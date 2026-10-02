// Mirror of core-rs/src/challenge.rs: Journey stages, solo puzzles with a
// fixed layout, a goal and a strike limit (docs/design/journey.md).
//
// The server replays a player's strikes with the Rust original before it
// grants stars, so this twin must agree with it to the bit: a stage strikes
// exactly as a match does (the same GameState helpers), and Settle follows
// the contract's eight steps in the same order as the Rust.
// conformance/journey_corpus.json says when the two drift.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    public enum FailReason
    {
        /// <summary>A forbidden kind fell on a strike that was not a foul.</summary>
        Forbidden,
        /// <summary>The strike limit ran out before the goal was met.</summary>
        OutOfShots,
    }

    public enum ChallengePhase
    {
        Playing,
        Won,
        Failed,
    }

    public struct ChallengeStatus : IEquatable<ChallengeStatus>
    {
        public ChallengePhase Phase;
        /// <summary>Won: 1 to 3.</summary>
        public int Stars;
        /// <summary>Failed: why.</summary>
        public FailReason Reason;

        public static ChallengeStatus Playing => default;
        public static ChallengeStatus Won(int stars) => new ChallengeStatus { Phase = ChallengePhase.Won, Stars = stars };
        public static ChallengeStatus Failed(FailReason reason) => new ChallengeStatus { Phase = ChallengePhase.Failed, Reason = reason };

        public bool IsOver => Phase != ChallengePhase.Playing;

        public bool Equals(ChallengeStatus o) => Phase == o.Phase
            && (Phase != ChallengePhase.Won || Stars == o.Stars)
            && (Phase != ChallengePhase.Failed || Reason == o.Reason);
        public override bool Equals(object obj) => obj is ChallengeStatus s && Equals(s);
        public override int GetHashCode() => HashCode.Combine(Phase, Phase == ChallengePhase.Won ? Stars : 0, Phase == ChallengePhase.Failed ? (int)Reason : 0);
        public static bool operator ==(ChallengeStatus a, ChallengeStatus b) => a.Equals(b);
        public static bool operator !=(ChallengeStatus a, ChallengeStatus b) => !a.Equals(b);
        public override string ToString() => Phase switch
        {
            ChallengePhase.Won => $"won ({Stars} stars)",
            ChallengePhase.Failed => $"failed ({Challenge.ReasonName(Reason)})",
            _ => "playing",
        };
    }

    /// <summary>What one strike did.</summary>
    public sealed class StrikeOutcome
    {
        /// <summary>Everything that fell, in order, including the striker.</summary>
        public List<int> Pocketed = new List<int>();
        /// <summary>Pieces put back in the centre, in order.</summary>
        public List<int> Returned = new List<int>();
        /// <summary>The striker fell.</summary>
        public bool Foul;
        /// <summary>The striker met a cushion (a recorded Cushion event) before any recorded hit on a piece.</summary>
        public bool CushionFirst;
        public int? FirstContact;
        public int Steps;
        /// <summary>The stage's status after the strike.</summary>
        public ChallengeStatus Status;
    }

    public sealed class ChallengeState
    {
        /// <summary>Stages are struck from seat 0, the bottom of the board.</summary>
        public const int Seat = 0;
        /// <summary>Points for a covered queen (whites and blacks score as in a match).</summary>
        public const int QueenPoints = 50;

        public JourneyStage Stage;
        /// <summary>Indexed by body id. The striker (0) is on the board only mid-strike.</summary>
        public Piece[] Pieces = new Piece[Layout.BodyCount];
        /// <summary>Which ids the stage placed. The others never take part.</summary>
        public bool[] Placed = new bool[Layout.BodyCount];
        public int ShotsUsed;
        public int Fouls;
        public QueenState Queen = QueenState.OnBoard;
        public int Points;
        public int CushionPots;
        public int BestSingle;
        public ChallengeStatus Status = ChallengeStatus.Playing;

        ChallengeState() { }

        /// <summary>A fresh attempt at <paramref name="stage"/>.</summary>
        public ChallengeState(JourneyStage stage)
        {
            Stage = stage;
            Pieces = PlacedPieces(stage);
            for (int id = 0; id < Layout.BodyCount; id++) Placed[id] = Pieces[id].OnBoard;
        }

        public ChallengeState Clone() => new ChallengeState
        {
            Stage = Stage,
            Pieces = (Piece[])Pieces.Clone(),
            Placed = (bool[])Placed.Clone(),
            ShotsUsed = ShotsUsed,
            Fouls = Fouls,
            Queen = Queen,
            Points = Points,
            CushionPots = CushionPots,
            BestSingle = BestSingle,
            Status = Status,
        };

        /// <summary>
        /// The bodies a layout places, by id: whites take 1..9, blacks 10..18 and
        /// the queen 19, in order of appearance. Unused ids stay off the board.
        /// </summary>
        public static Piece[] PlacedPieces(JourneyStage stage)
        {
            var pieces = new Piece[Layout.BodyCount];
            int white = 1, black = 10, queen = Layout.Queen;
            foreach (var p in stage.Pieces)
            {
                int id;
                switch (p.Kind)
                {
                    case Kind.White:
                        if (white >= 10) throw new FormatException($"stage {stage.Id}: too many white pieces");
                        id = white++;
                        break;
                    case Kind.Black:
                        if (black >= Layout.Queen) throw new FormatException($"stage {stage.Id}: too many black pieces");
                        id = black++;
                        break;
                    case Kind.Queen:
                        if (queen >= Layout.BodyCount) throw new FormatException($"stage {stage.Id}: too many queen pieces");
                        id = queen++;
                        break;
                    default:
                        throw new FormatException($"stage {stage.Id}: a layout cannot place the striker");
                }
                pieces[id] = new Piece { X = Fixed.Mm100(p.X), Y = Fixed.Mm100(p.Y), OnBoard = true };
            }
            return pieces;
        }

        public ShotError? CheckPlacement(long place) => GameState.CheckPlacementOn(Pieces, Seat, place);

        /// <summary>Rule 1: validate as a match does. A strike after the end is rejected.</summary>
        public ShotError? Validate(ShotInput shot)
        {
            if (Status.IsOver) return ShotError.GameOver;
            return GameState.CheckAim(shot) ?? CheckPlacement(shot.Place);
        }

        /// <summary>Bodies ready to simulate (rule 2), launched exactly as a match launches.</summary>
        public Body[] Launch(ShotInput shot)
        {
            var error = Validate(shot);
            if (error.HasValue) throw new ShotRejectedException(error.Value);
            return GameState.LaunchBodies(Pieces, Seat, shot);
        }

        /// <summary>Rules 3 to 8, once the strike has been simulated.</summary>
        public StrikeOutcome Settle(Body[] bodies, SimResult sim)
        {
            for (int id = 1; id < Layout.BodyCount; id++)
                Pieces[id] = new Piece { X = bodies[id].Pos.X, Y = bodies[id].Pos.Y, OnBoard = bodies[id].OnBoard };
            Pieces[Layout.Striker] = new Piece { X = 0, Y = 0, OnBoard = false };

            // 3. Classify.
            var fallen = sim.Pocketed.Where(id => id != Layout.Striker).ToList();
            bool foul = sim.Pocketed.Contains(Layout.Striker);
            bool cushionFirst = StrikerMetCushionFirst(sim.Events);
            var returned = new List<int>();

            if (foul)
            {
                // 4. A foul puts back everything it sank, and a pending queen.
                foreach (int id in fallen) ReturnToCentre(id, returned);
                if (Queen == QueenState.Pending)
                {
                    ReturnToCentre(Layout.Queen, returned);
                    Queen = QueenState.OnBoard;
                }
                Fouls++;
            }
            else
            {
                // 5. A clean strike keeps what it sank.
                if (fallen.Any(id => Stage.Forbid.Contains(Layout.KindOf(id))))
                    Status = ChallengeStatus.Failed(FailReason.Forbidden);
                var coins = fallen.Where(id => id != Layout.Queen).ToList();
                bool coveredNow = false;
                if (fallen.Contains(Layout.Queen))
                {
                    if (coins.Count == 0)
                    {
                        Queen = QueenState.Pending;
                    }
                    else
                    {
                        Queen = QueenState.Covered;
                        coveredNow = true;
                    }
                }
                else if (Queen == QueenState.Pending)
                {
                    if (coins.Count == 0)
                    {
                        ReturnToCentre(Layout.Queen, returned);
                        Queen = QueenState.OnBoard;
                    }
                    else
                    {
                        Queen = QueenState.Covered;
                        coveredNow = true;
                    }
                }
                if (cushionFirst) CushionPots += coins.Count;
                BestSingle = Math.Max(BestSingle, coins.Count);
                foreach (int id in coins) Points += GameState.CoinPoints(id);
                if (coveredNow) Points += QueenPoints;
            }

            // 6.
            ShotsUsed++;

            // 7 and 8 only decide a stage that is still being played: a
            // forbidden pot has already failed it.
            if (!Status.IsOver)
            {
                if (GoalMet()) Status = ChallengeStatus.Won(StarsNow());
                else if (ShotsUsed >= Stage.Shots) Status = ChallengeStatus.Failed(FailReason.OutOfShots);
            }

            return new StrikeOutcome
            {
                Pocketed = new List<int>(sim.Pocketed),
                Returned = returned,
                Foul = foul,
                CushionFirst = cushionFirst,
                FirstContact = sim.FirstContact,
                Steps = sim.Steps,
                Status = Status,
            };
        }

        /// <summary>
        /// Goal progress; the goal is met once Have reaches Need. For the pocket
        /// goals the queen counts only once it is covered — a pending queen may
        /// still come back.
        /// </summary>
        public (int Have, int Need) Progress()
        {
            var g = Stage.Goal;
            return g.Type switch
            {
                GoalType.PocketAll => (PocketedOf(g.Kinds), PlacedOf(g.Kinds)),
                GoalType.PocketCount => (PocketedOf(g.Kinds), g.Count),
                GoalType.QueenCover => (Queen == QueenState.Covered ? 1 : 0, 1),
                GoalType.CushionPot => (CushionPots, g.Count),
                GoalType.SingleStrike => (BestSingle, g.Count),
                _ => (Points, g.Points),
            };
        }

        public bool GoalMet()
        {
            var (have, need) = Progress();
            return have >= need;
        }

        /// <summary>Stars for a stage won now: 3 within s3 strikes and no foul, 2 within s2, otherwise 1.</summary>
        public int StarsNow()
        {
            if (ShotsUsed <= Stage.Stars[0] && Fouls == 0) return 3;
            if (ShotsUsed <= Stage.Stars[1]) return 2;
            return 1;
        }

        int PlacedOf(List<Kind> kinds)
        {
            int n = 0;
            for (int id = 1; id < Layout.BodyCount; id++)
                if (Placed[id] && kinds.Contains(Layout.KindOf(id))) n++;
            return n;
        }

        int PocketedOf(List<Kind> kinds)
        {
            int n = 0;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (!Placed[id] || !kinds.Contains(Layout.KindOf(id))) continue;
                bool off = id == Layout.Queen ? Queen == QueenState.Covered : !Pieces[id].OnBoard;
                if (off) n++;
            }
            return n;
        }

        void ReturnToCentre(int id, List<int> returned)
        {
            V2 spot = GameState.FreeCentreSpot(Pieces, id);
            Pieces[id] = new Piece { X = spot.X, Y = spot.Y, OnBoard = true };
            returned.Add(id);
        }

        /// <summary>
        /// Whether the striker met a cushion before its first piece: a striker Cushion
        /// event before any striker Hit. Within one step every hit is recorded before any
        /// cushion. Without such a cushion event the answer is no, even with no Hit
        /// recorded: a contact slower than min_event_speed leaves no event, and a slow
        /// direct nudge into a pocket must not pass for a cushion pot.
        /// </summary>
        static bool StrikerMetCushionFirst(List<SimEvent> events)
        {
            foreach (var e in events)
            {
                if (e.Kind == EventKind.Hit && (e.A == Layout.Striker || e.B == Layout.Striker)) return false;
                if (e.Kind == EventKind.Cushion && e.A == Layout.Striker) return true;
            }
            return false;
        }
    }

    public static class Challenge
    {
        /// <summary>Validate, simulate and settle one strike. Throws <see cref="ShotRejectedException"/> if it is not legal.</summary>
        public static StrikeOutcome ApplyShot(ChallengeState state, ShotInput shot, Action<int, Body[]> onStep = null) =>
            ApplyShot(state, shot, out _, onStep);

        /// <summary>Like <see cref="ApplyShot(ChallengeState, ShotInput, Action{int, Body[]})"/>, also returning the raw simulation.</summary>
        public static StrikeOutcome ApplyShot(ChallengeState state, ShotInput shot, out SimResult sim, Action<int, Body[]> onStep = null)
        {
            var bodies = state.Launch(shot);
            sim = Physics.Simulate(bodies, onStep);
            return state.Settle(bodies, sim);
        }

        /// <summary>Replay strikes on a fresh attempt, as the server verifies a claim.</summary>
        public static ChallengeState Replay(JourneyStage stage, IEnumerable<ShotInput> shots)
        {
            var state = new ChallengeState(stage);
            foreach (var shot in shots) ApplyShot(state, shot);
            return state;
        }

        /// <summary>
        /// Mirror of core-rs challenge::state_hash: FNV-1a 64 over a fixed
        /// little-endian encoding. Add fields only at the end, on both sides.
        /// </summary>
        public static string Hash(ChallengeState s)
        {
            var h = new Fnv();
            foreach (var p in s.Pieces)
            {
                h.Byte(p.OnBoard ? (byte)1 : (byte)0);
                h.I64(p.X);
                h.I64(p.Y);
            }
            h.I32(s.ShotsUsed);
            h.I32(s.Fouls);
            h.Byte(s.Queen switch
            {
                QueenState.OnBoard => 0,
                QueenState.Pending => 1,
                _ => 2,
            });
            h.I32(s.Points);
            h.I32(s.CushionPots);
            h.I32(s.BestSingle);
            switch (s.Status.Phase)
            {
                case ChallengePhase.Playing:
                    h.Byte(0);
                    break;
                case ChallengePhase.Won:
                    h.Byte(1);
                    h.Byte((byte)s.Status.Stars);
                    break;
                default:
                    h.Byte(2);
                    h.Byte(s.Status.Reason == FailReason.Forbidden ? (byte)0 : (byte)1);
                    break;
            }
            return h.Hex();
        }

        public static string ReasonName(FailReason r) => r == FailReason.Forbidden ? "forbidden" : "out_of_shots";

        /// <summary>Shaped like serde's output of core-rs ChallengeStatus.</summary>
        public static JObject ToJson(ChallengeStatus s)
        {
            switch (s.Phase)
            {
                case ChallengePhase.Won:
                    return new JObject { ["state"] = "won", ["stars"] = s.Stars };
                case ChallengePhase.Failed:
                    return new JObject { ["state"] = "failed", ["reason"] = ReasonName(s.Reason) };
                default:
                    return new JObject { ["state"] = "playing" };
            }
        }

        /// <summary>Shaped like serde's output of core-rs StrikeOutcome.</summary>
        public static JObject ToJson(StrikeOutcome o) => new JObject
        {
            ["pocketed"] = new JArray(o.Pocketed),
            ["returned"] = new JArray(o.Returned),
            ["foul"] = o.Foul,
            ["cushion_first"] = o.CushionFirst,
            ["first_contact"] = o.FirstContact.HasValue ? new JValue(o.FirstContact.Value) : JValue.CreateNull(),
            ["steps"] = o.Steps,
            ["status"] = ToJson(o.Status),
        };
    }
}
