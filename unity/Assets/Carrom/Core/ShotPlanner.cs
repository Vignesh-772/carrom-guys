// The computer opponent. Client-only: the server never plays for anyone,
// so floating point is fine here — nothing it computes has to match Rust.
//
// Strength runs from 1 to 10 and comes from three levers, changed together
// (as ChessMate's engine ladder does):
//   1. how many candidate shots it actually simulates,
//   2. how much it misjudges aim and power after choosing,
//   3. how often it settles for a lesser candidate.
// Strength 10 adds a fourth: after a shot that keeps the turn, it simulates
// the best follow-ups too, so it prefers pots that leave the next pot on.
//
// Style (aggressive, defensive, trickster, steady) only re-weighs the legal
// shots it has found. Physics and rules are the same for every style.
//
// At every strength and style it refuses a shot it has simulated to be a
// foul when a clean one exists — a computer that sinks its own striker on
// purpose reads as broken, not as weak. That filter runs before any taste or
// any settling, so neither can bring a foul back.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Carrom.Core
{
    public sealed class AiLevel
    {
        public const int Weakest = 1;
        public const int Strongest = 10;

        public int Candidates;
        public double AimNoise;
        public double PowerNoise;
        public double SettleRate;
        /// <summary>How many turn-keeping candidates it looks one shot past (0 = none).</summary>
        public int Lookahead;
        /// <summary>Follow-up shots simulated for each of those.</summary>
        public int FollowUps;

        // The five original levels, unchanged, as strengths 1, 3, 5, 7 and 9.
        // Even strengths sit halfway between their neighbours.
        static readonly AiLevel[] OddStrengths =
        {
            new AiLevel { Candidates = 4, AimNoise = 0.060, PowerNoise = 0.16, SettleRate = 0.50 },
            new AiLevel { Candidates = 10, AimNoise = 0.034, PowerNoise = 0.10, SettleRate = 0.30 },
            new AiLevel { Candidates = 24, AimNoise = 0.018, PowerNoise = 0.06, SettleRate = 0.15 },
            new AiLevel { Candidates = 48, AimNoise = 0.009, PowerNoise = 0.035, SettleRate = 0.05 },
            new AiLevel { Candidates = 90, AimNoise = 0.004, PowerNoise = 0.015, SettleRate = 0.0 },
        };

        // Sized to plan a mid-game position in well under 400 ms on a laptop's
        // debug build; see ShotPlannerStrengthTests for the measurement.
        static readonly AiLevel Ten = new AiLevel
        {
            Candidates = 100, AimNoise = 0.002, PowerNoise = 0.008, SettleRate = 0.0, Lookahead = 4, FollowUps = 8,
        };

        /// <summary>The settings for a strength; anything outside 1–10 is clamped.</summary>
        public static AiLevel For(int strength)
        {
            int s = Math.Max(Weakest, Math.Min(Strongest, strength));
            if (s == Strongest) return Ten.Copy();
            if (s % 2 == 1) return OddStrengths[s / 2].Copy();
            AiLevel a = OddStrengths[s / 2 - 1], b = OddStrengths[s / 2];
            return new AiLevel
            {
                Candidates = (int)Math.Round((a.Candidates + b.Candidates) / 2.0),
                AimNoise = (a.AimNoise + b.AimNoise) / 2,
                PowerNoise = (a.PowerNoise + b.PowerNoise) / 2,
                SettleRate = (a.SettleRate + b.SettleRate) / 2,
            };
        }

        AiLevel Copy() => (AiLevel)MemberwiseClone();
    }

    /// <summary>Which legal shot a computer opponent prefers. Never changes physics or the rules.</summary>
    public enum AiStyle
    {
        /// <summary>No bias: the most valuable shot.</summary>
        Steady,
        /// <summary>Hits harder and likes sinking several at once.</summary>
        Aggressive,
        /// <summary>When it gives up the turn, leaves the opponent as few easy pots as it can.</summary>
        Defensive,
        /// <summary>Likes banking the striker off a cushion and thin cuts.</summary>
        Trickster,
    }

    public static class AiStyles
    {
        /// <summary>"aggressive", "defensive", "trickster" or "steady"; anything else, null included, plays steady.</summary>
        public static AiStyle Parse(string style) => style?.Trim().ToLowerInvariant() switch
        {
            "aggressive" => AiStyle.Aggressive,
            "defensive" => AiStyle.Defensive,
            "trickster" => AiStyle.Trickster,
            _ => AiStyle.Steady,
        };
    }

    /// <summary>A planned shot and what the planner knew when it chose it.</summary>
    public sealed class PlannedShot
    {
        /// <summary>The shot it chose, before any human-like error.</summary>
        public ShotInput Intended;
        /// <summary>What it plays: <see cref="Intended"/> with its strength's aim and power error.</summary>
        public ShotInput Played;
        /// <summary>Its own simulation of <see cref="Intended"/> ended in a foul.</summary>
        public bool IntendedFoul;
        /// <summary>Candidate first shots it simulated.</summary>
        public int Simulated;
        /// <summary>Of those, how many fouled.</summary>
        public int Fouls;
    }

    public static class ShotPlanner
    {
        const int Placements = 15;
        /// <summary>Thinner than this and the coin barely moves; not worth simulating.</summary>
        const double MinCut = 0.3;
        /// <summary>A bank is harder to judge than a straight shot of the same length.</summary>
        const double BankPenalty = 0.5;
        /// <summary>A pot whose geometric score reaches this is one any opponent would take.</summary>
        const double EasyPot = 1.0;
        /// <summary>The follow-up shot counts for half: it is one more shot away from certain.</summary>
        const double FollowUpWeight = 0.5;
        /// <summary>Weight of the geometric score in a simulated shot's value.</summary>
        const double Sureness = 2.0;

        struct Candidate
        {
            public ShotInput Shot;
            public double Geometric;
            /// <summary>Cosine between the striker's path into the coin and the coin's path to the pocket.</summary>
            public double Cut;
            public bool Bank;
            public int Target;
            public int Pocket;

            public bool Simulated;
            public bool Foul;
            public bool Continues;
            public double Value;
            public GameState After;
        }

        /// <summary>
        /// Choose a shot for the player to move. Pure: <paramref name="state"/> is not changed.
        /// <paramref name="level"/> is the strength 1–10; <paramref name="style"/> is
        /// "aggressive", "defensive", "trickster" or "steady" (null plays steady).
        /// </summary>
        public static ShotInput Plan(GameState state, int level, int seed, string style = null) =>
            Decide(state, level, seed, style).Played;

        /// <summary><see cref="Plan"/>, also saying what the planner simulated and intended.</summary>
        public static PlannedShot Decide(GameState state, int level, int seed, string style = null)
        {
            var rng = new Random(seed);
            var lv = AiLevel.For(level);
            var taste = AiStyles.Parse(style);
            var result = new PlannedShot();

            if (state.ShotNumber == 0)
            {
                result.Intended = Break(state);
                result.Played = Jitter(state, result.Intended, lv, rng);
                return result;
            }

            var candidates = Generate(state, banks: true);
            Shape(candidates, taste);
            var shortlist = candidates
                .OrderByDescending(c => c.Geometric + Lean(taste, c))
                .Take(lv.Candidates)
                .ToList();
            SimulateAll(state, shortlist, taste, keepAfter: lv.Lookahead > 0);

            // Nothing aimed came out clean (or nothing could be aimed): try plain
            // straight shots before accepting a foul.
            if (!shortlist.Any(c => c.Simulated && !c.Foul))
            {
                var fallbacks = Fallbacks(state);
                SimulateAll(state, fallbacks, taste, keepAfter: false);
                shortlist.AddRange(fallbacks);
            }

            if (lv.Lookahead > 0) LookAhead(shortlist, lv, taste);

            var simulated = shortlist.Where(c => c.Simulated).ToList();
            result.Simulated = simulated.Count;
            result.Fouls = simulated.Count(c => c.Foul);
            if (simulated.Count == 0)
            {
                result.Intended = Fallback(state);
                result.Played = Jitter(state, result.Intended, lv, rng);
                return result;
            }

            var clean = simulated.Where(c => !c.Foul).OrderByDescending(c => c.Value).ToList();
            var pool = clean.Count > 0 ? clean : simulated.OrderByDescending(c => c.Value).ToList();
            var pick = pool[0];
            if (pool.Count > 1 && rng.NextDouble() < lv.SettleRate)
                pick = pool[1 + rng.Next(Math.Min(3, pool.Count - 1))];

            result.Intended = pick.Shot;
            result.IntendedFoul = pick.Foul;
            result.Played = Jitter(state, pick.Shot, lv, rng);
            return result;
        }

        static void SimulateAll(GameState state, List<Candidate> list, AiStyle taste, bool keepAfter)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (state.Validate(c.Shot).HasValue) continue;
                var after = state.Clone();
                var outcome = Rules.ApplyShot(after, c.Shot, out var sim);
                c.Simulated = true;
                c.Foul = outcome.Foul;
                c.Continues = outcome.Continues && !after.Status.Over;
                c.Value = Evaluate(state, after, outcome) + Sureness * c.Geometric + Taste(taste, c, state, after, outcome, sim);
                c.After = keepAfter ? after : null;
                list[i] = c;
            }
        }

        /// <summary>
        /// For the best few clean shots that keep the turn, add half the value of
        /// the best shot they leave. A poor follow-up adds nothing rather than
        /// taking away, or the turn-keepers it never examined would look better
        /// than the ones it did. Only first shots are ever played, so the foul
        /// filter still decides on them alone.
        /// </summary>
        static void LookAhead(List<Candidate> shortlist, AiLevel lv, AiStyle taste)
        {
            var keepers = Enumerable.Range(0, shortlist.Count)
                .Where(i => shortlist[i].Simulated && !shortlist[i].Foul && shortlist[i].Continues && shortlist[i].After != null)
                .OrderByDescending(i => shortlist[i].Value)
                .Take(lv.Lookahead)
                .ToList();
            foreach (int i in keepers)
            {
                var c = shortlist[i];
                c.Value += FollowUpWeight * Math.Max(0, BestFollowUp(c.After, lv.FollowUps, taste));
                shortlist[i] = c;
            }
        }

        static double BestFollowUp(GameState state, int count, AiStyle taste)
        {
            var list = Generate(state, banks: true);
            Shape(list, taste);
            var top = list.OrderByDescending(c => c.Geometric + Lean(taste, c)).Take(count).ToList();
            SimulateAll(state, top, taste, keepAfter: false);
            var simulated = top.Where(c => c.Simulated).ToList();
            if (simulated.Count == 0) return 0;
            var clean = simulated.Where(c => !c.Foul).ToList();
            return (clean.Count > 0 ? clean : simulated).Max(c => c.Value);
        }

        // ---- Candidates ---------------------------------------------------

        static List<Candidate> Generate(GameState state, bool banks)
        {
            var list = new List<Candidate>();
            int seat = state.SeatOf(state.Turn);
            var targets = Targets(state);
            var pockets = Layout.Pockets();
            double contact = Params.StrikerRadius + Params.CoinRadius;

            for (int k = 0; k < Placements; k++)
            {
                long place = -Params.BaselineHalf + 2 * Params.BaselineHalf * k / (Placements - 1);
                if (state.CheckPlacement(place).HasValue) continue;
                V2 s = Layout.StrikerPosition(seat, place);

                foreach (int t in targets)
                {
                    V2 tp = state.Pieces[t].Pos;
                    for (int p = 0; p < pockets.Length; p++)
                    {
                        V2 hole = pockets[p];
                        // Where the striker's centre must be at impact to send the coin at the pocket.
                        double ux = hole.X - tp.X, uy = hole.Y - tp.Y;
                        double toPocket = Math.Sqrt(ux * ux + uy * uy);
                        if (toPocket < 1) continue;
                        ux /= toPocket;
                        uy /= toPocket;
                        double gx = tp.X - ux * contact, gy = tp.Y - uy * contact;
                        double coinPath = PathPenalty(state, tp, hole.X, hole.Y, t, Params.CoinRadius);
                        var shape = new Candidate { Target = t, Pocket = p };

                        Direct(list, state, seat, place, s, gx, gy, ux, uy, toPocket, coinPath, shape);
                        if (!banks) continue;
                        for (int wall = 0; wall < 4; wall++)
                            Bank(list, state, seat, place, s, gx, gy, ux, uy, toPocket, coinPath, shape, wall);
                    }
                }
            }
            return list;
        }

        static void Direct(List<Candidate> list, GameState state, int seat, long place, V2 s,
            double gx, double gy, double ux, double uy, double toPocket, double coinPath, Candidate shape)
        {
            double dx = gx - s.X, dy = gy - s.Y;
            double toGhost = Math.Sqrt(dx * dx + dy * dy);
            if (toGhost < 1) return;
            double cut = (dx * ux + dy * uy) / toGhost;
            if (cut < MinCut) return;

            double clearance = PathPenalty(state, s, gx, gy, shape.Target, Params.StrikerRadius) + coinPath;
            double impact = ImpactSpeed(toPocket, cut);
            double launch = Math.Sqrt(impact * impact + 2 * Params.Friction * toGhost);

            shape.Geometric = cut * 2.0 - (toGhost + toPocket) / Fixed.Mm(740) - clearance;
            shape.Cut = cut;
            Add(list, seat, place, dx, dy, launch, shape);
        }

        /// <summary>
        /// The striker goes off one cushion and then into the coin. A cushion
        /// keeps the along-cushion part of the velocity and returns only
        /// <see cref="Params.ECushion"/> of the rest, so the striker aims at the
        /// ghost point mirrored across the cushion and stretched by 1/e.
        /// </summary>
        static void Bank(List<Candidate> list, GameState state, int seat, long place, V2 s,
            double gx, double gy, double ux, double uy, double toPocket, double coinPath, Candidate shape, int wall)
        {
            // wall: 0 = +x, 1 = -x, 2 = +y, 3 = -y. "a" is the axis across the cushion, "o" the one along it.
            bool acrossX = wall < 2;
            double sign = wall % 2 == 0 ? 1 : -1;
            double e = Params.ECushion / (double)Fixed.Q16;
            double turn = Params.BoardHalf - Params.StrikerRadius; // where the striker's centre meets the cushion
            double sa = acrossX ? s.X : s.Y, so = acrossX ? s.Y : s.X;
            double ga = acrossX ? gx : gy, go = acrossX ? gy : gx;
            double ua = acrossX ? ux : uy, uo = acrossX ? uy : ux;

            double sGap = turn - sign * sa, gGap = turn - sign * ga;
            if (sGap <= 0 || gGap <= 0) return;
            double aimA = sign * (turn + gGap / e) - sa, aimO = go - so;
            double len = Math.Sqrt(aimA * aimA + aimO * aimO);
            if (len < 1) return;
            double inA = aimA / len, inO = aimO / len;
            if (sign * inA <= 0) return;

            double leg1 = sGap / (sign * inA);
            double bounceO = so + inO * leg1;
            // Too near a corner and the striker drops into the pocket instead.
            if (Math.Abs(bounceO) > Params.BoardHalf - Params.PocketInset - Params.PocketCapture - Fixed.Mm(10)) return;

            double outA = -inA * e, outO = inO;
            double keep = Math.Sqrt(outA * outA + outO * outO);
            outA /= keep;
            outO /= keep;
            double cut = outA * ua + outO * uo;
            if (cut < MinCut) return;

            double bounceA = sign * turn;
            double leg2 = Math.Sqrt((ga - bounceA) * (ga - bounceA) + (go - bounceO) * (go - bounceO));
            double bx = acrossX ? bounceA : bounceO, by = acrossX ? bounceO : bounceA;
            double clearance = PathPenalty(state, s, bx, by, shape.Target, Params.StrikerRadius)
                               + PathPenalty(state, new V2((long)bx, (long)by), gx, gy, shape.Target, Params.StrikerRadius)
                               + coinPath;

            double impact = ImpactSpeed(toPocket, cut);
            double afterCushion = Math.Sqrt(impact * impact + 2 * Params.Friction * leg2);
            double beforeCushion = afterCushion / keep;
            double launch = Math.Sqrt(beforeCushion * beforeCushion + 2 * Params.Friction * leg1);

            shape.Geometric = cut * 2.0 - (leg1 + leg2 + toPocket) / Fixed.Mm(740) - clearance - BankPenalty;
            shape.Cut = cut;
            shape.Bank = true;
            double dx = acrossX ? aimA : aimO, dy = acrossX ? aimO : aimA;
            Add(list, seat, place, dx, dy, launch, shape);
        }

        static void Add(List<Candidate> list, int seat, long place, double dx, double dy, double launch, Candidate shape)
        {
            V2 local = Layout.WorldToSeat(seat, new V2((long)dx, (long)dy));
            if (local.Y <= 0) return;
            long dirX = local.X / 1024, dirY = local.Y / 1024;
            // Directions must stay within the rules' limits after scaling.
            if (Math.Abs(dirX) > GameState.DirLimit || dirY <= 0 || dirY > GameState.DirLimit) return;
            shape.Shot = new ShotInput { Place = place, DirX = dirX, DirY = dirY, Power = PowerFor(launch) };
            list.Add(shape);
        }

        /// <summary>Plain straight shots from free baseline spots, for when nothing aimed works.</summary>
        static List<Candidate> Fallbacks(GameState state)
        {
            var list = new List<Candidate>();
            for (int k = -4; k <= 4; k++)
            {
                long place = k * Params.BaselineHalf / 4;
                if (state.CheckPlacement(place).HasValue) continue;
                list.Add(new Candidate
                {
                    Shot = new ShotInput { Place = place, DirX = 0, DirY = 1000, Power = 650 },
                    Geometric = -10 - Math.Abs(k),
                    Cut = 1,
                    Target = -1,
                    Pocket = -1,
                });
            }
            return list;
        }

        /// <summary>Coins this player may usefully aim at.</summary>
        static List<int> Targets(GameState state)
        {
            var result = new List<int>();
            bool freestyle = state.Config.Mode == Mode.Freestyle;
            int team = state.TeamOf(state.Turn);
            Kind own = team == 0 ? Kind.White : Kind.Black;
            bool queenAllowed = freestyle
                                || state.Config.Mode == Mode.DiscPool
                                || state.OwnPocketed(team) > 0;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (!state.Pieces[id].OnBoard) continue;
                var kind = Layout.KindOf(id);
                if (freestyle
                    || kind == own
                    || (kind == Kind.Queen && queenAllowed && state.Queen.State == QueenState.OnBoard))
                    result.Add(id);
            }
            return result;
        }

        /// <summary>Striker speed at impact for the coin to reach the pocket with some to spare.</summary>
        static double ImpactSpeed(double toPocket, double cut)
        {
            double decel = Params.Friction; // units per step per step
            double coinSpeed = Math.Sqrt(2 * decel * toPocket) * 1.25 + 2 * decel;
            // Speed handed to a coin by a full-on hit: (1 + e) * m_striker / (m_striker + m_coin).
            double restitution = Params.EPiece / (double)Fixed.Q16;
            double transfer = (1 + restitution) * Params.StrikerMass / (double)(Params.StrikerMass + Params.CoinMass);
            return coinSpeed / Math.Max(0.3, cut * transfer);
        }

        static int PowerFor(double launch)
        {
            int power = (int)Math.Round(launch / Params.MaxSpeed * GameState.MaxPower);
            return Math.Max(120, Math.Min(GameState.MaxPower, power));
        }

        /// <summary>How badly other pieces sit on a straight path (0 = clear).</summary>
        static double PathPenalty(GameState state, V2 from, double toX, double toY, int ignore, long moverRadius)
        {
            double fx = from.X, fy = from.Y;
            double vx = toX - fx, vy = toY - fy;
            double len2 = vx * vx + vy * vy;
            if (len2 < 1) return 0;
            double penalty = 0;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (id == ignore || !state.Pieces[id].OnBoard) continue;
                double px = state.Pieces[id].X - fx, py = state.Pieces[id].Y - fy;
                double along = (px * vx + py * vy) / len2;
                if (along <= 0 || along >= 1) continue;
                double cx = px - along * vx, cy = py - along * vy;
                double gap = Math.Sqrt(cx * cx + cy * cy);
                if (gap < moverRadius + Params.CoinRadius) penalty += 1.5;
            }
            return penalty;
        }

        // ---- Value and taste ----------------------------------------------

        static double Evaluate(GameState before, GameState after, ShotOutcome outcome)
        {
            int me = before.Turn;
            double value = 0;
            if (after.Status.Over) return after.Status.Winners.Contains(me) ? 10_000 : -10_000;
            if (outcome.Foul) value -= 60;
            if (outcome.Continues) value += 12;

            if (before.Config.Mode == Mode.Freestyle)
            {
                value += after.Scores[me] - before.Scores[me];
            }
            else
            {
                int team = before.TeamOf(me);
                value += 18 * (after.OwnPocketed(team) - before.OwnPocketed(team));
                value -= 14 * (after.OwnPocketed(1 - team) - before.OwnPocketed(1 - team));
                if (after.Queen == Queen.Covered(team) && before.Queen != Queen.Covered(team)) value += 45;
                if (after.Queen == Queen.Pending(team)) value += 8;
            }
            return value;
        }

        /// <summary>The aggressive player hits everything harder than it needs to.</summary>
        static void Shape(List<Candidate> list, AiStyle taste)
        {
            if (taste != AiStyle.Aggressive) return;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                c.Shot.Power = Math.Min(GameState.MaxPower, (int)Math.Round(c.Shot.Power * 1.15 + 40));
                list[i] = c;
            }
        }

        /// <summary>Style's say in which candidates get simulated at all.</summary>
        static double Lean(AiStyle taste, Candidate c) => taste switch
        {
            // Enough to put banks and thin cuts on the shortlist, not enough to crowd out a sitter.
            AiStyle.Trickster => (c.Bank ? BankPenalty + 0.3 : 0) + 0.5 * (1 - c.Cut),
            _ => 0,
        };

        /// <summary>Style's bias on a simulated shot, added to its value. A finished game is beyond taste.</summary>
        static double Taste(AiStyle taste, Candidate c, GameState before, GameState after, ShotOutcome outcome, SimResult sim)
        {
            if (taste == AiStyle.Steady || after.Status.Over) return 0;
            int fell = 0;
            foreach (int id in outcome.Pocketed) if (id != Layout.Striker) fell++;
            switch (taste)
            {
                case AiStyle.Aggressive:
                    return 6.0 * c.Shot.Power / GameState.MaxPower + (outcome.Foul ? 0 : 8.0 * Math.Max(0, fell - 1));
                case AiStyle.Defensive:
                    // What the shot leaves the next opponent counts in full when they
                    // are about to play it, and a little while the turn goes on.
                    return -(outcome.Continues ? 1.0 : 3.0) * EasyPots(after, before.NextPlayer());
                case AiStyle.Trickster:
                    double flair = StrikerMetCushionFirst(sim) ? 2 : 0;
                    if (!outcome.Foul && fell > 0) flair += 3 * (1 - c.Cut);
                    return flair;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Easy pots for <paramref name="player"/> in this position: coin–pocket pairs
        /// they could play straight from some baseline spot with a geometric score of
        /// at least <see cref="EasyPot"/>.
        /// </summary>
        static int EasyPots(GameState state, int player)
        {
            var view = state.Clone();
            view.Turn = player;
            var easy = new HashSet<int>();
            foreach (var c in Generate(view, banks: false))
                if (c.Geometric >= EasyPot) easy.Add(c.Target * 4 + c.Pocket);
            return easy.Count;
        }

        static bool StrikerMetCushionFirst(SimResult sim)
        {
            foreach (var e in sim.Events)
            {
                if (e.A != Layout.Striker) continue;
                if (e.Kind == EventKind.Hit) return false;
                if (e.Kind == EventKind.Cushion) return true;
            }
            return false;
        }

        // ---- Fixed shots and error ----------------------------------------

        static ShotInput Break(GameState state)
        {
            long place = 0;
            for (int k = 0; k < 8 && state.CheckPlacement(place).HasValue; k++) place += Params.Pitch;
            return new ShotInput { Place = place, DirX = 0, DirY = 1000, Power = 1000 };
        }

        static ShotInput Fallback(GameState state)
        {
            for (int k = 0; k <= 8; k++)
            {
                foreach (long sign in new long[] { 1, -1 })
                {
                    long place = sign * k * Params.BaselineHalf / 8;
                    if (!state.CheckPlacement(place).HasValue)
                        return new ShotInput { Place = place, DirX = 0, DirY = 1000, Power = 650 };
                }
            }
            return new ShotInput { Place = 0, DirX = 0, DirY = 1000, Power = 650 };
        }

        /// <summary>Human-like error: turn the aim a little and misjudge the power.</summary>
        static ShotInput Jitter(GameState state, ShotInput shot, AiLevel lv, Random rng)
        {
            double angle = Gaussian(rng) * lv.AimNoise;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            double x = shot.DirX * cos - shot.DirY * sin;
            double y = shot.DirX * sin + shot.DirY * cos;
            var jittered = new ShotInput
            {
                Place = shot.Place,
                DirX = (long)Math.Round(x),
                DirY = Math.Max(0, (long)Math.Round(y)),
                Power = (int)Math.Round(shot.Power * (1 + Gaussian(rng) * lv.PowerNoise)),
            };
            jittered.Power = Math.Max(1, Math.Min(GameState.MaxPower, jittered.Power));
            if (jittered.DirX == 0 && jittered.DirY == 0) jittered.DirY = 1;
            return state.Validate(jittered).HasValue ? shot : jittered;
        }

        static double Gaussian(Random rng)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
