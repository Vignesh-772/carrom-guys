// Offline games: pass-and-play and against the computer. Everything is
// decided on this device by the same core the server uses online.
using System;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;

namespace Carrom.Game.Play
{
    public sealed class LocalSession : IMatchSession
    {
        public GameState State { get; private set; }
        public SeatInfo[] Seats { get; }
        public int Viewer { get; }

        public event Action<ResolvedShot> ShotResolved;
        public event Action<int, long> TurnStarted;
        public event Action<int, ShotInput> AimChanged;
#pragma warning disable CS0067 // Offline games never skip turns or get corrected.
        public event Action<int, GameState> TurnSkipped;
        public event Action<GameState> StateReplaced;
#pragma warning restore CS0067
        public event Action<string> Notice;
        public event Action<GameOverInfo> Ended;

        bool _started;
        bool _over;
        Task<ShotInput> _thinking;
        int _thinkingFor = -1;
        float _thinkClock;
        ShotInput _planned;
        bool _hasPlan;
        readonly int _seed = Environment.TickCount;

        public LocalSession(GameConfig config, SeatInfo[] seats)
        {
            State = new GameState(config);
            Seats = seats;
            int humans = seats.Count(s => s.Kind == SeatKind.Local);
            Viewer = humans == 1 ? Array.FindIndex(seats, s => s.Kind == SeatKind.Local) : -1;
        }

        public bool SubmitShot(ShotInput shot)
        {
            if (_over || State.Status.Over) return false;
            var error = State.Validate(shot);
            if (error.HasValue)
            {
                Notice?.Invoke("That shot isn't allowed");
                return false;
            }
            var before = State.Clone();
            int player = State.Turn;
            var outcome = Rules.ApplyShot(State, shot);
            ShotResolved?.Invoke(new ResolvedShot { Player = player, Shot = shot, Before = before, After = State.Clone(), Outcome = outcome });
            AfterShot();
            return true;
        }

        void AfterShot()
        {
            if (State.Status.Over)
            {
                _over = true;
                Ended?.Invoke(new GameOverInfo { Winners = State.Status.Winners.ToArray(), Reason = "finished" });
                return;
            }
            StartTurn();
        }

        void StartTurn()
        {
            _hasPlan = false;
            _thinking = null;
            _thinkingFor = -1;
            TurnStarted?.Invoke(State.Turn, -1);
        }

        public void ReportAim(ShotInput aim)
        {
        }

        public void Resign()
        {
            if (_over) return;
            _over = true;
            int me = Viewer >= 0 ? Viewer : State.Turn;
            var winners = ResignWinners(State, me);
            Ended?.Invoke(new GameOverInfo { Winners = winners, Reason = "resigned" });
        }

        /// <summary>
        /// Who wins when <paramref name="resigner"/> gives up. Colour games go to the other side.
        /// Freestyle goes to the best score among the rest, ties sharing: with 3 or 4 at the
        /// board, crowning everyone else would make a winner of someone behind on points, and
        /// the server decides a Freestyle game that ends a player short the same way.
        /// </summary>
        public static int[] ResignWinners(GameState state, int resigner)
        {
            var others = Enumerable.Range(0, state.Config.Players).Where(p => p != resigner).ToArray();
            if (state.Config.Mode != Mode.Freestyle)
                return others.Where(p => state.TeamOf(p) != state.TeamOf(resigner)).ToArray();
            int best = others.Max(p => state.Scores[p]);
            return others.Where(p => state.Scores[p] == best).ToArray();
        }

        public void Tick(float dt)
        {
            if (!_started)
            {
                _started = true;
                StartTurn();
                return;
            }
            if (_over) return;
            var seat = Seats[State.Turn];
            if (seat.Kind != SeatKind.Computer) return;

            if (_thinkingFor != (int)State.ShotNumber)
            {
                _thinkingFor = (int)State.ShotNumber;
                _thinkClock = 0;
                var snapshot = State.Clone();
                int level = seat.Level, seed = _seed + (int)State.ShotNumber * 7919;
                string style = seat.Style;
                _thinking = Task.Run(() =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var plan = ShotPlanner.Plan(snapshot, level, seed, style);
                    UnityEngine.Debug.Log($"[carrom] computer (strength {level}, {style ?? "steady"}) planned shot {snapshot.ShotNumber} in {clock.ElapsedMilliseconds} ms");
                    GameEvents.PlannerTimed(clock.ElapsedMilliseconds);
                    return plan;
                });
                return;
            }

            _thinkClock += dt;
            if (!_hasPlan && _thinking != null && _thinking.IsCompleted)
            {
                // The computer plans once per shot, so a plan the rules would
                // reject must be replaced here or it would wait forever.
                bool planned = _thinking.Status == TaskStatus.RanToCompletion;
                _planned = planned ? _thinking.Result : default;
                if (!planned || State.Validate(_planned).HasValue)
                {
                    // Reading the fault also observes it, so it is not left for the finaliser.
                    if (!planned)
                    {
                        var fault = _thinking.Exception?.GetBaseException();
                        UnityEngine.Debug.LogWarning($"[carrom] the computer's planner failed ({fault?.Message}); playing straight instead");
                        Crash.Report(fault ?? new InvalidOperationException("planner " + _thinking.Status), "planner",
                            ("level", seat.Level), ("style", seat.Style ?? "steady"), ("shot", State.ShotNumber));
                    }
                    else
                    {
                        UnityEngine.Debug.LogWarning($"[carrom] computer planned an illegal shot ({State.Validate(_planned)}); playing straight instead");
                        Crash.Failure("PlannerIllegalShot", $"planned {State.Validate(_planned)}", "planner",
                            ("level", seat.Level), ("style", seat.Style ?? "steady"), ("shot", State.ShotNumber));
                    }
                    _planned = new ShotInput { Place = AimInput.DefaultPlace(State), DirX = 0, DirY = 1000, Power = 600 };
                }
                _hasPlan = true;
                _thinkClock = 0;
            }
            if (!_hasPlan) return;

            // Let people see the computer line up: slide to the spot, then draw the shot back.
            const float slide = 0.6f, pull = 0.7f;
            if (_thinkClock < slide + pull)
            {
                float t = _thinkClock / slide;
                var aim = _planned;
                if (_thinkClock < slide)
                {
                    aim.Place = (long)(_planned.Place * Math.Min(1f, t));
                    aim.Power = 0;
                }
                else
                {
                    aim.Power = (int)(_planned.Power * Math.Min(1f, (_thinkClock - slide) / pull));
                }
                AimChanged?.Invoke(State.Turn, aim);
                return;
            }
            _hasPlan = false;
            SubmitShot(_planned);
        }

        public void Dispose()
        {
        }
    }
}
