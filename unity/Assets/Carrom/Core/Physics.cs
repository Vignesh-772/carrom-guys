// Mirror of core-rs/src/physics.rs. The order of operations inside a step,
// the order contacts are resolved in (earliest touch first; equal times go
// to the lower i, then the lower j) and every rounding are the contract with
// the server. Reordering two lines is a behaviour change even when it "can't
// matter"; conformance/corpus.json will say so.
//
// Each contact is resolved where the pair touched: rewound along this step's
// paths to the moment of touch, the normal taken from the line of centres
// there, and both pieces finishing the step on their new velocities. See
// physics.rs for why, and for why the touch quadratic fits in a long.
using System;
using System.Collections.Generic;

namespace Carrom.Core
{
    public struct Body
    {
        public V2 Pos;
        public V2 Vel;
        public bool OnBoard;
    }

    public enum EventKind
    {
        Hit,
        Cushion,
        Pocketed,
    }

    public struct SimEvent
    {
        public EventKind Kind;
        public int Step;
        /// <summary>Hit: first piece. Cushion/Pocketed: the piece.</summary>
        public int A;
        /// <summary>Hit: second piece. Pocketed: pocket index.</summary>
        public int B;
        /// <summary>Hit/Cushion: closing speed in units per step.</summary>
        public long Speed;
    }

    public sealed class SimResult
    {
        public readonly List<SimEvent> Events = new List<SimEvent>();
        public readonly List<int> Pocketed = new List<int>();
        public int? FirstContact;
        public int Steps;
    }

    public static class Physics
    {
        /// <summary>A pair is resolved at most this many times in one step; pieces that keep meeting are jammed.</summary>
        const int MaxPairContacts = 3;

        /// <summary>The touch quadratic is solved in micrometres (this many units) so every product fits in a long.</summary>
        const long Micrometre = 256;

        const int PairSlots = Layout.BodyCount * (Layout.BodyCount - 1) / 2;

        /// <summary>Two pieces found overlapping at the end of a step.</summary>
        struct Touch
        {
            /// <summary>How far back from the end of the step they touched, Q16 of a step.</summary>
            public long Back;
            public int I;
            public int J;

            /// <summary>The contract's order: earliest touch first; equal times go to the lower i, then the lower j.</summary>
            public bool Before(Touch o)
            {
                if (Back != o.Back) return Back > o.Back;
                return I != o.I ? I < o.I : J < o.J;
            }
        }

        /// <summary>
        /// One step's working memory. Nothing in it outlives the step, so one
        /// per thread is enough: the planner simulates on a pool thread while
        /// the table replays a shot on the main one.
        /// </summary>
        sealed class Scratch
        {
            public readonly V2[] Path = new V2[Layout.BodyCount];
            public readonly long[] Free = new long[Layout.BodyCount];
            public readonly int[] Movers = new int[Layout.BodyCount];
            public readonly Touch[] Touches = new Touch[PairSlots];
            public int TouchCount;
            public readonly byte[] Met = new byte[Layout.BodyCount * Layout.BodyCount];
        }

        [ThreadStatic] static Scratch _scratch;

        static Scratch ThreadScratch => _scratch ??= new Scratch();

        /// <summary>
        /// Run a shot to rest. <paramref name="onStep"/> sees the bodies after
        /// every 1 ms step; the renderer records frames from it.
        /// </summary>
        public static SimResult Simulate(Body[] bodies, Action<int, Body[]> onStep = null)
        {
            var result = new SimResult();
            var scratch = ThreadScratch;
            int step = 0;
            while (step < Params.MaxSteps)
            {
                step++;
                bool moving = Advance(bodies, step, result, scratch);
                onStep?.Invoke(step, bodies);
                if (!moving) break;
            }
            if (step >= Params.MaxSteps)
            {
                for (int i = 0; i < bodies.Length; i++) bodies[i].Vel = V2.Zero;
            }
            result.Steps = step;
            return result;
        }

        public static bool Advance(Body[] bodies, int step, SimResult result) => Advance(bodies, step, result, ThreadScratch);

        static bool Advance(Body[] bodies, int step, SimResult result, Scratch s)
        {
            int n = Layout.BodyCount;
            V2[] path = s.Path;
            long[] free = s.Free;

            // 1. Move. A contact rewinds a piece along Path (where it went this
            // step), but only as far as Free (Q16 of the step, counted back
            // from its end) since it last changed course.
            for (int id = 0; id < n; id++)
            {
                free[id] = Fixed.Q16;
                if (bodies[id].OnBoard && !bodies[id].Vel.IsZero)
                {
                    bodies[id].Pos = bodies[id].Pos.Add(bodies[id].Vel);
                    path[id] = bodies[id].Vel;
                }
                else
                {
                    path[id] = V2.Zero;
                }
            }

            // 2. Piece contacts, earliest touch first. Only a pair with a moving
            // piece can have met, so each moving piece is paired with every
            // piece after it and each still piece with the moving ones after it.
            int[] movers = s.Movers;
            int movingCount = 0;
            for (int id = 0; id < n; id++)
            {
                if (bodies[id].OnBoard && !bodies[id].Vel.IsZero) movers[movingCount++] = id;
            }
            s.TouchCount = 0;
            int later = 0;
            for (int i = 0; i < n; i++)
            {
                if (later < movingCount && movers[later] == i)
                {
                    later++;
                    for (int j = i + 1; j < n; j++) FindTouch(bodies, i, j, s);
                }
                else if (bodies[i].OnBoard)
                {
                    for (int k = later; k < movingCount; k++) FindTouch(bodies, i, movers[k], s);
                }
            }
            if (s.TouchCount > 0) Contacts(bodies, step, result, s);

            // 3. Cushions. A piece that went over the cushion line met it
            // partway through the step and has been coming back since, at the
            // rebound speed; one pushed into it without moving towards it just
            // stops on the line.
            long h = Params.BoardHalf;
            for (int id = 0; id < n; id++)
            {
                if (!bodies[id].OnBoard) continue;
                long r = Layout.Radius(id);
                long hitSpeed = 0;
                ref Body b = ref bodies[id];
                if (b.Pos.X - r < -h)
                {
                    long over = -h + r - b.Pos.X;
                    b.Pos.X = -h + r;
                    if (b.Vel.X < 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, -b.Vel.X);
                        b.Vel.X = -Fixed.MulQ16(b.Vel.X, Params.ECushion);
                        b.Pos.X += Fixed.MulQ16(over, Params.ECushion);
                    }
                }
                else if (b.Pos.X + r > h)
                {
                    long over = b.Pos.X + r - h;
                    b.Pos.X = h - r;
                    if (b.Vel.X > 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, b.Vel.X);
                        b.Vel.X = -Fixed.MulQ16(b.Vel.X, Params.ECushion);
                        b.Pos.X -= Fixed.MulQ16(over, Params.ECushion);
                    }
                }
                if (b.Pos.Y - r < -h)
                {
                    long over = -h + r - b.Pos.Y;
                    b.Pos.Y = -h + r;
                    if (b.Vel.Y < 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, -b.Vel.Y);
                        b.Vel.Y = -Fixed.MulQ16(b.Vel.Y, Params.ECushion);
                        b.Pos.Y += Fixed.MulQ16(over, Params.ECushion);
                    }
                }
                else if (b.Pos.Y + r > h)
                {
                    long over = b.Pos.Y + r - h;
                    b.Pos.Y = h - r;
                    if (b.Vel.Y > 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, b.Vel.Y);
                        b.Vel.Y = -Fixed.MulQ16(b.Vel.Y, Params.ECushion);
                        b.Pos.Y -= Fixed.MulQ16(over, Params.ECushion);
                    }
                }
                if (hitSpeed >= Params.MinEventSpeed)
                    result.Events.Add(new SimEvent { Kind = EventKind.Cushion, Step = step, A = id, Speed = hitSpeed });
            }

            // 4. Pockets.
            long capture2 = Params.PocketCapture * Params.PocketCapture;
            var holes = Layout.Pockets();
            for (int id = 0; id < n; id++)
            {
                if (!bodies[id].OnBoard) continue;
                for (int p = 0; p < holes.Length; p++)
                {
                    if (bodies[id].Pos.Sub(holes[p]).Len2 < capture2)
                    {
                        bodies[id].OnBoard = false;
                        bodies[id].Vel = V2.Zero;
                        result.Pocketed.Add(id);
                        result.Events.Add(new SimEvent { Kind = EventKind.Pocketed, Step = step, A = id, B = p });
                        break;
                    }
                }
            }

            // 5. Friction.
            bool moving = false;
            for (int id = 0; id < n; id++)
            {
                ref Body b = ref bodies[id];
                if (!b.OnBoard || b.Vel.IsZero) continue;
                long speed = Fixed.Isqrt(b.Vel.Len2);
                if (speed <= Params.Friction)
                {
                    b.Vel = V2.Zero;
                }
                else
                {
                    long slower = speed - Params.Friction;
                    b.Vel = new V2(b.Vel.X * slower / speed, b.Vel.Y * slower / speed);
                    moving = true;
                }
            }
            return moving;
        }

        /// <summary>
        /// Resolve every contact of a step that has at least one. A contact
        /// moves only its own two pieces, so after one only their pairs with the
        /// other pieces are looked at again. The pair itself waits until one of
        /// its pieces meets a third: until then the two are separating.
        /// </summary>
        static void Contacts(Body[] bodies, int step, SimResult result, Scratch s)
        {
            int n = Layout.BodyCount;
            byte[] met = s.Met;
            Array.Clear(met, 0, met.Length);
            Touch[] touches = s.Touches;
            while (s.TouchCount > 0)
            {
                int best = 0;
                for (int k = 1; k < s.TouchCount; k++)
                {
                    if (touches[k].Before(touches[best])) best = k;
                }
                Touch first = touches[best];
                int i = first.I, j = first.J;
                // Drop every touch of either piece; the order left behind does not matter.
                int kept = 0;
                for (int k = 0; k < s.TouchCount; k++)
                {
                    Touch t = touches[k];
                    if (t.I != i && t.I != j && t.J != i && t.J != j) touches[kept++] = t;
                }
                s.TouchCount = kept;
                met[i * n + j]++;
                Collide(bodies, first, step, result, s);
                for (int side = 0; side < 2; side++)
                {
                    int moved = side == 0 ? i : j, partner = side == 0 ? j : i;
                    for (int other = 0; other < n; other++)
                    {
                        if (other == moved || other == partner) continue;
                        int a = Math.Min(moved, other), b = Math.Max(moved, other);
                        if (met[a * n + b] < MaxPairContacts) FindTouch(bodies, a, b, s);
                    }
                }
            }
        }

        /// <summary>
        /// If pieces <paramref name="i"/> &lt; <paramref name="j"/> overlap at the
        /// end of the step, record when they touched: the positive root of
        /// a·back² − 2·bq·back + c = 0 (a = dv·dv, bq = d·dv, c = d·d − reach²),
        /// in micrometres, never further back than either last changed course.
        /// </summary>
        static void FindTouch(Body[] bodies, int i, int j, Scratch s)
        {
            if (!bodies[i].OnBoard || !bodies[j].OnBoard) return;
            if (bodies[i].Vel.IsZero && bodies[j].Vel.IsZero) return;
            V2 d = bodies[j].Pos.Sub(bodies[i].Pos);
            long reach = Layout.Radius(i) + Layout.Radius(j);
            // Cheap reject before squaring: keeps every product far from overflow.
            if (Math.Abs(d.X) >= reach || Math.Abs(d.Y) >= reach || d.Len2 >= reach * reach) return;
            long latest = Math.Min(s.Free[i], s.Free[j]);
            V2 dv = s.Path[j].Sub(s.Path[i]);
            long dx = d.X / Micrometre, dy = d.Y / Micrometre;
            long vx = dv.X / Micrometre, vy = dv.Y / Micrometre;
            long r = reach / Micrometre;
            long a = vx * vx + vy * vy;
            long back;
            if (a == 0)
            {
                // Under a micrometre apart in a whole step: already overlapping when it began.
                back = latest;
            }
            else
            {
                long bq = dx * vx + dy * vy;
                long c = dx * dx + dy * dy - r * r;
                long root = Fixed.Isqrt(Math.Max(0, bq * bq - a * c));
                // Overlap under a micrometre can round to just after the step; that is its end.
                back = Math.Max(0, Math.Min((bq + root) * Fixed.Q16 / a, latest));
            }
            s.Touches[s.TouchCount++] = new Touch { Back = back, I = i, J = j };
        }

        /// <summary><paramref name="v"/> scaled by a Q16 fraction of a step.</summary>
        static V2 During(V2 v, long back) => new V2(Fixed.MulQ16(v.X, back), Fixed.MulQ16(v.Y, back));

        static void Collide(Body[] bodies, Touch t, int step, SimResult result, Scratch s)
        {
            int i = t.I, j = t.J;
            long reach = Layout.Radius(i) + Layout.Radius(j);
            // Where they were when they touched.
            V2 atI = bodies[i].Pos.Sub(During(s.Path[i], t.Back));
            V2 atJ = bodies[j].Pos.Sub(During(s.Path[j], t.Back));
            V2 d = atJ.Sub(atI);
            long dist = Fixed.Isqrt(d.Len2);
            V2 n = dist == 0 ? new V2(Fixed.Q16, 0) : new V2(d.X * Fixed.Q16 / dist, d.Y * Fixed.Q16 / dist);

            long mi = Layout.Mass(i), mj = Layout.Mass(j);
            long total = mi + mj;

            V2 rel = bodies[j].Vel.Sub(bodies[i].Vel);
            long vn = (rel.X * n.X + rel.Y * n.Y) / Fixed.Q16;
            if (vn < 0)
            {
                long k = Fixed.MulQ16(vn, Fixed.Q16 + Params.EPiece);
                long ji = k * mj / total;
                long jj = k * mi / total;
                bodies[i].Vel = bodies[i].Vel.Add(n.ScaleQ16(ji));
                bodies[j].Vel = bodies[j].Vel.Sub(n.ScaleQ16(jj));
                if (i == Layout.Striker && result.FirstContact == null) result.FirstContact = j;
                if (-vn >= Params.MinEventSpeed)
                    result.Events.Add(new SimEvent { Kind = EventKind.Hit, Step = step, A = i, B = j, Speed = -vn });
                // Both finish the step from the touch on their new courses.
                bodies[i].Pos = atI.Add(During(bodies[i].Vel, t.Back));
                s.Path[i] = bodies[i].Vel;
                s.Free[i] = t.Back;
                bodies[j].Pos = atJ.Add(During(bodies[j].Vel, t.Back));
                s.Path[j] = bodies[j].Vel;
                s.Free[j] = t.Back;
            }

            // Separate what overlap is left (overlapping when the step began,
            // already separating, or rounding), heavier piece moving less.
            V2 e = bodies[j].Pos.Sub(bodies[i].Pos);
            long dist2 = e.Len2;
            if (dist2 >= reach * reach) return;
            long edist = Fixed.Isqrt(dist2);
            V2 en = edist == 0 ? new V2(Fixed.Q16, 0) : new V2(e.X * Fixed.Q16 / edist, e.Y * Fixed.Q16 / edist);
            long overlap = reach - edist;
            long pushI = overlap * mj / total;
            long pushJ = overlap - pushI;
            bodies[i].Pos = bodies[i].Pos.Sub(en.ScaleQ16(pushI));
            bodies[j].Pos = bodies[j].Pos.Add(en.ScaleQ16(pushJ));
        }
    }
}
