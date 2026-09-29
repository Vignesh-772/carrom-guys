// Every surface in the game is painted here, in code, from the same numbers
// the physics uses — so the printed baseline is exactly where the striker may
// sit, and the arrows point at the real pockets. Generating instead of
// shipping images keeps the repository free of binary art that nobody can
// review, and lets a skin be a few lines of colour.
//
// All methods return CPU pixels and are safe to call on a worker thread.
using System;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class ProceduralTextures
    {

        /// <summary>Board millimetres (origin at the centre) to surface UV.</summary>
        static Vector2 Uv(float xMm, float yMm) => new Vector2(xMm / 740f + 0.5f, yMm / 740f + 0.5f);

        static float Mm(float mm) => mm / 740f;

        static Color32 Rgb(int r, int g, int b, int a = 255) => new Color32((byte)r, (byte)g, (byte)b, (byte)a);

        public struct WoodStyle
        {
            public Color32 Light;
            public Color32 Dark;
            public float RingFrequency;
            public float Turbulence;
            public int Seed;
        }

        public static readonly WoodStyle Birch = new WoodStyle
        {
            Light = Rgb(238, 212, 166), Dark = Rgb(214, 178, 124), RingFrequency = 14, Turbulence = 2.6f, Seed = 11,
        };

        public static readonly WoodStyle Rosewood = new WoodStyle
        {
            Light = Rgb(122, 58, 34), Dark = Rgb(62, 24, 14), RingFrequency = 26, Turbulence = 7f, Seed = 23,
        };

        public static readonly WoodStyle Walnut = new WoodStyle
        {
            Light = Rgb(88, 58, 38), Dark = Rgb(42, 26, 17), RingFrequency = 18, Turbulence = 6f, Seed = 37,
        };

        /// <summary>Plank-sawn grain running along v.</summary>
        public static Color32 WoodAt(Noise n, WoodStyle w, float u, float v)
        {
            // Growth rings seen edge-on: a slowly wandering stripe pattern…
            float warp = n.Fbm(u * 1.7f + 3.1f, v * 0.9f, 4) * w.Turbulence;
            float rings = (float)Math.Sin((u * w.RingFrequency + warp) * Math.PI);
            float grain = (float)Math.Pow(0.5f + 0.5f * rings, 3.0);
            // …broken up by broad colour variation and fine fibres along the grain.
            float patch = n.Fbm(u * 2.3f + 11f, v * 1.1f + 5f, 3) * 0.35f;
            float fibre = n.Fbm(u * 140f, v * 4f, 2) * 0.22f;
            float t = Mathf.Clamp01(grain * 0.55f + patch + fibre + 0.2f);
            return Color32.Lerp(w.Light, w.Dark, t);
        }

        public static Pixels Wood(int size, WoodStyle w)
        {
            var n = new Noise(w.Seed);
            var px = new Pixels(size);
            px.Fill((u, v) => WoodAt(n, w, u, v));
            return px;
        }

        /// <summary>The playing surface: birch, ICF markings, a little wear toward the edges.</summary>
        public static Pixels BoardSurface(int size, WoodStyle wood)
        {
            var n = new Noise(wood.Seed);
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                var c = WoodAt(n, wood, u, v);
                // Lacquer darkens slightly toward the frame where hands rest.
                float edge = Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v));
                float shade = 0.9f + 0.1f * Mathf.Clamp01(edge * 8f);
                return new Color32((byte)(c.r * shade), (byte)(c.g * shade), (byte)(c.b * shade), 255);
            });

            var ink = Rgb(38, 22, 12);
            var red = Rgb(176, 28, 30);
            float line = Mm(1.6f);

            // Baselines: two lines 31.8 mm apart either side of the striker's centre line,
            // each ending in a red circle where the striker may be placed at its extremes.
            float offset = (float)(Params.BaselineOffset / (double)Fixed.UnitsPerMm);
            float half = (float)(Params.BaselineHalf / (double)Fixed.UnitsPerMm);
            float circleR = 15.9f;
            for (int seat = 0; seat < 4; seat++)
            {
                Vector2 P(float along, float across)
                {
                    var local = new V2((long)(along * 1000), (long)(-(offset + across) * 1000));
                    var w = Layout.SeatToWorld(seat, local);
                    return Uv(w.X / 1000f, w.Y / 1000f);
                }
                px.Line(P(-half, -15.9f), P(half, -15.9f), line, ink);
                px.Line(P(-half, 15.9f), P(half, 15.9f), line, ink);
                foreach (float end in new[] { -half, half })
                {
                    px.Disc(P(end, 0), Mm(circleR), red);
                    px.Ring(P(end, 0), Mm(circleR), line, ink);
                }
            }

            // Arrows toward each pocket, with the decorative arc at their inner end.
            var pockets = Layout.Pockets();
            foreach (var p in pockets)
            {
                var pc = new Vector2(p.X / (float)Fixed.UnitsPerMm, p.Y / (float)Fixed.UnitsPerMm);
                var dir = -pc.normalized;
                var start = pc + dir * 70f;
                var end = start + dir * 265f;
                px.Line(Uv(start.x, start.y), Uv(end.x, end.y), line, ink);
                var side = new Vector2(-dir.y, dir.x);
                // Arrowhead pointing into the pocket.
                var tip = start;
                var wingA = tip + (dir + side * 0.45f).normalized * 16f;
                var wingB = tip + (dir - side * 0.45f).normalized * 16f;
                px.Line(Uv(tip.x, tip.y), Uv(wingA.x, wingA.y), line, ink);
                px.Line(Uv(tip.x, tip.y), Uv(wingB.x, wingB.y), line, ink);
                var arcCentre = end + dir * 20f;
                px.Ring(Uv(arcCentre.x, arcCentre.y), Mm(20f), line, ink);
                // Worn, darker lacquer around each pocket mouth.
                px.Ring(Uv(pc.x, pc.y), Mm(26f), Mm(5f), Rgb(60, 36, 20, 120));
            }

            // Centre: the 170 mm circle, a rosette, and the red spot under the queen.
            var centre = Uv(0, 0);
            px.Ring(centre, Mm(85f), line, ink);
            px.Ring(centre, Mm(80f), Mm(0.9f), ink);
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                var tip = Uv((float)Math.Cos(a) * 62f, (float)Math.Sin(a) * 62f);
                var l = Uv((float)Math.Cos(a + 0.35) * 24f, (float)Math.Sin(a + 0.35) * 24f);
                var r = Uv((float)Math.Cos(a - 0.35) * 24f, (float)Math.Sin(a - 0.35) * 24f);
                px.Line(l, tip, Mm(1.1f), red);
                px.Line(r, tip, Mm(1.1f), red);
            }
            px.Disc(centre, Mm(16f), red);
            px.Ring(centre, Mm(16f), line, ink);
            return px;
        }

        /// <summary>Top face of a coin: lacquered base with turned grooves.</summary>
        public static Pixels CoinTop(int size, Color32 body, Color32 groove, int seed)
        {
            var n = new Noise(seed);
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float dx = u - 0.5f, dy = v - 0.5f;
                float r = (float)Math.Sqrt(dx * dx + dy * dy) * 2f;
                float grooves = 0;
                foreach (float at in new[] { 0.28f, 0.55f, 0.82f })
                    grooves = Math.Max(grooves, Mathf.Clamp01(1f - Math.Abs(r - at) / 0.035f));
                float grainN = n.Fbm(u * 18f, v * 18f, 3) * 0.06f;
                var c = Color32.Lerp(body, groove, Mathf.Clamp01(grooves * 0.85f + grainN));
                return c;
            });
            return px;
        }

        /// <summary>Striker face: an acrylic disc with a coloured inlay — the part a skin changes.</summary>
        public static Pixels StrikerTop(int size, Color32 body, Color32 inlay, Color32 accent)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float dx = u - 0.5f, dy = v - 0.5f;
                float r = (float)Math.Sqrt(dx * dx + dy * dy) * 2f;
                double a = Math.Atan2(dy, dx);
                float petals = (float)(0.5 + 0.5 * Math.Cos(a * 6));
                if (r < 0.34f * (0.75f + 0.25f * petals)) return accent;
                if (r > 0.58f && r < 0.74f) return inlay;
                return body;
            });
            return px;
        }

        /// <summary>A soft radial shadow/glow used for pocket depths and contact shadows.</summary>
        public static Pixels RadialFade(int size, Color32 colour)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float dx = u - 0.5f, dy = v - 0.5f;
                float r = Mathf.Clamp01((float)Math.Sqrt(dx * dx + dy * dy) * 2f);
                byte a = (byte)(colour.a * (1f - r * r));
                return new Color32(colour.r, colour.g, colour.b, a);
            });
            return px;
        }
    }
}
