// What the aim guide predicts, in board units and with no screen in it: where
// the striker first touches a coin (or the cushion), and which way that coin
// goes. A single contact is all it models, so when the coin it hits is already
// touching another coin or a cushion the deflection is a guess, and the guide
// says so by dimming it (155 of the 156 guide errors over 10° in the physics
// investigation were that case). Engine-free, like AimGesture.
using System;
using Carrom.Core;

namespace Carrom.Game.Play
{
    public struct GuideLine
    {
        /// <summary>The striker's centre as it is shot.</summary>
        public V2 Start;
        /// <summary>The striker's centre where it first touches a coin or meets the cushion.</summary>
        public V2 Contact;
        /// <summary>The coin it touches first (-1: it reaches the cushion first).</summary>
        public int Hit;
        /// <summary>Where the struck coin heads, 140 mm along its line of centres (null: no coin).</summary>
        public V2? DeflectTo;
        /// <summary>The struck coin touches another coin or a cushion: the deflection is not to be trusted.</summary>
        public bool Unsure;
    }

    public static class AimGuide
    {
        /// <summary>Within this gap a coin counts as touching its neighbour or the cushion.</summary>
        static long TouchGap => Fixed.Mm(2);

        /// <summary>The guide for <paramref name="aim"/> by whoever is to move in <paramref name="state"/> (null: no direction).</summary>
        public static GuideLine? Predict(GameState state, ShotInput aim)
        {
            int seat = state.SeatOf(state.Turn);
            var start = Layout.StrikerPosition(seat, aim.Place);
            var dirWorld = Layout.SeatToWorld(seat, new V2(aim.DirX, aim.DirY));
            double dl = Math.Sqrt((double)dirWorld.X * dirWorld.X + (double)dirWorld.Y * dirWorld.Y);
            if (dl <= 0) return null;
            double dx = dirWorld.X / dl, dy = dirWorld.Y / dl;

            // First coin the striker's circle would touch along the ray.
            double best = double.MaxValue;
            int hit = -1;
            double reach = Params.StrikerRadius + Params.CoinRadius;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (!state.Pieces[id].OnBoard) continue;
                double px = state.Pieces[id].X - start.X, py = state.Pieces[id].Y - start.Y;
                double along = px * dx + py * dy;
                if (along <= 0) continue;
                double perp2 = px * px + py * py - along * along;
                if (perp2 > reach * reach) continue;
                double t = along - Math.Sqrt(reach * reach - perp2);
                if (t < best)
                {
                    best = t;
                    hit = id;
                }
            }
            // Otherwise, where it meets the cushion.
            double wall = WallDistance(start, dx, dy, Params.StrikerRadius);
            double travel = Math.Min(best, wall);
            var line = new GuideLine
            {
                Start = start,
                Contact = new V2(start.X + (long)(dx * travel), start.Y + (long)(dy * travel)),
                Hit = -1,
            };
            if (hit >= 0 && best <= wall)
            {
                line.Hit = hit;
                var coin = state.Pieces[hit].Pos;
                double cx = coin.X - line.Contact.X, cy = coin.Y - line.Contact.Y;
                double cl = Math.Sqrt(cx * cx + cy * cy);
                if (cl > 0)
                {
                    double length = Fixed.Mm(140);
                    line.DeflectTo = new V2(coin.X + (long)(cx / cl * length), coin.Y + (long)(cy / cl * length));
                }
                line.Unsure = Crowded(state, hit);
            }
            return line;
        }

        /// <summary>The piece touches (within 2 mm) another piece on the board or a cushion.</summary>
        public static bool Crowded(GameState state, int id)
        {
            var c = state.Pieces[id];
            long gap = TouchGap;
            long wall = Params.BoardHalf - Layout.Radius(id) - gap;
            if (Math.Abs(c.X) >= wall || Math.Abs(c.Y) >= wall) return true;
            for (int other = 1; other < Layout.BodyCount; other++)
            {
                if (other == id || !state.Pieces[other].OnBoard) continue;
                double ox = state.Pieces[other].X - c.X, oy = state.Pieces[other].Y - c.Y;
                double near = Layout.Radius(id) + Layout.Radius(other) + gap;
                if (ox * ox + oy * oy <= near * near) return true;
            }
            return false;
        }

        static double WallDistance(V2 from, double dx, double dy, long radius)
        {
            double h = Params.BoardHalf - radius;
            double t = double.MaxValue;
            if (dx > 0) t = Math.Min(t, (h - from.X) / dx);
            if (dx < 0) t = Math.Min(t, (-h - from.X) / dx);
            if (dy > 0) t = Math.Min(t, (h - from.Y) / dy);
            if (dy < 0) t = Math.Min(t, (-h - from.Y) / dy);
            return Math.Max(0, t);
        }
    }
}
