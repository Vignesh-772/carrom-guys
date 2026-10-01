// The computer opponent. Client-only: the server never plays for anyone,
// so floating point is fine here — nothing it computes has to match Rust.
//
// Strength comes from three levers, changed together (as ChessMate's engine
// ladder does):
//   1. how many candidate shots it actually simulates,
//   2. how much it misjudges aim and power after choosing,
//   3. how often it settles for a lesser candidate.
// At every level it refuses a shot it has simulated to be a foul when a
// clean one exists — a computer that sinks its own striker on purpose reads
// as broken, not as weak.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Carrom.Core
{
    public sealed class AiLevel
    {
        public int Candidates;
        public double AimNoise;
        public double PowerNoise;
        public double SettleRate;

        public static AiLevel For(int level) => Math.Max(1, Math.Min(5, level)) switch
        {
            1 => new AiLevel { Candidates = 4, AimNoise = 0.060, PowerNoise = 0.16, SettleRate = 0.50 },
            2 => new AiLevel { Candidates = 10, AimNoise = 0.034, PowerNoise = 0.10, SettleRate = 0.30 },
            3 => new AiLevel { Candidates = 24, AimNoise = 0.018, PowerNoise = 0.06, SettleRate = 0.15 },
            4 => new AiLevel { Candidates = 48, AimNoise = 0.009, PowerNoise = 0.035, SettleRate = 0.05 },
            _ => new AiLevel { Candidates = 90, AimNoise = 0.004, PowerNoise = 0.015, SettleRate = 0.0 },
        };
    }

    public static class ShotPlanner
    {
        const int Placements = 15;

        struct Candidate
        {
            public ShotInput Shot;
            public double Geometric;
            public double Value;
            public bool Foul;
        }

        /// <summary>Choose a shot for the player to move. Pure: <paramref name="state"/> is not changed.</summary>
        public static ShotInput Plan(GameState state, int level, int seed)
        {
            var rng = new Random(seed);
            var lv = AiLevel.For(level);
            int seat = state.SeatOf(state.Turn);

            if (state.ShotNumber == 0) return Jitter(state, Break(state), lv, rng);

            var candidates = Generate(state, seat);
            if (candidates.Count == 0) return Jitter(state, Fallback(state), lv, rng);

            var shortlist = candidates.OrderByDescending(c => c.Geometric).Take(lv.Candidates).ToList();
            for (int i = 0; i < shortlist.Count; i++)
            {
                var c = shortlist[i];
                var trial = state.Clone();
                if (trial.Validate(c.Shot).HasValue) continue;
                var outcome = Rules.ApplyShot(trial, c.Shot);
                c.Foul = outcome.Foul;
                c.Value = Evaluate(state, trial, outcome);
                shortlist[i] = c;
            }

            var clean = shortlist.Where(c => !c.Foul).OrderByDescending(c => c.Value).ToList();
            var pool = clean.Count > 0 ? clean : shortlist.OrderByDescending(c => c.Value).ToList();
            var pick = pool[0];
            if (pool.Count > 1 && rng.NextDouble() < lv.SettleRate)
                pick = pool[1 + rng.Next(Math.Min(3, pool.Count - 1))];
            return Jitter(state, pick.Shot, lv, rng);
        }

        static List<Candidate> Generate(GameState state, int seat)
        {
            var list = new List<Candidate>();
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
                    foreach (V2 hole in pockets)
                    {
                        // Where the striker's centre must be at impact to send the coin at the pocket.
                        double ux = hole.X - tp.X, uy = hole.Y - tp.Y;
                        double toPocket = Math.Sqrt(ux * ux + uy * uy);
                        if (toPocket < 1) continue;
                        ux /= toPocket;
                        uy /= toPocket;
                        double gx = tp.X - ux * contact, gy = tp.Y - uy * contact;
                        double dx = gx - s.X, dy = gy - s.Y;
                        double toGhost = Math.Sqrt(dx * dx + dy * dy);
                        if (toGhost < 1) continue;

                        V2 local = Layout.WorldToSeat(seat, new V2((long)dx, (long)dy));
                        if (local.Y <= 0) continue;

                        double cut = (dx * ux + dy * uy) / toGhost;
                        if (cut < 0.3) continue;

                        double clearance = PathPenalty(state, s, gx, gy, t, Params.StrikerRadius)
                                           + PathPenalty(state, tp, hole.X, hole.Y, t, Params.CoinRadius);
                        double geometric = cut * 2.0 - (toGhost + toPocket) / Fixed.Mm(740) - clearance;

                        list.Add(new Candidate
                        {
                            Shot = new ShotInput
                            {
                                Place = place,
                                DirX = local.X / 1024,
                                DirY = local.Y / 1024,
                                Power = PowerFor(toGhost, toPocket, cut),
                            },
                            Geometric = geometric,
                        });
                    }
                }
            }
            // Directions must stay within the rules' limits after scaling.
            return list.Where(c => Math.Abs(c.Shot.DirX) <= GameState.DirLimit && c.Shot.DirY > 0 && c.Shot.DirY <= GameState.DirLimit).ToList();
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

        /// <summary>Striker speed needed: coin must reach the pocket, striker must reach the coin.</summary>
        static int PowerFor(double toGhost, double toPocket, double cut)
        {
            double decel = Params.Friction; // units per step per step
            double coinSpeed = Math.Sqrt(2 * decel * toPocket) * 1.25 + 2 * decel;
            // Speed handed to a coin by a full-on hit: (1 + e) * m_striker / (m_striker + m_coin).
            double restitution = Params.EPiece / (double)Fixed.Q16;
            double transfer = (1 + restitution) * Params.StrikerMass / (double)(Params.StrikerMass + Params.CoinMass);
            double impact = coinSpeed / Math.Max(0.3, cut * transfer);
            double launch = Math.Sqrt(impact * impact + 2 * decel * toGhost);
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
