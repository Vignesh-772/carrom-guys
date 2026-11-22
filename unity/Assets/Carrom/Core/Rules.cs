// Mirror of core-rs/src/rules.rs. Game state and the three rule sets.
//
// The server runs the Rust original to decide what a shot meant; this twin
// runs on the phone to animate shots, drive the offline game and plan the
// computer's moves. Keep every branch in the same order as the Rust — the
// order of `Returned` entries and of centre-return spots is observable.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Carrom.Core
{
    public enum Mode
    {
        Freestyle,
        Classic,
        DiscPool,
    }

    public struct GameConfig
    {
        public Mode Mode;
        /// <summary>2 or 4, or 3 in Freestyle: see <see cref="IsSupported"/>.</summary>
        public int Players;
        public int TargetPoints;

        public GameConfig(Mode mode, int players)
        {
            Mode = mode;
            Players = players;
            TargetPoints = 160;
        }

        /// <summary>
        /// Whether this many players can play this mode. Classic and Disc Pool are
        /// white against black with partners opposite (TeamOf is player % 2), so 3
        /// would be two against one: they take 2 or 4. Freestyle takes 3 as well.
        /// The one rule every count check uses, as in core-rs.
        /// </summary>
        public bool IsSupported => Players == 2 || Players == 4 || (Players == 3 && Mode == Mode.Freestyle);
    }

    public enum QueenState
    {
        OnBoard,
        Pending,
        Covered,
    }

    /// <summary>Owner is a player in Freestyle, a team (0 white, 1 black) otherwise.</summary>
    public struct Queen : IEquatable<Queen>
    {
        public QueenState State;
        public int By;

        public static readonly Queen OnBoard = new Queen { State = QueenState.OnBoard };
        public static Queen Pending(int by) => new Queen { State = QueenState.Pending, By = by };
        public static Queen Covered(int by) => new Queen { State = QueenState.Covered, By = by };

        public bool Equals(Queen o) => State == o.State && (State == QueenState.OnBoard || By == o.By);
        public override bool Equals(object obj) => obj is Queen q && Equals(q);
        public override int GetHashCode() => HashCode.Combine(State, State == QueenState.OnBoard ? 0 : By);
        public static bool operator ==(Queen a, Queen b) => a.Equals(b);
        public static bool operator !=(Queen a, Queen b) => !a.Equals(b);
    }

    public sealed class Status
    {
        public bool Over;
        /// <summary>Winning players (not teams). Empty while playing.</summary>
        public List<int> Winners = new List<int>();

        public static Status Playing() => new Status();
        public static Status Finished(IEnumerable<int> winners) => new Status { Over = true, Winners = winners.ToList() };
        public Status Clone() => new Status { Over = Over, Winners = new List<int>(Winners) };
    }

    public struct Piece
    {
        public long X;
        public long Y;
        public bool OnBoard;

        public V2 Pos => new V2(X, Y);
    }

    public struct ShotInput
    {
        public long Place;
        public long DirX;
        public long DirY;
        /// <summary>1..=1000, per mille of full power.</summary>
        public int Power;
    }

    public enum ShotError
    {
        GameOver,
        BadPower,
        BadDirection,
        OffBaseline,
        Overlap,
    }

    public static class ShotErrorCodes
    {
        public static string Code(this ShotError e) => e switch
        {
            ShotError.GameOver => "game_over",
            ShotError.BadPower => "bad_power",
            ShotError.BadDirection => "bad_direction",
            ShotError.OffBaseline => "off_baseline",
            _ => "overlap",
        };
    }

    public sealed class ShotRejectedException : Exception
    {
        public readonly ShotError Error;
        public ShotRejectedException(ShotError error) : base(error.Code()) => Error = error;
    }

    public sealed class ShotOutcome
    {
        public int Shooter;
        public List<int> Pocketed = new List<int>();
        public List<int> Returned = new List<int>();
        public bool Foul;
        public bool Continues;
        public int? FirstContact;
        public int Steps;
    }

    public sealed class GameState
    {
        public const long DirLimit = 1L << 20;
        public const int MaxPower = 1000;

        public GameConfig Config;
        public Piece[] Pieces = new Piece[Layout.BodyCount];
        public int Turn;
        public long ShotNumber;
        public int[] Scores = new int[4];
        public int[] CreditedTo = new int[Layout.BodyCount];
        public Queen Queen = Queen.OnBoard;
        public int[] Dues = new int[4];
        public Status Status = Status.Playing();

        public GameState() { }

        public GameState(GameConfig config)
        {
            if (!config.IsSupported)
                throw new ArgumentException("carrom is played by 2 or 4, or by 3 in Freestyle", nameof(config));
            Config = config;
            var open = Layout.Opening();
            for (int id = 1; id < Layout.BodyCount; id++)
                Pieces[id] = new Piece { X = open[id].X, Y = open[id].Y, OnBoard = true };
            for (int id = 0; id < Layout.BodyCount; id++) CreditedTo[id] = -1;
        }

        public GameState Clone() => new GameState
        {
            Config = Config,
            Pieces = (Piece[])Pieces.Clone(),
            Turn = Turn,
            ShotNumber = ShotNumber,
            Scores = (int[])Scores.Clone(),
            CreditedTo = (int[])CreditedTo.Clone(),
            Queen = Queen,
            Dues = (int[])Dues.Clone(),
            Status = Status.Clone(),
        };

        /// <summary>2 sit opposite; 3 and 4 go round from the bottom, so with 3 the left side is empty.</summary>
        public int SeatOf(int player) => Config.Players == 2 ? player * 2 : player;
        /// <summary>Classic and Disc Pool only, which are never played by 3.</summary>
        public int TeamOf(int player) => player % 2;
        public int NextPlayer() => (Turn + 1) % Config.Players;

        public ShotError? CheckPlacement(long place) => CheckPlacementOn(Pieces, SeatOf(Turn), place);

        public ShotError? Validate(ShotInput shot)
        {
            if (Status.Over) return ShotError.GameOver;
            return CheckAim(shot) ?? CheckPlacement(shot.Place);
        }

        public Body[] Launch(ShotInput shot)
        {
            var error = Validate(shot);
            if (error.HasValue) throw new ShotRejectedException(error.Value);
            return LaunchBodies(Pieces, SeatOf(Turn), shot);
        }

        // The parts of a strike that do not depend on match rules. Journey
        // stages (Challenge.cs) validate, launch and return coins through
        // these same functions, mirroring core-rs rules.rs.

        /// <summary>Power and aim checks for any strike, in the order a match reports them.</summary>
        internal static ShotError? CheckAim(ShotInput shot)
        {
            if (shot.Power < 1 || shot.Power > MaxPower) return ShotError.BadPower;
            // Compared without Math.Abs: Math.Abs(long.MinValue) throws, while the
            // Rust twin must refuse that value like any other out of range.
            if (shot.DirY < 0 || (shot.DirX == 0 && shot.DirY == 0) || shot.DirX < -DirLimit || shot.DirX > DirLimit || shot.DirY > DirLimit)
                return ShotError.BadDirection;
            return null;
        }

        /// <summary>Whether a striker at <paramref name="place"/> on a seat's baseline is on the line and clear of every piece.</summary>
        internal static ShotError? CheckPlacementOn(Piece[] pieces, int seat, long place)
        {
            if (place < -Params.BaselineHalf || place > Params.BaselineHalf) return ShotError.OffBaseline;
            V2 at = Layout.StrikerPosition(seat, place);
            long reach = Params.StrikerRadius + Params.CoinRadius;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (pieces[id].OnBoard && pieces[id].Pos.Sub(at).Len2 < reach * reach) return ShotError.Overlap;
            }
            return null;
        }

        /// <summary>The striker's starting velocity for a shot from a seat, in board coordinates.</summary>
        internal static V2 LaunchVelocity(int seat, ShotInput shot)
        {
            long len = Fixed.Isqrt(shot.DirX * shot.DirX + shot.DirY * shot.DirY);
            var unitLocal = new V2(shot.DirX * Fixed.Q16 / len, shot.DirY * Fixed.Q16 / len);
            long speed = Params.MaxSpeed * shot.Power / MaxPower;
            return Layout.SeatToWorld(seat, unitLocal).ScaleQ16(speed);
        }

        /// <summary>Bodies at rest where the pieces lie, plus the striker launched from a seat. The shot must be valid.</summary>
        internal static Body[] LaunchBodies(Piece[] pieces, int seat, ShotInput shot)
        {
            var bodies = new Body[Layout.BodyCount];
            for (int id = 0; id < Layout.BodyCount; id++)
                bodies[id] = new Body { Pos = pieces[id].Pos, Vel = V2.Zero, OnBoard = pieces[id].OnBoard };
            bodies[Layout.Striker] = new Body
            {
                Pos = Layout.StrikerPosition(seat, shot.Place),
                Vel = LaunchVelocity(seat, shot),
                OnBoard = true,
            };
            return bodies;
        }

        /// <summary>Where a coin returned to the centre goes: the centre, or the nearest candidate spot that overlaps no piece on the board.</summary>
        internal static V2 FreeCentreSpot(Piece[] pieces, int id)
        {
            long r = Layout.Radius(id);
            foreach (V2 spot in Layout.CentreCandidates())
            {
                bool free = true;
                for (int other = 1; other < Layout.BodyCount; other++)
                {
                    if (other == id || !pieces[other].OnBoard) continue;
                    long reach = r + Layout.Radius(other);
                    if (pieces[other].Pos.Sub(spot).Len2 < reach * reach)
                    {
                        free = false;
                        break;
                    }
                }
                if (free) return spot;
            }
            throw new InvalidOperationException("no free spot near the centre — impossible with nineteen coins");
        }

        public ShotOutcome Settle(Body[] bodies, SimResult sim)
        {
            for (int id = 1; id < Layout.BodyCount; id++)
                Pieces[id] = new Piece { X = bodies[id].Pos.X, Y = bodies[id].Pos.Y, OnBoard = bodies[id].OnBoard };
            Pieces[Layout.Striker] = new Piece { X = 0, Y = 0, OnBoard = false };

            var outcome = new ShotOutcome
            {
                Shooter = Turn,
                Pocketed = new List<int>(sim.Pocketed),
                Foul = sim.Pocketed.Contains(Layout.Striker),
                FirstContact = sim.FirstContact,
                Steps = sim.Steps,
            };
            var fallen = sim.Pocketed.Where(id => id != Layout.Striker).ToList();

            if (Config.Mode == Mode.Freestyle) ResolveFreestyle(fallen, outcome);
            else ResolveColours(fallen, outcome);

            ShotNumber++;
            DecideWinner();
            if (!Status.Over && !outcome.Continues) Turn = NextPlayer();
            return outcome;
        }

        /// <summary>A turn that ran out of time: nothing moves, a pending queen goes back.</summary>
        public void SkipTurn()
        {
            if (Status.Over) return;
            int owner = OwnerOf(Turn);
            if (Queen == Queen.Pending(owner))
            {
                ReturnToCentre(Layout.Queen, new List<int>());
                Queen = Queen.OnBoard;
            }
            ShotNumber++;
            Turn = NextPlayer();
        }

        public int OwnerOf(int player) => Config.Mode == Mode.Freestyle ? player : TeamOf(player);

        public int CoinsOnBoard()
        {
            int n = 0;
            for (int id = 1; id < Layout.Queen; id++) if (Pieces[id].OnBoard) n++;
            return n;
        }

        void ResolveFreestyle(List<int> fallen, ShotOutcome outcome)
        {
            int p = outcome.Shooter;
            bool queenFell = fallen.Contains(Layout.Queen);
            var coins = fallen.Where(id => id != Layout.Queen).ToList();

            if (outcome.Foul)
            {
                foreach (int id in fallen) ReturnToCentre(id, outcome.Returned);
                if (Queen == Queen.Pending(p))
                {
                    ReturnToCentre(Layout.Queen, outcome.Returned);
                    Queen = Queen.OnBoard;
                }
                int paid = -1;
                for (int id = Layout.Queen - 1; id >= 1; id--)
                {
                    if (CreditedTo[id] == p)
                    {
                        paid = id;
                        break;
                    }
                }
                if (paid >= 0)
                {
                    Scores[p] -= CoinPoints(paid);
                    CreditedTo[paid] = -1;
                    ReturnToCentre(paid, outcome.Returned);
                }
                else
                {
                    Dues[p] = Math.Min(255, Dues[p] + 1);
                }
                return;
            }

            foreach (int id in coins)
            {
                if (Dues[p] > 0)
                {
                    Dues[p]--;
                    ReturnToCentre(id, outcome.Returned);
                }
                else
                {
                    Scores[p] += CoinPoints(id);
                    CreditedTo[id] = p;
                }
            }

            if (queenFell)
            {
                if (coins.Count > 0 || CoinsOnBoard() == 0) CoverQueenFreestyle(p);
                else Queen = Queen.Pending(p);
            }
            else if (Queen == Queen.Pending(p))
            {
                if (coins.Count == 0)
                {
                    ReturnToCentre(Layout.Queen, outcome.Returned);
                    Queen = Queen.OnBoard;
                }
                else
                {
                    CoverQueenFreestyle(p);
                }
            }
            outcome.Continues = fallen.Count > 0;
        }

        void CoverQueenFreestyle(int p)
        {
            Queen = Queen.Covered(p);
            Scores[p] += 50;
            CreditedTo[Layout.Queen] = p;
        }

        void ResolveColours(List<int> fallen, ShotOutcome outcome)
        {
            int team = TeamOf(outcome.Shooter);
            Kind ownKind = team == 0 ? Kind.White : Kind.Black;
            bool strict = Config.Mode == Mode.Classic;
            var own = fallen.Where(id => Layout.KindOf(id) == ownKind).ToList();
            int ownBefore = OwnPocketed(team) - own.Count;
            bool queenFell = fallen.Contains(Layout.Queen);
            int ownKept = 0;
            bool queenCounts = false;

            if (outcome.Foul)
            {
                foreach (int id in own) ReturnToCentre(id, outcome.Returned);
                if (queenFell) ReturnToCentre(Layout.Queen, outcome.Returned);
                if (Queen == Queen.Pending(team))
                {
                    ReturnToCentre(Layout.Queen, outcome.Returned);
                    Queen = Queen.OnBoard;
                }
                int penalty = -1;
                for (int id = Layout.Queen - 1; id >= 1; id--)
                {
                    if (Layout.KindOf(id) == ownKind && !Pieces[id].OnBoard)
                    {
                        penalty = id;
                        break;
                    }
                }
                if (penalty >= 0) ReturnToCentre(penalty, outcome.Returned);
                else if (strict) Dues[team] = Math.Min(255, Dues[team] + 1);
            }
            else
            {
                ownKept = own.Count;
                if (strict)
                {
                    foreach (int id in own)
                    {
                        if (Dues[team] == 0) break;
                        Dues[team]--;
                        ReturnToCentre(id, outcome.Returned);
                        ownKept--;
                    }
                }

                if (queenFell)
                {
                    if (strict && ownBefore == 0 && ownKept == 0)
                    {
                        ReturnToCentre(Layout.Queen, outcome.Returned);
                    }
                    else if (ownKept > 0)
                    {
                        Queen = Queen.Covered(team);
                        queenCounts = true;
                    }
                    else
                    {
                        Queen = Queen.Pending(team);
                        queenCounts = true;
                    }
                }
                else if (Queen == Queen.Pending(team))
                {
                    if (ownKept > 0)
                    {
                        Queen = Queen.Covered(team);
                    }
                    else
                    {
                        ReturnToCentre(Layout.Queen, outcome.Returned);
                        Queen = Queen.OnBoard;
                    }
                }
            }

            bool lastCoinReturned = false;
            if (Queen.State != QueenState.Covered)
            {
                foreach (var (colour, colourTeam) in new[] { (Kind.White, 0), (Kind.Black, 1) })
                {
                    if (OwnPocketed(colourTeam) != Layout.CoinsPerColour) continue;
                    for (int k = fallen.Count - 1; k >= 0; k--)
                    {
                        if (Layout.KindOf(fallen[k]) == colour)
                        {
                            ReturnToCentre(fallen[k], outcome.Returned);
                            lastCoinReturned |= colour == ownKind;
                            break;
                        }
                    }
                }
            }

            outcome.Continues = !outcome.Foul && (ownKept > 0 || queenCounts) && !lastCoinReturned;
        }

        /// <summary>Coins of a team's colour that are off the board.</summary>
        public int OwnPocketed(int team)
        {
            int from = team == 0 ? 1 : 10, to = team == 0 ? 10 : 19;
            int n = 0;
            for (int id = from; id < to; id++) if (!Pieces[id].OnBoard) n++;
            return n;
        }

        /// <summary>
        /// A player's score as the board shows it: Freestyle points, or in Classic and Disc Pool
        /// the coins of their colour off the board, out of 9. A tournament bracket's scores are
        /// this, computed by the server (core-rs's score_of), so they read as the table did.
        /// </summary>
        public int ScoreOf(int player)
        {
            if (Config.Mode != Mode.Freestyle) return OwnPocketed(TeamOf(player));
            return player >= 0 && player < Scores.Length ? Scores[player] : 0;
        }

        void DecideWinner()
        {
            if (Status.Over) return;
            if (Config.Mode == Mode.Freestyle)
            {
                int n = Config.Players;
                int best = 0;
                for (int p = 0; p < n; p++) best = p == 0 ? Scores[0] : Math.Max(best, Scores[p]);
                bool boardClear = CoinsOnBoard() == 0 && !Pieces[Layout.Queen].OnBoard;
                if (best >= Config.TargetPoints || boardClear)
                {
                    var winners = new List<int>();
                    for (int p = 0; p < n; p++) if (Scores[p] == best) winners.Add(p);
                    Status = Status.Finished(winners);
                }
            }
            else
            {
                if (Queen.State != QueenState.Covered) return;
                for (int team = 0; team < 2; team++)
                {
                    if (OwnPocketed(team) == Layout.CoinsPerColour)
                    {
                        var winners = new List<int>();
                        for (int p = 0; p < Config.Players; p++) if (TeamOf(p) == team) winners.Add(p);
                        Status = Status.Finished(winners);
                        return;
                    }
                }
            }
        }

        void ReturnToCentre(int id, List<int> returned)
        {
            V2 spot = FreeCentreSpot(Pieces, id);
            Pieces[id] = new Piece { X = spot.X, Y = spot.Y, OnBoard = true };
            if (Config.Mode == Mode.Freestyle && id != Layout.Queen) CreditedTo[id] = -1;
            returned.Add(id);
        }

        public static int CoinPoints(int id) => Layout.KindOf(id) switch
        {
            Kind.White => 20,
            Kind.Black => 10,
            Kind.Queen => 50,
            _ => 0,
        };
    }

    public static class Rules
    {
        /// <summary>
        /// Validate, simulate and resolve one shot. <paramref name="onStep"/>
        /// receives the bodies after every physics step.
        /// </summary>
        public static ShotOutcome ApplyShot(GameState state, ShotInput shot, Action<int, Body[]> onStep = null)
        {
            var bodies = state.Launch(shot);
            var sim = Physics.Simulate(bodies, onStep);
            return state.Settle(bodies, sim);
        }

        /// <summary>Like <see cref="ApplyShot"/>, also returning the raw simulation (events for sound and effects).</summary>
        public static ShotOutcome ApplyShot(GameState state, ShotInput shot, out SimResult sim, Action<int, Body[]> onStep = null)
        {
            var bodies = state.Launch(shot);
            sim = Physics.Simulate(bodies, onStep);
            return state.Settle(bodies, sim);
        }
    }
}
