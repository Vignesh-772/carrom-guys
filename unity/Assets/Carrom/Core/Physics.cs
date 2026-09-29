// Mirror of core-rs/src/physics.rs. The order of operations inside a step,
// the pair order (i ascending, then j ascending) and every rounding are the
// contract with the server. Reordering two lines is a behaviour change even
// when it "can't matter"; conformance/corpus.json will say so.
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
        /// <summary>
        /// Run a shot to rest. <paramref name="onStep"/> sees the bodies after
        /// every 1 ms step; the renderer records frames from it.
        /// </summary>
        public static SimResult Simulate(Body[] bodies, Action<int, Body[]> onStep = null)
        {
            var result = new SimResult();
            int step = 0;
            while (step < Params.MaxSteps)
            {
                step++;
                bool moving = Advance(bodies, step, result);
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

        public static bool Advance(Body[] bodies, int step, SimResult result)
        {
            int n = Layout.BodyCount;

            // 1. Move.
            for (int id = 0; id < n; id++)
            {
                if (bodies[id].OnBoard && !bodies[id].Vel.IsZero)
                    bodies[id].Pos = bodies[id].Pos.Add(bodies[id].Vel);
            }

            // 2. Piece contacts.
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (!bodies[i].OnBoard || !bodies[j].OnBoard) continue;
                    if (bodies[i].Vel.IsZero && bodies[j].Vel.IsZero) continue;
                    Collide(bodies, i, j, step, result);
                }
            }

            // 3. Cushions.
            long h = Params.BoardHalf;
            for (int id = 0; id < n; id++)
            {
                if (!bodies[id].OnBoard) continue;
                long r = Layout.Radius(id);
                long hitSpeed = 0;
                ref Body b = ref bodies[id];
                if (b.Pos.X - r < -h)
                {
                    b.Pos.X = -h + r;
                    if (b.Vel.X < 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, -b.Vel.X);
                        b.Vel.X = -Fixed.MulQ16(b.Vel.X, Params.ECushion);
                    }
                }
                else if (b.Pos.X + r > h)
                {
                    b.Pos.X = h - r;
                    if (b.Vel.X > 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, b.Vel.X);
                        b.Vel.X = -Fixed.MulQ16(b.Vel.X, Params.ECushion);
                    }
                }
                if (b.Pos.Y - r < -h)
                {
                    b.Pos.Y = -h + r;
                    if (b.Vel.Y < 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, -b.Vel.Y);
                        b.Vel.Y = -Fixed.MulQ16(b.Vel.Y, Params.ECushion);
                    }
                }
                else if (b.Pos.Y + r > h)
                {
                    b.Pos.Y = h - r;
                    if (b.Vel.Y > 0)
                    {
                        hitSpeed = Math.Max(hitSpeed, b.Vel.Y);
                        b.Vel.Y = -Fixed.MulQ16(b.Vel.Y, Params.ECushion);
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

        static void Collide(Body[] bodies, int i, int j, int step, SimResult result)
        {
            V2 d = bodies[j].Pos.Sub(bodies[i].Pos);
            long reach = Layout.Radius(i) + Layout.Radius(j);
            if (Math.Abs(d.X) >= reach || Math.Abs(d.Y) >= reach) return;
            long dist2 = d.Len2;
            if (dist2 >= reach * reach) return;
            long dist = Fixed.Isqrt(dist2);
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
            }

            long overlap = reach - dist;
            long pushI = overlap * mj / total;
            long pushJ = overlap - pushI;
            bodies[i].Pos = bodies[i].Pos.Sub(n.ScaleQ16(pushI));
            bodies[j].Pos = bodies[j].Pos.Add(n.ScaleQ16(pushJ));
        }
    }
}
