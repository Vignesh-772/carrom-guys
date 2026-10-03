// One board of a career match (docs/design/career.md): a LocalSession with the
// player in seat 0 and the round's opponent in seat 1, wearing the career
// contract. When the board ends it moves the run on (CareerRun) and fills the
// result screen's words: the headline under the banner and the label of the
// button that continues the run (the next board, the next round, the final,
// another go after a loss).
//
// Leaving a board is not losing it. The run waits at the round reached, as a
// player who quits a tournament and comes back expects.
using System;
using Carrom.Core;
using Carrom.Game.Play;

namespace Carrom.Game.Career
{
    public sealed class CareerSession : ICareerSession
    {
        /// <summary>The player's seat; the opponent sits in seat 1.</summary>
        public const int Me = 0;

        readonly IMatchSession _inner;
        readonly CareerRun _run;
        readonly Action<CareerSession, BoardResult> _recorded;
        bool _quit;
        bool _ended;

        public string EventId => _run.Event.Id;
        public string Headline { get; }
        public string Detail { get; }

        public CareerTable.Event Event => _run.Event;
        /// <summary>The round this board belongs to (0-based) and its number within the round (from 1).</summary>
        public int RoundIndex { get; }
        public int BoardNumber { get; }
        public string OpponentName { get; }
        /// <summary>Set when the board has ended (not when it was left).</summary>
        public BoardResult Result { get; private set; }
        /// <summary>The next Street match, for a Street win's "Next match"; null otherwise.</summary>
        public string NextEventId { get; }
        /// <summary>What the result screen's main button plays: this event's run, or the next Street match.</summary>
        public string ContinueEventId => Result != null && Result.Step == RunStep.EventWon && NextEventId != null ? NextEventId : EventId;

        public GameState State => _inner.State;
        public SeatInfo[] Seats => _inner.Seats;
        public int Viewer => _inner.Viewer;

        public event Action<ResolvedShot> ShotResolved { add => _inner.ShotResolved += value; remove => _inner.ShotResolved -= value; }
        public event Action<int, long> TurnStarted { add => _inner.TurnStarted += value; remove => _inner.TurnStarted -= value; }
        public event Action<int, ShotInput> AimChanged { add => _inner.AimChanged += value; remove => _inner.AimChanged -= value; }
        public event Action<int, GameState> TurnSkipped { add => _inner.TurnSkipped += value; remove => _inner.TurnSkipped -= value; }
        public event Action<GameState> StateReplaced { add => _inner.StateReplaced += value; remove => _inner.StateReplaced -= value; }
        public event Action<string> Notice { add => _inner.Notice += value; remove => _inner.Notice -= value; }
        public event Action<GameOverInfo> Ended;

        /// <param name="inner">The board itself: a LocalSession with the player in seat 0.</param>
        /// <param name="recorded">Told of each board's result, before Ended, so the run and any title are saved first.</param>
        public CareerSession(IMatchSession inner, CareerRun run, string opponentName, string nextEventId, Action<CareerSession, BoardResult> recorded)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _recorded = recorded;
            OpponentName = opponentName ?? "Your opponent";
            NextEventId = nextEventId;
            RoundIndex = run.Round;
            BoardNumber = run.BoardNumber;
            Headline = HeadlineOf(run.Event, run.CurrentRound);
            Detail = run.Boards > 1
                ? $"Board {run.BoardNumber} of {run.Boards}" + (run.BoardNumber > 1 ? " · " + Lead(run.BoardsWon, run.BoardsLost, OpponentName) : "")
                : "";
            _inner.Ended += OnBoardEnded;
        }

        /// <summary>"Royapuram Open · Semi-final"; a Street match is its own round.</summary>
        public static string HeadlineOf(CareerTable.Event e, CareerTable.Round round) =>
            e.Kind == CareerTable.EventKind.Match || round.Name == e.Name ? e.Name : $"{e.Name} · {round.Name}";

        /// <summary>The score of a best-of match, the leader's boards first: "You lead 1–0".</summary>
        public static string Lead(int mine, int theirs, string opponent) =>
            mine == theirs ? $"All square {mine}–{theirs}"
            : mine > theirs ? $"You lead {mine}–{theirs}"
            : $"{opponent} leads {theirs}–{mine}";

        void OnBoardEnded(GameOverInfo info)
        {
            if (_ended) return;
            _ended = true;
            if (!_quit)
            {
                bool won = info.Winners != null && Array.IndexOf(info.Winners, Me) >= 0;
                Result = _run.Record(won);
                Describe(info, Result);
                _recorded?.Invoke(this, Result);
            }
            Ended?.Invoke(info);
        }

        void Describe(GameOverInfo info, BoardResult r)
        {
            var e = _run.Event;
            bool match = e.Kind == CareerTable.EventKind.Match;
            switch (r.Step)
            {
                case RunStep.NextBoard:
                    info.ContinueLabel = "Next board";
                    info.Headline = Lead(r.BoardsWon, r.BoardsLost, OpponentName);
                    break;
                case RunStep.NextRound:
                {
                    var next = e.Rounds[r.RoundIndex + 1];
                    bool final = r.RoundIndex + 1 == e.Rounds.Count - 1;
                    info.ContinueLabel = final ? "Play the final" : "Next round";
                    info.Headline = $"Through to the {next.Name.ToLowerInvariant()}";
                    break;
                }
                case RunStep.EventWon:
                    info.ContinueLabel = NextEventId != null ? "Next match" : "Play again";
                    info.Headline = match ? $"You beat {OpponentName}!" : $"{e.Name} won!";
                    break;
                default:
                    info.ContinueLabel = "Try again";
                    info.Headline = match ? $"{OpponentName} wins this time" : $"Knocked out of the {e.Name}";
                    break;
            }
        }

        public void SubmitShot(ShotInput shot) => _inner.SubmitShot(shot);
        public void ReportAim(ShotInput aim) => _inner.ReportAim(aim);
        public void Tick(float deltaSeconds) => _inner.Tick(deltaSeconds);

        /// <summary>Leaving the board: the run stays where it was.</summary>
        public void Resign()
        {
            if (_ended) return;
            _quit = true;
            _inner.Resign();
        }

        public void Dispose()
        {
            _inner.Ended -= OnBoardEnded;
            _inner.Dispose();
        }
    }
}
