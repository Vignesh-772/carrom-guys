// A Journey stage on the table: a solo board where the player is always to
// move, a goal, a strike limit and star thresholds (docs/design/journey.md).
// Carrom.Core.Challenge decides every strike exactly as the server's replay
// will, so the stars shown at the end are the stars the server grants.
//
// The table only understands GameState, so the stage's pieces are mirrored
// into one (seat 0, the bottom baseline, as a stage is struck). Frames are
// pure physics and identical either way; the mirrored After is the stage's
// authority, so shots are marked RulesFree and the renderer does not compare
// them against a match-rules replay.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;

namespace Carrom.Game.Progression
{
    public sealed class ChallengeSession : IChallengeSession
    {
        readonly JourneyStage _stage;
        readonly ChallengeState _state;
        readonly IProgression _progress;
        readonly List<ShotInput> _shots = new List<ShotInput>();
        bool _started;
        bool _over;

        public GameState State { get; private set; }
        public SeatInfo[] Seats { get; }
        public int Viewer => ChallengeState.Seat;

        public string StageId => _stage.Id;
        public string Brief => _stage.Brief;
        public int ShotsUsed => _state.ShotsUsed;
        public int ShotsAllowed => _stage.Shots;
        public int[] StarThresholds => (int[])_stage.Stars.Clone();
        public string ProgressText => Describe(_stage, _state);

        /// <summary>The stage's own state (strikes, fouls, goal progress, status).</summary>
        public ChallengeState Attempt => _state;
        /// <summary>Every strike played so far, in order: what is sent to the server.</summary>
        public IReadOnlyList<ShotInput> Shots => _shots;

        public event Action<ResolvedShot> ShotResolved;
        public event Action<int, long> TurnStarted;
#pragma warning disable CS0067 // Nobody else plays, nothing is skipped or corrected.
        public event Action<int, ShotInput> AimChanged;
        public event Action<int, GameState> TurnSkipped;
        public event Action<GameState> StateReplaced;
#pragma warning restore CS0067
        public event Action<string> Notice;
        public event Action<GameOverInfo> Ended;

        /// <param name="progress">Where a won stage is reported; Progress.Service when null.</param>
        public ChallengeSession(JourneyStage stage, IProgression progress = null, string playerName = null)
        {
            _stage = stage ?? throw new ArgumentNullException(nameof(stage));
            _state = new ChallengeState(stage);
            _progress = progress;
            Seats = new[] { new SeatInfo { Name = playerName ?? Settings.PlayerName, Kind = SeatKind.Local } };
            State = Mirror(_state);
        }

        /// <summary>Starts a stage on the table; the result screen's rematch plays it again from the start.</summary>
        public static void Start(App app, string stageId)
        {
            if (app == null) return;
            var service = Progress.Service as ProgressionService;
            var journey = service?.Journey ?? GameData.FromResources().Journey;
            var stage = journey.Stage(stageId);
            if (stage == null)
            {
                UnityEngine.Debug.LogWarning($"[carrom] no Journey stage {stageId}");
                return;
            }
            app.StartSession(new ChallengeSession(stage), () => Start(app, stageId));
        }

        public bool SubmitShot(ShotInput shot)
        {
            if (_over || _state.Status.IsOver) return false;
            var error = _state.Validate(shot);
            if (error.HasValue)
            {
                Notice?.Invoke(Net.Friendly.ShotRejected(error.Value.Code()));
                return false;
            }
            var before = State.Clone();
            var outcome = Carrom.Core.Challenge.ApplyShot(_state, shot);
            _shots.Add(shot);
            State = Mirror(_state);
            ShotResolved?.Invoke(new ResolvedShot
            {
                RulesFree = true,
                Player = ChallengeState.Seat,
                Shot = shot,
                Before = before,
                After = State.Clone(),
                Outcome = new ShotOutcome
                {
                    Shooter = ChallengeState.Seat,
                    Pocketed = new List<int>(outcome.Pocketed),
                    Returned = new List<int>(outcome.Returned),
                    Foul = outcome.Foul,
                    // "Shoot again" is the match's word for keeping the turn; in a stage the turn is always yours.
                    Continues = !outcome.Foul && !outcome.Status.IsOver && outcome.Pocketed.Any(id => id != Layout.Striker),
                    FirstContact = outcome.FirstContact,
                    Steps = outcome.Steps,
                },
            });
            if (_state.Status.IsOver) Finish();
            else TurnStarted?.Invoke(ChallengeState.Seat, -1);
            return true;
        }

        void Finish()
        {
            _over = true;
            var status = _state.Status;
            bool won = status.Phase == ChallengePhase.Won;
            int stars = won ? status.Stars : 0;
            if (won)
            {
                // Reported before the result shows, so the map and the result already hold the stars.
                (_progress ?? Progress.Service)?.ReportStage(new StageResult
                {
                    StageId = _stage.Id,
                    Shots = new List<ShotInput>(_shots),
                    Stars = stars,
                });
            }
            Ended?.Invoke(new GameOverInfo
            {
                Winners = won ? new[] { ChallengeState.Seat } : new int[0],
                Reason = won ? "cleared" : Carrom.Core.Challenge.ReasonName(status.Reason),
                StageId = _stage.Id,
                Stars = stars,
            });
        }

        public void ReportAim(ShotInput aim)
        {
        }

        public void Resign()
        {
            if (_over) return;
            _over = true;
            Ended?.Invoke(new GameOverInfo { Winners = new int[0], Reason = "resigned", StageId = _stage.Id, Stars = 0 });
        }

        public void Tick(float deltaSeconds)
        {
            if (_started || _over) return;
            _started = true;
            TurnStarted?.Invoke(ChallengeState.Seat, -1);
        }

        public void Dispose()
        {
        }

        /// <summary>The stage's pieces as a two-seat Freestyle state, seat 0 to move, its points as player 0's score.</summary>
        public static GameState Mirror(ChallengeState c)
        {
            var s = new GameState(new GameConfig(Mode.Freestyle, 2));
            for (int id = 0; id < Layout.BodyCount; id++)
            {
                s.Pieces[id] = c.Pieces[id];
                s.CreditedTo[id] = id != Layout.Striker && c.Placed[id] && !c.Pieces[id].OnBoard ? ChallengeState.Seat : -1;
            }
            s.Turn = ChallengeState.Seat;
            s.ShotNumber = c.ShotsUsed;
            s.Scores[ChallengeState.Seat] = c.Points;
            s.Queen = c.Queen switch
            {
                QueenState.Pending => Queen.Pending(ChallengeState.Seat),
                QueenState.Covered => Queen.Covered(ChallengeState.Seat),
                _ => Queen.OnBoard,
            };
            if (c.Status.IsOver)
                s.Status = c.Status.Phase == ChallengePhase.Won ? Status.Finished(new[] { ChallengeState.Seat }) : Status.Finished(new int[0]);
            return s;
        }

        /// <summary>Goal progress for the HUD, e.g. "2 / 3 whites".</summary>
        public static string Describe(JourneyStage stage, ChallengeState state)
        {
            var (have, need) = state.Progress();
            var g = stage.Goal;
            switch (g.Type)
            {
                case GoalType.PocketAll:
                case GoalType.PocketCount:
                    return $"{have} / {need} {KindsName(g.Kinds, need)}";
                case GoalType.QueenCover:
                    return have >= need ? "Queen covered" : state.Queen == QueenState.Pending ? "Queen pocketed: cover it" : "Cover the queen";
                case GoalType.CushionPot:
                    return $"{have} / {need} cushion {(need == 1 ? "pot" : "pots")}";
                case GoalType.SingleStrike:
                    return $"Best strike: {have} / {need} coins";
                default:
                    return $"{have} / {need} points";
            }
        }

        static string KindsName(List<Kind> kinds, int count)
        {
            bool one = count == 1;
            if (kinds.Count == 1)
            {
                switch (kinds[0])
                {
                    case Kind.White: return one ? "white" : "whites";
                    case Kind.Black: return one ? "black" : "blacks";
                    case Kind.Queen: return "queen";
                }
            }
            return one ? "coin" : "coins";
        }
    }
}
