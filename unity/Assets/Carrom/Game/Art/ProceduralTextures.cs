// Everything the game paints itself, from the same numbers the physics uses:
// the printed markings (so the baseline is exactly where the striker may sit
// and the arrows point at the real pockets), composited onto the photo maple;
// the coins and strikers with their turned grooves as normal maps; the pocket
// nets; and the soft sprites the effects use. The wood itself is shipped
// (Poly Haven, CC0) — see Art/CREDITS.md.
//
// All methods return CPU pixels and are safe to call on a worker thread: no
// Unity API beyond plain structs (Color32, Vector2, Mathf), and noise from
// Art/Noise rather than Mathf.PerlinNoise.
using System;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Art
{
    /// <summary>Albedo, tangent-space normal and URP metallic/smoothness maps for one surface.</summary>
    public sealed class PaintedMaps
    {
        public Pixels Albedo, Normal, Gloss;
    }

    public static partial class ProceduralTextures
    {
        /// <summary>The playing surface is 740 mm square.</summary>
        const float SurfaceMm = 740f;

        /// <summary>Board millimetres (origin at the centre) to surface UV.</summary>
        static Vector2 Uv(float xMm, float yMm) => new Vector2(xMm / SurfaceMm + 0.5f, yMm / SurfaceMm + 0.5f);

        static float Mm(float mm) => mm / SurfaceMm;

        /// <summary>
        /// How far the opening's corner coins reach from the centre, in mm: two
        /// pitches and a coin's radius.
        /// </summary>
        public static float OpeningRimMm => (float)((2 * Params.Pitch + Params.CoinRadius) / (double)Fixed.UnitsPerMm);

        /// <summary>
        /// The scale of the centre circle and its design. They are drawn round the
        /// 6 October opening (coins of 18 mm radius on a 36.2 mm pitch, reaching 90.4 mm
        /// from the centre, 5.4 mm past the line of ICF's 85 mm circle) and grow with the
        /// opening, so bigger coins still sit in the circle as those did instead of
        /// spilling over it.
        /// </summary>
        public static float CentreScale => OpeningRimMm / 90.4f;

        /// <summary>The centre circle's radius in mm: ICF's 85, grown with the opening.</summary>
        public static float CentreCircleMm => 85f * CentreScale;

        static Color32 Rgb(int r, int g, int b, int a = 255) => new Color32((byte)r, (byte)g, (byte)b, (byte)a);

        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }

        static byte B(float v) => (byte)(v <= 0 ? 0 : v >= 255 ? 255 : v + 0.5f);

        static Color Lerp(Color a, Color b, float t) => a + (b - a) * Mathf.Clamp01(t);

        static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        // ------------------------------------------------------------------
        // Procedural wood: only a fallback now, for when the photo maps are
        // missing (the ArtPreview tool, or a stripped build).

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

        /// <summary>Plank-sawn grain running along u.</summary>
        public static Color32 WoodAt(Noise n, WoodStyle w, float u, float v)
        {
            float warp = n.Fbm(v * 1.7f + 3.1f, u * 0.9f, 4) * w.Turbulence;
            float rings = (float)Math.Sin((v * w.RingFrequency + warp) * Math.PI);
            float grain = (float)Math.Pow(0.5f + 0.5f * rings, 3.0);
            float patch = n.Fbm(v * 2.3f + 11f, u * 1.1f + 5f, 3) * 0.35f;
            float fibre = n.Fbm(v * 140f, u * 4f, 2) * 0.22f;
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

        // ------------------------------------------------------------------
        // The playing surface.

        /// <summary>How much the maple's figure is strengthened: the scan is very even (σ ≈ 1.5%).</summary>
        const float GrainContrast = 1.9f;

        /// <summary>
        /// The playing surface: the maple veneer (stretched once over the
        /// board, as the normal and gloss maps are) multiplied by the theme's
        /// tint, darker lacquer toward the frame, and the ICF markings on top.
        /// <paramref name="maple"/> may be null (procedural fallback).
        /// </summary>
        public static Pixels BoardSurface(int size, BoardTheme theme, Pixels maple)
        {
            var px = new Pixels(size);
            var data = px.Data;
            // Grain boost and tint are per-channel and linear in the input, so
            // they are three 256-entry tables; the per-pixel work is the
            // upsample and the edge shading.
            float mr = 0, mg = 0, mb = 0;
            if (maple != null)
            {
                long sr = 0, sg = 0, sb = 0, count = 0;
                for (int i = 0; i < maple.Data.Length; i += 61)
                {
                    sr += maple.Data[i].r;
                    sg += maple.Data[i].g;
                    sb += maple.Data[i].b;
                    count++;
                }
                mr = sr / (float)count;
                mg = sg / (float)count;
                mb = sb / (float)count;
            }
            float contrast = (maple != null ? GrainContrast : 1f) * theme.SurfaceGrain;
            float lift = theme.SurfaceLift;
            var lutR = new float[256];
            var lutG = new float[256];
            var lutB = new float[256];
            for (int i = 0; i < 256; i++)
            {
                lutR[i] = Math.Max(0, mr + (i - mr) * contrast) * (theme.SurfaceTint.r / 255f) * lift;
                lutG[i] = Math.Max(0, mg + (i - mg) * contrast) * (theme.SurfaceTint.g / 255f) * lift;
                lutB[i] = Math.Max(0, mb + (i - mb) * contrast) * (theme.SurfaceTint.b / 255f) * lift;
            }
            // Slow tone drift across the veneer, from a coarse noise grid.
            const int grid = 33;
            var drift = new float[grid * grid];
            var tone = new Noise(41);
            for (int gy = 0; gy < grid; gy++)
                for (int gx = 0; gx < grid; gx++)
                    drift[gy * grid + gx] = 1f + 0.035f * tone.Fbm(gx / (grid - 1f) * 2.2f, gy / (grid - 1f) * 2.2f, 3);
            int edgePixels = (int)Math.Ceiling(size * 26f / SurfaceMm);
            float shadowPixels = size * 6f / SurfaceMm;
            var fallback = new Noise(Birch.Seed);
            var row = new float[size * 3];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                SampleRow(maple, size, y, row, fallback);
                float gyf = v * (grid - 1);
                int gy0 = Math.Min(grid - 2, (int)gyf);
                float fy = gyf - gy0;
                int ey = Math.Min(y, size - 1 - y);
                for (int x = 0; x < size; x++)
                {
                    float gxf = (x + 0.5f) / size * (grid - 1);
                    int gx0 = Math.Min(grid - 2, (int)gxf);
                    float fx = gxf - gx0;
                    float d = (drift[gy0 * grid + gx0] * (1 - fx) + drift[gy0 * grid + gx0 + 1] * fx) * (1 - fy)
                              + (drift[(gy0 + 1) * grid + gx0] * (1 - fx) + drift[(gy0 + 1) * grid + gx0 + 1] * fx) * fy;
                    // The lamp's pool, painted in: the lamp itself lights only the table, as
                    // its reflection in the lacquer was a white blot on the centre design.
                    float cx = (x + 0.5f) / size - 0.5f, cy = v - 0.5f;
                    float pool = 1.045f - 0.15f * Smooth(0.12f, 0.72f, (float)Math.Sqrt(cx * cx + cy * cy));
                    d *= pool;
                    float sR = d, sG = d, sB = d;
                    int e = Math.Min(ey, Math.Min(x, size - 1 - x));
                    if (e < edgePixels)
                    {
                        // Lacquer is a little deeper and warmer where it meets the frame,
                        // and the cushion's soft shadow lies along its foot.
                        float k = Smooth(0f, edgePixels, e);
                        float foot = 0.58f + 0.42f * (float)Math.Pow(Smooth(0f, shadowPixels, e), 0.7);
                        sR *= (0.80f + 0.20f * k) * foot;
                        sG *= (0.74f + 0.26f * k) * foot;
                        sB *= (0.66f + 0.34f * k) * foot;
                    }
                    int r = (int)row[3 * x], g = (int)row[3 * x + 1], b = (int)row[3 * x + 2];
                    data[y * size + x] = new Color32(B(lutR[r] * sR), B(lutG[g] * sG), B(lutB[b] * sB), 255);
                }
            }
            if (theme.InlayMarkings) px.Mask = new byte[size * size];
            PaintMarkings(px, theme);
            if (px.Mask != null)
            {
                Inlay(px, px.Mask);
                px.Mask = null;
            }
            return px;
        }

        /// <summary>
        /// Turn painted markings into inlaid polished metal. Each shape gets a
        /// bevel along its edges, bright on the side facing the key light (the
        /// upper left) and dark on the far side; across the board runs a broad
        /// sheen band and a thin second one, as polished gold mirrors a window;
        /// and a dark seam is cut round it in the wood. The painted colour is
        /// the metal's mid tone: the shading spans dark gold to a near-white
        /// glint, so it reads as metal, not as yellow paint.
        /// </summary>
        static void Inlay(Pixels px, byte[] mask)
        {
            int n = px.Size;
            var data = px.Data;
            // The bevel is about 1.5 mm wide at any texture size: two pixels on a phone.
            int k = Math.Max(1, (int)Math.Round(n * 1.5f / SurfaceMm));
            int seam = Math.Max(1, (int)Math.Round(n * 0.6f / SurfaceMm));
            const float lx = -0.7071f, ly = 0.7071f;
            var src = (byte[])mask.Clone();
            int M(int x, int y) => src[Math.Max(0, Math.Min(n - 1, y)) * n + Math.Max(0, Math.Min(n - 1, x))];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    int m = src[i];
                    if (m == 0)
                    {
                        // The seam: wood just outside an inlay is cut darker.
                        int near = Math.Max(Math.Max(M(x - seam, y), M(x + seam, y)), Math.Max(M(x, y - seam), M(x, y + seam)));
                        if (near > 0)
                        {
                            float d = 1f - 0.5f * near / 255f;
                            ref Color32 w = ref data[i];
                            w = new Color32(B(w.r * d), B(w.g * d), B(w.b * d), 255);
                        }
                        continue;
                    }
                    float gx = (M(x + k, y) - M(x - k, y)) / 510f, gy = (M(x, y + k) - M(x, y - k)) / 510f;
                    // The mask rises into the metal; a bevel faces the light where it rises away from it.
                    float bevel = Mathf.Clamp(-(gx * lx + gy * ly) * 2.2f, -1f, 1f);
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                    // Toward the upper left, along the light (+1 at the top-left corner).
                    float across = v - u;
                    float sheen = (float)Math.Exp(-Math.Pow((across - 0.16f) / 0.14f, 2)) + 0.6f * (float)Math.Exp(-Math.Pow((across + 0.38f) / 0.05f, 2));
                    float t = 0.34f + 0.24f * Smooth(-0.9f, 0.9f, across) + 0.42f * sheen + 0.48f * bevel;
                    ref Color32 c = ref data[i];
                    var metal = MetalTone(c, t);
                    float a = m / 255f;
                    c = new Color32(B(c.r + (metal.r - c.r) * a), B(c.g + (metal.g - c.g) * a), B(c.b + (metal.b - c.b) * a), 255);
                }
            }
        }

        /// <summary>A painted gold at tone <paramref name="t"/> (0 dark, about 0.5 itself, 1 a near-white glint).</summary>
        static Color MetalTone(Color32 painted, float t)
        {
            Color p = painted;
            var dark = new Color(p.r * 0.42f, p.g * 0.36f, p.b * 0.3f);
            var high = new Color(Math.Min(1f, p.r * 1.12f), Math.Min(1f, p.g * 1.14f), Math.Min(1f, p.b * 1.25f));
            var glint = new Color(1f, 0.97f, 0.86f);
            Color c;
            if (t < 0.5f) c = Lerp(dark, p, Smooth(0f, 0.5f, t));
            else if (t < 0.8f) c = Lerp(p, high, Smooth(0.5f, 0.8f, t));
            else c = Lerp(high, glint, Smooth(0.8f, 1.15f, t));
            return new Color(c.r * 255f, c.g * 255f, c.b * 255f);
        }

        /// <summary>
        /// The maple for a light (stained) frame: its figure strengthened —
        /// the scan is very even — in brightness only, so the stain alone
        /// decides the colour and the scan's chroma noise stays hidden.
        /// </summary>
        public static Pixels FrameMaple(Pixels maple, float contrast = 3.4f)
        {
            var src = maple.Data;
            double sum = 0;
            for (int i = 0; i < src.Length; i += 7) sum += 0.2126 * src[i].r + 0.7152 * src[i].g + 0.0722 * src[i].b;
            float mean = (float)(sum / ((src.Length + 6) / 7));
            var px = new Pixels(maple.Size);
            var dst = px.Data;
            for (int i = 0; i < src.Length; i++)
            {
                var c = src[i];
                float l = Math.Max(1f, 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);
                float k = Math.Max(0.2f, mean + (l - mean) * contrast) / l;
                dst[i] = new Color32(B(c.r * k), B(c.g * k), B(c.b * k), 255);
            }
            return px;
        }

        /// <summary>One row of the maple resampled to <paramref name="size"/> (0–255 floats), or the procedural fallback.</summary>
        static void SampleRow(Pixels maple, int size, int y, float[] row, Noise fallback)
        {
            float v = (y + 0.5f) / size;
            if (maple == null)
            {
                for (int x = 0; x < size; x++)
                {
                    var c = WoodAt(fallback, Birch, (x + 0.5f) / size, v);
                    row[3 * x] = c.r;
                    row[3 * x + 1] = c.g;
                    row[3 * x + 2] = c.b;
                }
                return;
            }
            int n = maple.Size;
            var src = maple.Data;
            float fy = v * n - 0.5f;
            int y0 = (int)Math.Floor(fy);
            float ty = fy - y0;
            int ya = Math.Max(0, Math.Min(n - 1, y0)) * n, yb = Math.Max(0, Math.Min(n - 1, y0 + 1)) * n;
            float scale = n / (float)size;
            for (int x = 0; x < size; x++)
            {
                float fx = (x + 0.5f) * scale - 0.5f;
                int x0 = (int)Math.Floor(fx);
                float tx = fx - x0;
                int xa = Math.Max(0, Math.Min(n - 1, x0)), xb = Math.Max(0, Math.Min(n - 1, x0 + 1));
                Color32 a = src[ya + xa], b = src[ya + xb], c = src[yb + xa], d = src[yb + xb];
                float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                row[3 * x] = Math.Min(255f, a.r * w00 + b.r * w10 + c.r * w01 + d.r * w11);
                row[3 * x + 1] = Math.Min(255f, a.g * w00 + b.g * w10 + c.g * w01 + d.g * w11);
                row[3 * x + 2] = Math.Min(255f, a.b * w00 + b.b * w10 + c.b * w01 + d.b * w11);
            }
        }

        /// <summary>The ICF markings, in the theme's ink and accent.</summary>
        public static void PaintMarkings(Pixels px, BoardTheme theme)
        {
            var ink = new Color32(theme.Ink.r, theme.Ink.g, theme.Ink.b, 240);
            var accent = new Color32(theme.Accent.r, theme.Accent.g, theme.Accent.b, 242);
            // About 4 px on a 1080-wide phone: bold enough to stand beside the filled
            // circles and the centre design, as a printed board's lines do.
            float line = Mm(3.3f);
            float fine = Mm(1.2f);

            // Baselines: two lines a coin's width apart either side of the striker's centre
            // line (as ICF draws them), each ending in a filled circle where the striker may be
            // placed at its extremes.
            float offset = (float)(Params.BaselineOffset / (double)Fixed.UnitsPerMm);
            float half = (float)(Params.BaselineHalf / (double)Fixed.UnitsPerMm);
            float circleR = (float)(Params.CoinRadius / (double)Fixed.UnitsPerMm);
            for (int seat = 0; seat < 4; seat++)
            {
                Vector2 P(float along, float across)
                {
                    var local = new V2((long)(along * 1000), (long)(-(offset + across) * 1000));
                    var w = Layout.SeatToWorld(seat, local);
                    return Uv(w.X / 1000f, w.Y / 1000f);
                }
                px.Line(P(-half, -circleR), P(half, -circleR), line, ink);
                px.Line(P(-half, circleR), P(half, circleR), line, ink);
                foreach (float end in new[] { -half, half })
                {
                    // A solid accent spot, a ring of bare wood, then the outline, as the
                    // leading games print them: a disc solid to its edge was a red mass
                    // the size of the queen, eight times over.
                    px.Disc(P(end, 0), Mm(circleR - 4.4f), accent);
                    px.Ring(P(end, 0), Mm(circleR), line, ink);
                }
            }

            // Arrows toward each pocket, with the decorative arc at their inner end.
            foreach (var p in Layout.Pockets())
            {
                var pc = new Vector2(p.X / (float)Fixed.UnitsPerMm, p.Y / (float)Fixed.UnitsPerMm);
                var dir = -pc.normalized;
                var start = pc + dir * 72f;
                var end = start + dir * 262f;
                var side = new Vector2(-dir.y, dir.x);
                var tip = start;
                // A closed, slightly swept arrowhead: two barbs and a notch, filled.
                var head = new[]
                {
                    Uv(tip.x, tip.y),
                    Uv(tip.x + (dir.x * 21f + side.x * 9.5f), tip.y + (dir.y * 21f + side.y * 9.5f)),
                    Uv(tip.x + dir.x * 15f, tip.y + dir.y * 15f),
                    Uv(tip.x + (dir.x * 21f - side.x * 9.5f), tip.y + (dir.y * 21f - side.y * 9.5f)),
                };
                var shaft = start + dir * 14f;
                px.Line(Uv(shaft.x, shaft.y), Uv(end.x, end.y), line, ink);
                var headBounds = new Rect(Uv(tip.x, tip.y) - new Vector2(Mm(24f), Mm(24f)), new Vector2(Mm(48f), Mm(48f)));
                px.Shape(headBounds, (u, v) => PolygonDistance(new Vector2(u, v), head), ink);
                // An open arc curling round the arrow's inner end.
                var arcCentre = end + dir * 21f;
                Arc(px, Uv(arcCentre.x, arcCentre.y), Mm(21f), line, ink, dir, 0.18f);
                // Round each pocket mouth, a soft dark ring in the wood (its depth shows
                // through the lacquer), not a printed circle: a line round the hole read
                // as a target.
                float capture = (float)(Params.PocketCapture / (double)Fixed.UnitsPerMm);
                PocketShade(px, Uv(pc.x, pc.y), Mm(capture));
            }

            // Centre: the circle, the theme's design, and the queen's spot as a ring: a
            // solid red disc there, the queen's size and colour, read as the queen
            // sitting on the board. Only the queen is a solid red disc. Sizes grow with
            // the opening (CentreScale); line widths stay what reads on a phone.
            var centre = Uv(0, 0);
            float k = CentreScale;
            px.Ring(centre, Mm(CentreCircleMm), line, ink);
            px.Ring(centre, Mm(80.5f * k), fine, ink);
            PaintMotif(px, theme, centre, ink, accent, fine, k);
            px.Ring(centre, Mm(16f * k), Mm(1.8f), theme.InlayMarkings ? ink : new Color32(ink.r, ink.g, ink.b, 190));
            px.Ring(centre, Mm(11f * k), fine, theme.InlayMarkings ? ink : new Color32(ink.r, ink.g, ink.b, 150));
        }

        /// <summary>
        /// A soft dark ring in the wood round a pocket's mouth (radius
        /// <paramref name="radius"/>, UV): black at about 35%, fading out over
        /// about 15% of the radius beyond it, so the hole reads deep.
        /// </summary>
        static void PocketShade(Pixels px, Vector2 centre, float radius)
        {
            int n = px.Size;
            float reach = radius * 0.22f;
            int x0 = Math.Max(0, (int)((centre.x - radius - reach) * n) - 1), x1 = Math.Min(n - 1, (int)((centre.x + radius + reach) * n) + 1);
            int y0 = Math.Max(0, (int)((centre.y - radius - reach) * n) - 1), y1 = Math.Min(n - 1, (int)((centre.y + radius + reach) * n) + 1);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float d = (float)Math.Sqrt((u - centre.x) * (u - centre.x) + (v - centre.y) * (v - centre.y)) - radius;
                if (d < -radius * 0.05f || d > reach) continue;
                float k = 0.35f * (float)Math.Pow(1f - Smooth(0f, reach, Math.Max(0f, d)), 1.6);
                ref Color32 c = ref px.Data[y * n + x];
                c = new Color32(B(c.r * (1f - k)), B(c.g * (1f - k * 1.04f)), B(c.b * (1f - k * 1.08f)), 255);
            }
        }

        /// <summary>
        /// The design inside the centre circle, round the queen's spot. Its sizes are
        /// the 6 October ones (inside 80 mm, round a 16 mm spot), scaled by
        /// <paramref name="k"/> (<see cref="CentreScale"/>).
        /// </summary>
        static void PaintMotif(Pixels px, BoardTheme theme, Vector2 centre, Color32 ink, Color32 accent, float fine, float k)
        {
            void Design(float maxMm, Func<float, float, Color32> sample) => Field(px, maxMm * k, (x, y) => sample(x / k, y / k));
            // A fine-line design with the grain showing through: printed fills at
            // about 40%, outlines a little stronger. Opaque, saturated fills made the
            // centre the loudest thing on the board. Inlaid metal stays solid.
            bool inlay = theme.InlayMarkings;
            byte fillA = inlay ? (byte)222 : (byte)104, lineA = inlay ? (byte)236 : (byte)168;
            var a1 = new Color32(accent.r, accent.g, accent.b, fillA);
            var a2 = new Color32(theme.Accent2.r, theme.Accent2.g, theme.Accent2.b, fillA);
            var inkA = new Color32(ink.r, ink.g, ink.b, lineA);
            float lw = 1.0f / k; // outline width: 1 mm on the board, whatever the scale
            var clear = new Color32(0, 0, 0, 0);
            switch (theme.Motif)
            {
                case Motif.Kolam:
                {
                    // Two squares make an eight-point star; a smaller one inside in the
                    // second colour, and a dot beyond each point.
                    Design(76f, (x, y) =>
                    {
                        float outer = Math.Min(SquareDistance(x, y, 43f, 0f), SquareDistance(x, y, 43f, (float)(Math.PI / 4)));
                        float inner = Math.Min(SquareDistance(x, y, 27f, 0f), SquareDistance(x, y, 27f, (float)(Math.PI / 4)));
                        if (Math.Abs(inner) < lw / 2 || Math.Abs(outer) < lw / 2) return inkA;
                        if (inner < 0) return a2;
                        if (outer < 0) return a1;
                        float r = (float)Math.Sqrt(x * x + y * y), a = (float)Math.Atan2(y, x);
                        float tip = 43f * 1.4142f + 7.5f;
                        var near = Polar(Nearest(a, 8, 0f), tip);
                        float dot = Vector2.Distance(new Vector2(x, y), near);
                        if (dot < 3.2f) return dot > 3.2f - lw ? inkA : a2;
                        var mid = Polar(Nearest(a, 8, (float)(Math.PI / 8)), 50f);
                        if (Vector2.Distance(new Vector2(x, y), mid) < 2f) return inkA;
                        return clear;
                    });
                    break;
                }
                case Motif.Chakra:
                {
                    // Sixteen saffron petals behind a navy wheel of 24 spokes.
                    Design(72f, (x, y) =>
                    {
                        float r = (float)Math.Sqrt(x * x + y * y), a = (float)Math.Atan2(y, x);
                        if (r >= 38f && r <= 44f) return Math.Abs(r - 41f) > 3f - lw ? inkA : a2;
                        if (r < 38f)
                        {
                            float spoke = Math.Abs(Wrap(a, 24, 0f)) * r;
                            float half = Mathf.Lerp(1.5f, 0.55f, (r - 16f) / 22f);
                            if (r > 16f && spoke < half) return a2;
                            float dot = Vector2.Distance(new Vector2(x, y), Polar(Nearest(a, 24, (float)(Math.PI / 24)), 35.5f));
                            if (dot < 1.3f) return a2;
                            return clear;
                        }
                        float edge = PetalEdge(r, a, 16, 42f, 68f, 6.2f, (float)(Math.PI / 16));
                        if (Math.Abs(edge) < lw / 2) return inkA;
                        if (edge < 0) return a1;
                        return clear;
                    });
                    break;
                }
                case Motif.Sun:
                {
                    // Sixteen rays, long and short, round a disc with a wavy rim.
                    Design(72f, (x, y) =>
                    {
                        float r = (float)Math.Sqrt(x * x + y * y), a = (float)Math.Atan2(y, x);
                        float wave = 27f + 1.6f * (float)Math.Sin(a * 16);
                        if (r < wave + lw / 2)
                        {
                            if (r > wave - lw / 2) return inkA;
                            return r > 20f ? a2 : clear;
                        }
                        int k = (int)Math.Round(a / (Math.PI / 8));
                        bool longRay = (k & 1) == 0;
                        float tip = longRay ? 69f : 52f;
                        float d = Math.Abs(Wrap(a, 16, 0f));
                        float halfAngle = (float)(Math.PI / 16) * 0.92f * Mathf.Clamp01((tip - r) / (tip - 26f));
                        float edge = (d - halfAngle) * r;
                        if (r > tip + lw) return clear;
                        if (Math.Abs(edge) < lw / 2) return inkA;
                        if (edge < 0) return longRay ? a1 : a2;
                        return clear;
                    });
                    break;
                }
                case Motif.Lotus:
                {
                    // Eight broad petals, and eight more between them in the second colour.
                    Design(72f, (x, y) =>
                    {
                        float r = (float)Math.Sqrt(x * x + y * y), a = (float)Math.Atan2(y, x);
                        float inner = PetalEdge(r, a, 8, 18f, 50f, 9.5f, (float)(Math.PI / 8));
                        if (Math.Abs(inner) < lw / 2) return inkA;
                        if (inner < 0) return a2;
                        float outer = PetalEdge(r, a, 8, 20f, 70f, 15f, 0f);
                        if (Math.Abs(outer) < lw / 2) return inkA;
                        if (outer < 0)
                        {
                            // A vein down each outer petal.
                            float vein = Math.Abs(Wrap(a, 8, 0f)) * r;
                            return vein < 0.45f && r > 28f && r < 62f ? inkA : a1;
                        }
                        if (Math.Abs(r - 21f) < lw / 2) return inkA;
                        return clear;
                    });
                    break;
                }
                case Motif.Mandala:
                {
                    // A band of sixteen scallops, a ring of dots, twelve petals inside.
                    Design(72f, (x, y) =>
                    {
                        float r = (float)Math.Sqrt(x * x + y * y), a = (float)Math.Atan2(y, x);
                        var p = new Vector2(x, y);
                        float scallop = Vector2.Distance(p, Polar(Nearest(a, 16, 0f), 56f)) - 7f;
                        float band = Math.Max(48f - r, r - 56f);
                        float shape = r > 48f ? Math.Min(scallop, band) : band;
                        if (Math.Abs(shape) < lw / 2) return inkA;
                        if (shape < 0) return a2;
                        float dot = Vector2.Distance(p, Polar(Nearest(a, 16, (float)(Math.PI / 16)), 66.5f));
                        if (dot < 2.2f) return dot > 2.2f - lw ? inkA : a1;
                        float petal = PetalEdge(r, a, 12, 19f, 46f, 6.5f, 0f);
                        if (Math.Abs(petal) < lw / 2) return inkA;
                        if (petal < 0) return a1;
                        if (Math.Abs(r - 19f) < lw / 2) return inkA;
                        return clear;
                    });
                    break;
                }
                default:
                {
                    // A compass rose: eight long points in the accent and eight short ones
                    // between them in the second colour, every point split down its axis
                    // into a light half and a dark half turning the same way, as if
                    // bevelled and lit from one side.
                    var mainLight = new Color32(accent.r, accent.g, accent.b, inlay ? (byte)236 : (byte)112);
                    var mainDark = new Color32(B(accent.r * 0.6f), B(accent.g * 0.6f), B(accent.b * 0.6f), inlay ? (byte)236 : (byte)138);
                    var secLight = a2;
                    var secDark = new Color32(B(a2.r * 0.68f), B(a2.g * 0.68f), B(a2.b * 0.68f), inlay ? (byte)228 : (byte)124);
                    float mainPhase = (float)(Math.PI / 2), secPhase = mainPhase + (float)(Math.PI / 8);
                    Design(66f, (x, y) =>
                    {
                        float a = (float)Math.Atan2(y, x);
                        float main = StarEdge(x, y, a, 64f, 27f, 8, mainPhase);
                        if (main < lw / 2)
                        {
                            if (main > -lw / 2) return inkA;
                            return Wrap(a, 8, mainPhase) >= 0 ? mainLight : mainDark;
                        }
                        float sec = StarEdge(x, y, a, 44f, 22f, 8, secPhase);
                        if (sec < lw / 2)
                        {
                            if (sec > -lw / 2) return inkA;
                            return Wrap(a, 8, secPhase) >= 0 ? secLight : secDark;
                        }
                        return clear;
                    });
                    px.Ring(centre, Mm(22f * k), fine, ink);
                    break;
                }
            }
        }

        /// <summary>
        /// Paint a design over the disc of <paramref name="maxMm"/> round the
        /// board's centre: <paramref name="sample"/> gives the colour at a point
        /// in millimetres (alpha 0: nothing there). 3×3 samples per pixel, so
        /// hard-edged shapes come out antialiased at any texture size.
        /// </summary>
        static void Field(Pixels px, float maxMm, Func<float, float, Color32> sample)
        {
            const int ss = 3;
            int n = px.Size;
            float mmPerPx = SurfaceMm / n;
            int lo = Math.Max(0, (int)((0.5f - maxMm / SurfaceMm) * n) - 1), hi = Math.Min(n - 1, (int)((0.5f + maxMm / SurfaceMm) * n) + 1);
            float limit = (maxMm + 2 * mmPerPx) * (maxMm + 2 * mmPerPx);
            for (int y = lo; y <= hi; y++)
            {
                for (int x = lo; x <= hi; x++)
                {
                    float cx = ((x + 0.5f) / n - 0.5f) * SurfaceMm, cy = ((y + 0.5f) / n - 0.5f) * SurfaceMm;
                    if (cx * cx + cy * cy > limit) continue;
                    float r = 0, g = 0, b = 0, cover = 0;
                    for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        var c = sample(cx + ((sx + 0.5f) / ss - 0.5f) * mmPerPx, cy + ((sy + 0.5f) / ss - 0.5f) * mmPerPx);
                        if (c.a == 0) continue;
                        float k = c.a / 255f;
                        r += c.r * k;
                        g += c.g * k;
                        b += c.b * k;
                        cover += k;
                    }
                    if (cover <= 0) continue;
                    px.Blend(x, y, new Color32(B(r / cover), B(g / cover), B(b / cover), 255), cover / (ss * ss));
                }
            }
        }

        /// <summary>Angle from the nearest of <paramref name="n"/> directions (the first at <paramref name="phase"/>).</summary>
        static float Wrap(float a, int n, float phase)
        {
            float sector = (float)(2 * Math.PI / n);
            float d = a - phase;
            return d - sector * (float)Math.Round(d / sector);
        }

        /// <summary>The nearest of <paramref name="n"/> directions to angle <paramref name="a"/>.</summary>
        static float Nearest(float a, int n, float phase) => a - Wrap(a, n, phase);

        static Vector2 Polar(float a, float r) => new Vector2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);

        /// <summary>Distance (mm, negative inside) to a square of half-size <paramref name="h"/> turned by <paramref name="turn"/>.</summary>
        static float SquareDistance(float x, float y, float h, float turn)
        {
            float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn);
            float u = x * c + y * s, v = -x * s + y * c;
            return Math.Max(Math.Abs(u), Math.Abs(v)) - h;
        }

        /// <summary>
        /// Distance (mm, negative inside) to the nearest of <paramref name="n"/>
        /// pointed petals between radii <paramref name="r0"/> and <paramref name="r1"/>,
        /// at most <paramref name="w"/> mm either side of its axis.
        /// </summary>
        static float PetalEdge(float r, float a, int n, float r0, float r1, float w, float phase)
        {
            float t = (r - r0) / (r1 - r0);
            if (t <= 0 || t >= 1) return 1000f; // the petals come to points: no edge out here
            float half = w * (float)Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.8)), 0.8);
            return Math.Abs(Wrap(a, n, phase)) * r - half;
        }

        /// <summary>A circle with a gap facing <paramref name="gapDir"/> (<paramref name="gap"/>: fraction of the half-turn left open each side).</summary>
        static void Arc(Pixels px, Vector2 centre, float radius, float width, Color32 c, Vector2 gapDir, float gap)
        {
            float r = radius + width;
            float gapCos = (float)Math.Cos(gap * Math.PI);
            var open = -gapDir.normalized;
            // The arc's two ends, either side of the gap.
            float ga = (float)Math.Atan2(open.y, open.x), half = (float)(gap * Math.PI);
            var endA = centre + new Vector2((float)Math.Cos(ga + half), (float)Math.Sin(ga + half)) * radius;
            var endB = centre + new Vector2((float)Math.Cos(ga - half), (float)Math.Sin(ga - half)) * radius;
            px.Shape(new Rect(centre.x - r, centre.y - r, 2 * r, 2 * r), (u, v) =>
            {
                var p = new Vector2(u, v);
                var d = p - centre;
                float len = d.magnitude;
                if (len > 1e-6f && Vector2.Dot(d / len, open) > gapCos)
                    return Math.Min(Vector2.Distance(p, endA), Vector2.Distance(p, endB)) - width / 2;
                return Math.Abs(len - radius) - width / 2;
            }, c);
        }

        /// <summary>
        /// Signed distance (mm, negative inside) to an <paramref name="n"/>-point
        /// star of tip radius <paramref name="outer"/> and valley radius
        /// <paramref name="inner"/>, its first tip at <paramref name="phase"/>:
        /// the two edges of the point nearest the angle <paramref name="a"/>.
        /// </summary>
        static float StarEdge(float x, float y, float a, float outer, float inner, int n, float phase)
        {
            float axis = Nearest(a, n, phase), half = (float)Math.PI / n;
            var tip = Polar(axis, outer);
            var v1 = Polar(axis - half, inner);
            var v2 = Polar(axis + half, inner);
            var p = new Vector2(x, y);
            return Math.Max(LineSide(p, v1, tip), LineSide(p, tip, v2));
        }

        /// <summary>Signed distance from <paramref name="p"/> to the line a→b: positive on its right.</summary>
        static float LineSide(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = (b - a).normalized;
            var q = p - a;
            return d.y * q.x - d.x * q.y;
        }

        /// <summary>A filled star polygon with an outline.</summary>
        static void Star(Pixels px, Vector2 centre, float outer, float inner, int points, float phase, Color32 fill, Color32 outline, float width)
        {
            int n = points * 2;
            var verts = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                double a = phase + i * Math.PI / points + Math.PI / 2;
                float rr = i % 2 == 0 ? outer : inner;
                verts[i] = centre + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * rr;
            }
            var bounds = new Rect(centre.x - outer, centre.y - outer, 2 * outer, 2 * outer);
            px.Shape(bounds, (u, v) => PolygonDistance(new Vector2(u, v), verts), fill);
            px.Shape(bounds, (u, v) => Math.Abs(PolygonDistance(new Vector2(u, v), verts)) - width / 2, outline);
        }

        /// <summary>Signed distance to a simple polygon (negative inside).</summary>
        static float PolygonDistance(Vector2 p, Vector2[] verts)
        {
            float best = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = verts.Length - 1; i < verts.Length; j = i++)
            {
                Vector2 a = verts[j], b = verts[i];
                best = Math.Min(best, Pixels.SegmentDistance(p, a, b));
                if ((b.y > p.y) != (a.y > p.y) && p.x < (a.x - b.x) * (p.y - b.y) / (a.y - b.y) + b.x) inside = !inside;
            }
            return inside ? -best : best;
        }

        // ------------------------------------------------------------------
        // Discs: coins and strikers. Coordinates are (x, y) in [-1, 1] across
        // the disc's full diameter; r = 1 is the edge, the flat top ends where
        // the mesh's bevel starts (about r = 0.92).

        delegate void DiscSampler(float x, float y, out Color colour, out float metal, out float gloss);

        /// <summary>Supersampled albedo and gloss for a disc design.</summary>
        static void PaintDisc(int size, DiscSampler sample, out Pixels albedo, out Pixels gloss, int ss = 3)
        {
            albedo = new Pixels(size);
            gloss = new Pixels(size) { Linear = true };
            float inv = 1f / (ss * ss);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color acc = Color.clear;
                    float metal = 0, sm = 0;
                    for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        float fx = ((x + (sx + 0.5f) / ss) / size) * 2 - 1;
                        float fy = ((y + (sy + 0.5f) / ss) / size) * 2 - 1;
                        sample(fx, fy, out var c, out var m, out var g);
                        acc += c;
                        metal += m;
                        sm += g;
                    }
                    acc *= inv;
                    albedo.Data[y * size + x] = new Color32(B(acc.r * 255), B(acc.g * 255), B(acc.b * 255), 255);
                    gloss.Data[y * size + x] = new Color32(B(metal * inv * 255), 0, 0, B(sm * inv * 255));
                }
            }
        }

        /// <summary>
        /// A radial height field to a tangent-space normal map. X goes in
        /// both R and A: phones read normal maps either as RGB (XYZ encoding)
        /// or as AG (DXT5nm-style, this project's Android setting, which the
        /// editor uses too), and a map with A = 1 reads as a normal lying on
        /// its side under AG — every coin then mirrors the room instead of
        /// showing its colour.
        /// </summary>
        static Pixels RadialNormals(int size, Func<float, float> height, float strength)
        {
            var px = new Pixels(size) { Linear = true };
            float e = 1f / size;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float fx = ((x + 0.5f) / size) * 2 - 1, fy = ((y + 0.5f) / size) * 2 - 1;
                    float r = (float)Math.Sqrt(fx * fx + fy * fy);
                    float slope = r > 1.02f ? 0 : (height(r + e) - height(r - e)) / (2 * e) * strength;
                    float nx = 0, ny = 0;
                    if (r > 1e-5f)
                    {
                        nx = -slope * fx / r;
                        ny = -slope * fy / r;
                    }
                    float len = (float)Math.Sqrt(nx * nx + ny * ny + 1);
                    byte bx = B((nx / len * 0.5f + 0.5f) * 255);
                    px.Data[y * size + x] = new Color32(bx, B((ny / len * 0.5f + 0.5f) * 255), B((1 / len * 0.5f + 0.5f) * 255), bx);
                }
            }
            return px;
        }

        static float Bump(float r, float at, float width) => (float)Math.Exp(-((r - at) / width) * ((r - at) / width));

        /// <summary>Where the turned grooves of a coin sit (fractions of the radius).</summary>
        static readonly float[] CoinGrooves = { 0.14f, 0.37f, 0.57f };
        /// <summary>The raised bead: inside the round-over, which starts at <see cref="ProceduralMeshes.CoinTop"/> of the radius.</summary>
        const float CoinBead = 0.74f;

        /// <summary>Where the light painted into the pieces comes from (unit, on the face): the top of the screen, a little to the left.</summary>
        static readonly Vector2 PaintedLight = new Vector2(-0.42f, 0.91f).normalized;

        /// <summary>A coin's face: lacquer with turned grooves, a raised bead, and the bevelled edge.</summary>
        public static PaintedMaps Coin(int size, CoinSet set, Kind kind, int seed)
        {
            Color body, groove;
            switch (kind)
            {
                case Kind.Black:
                    body = set.Black;
                    groove = set.BlackGroove;
                    break;
                case Kind.Queen:
                    body = set.Queen;
                    groove = Shade(set.Queen, 0.62f);
                    break;
                default:
                    body = set.White;
                    groove = set.WhiteGroove;
                    break;
            }
            Color ring = set.QueenRing;
            bool isQueen = kind == Kind.Queen;
            bool dark = kind == Kind.Black;
            var n = new Noise(seed);
            float baseGloss = set.Smoothness;
            var finish = set.Finish;

            void Sample(float x, float y, out Color c, out float metal, out float gloss)
            {
                float r = (float)Math.Sqrt(x * x + y * y);
                metal = 0;
                gloss = baseGloss;
                c = body;
                // Finish: the body's own figure.
                switch (finish)
                {
                    case CoinFinish.Lacquer:
                        c = Shade(c, 1f + 0.03f * n.Fbm(x * 3f + 7, y * 3f, 3) + 0.012f * (float)Math.Sin(r * 310f));
                        break;
                    case CoinFinish.Wood:
                    {
                        float w = n.Fbm(x * 1.2f, y * 9f, 4);
                        float stripes = 0.5f + 0.5f * (float)Math.Sin((y * 9f + w * 3f) * Math.PI);
                        c = Lerp(c, Shade(c, 0.78f), stripes * 0.55f);
                        break;
                    }
                    case CoinFinish.Marble:
                    {
                        float t = n.Fbm(x * 1.6f + 3, y * 1.6f, 5) * 3.2f;
                        float vein = (float)Math.Pow(1 - Math.Abs(Math.Sin((x * 2.1f + y * 1.3f + t) * Math.PI)), 9);
                        c = Lerp(c, groove, vein * 0.8f);
                        c = Shade(c, 1f + 0.05f * n.Fbm(x * 5, y * 5, 3));
                        gloss = baseGloss + 0.05f;
                        break;
                    }
                    case CoinFinish.Neon:
                        c = Shade(c, 1f + 0.02f * n.Fbm(x * 4, y * 4, 2));
                        break;
                }
                // Turned grooves: darker on light coins, lighter on dark ones (they catch
                // the light), but only faintly there: tan rings on a dark face read as a
                // bullseye or a slice of wood, not a black coin.
                float g = 0;
                foreach (float at in CoinGrooves) g = Math.Max(g, Bump(r, at, 0.026f));
                float grooveMix = finish == CoinFinish.Neon ? 1f : dark ? 0.45f : 0.9f;
                c = Lerp(c, groove, g * grooveMix);
                gloss -= g * 0.12f;
                // The raised bead near the edge, polished.
                float bead = Bump(r, CoinBead, 0.045f);
                c = Lerp(c, dark ? Lerp(body, groove, 0.3f) : Shade(body, 1.05f), bead * 0.6f);
                gloss += bead * 0.06f;
                if (!isQueen && set.Inlay.a > 0)
                {
                    float w = set.InlayWidth;
                    float inlay = Smooth(w, w - 0.012f, Math.Abs(r - set.InlayAt));
                    c = Lerp(c, set.InlayFoil ? Foil(set.Inlay, x, y) : (Color)set.Inlay, inlay);
                    if (set.InlayFoil)
                    {
                        metal = inlay * FoilMetal;
                        gloss = Mathf.Lerp(gloss, FoilGloss, inlay);
                    }
                }
                if (isQueen)
                {
                    float gold = Smooth(0.034f, 0.022f, Math.Abs(r - CoinBead));
                    var foil = Foil(ring, x, y);
                    c = Lerp(c, foil, gold);
                    metal = gold * FoilMetal;
                    gloss = Mathf.Lerp(gloss, FoilGloss, gold);
                    // A small gold star in the middle: the queen reads as the queen even at 38 px.
                    float a = (float)Math.Atan2(y, x);
                    float star = 0.19f * (0.55f + 0.45f * (float)Math.Pow(Math.Abs(Math.Cos(2.5f * a)), 3));
                    float s = Smooth(star + 0.012f, star - 0.012f, r);
                    c = Lerp(c, foil, s * 0.9f);
                    metal = Math.Max(metal, s * 0.9f * FoilMetal);
                }
                // The round-over: a touch darker toward the wall, so the edge reads even
                // unlit, and less glossy, so its fine normals never sparkle.
                if (r > 0.9f) c = Shade(c, Mathf.Lerp(1f, 0.88f, Smooth(0.9f, 1f, r)));
                gloss *= Mathf.Lerp(1f, 0.72f, Smooth(0.86f, 0.97f, r));
                // A glossy button, lit from the top of the screen: the upper half brighter
                // (it mirrors the sky), the lower half and its lip darker (the coin's own
                // thickness). The pieces turn with the view, so this stays up the screen.
                float toward = (x * PaintedLight.x + y * PaintedLight.y);
                // Light faces sit high on the tonemapper's shoulder, which flattens them: they
                // need the stronger split to show one on screen (about 10%).
                bool light = kind == Kind.White;
                float split = dark ? 0.1f : light ? 0.18f : 0.09f;
                float lip = Smooth(0.84f, 0.97f, r) * Clamp01(-toward / Math.Max(0.2f, r));
                c = Shade(c, (1f + split * toward) * (1f - (light ? 0.22f : dark ? 0.1f : 0.12f) * lip));
            }

            // Every feature of a coin is a smooth function of the radius: no supersampling needed.
            PaintDisc(size, Sample, out var albedo, out var glossMap, ss: 1);
            // The grooves and the bead only: the pillowed top and the round-over are
            // in the mesh's normals, so the two never fight at the edge.
            var normal = RadialNormals(size, r =>
            {
                float h = 0;
                foreach (float at in CoinGrooves) h -= 0.012f * Bump(r, at, 0.03f);
                h += 0.012f * Bump(r, CoinBead, 0.045f);
                return h;
            }, 1f);
            return new PaintedMaps { Albedo = albedo, Normal = normal, Gloss = glossMap };
        }

        /// <summary>A striker's face: clear acrylic over a printed design, with a rim band.</summary>
        public static PaintedMaps Striker(int size, StrikerSkin skin)
        {
            Color body = skin.Body, print = skin.Print, accent = skin.Accent, rim = skin.Rim;
            bool darkBody = body.grayscale < 0.3f;
            var ink = new Ink();

            void Sample(float x, float y, out Color c, out float metal, out float gloss)
            {
                float r = (float)Math.Sqrt(x * x + y * y);
                metal = 0;
                gloss = 0.9f;
                // Acrylic: the base colour with a soft depth gradient (thicker looking in the middle).
                c = Shade(body, darkBody ? 1f + 0.25f * (1 - r) : 1f - 0.035f * r * r);
                if (r > 0.905f)
                {
                    // The clear edge: lighter, slightly translucent-looking.
                    c = Lerp(c, darkBody ? Shade(body, 1.8f) : Color.white, 0.25f * Smooth(0.905f, 0.99f, r));
                    return;
                }
                // Rim band, with a dark hairline where the print stops (it sits under the acrylic).
                if (r > 0.79f)
                {
                    if (r < 0.885f)
                    {
                        c = rim;
                        if (skin.FoilRim)
                        {
                            metal = FoilMetal;
                            gloss = FoilGloss;
                            c = Foil(rim, x, y);
                        }
                    }
                    else c = Shade(c, 0.88f);
                    return;
                }
                if (skin.Premium && r > 0.745f)
                {
                    if (r < 0.768f)
                    {
                        c = skin.Foil ? Foil(print, x, y) : accent;
                        if (skin.Foil) { metal = FoilMetal; gloss = FoilGloss; }
                    }
                    return;
                }
                ink.C = c;
                ink.Metal = metal;
                ink.Gloss = gloss;
                ink.X = x;
                ink.Y = y;
                Pattern(skin, x / 0.74f, y / 0.74f, ink, body, print, accent);
                c = ink.C;
                metal = ink.Metal;
                gloss = ink.Gloss;
            }

            // The printed designs have hard edges: 2×2 samples per pixel.
            PaintDisc(size, Sample, out var albedo, out var glossMap, ss: 2);
            var normal = RadialNormals(size, r => 0.006f * Bump(r, 0.79f, 0.012f) + 0.006f * Bump(r, 0.885f, 0.012f), 1f);
            return new PaintedMaps { Albedo = albedo, Normal = normal, Gloss = glossMap };
        }

        /// <summary>How metallic foil is: partly, so its colour survives a dark room in the reflection.</summary>
        const float FoilMetal = 0.5f;
        const float FoilGloss = 0.86f;

        /// <summary>
        /// Foil with its sheen painted in: a brushed-metal sweep, brightest
        /// toward the key light (top left) and opposite it. A fully metallic
        /// foil shows only what it mirrors, and seen from straight above that
        /// is the room's dim ceiling: gold came out brown.
        /// </summary>
        static Color Foil(Color c, float x, float y)
        {
            float a = (float)Math.Atan2(y, x);
            float sweep = 0.5f + 0.5f * (float)Math.Cos(2 * (a - 2.36f));
            // A soft gradient, never a white spot: the lights add the real highlight.
            var lit = Shade(c, 0.78f + 0.42f * sweep * sweep);
            lit = Lerp(lit, Color.white, 0.1f * (float)Math.Pow(sweep, 4));
            return new Color(Math.Min(1f, lit.r), Math.Min(1f, lit.g), Math.Min(1f, lit.b), 1f);
        }

        /// <summary>One sample of a printed design: colour, metallic, smoothness.</summary>
        sealed class Ink
        {
            public Color C;
            public float Metal, Gloss;
            /// <summary>Where on the disc (−1…1), for the foil's sheen.</summary>
            public float X, Y;

            public void Put(Color colour, bool foil)
            {
                C = foil ? Foil(colour, X, Y) : colour;
                if (foil)
                {
                    Metal = FoilMetal;
                    Gloss = FoilGloss;
                }
            }
        }

        /// <summary>The printed design inside the rim; (x, y) is the unit disc of the print area.</summary>
        static void Pattern(StrikerSkin skin, float x, float y, Ink ink, Color body, Color print, Color accent)
        {
            float r = (float)Math.Sqrt(x * x + y * y);
            float a = (float)Math.Atan2(y, x);
            Action<Color, bool> Ink = ink.Put;
            bool foilPrint = skin.Foil;
            switch (skin.Pattern)
            {
                case StrikerPattern.Petals:
                {
                    // Bold enough to read at 45 px: eight solid petals, a gold eye, an outer ring.
                    float petal = 0.5f + 0.45f * (float)Math.Pow(Math.Abs(Math.Cos(4 * a)), 1.3);
                    if (r > 0.86f && r < 0.98f) Ink(print, foilPrint);
                    else if (r < petal * 0.9f && r > 0.32f) Ink(Lerp(print, Color.white, 0.1f * (1 - r)), foilPrint);
                    else if (r < petal && r > 0.32f) Ink(Shade(print, 0.62f), foilPrint);
                    else if (r < 0.27f) Ink(accent, false);
                    else if (r < 0.32f) Ink(Shade(print, 0.62f), foilPrint);
                    break;
                }
                case StrikerPattern.Rings:
                {
                    if (r < 0.26f) Ink(print, foilPrint);
                    else if (r > 0.34f && r < 0.48f) Ink(accent, false);
                    else if (r > 0.56f && r < 0.74f) Ink(print, foilPrint);
                    else if (r > 0.82f && r < 0.98f) Ink(accent, false);
                    break;
                }
                case StrikerPattern.Gem:
                {
                    // A six-point star cut like a gem: facets alternate light and dark.
                    float sector = a / (float)(Math.PI / 6);
                    int idx = (int)Math.Floor(sector);
                    float frac = sector - idx;
                    float tip = 0.95f, inner = 0.5f;
                    float edgeR = idx % 2 == 0 ? Mathf.Lerp(tip, inner, frac) : Mathf.Lerp(inner, tip, frac);
                    if (r < edgeR)
                    {
                        bool light = frac < 0.5f;
                        var face = light ? Lerp(print, Color.white, 0.25f) : Shade(print, 0.72f);
                        if (r < 0.32f) face = Lerp(accent, Color.white, 0.2f + 0.3f * (1 - r / 0.32f));
                        Ink(face, foilPrint);
                    }
                    else if (r > 0.96f) Ink(print, foilPrint);
                    break;
                }
                case StrikerPattern.Sunburst:
                {
                    float rays = (float)Math.Abs(Math.Cos(8 * a));
                    if (r < 0.34f)
                    {
                        float star = 0.34f * (0.5f + 0.5f * (float)Math.Pow(Math.Abs(Math.Cos(4 * a)), 2));
                        Ink(r < star ? accent : print, foilPrint && r >= star);
                    }
                    else if (r < 0.98f && rays > 0.05f + 0.35f * (r - 0.34f)) Ink(print, foilPrint);
                    break;
                }
                case StrikerPattern.Brilliant:
                {
                    // A brilliant cut seen from above: an octagonal table, star and kite facets.
                    float oct = r * (float)Math.Cos((a % (Math.PI / 4) + Math.PI / 4) % (Math.PI / 4) - Math.PI / 8);
                    int facet = (int)Math.Floor((a + Math.PI) / (Math.PI / 8));
                    if (oct < 0.42f) Ink(Lerp(print, Color.white, 0.45f + 0.1f * (float)Math.Sin(a * 4)), foilPrint);
                    else if (r < 0.97f)
                    {
                        float shade = facet % 2 == 0 ? 1.12f : 0.78f;
                        if (r > 0.7f) shade = facet % 2 == 0 ? 0.88f : 1.05f;
                        Ink(Shade(Lerp(print, accent, r > 0.7f ? 0.35f : 0.1f), shade), foilPrint);
                        if (Math.Abs(oct - 0.42f) < 0.015f || Math.Abs(r - 0.7f) < 0.012f) Ink(Color.white, false);
                    }
                    break;
                }
                case StrikerPattern.Laurel:
                {
                    // A laurel wreath round a star.
                    if (r > 0.6f && r < 0.98f)
                    {
                        float from = -(float)Math.PI / 2 + 0.35f;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            for (int k = 0; k < 9; k++)
                            {
                                float t = from + k * 0.27f;
                                float ang = side < 0 ? (float)Math.PI - t : t;
                                float lr = 0.79f + (k % 2 == 0 ? 0.08f : -0.08f);
                                var centre = new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang)) * lr;
                                var along = new Vector2(-(float)Math.Sin(ang), (float)Math.Cos(ang)) * side;
                                var tilt = (along + centre.normalized * (k % 2 == 0 ? 0.6f : -0.6f)).normalized;
                                var d = new Vector2(x, y) - centre;
                                float du = Vector2.Dot(d, tilt), dv = Vector2.Dot(d, new Vector2(-tilt.y, tilt.x));
                                if (du * du / 0.02f + dv * dv / 0.0055f < 1) Ink(Lerp(print, Color.white, du > 0 ? 0.15f : 0f), foilPrint);
                            }
                        }
                        if (Math.Abs(r - 0.79f) < 0.012f && y < 0.75f) Ink(Shade(print, 0.8f), foilPrint);
                    }
                    float star5 = 0.54f * (0.42f + 0.58f * (float)Math.Pow(Math.Abs(Math.Cos(2.5f * (a - Math.PI / 2))), 2.2));
                    if (r < star5) Ink(accent, false);
                    else if (r < star5 + 0.05f && r < 0.62f) Ink(print, foilPrint);
                    break;
                }
                case StrikerPattern.Chakra:
                {
                    // The wheel, bold enough to read at 45 px: a thick rim, a hub and
                    // twelve spokes, inside a green ring (the rim band is saffron).
                    if (r > 0.88f) Ink(new Color(0.07f, 0.5f, 0.2f), false);
                    else if (r > 0.82f) Ink(Color.white, false);
                    else if (r > 0.66f) Ink(print, false);
                    else if (r < 0.2f) Ink(print, false);
                    else
                    {
                        float spoke = Math.Abs(Wrap(a, 12, 0f)) * r;
                        if (spoke < 0.075f) Ink(print, false);
                    }
                    break;
                }
                case StrikerPattern.Crown:
                {
                    // A crown over a band, jewels, and a ring of dots.
                    float bx = Math.Abs(x);
                    bool band = y > -0.42f && y < -0.2f && bx < 0.55f;
                    float peak = -0.2f + 0.62f * (float)Math.Pow(Math.Abs(Math.Cos(x * Math.PI * 2.5 / 1.1)), 0.7) * (1 - bx * 0.6f);
                    bool body2 = y >= -0.2f && y < peak && bx < 0.55f;
                    if (band || body2) Ink(Lerp(print, Color.white, band ? 0.1f : 0.25f * (y + 0.2f)), foilPrint);
                    var jewelC = new Vector2(0, -0.31f);
                    foreach (float jx in new[] { -0.3f, 0f, 0.3f })
                        if ((new Vector2(x - jx, y) - jewelC).sqrMagnitude < 0.006f) Ink(accent, false);
                    foreach (float jx in new[] { -0.55f, 0f, 0.55f })
                    {
                        float tipY = jx == 0 ? 0.48f : 0.3f;
                        if ((new Vector2(x - jx, y - tipY)).sqrMagnitude < 0.007f) Ink(print, foilPrint);
                    }
                    if (Math.Abs(r - 0.86f) < 0.045f && Math.Abs(Math.Sin(a * 14)) > 0.55f) Ink(print, foilPrint);
                    break;
                }
                case StrikerPattern.Flame:
                {
                    float wobble = 0.08f * (float)Math.Sin(r * 9 + a * 2);
                    float tongue = (float)Math.Pow(0.5 + 0.5 * Math.Cos(7 * (a + wobble)), 2.2);
                    float reach = 0.42f + 0.52f * tongue;
                    if (r < reach) Ink(Lerp(accent, print, Smooth(0.15f, reach, r)), false);
                    if (r < 0.2f) Ink(Lerp(Color.white, accent, r / 0.2f), false);
                    break;
                }
                case StrikerPattern.Frost:
                {
                    // A six-armed snowflake.
                    float best = 1;
                    for (int k = 0; k < 6; k++)
                    {
                        float ang = k * (float)Math.PI / 3;
                        var dir = new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang));
                        var p = new Vector2(x, y);
                        best = Math.Min(best, Pixels.SegmentDistance(p, Vector2.zero, dir * 0.92f));
                        foreach (float at in new[] { 0.42f, 0.68f })
                        {
                            var root = dir * at;
                            float len = at < 0.5f ? 0.24f : 0.17f;
                            foreach (float turn in new[] { 1f, -1f })
                            {
                                float b = ang + turn * (float)Math.PI / 3;
                                best = Math.Min(best, Pixels.SegmentDistance(p, root, root + new Vector2((float)Math.Cos(b), (float)Math.Sin(b)) * len));
                            }
                        }
                    }
                    if (best < 0.075f) Ink(print, false);
                    if (r < 0.2f) Ink(accent, false);
                    break;
                }
                case StrikerPattern.Mandala:
                {
                    // Twelve dots on a ring, eight petals, a jewel in the middle.
                    var p = new Vector2(x, y);
                    if (r > 0.84f && r < 0.98f) Ink(print, foilPrint);
                    float dot = Vector2.Distance(p, Polar(Nearest(a, 12, 0f), 0.74f));
                    if (dot < 0.075f) Ink(accent, false);
                    float petal = PetalEdge(r * 100f, a, 8, 24f, 64f, 15f, (float)(Math.PI / 8));
                    if (petal < -2.5f) Ink(Lerp(print, Color.white, 0.12f * (1 - r)), foilPrint);
                    else if (petal < 0) Ink(Shade(print, 0.6f), foilPrint);
                    if (r < 0.22f) Ink(Lerp(accent, Color.white, 0.35f * (1 - r / 0.22f)), false);
                    else if (r < 0.27f) Ink(print, foilPrint);
                    break;
                }
                case StrikerPattern.Wave:
                {
                    float w = r * 3.6f + 0.1f * (float)Math.Sin(a * 6);
                    float band = w - (float)Math.Floor(w);
                    if (band < 0.55f) Ink(((int)Math.Floor(w)) % 2 == 0 ? print : accent, false);
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // Pockets, table and effect sprites.

        /// <summary>
        /// The floor of a pocket, seen down the hole: a smooth radial gradient
        /// from #2F2F2F in the middle to #050505 at the rim (display colours;
        /// the grade barely moves values this dark), with a trace of noise so
        /// it never bands. No net and no cords: drawn small, any structure read
        /// as a drain or a speaker grille.
        /// </summary>
        public static Pixels PocketNet(int size)
        {
            var px = new Pixels(size);
            var n = new Noise(19);
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = Math.Min(1f, (float)Math.Sqrt(x * x + y * y));
                float t = (float)Math.Pow(r, 1.4);
                float val = 47f + (5f - 47f) * t + 1.2f * n.Fbm(u * 12f, v * 12f, 2);
                return new Color32(B(val), B(val * 0.97f), B(val * 0.94f), 255);
            });
            return px;
        }

        /// <summary>A soft, darkening vignette over the table (black, alpha rising toward the edges).</summary>
        public static Pixels Vignette(int size, float inner, float outer, float strength)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = (float)Math.Sqrt(x * x + y * y);
                return new Color32(0, 0, 0, B(255 * strength * Smooth(inner, outer, r)));
            });
            return px;
        }

        /// <summary>The board's soft shadow on the table: a rounded square fading out over <paramref name="soft"/> of the half-size.</summary>
        public static Pixels SoftSquare(int size, float soft, byte alpha, byte value = 0)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = Math.Abs(u * 2 - 1), y = Math.Abs(v * 2 - 1);
                float edge = Math.Max(x, y);
                float k = Smooth(1f, 1f - soft, edge);
                return new Color32(value, value, value, B(alpha * k * k));
            });
            return px;
        }

        /// <summary>A soft radial shadow/glow used for contact shadows.</summary>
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

        /// <summary>A contact shadow: dark core under the piece, soft penumbra beyond it.</summary>
        public static Pixels ContactShadow(int size, float core, byte alpha)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float k = r < core ? 1f : (float)Math.Exp(-Math.Pow((r - core) / ((1 - core) * 0.45f), 2));
                return new Color32(0, 0, 0, B(alpha * k * Smooth(1f, 0.92f, r)));
            });
            return px;
        }

        /// <summary>A white glow, gaussian, alpha only — tinted by the material.</summary>
        public static Pixels Glow(int size, float sharpness = 3.2f)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float k = (float)Math.Exp(-r * r * sharpness) * Smooth(1f, 0.85f, r);
                return new Color32(255, 255, 255, B(255 * k));
            });
            return px;
        }

        /// <summary>A soft ring of light at radius <paramref name="at"/> (fraction of the half-size).</summary>
        public static Pixels RingGlow(int size, float at, float width)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float k = (float)Math.Exp(-Math.Pow((r - at) / width, 2)) * Smooth(1f, 0.9f, r);
                return new Color32(255, 255, 255, B(255 * k));
            });
            return px;
        }

        /// <summary>
        /// A line's cross-section for LineRenderers (v runs across the line):
        /// a solid core with a soft, antialiased shoulder, so a 4 px guide
        /// reads as drawn rather than as a strip of pixels.
        /// </summary>
        public static Pixels SoftLine(int size, float core = 0.45f)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float d = Math.Abs(v * 2 - 1);
                float k = Smooth(1f, core, d);
                return new Color32(255, 255, 255, B(255 * k));
            });
            return px;
        }

        /// <summary>
        /// A ribbon's sprite, for a LineRenderer stretched along its length (u
        /// runs tail to head, v across): soft across its width, fading out
        /// toward the tail (unless <paramref name="along"/> is false: a glow
        /// beside a line, even along its length); <paramref name="flat"/> above 2
        /// flattens its middle. A round glow here lit only the middle of the ribbon.
        /// </summary>
        public static Pixels Ribbon(int size, float sharpness = 5f, bool along = true, float flat = 2f)
        {
            var px = new Pixels(size);
            bool fades = along;
            px.Fill((u, v) =>
            {
                float d = Math.Abs(v * 2 - 1);
                // flat 2 is a gaussian; higher keeps the middle even and the edge soft but short.
                float across = (float)Math.Exp(-Math.Pow(d, flat) * sharpness) * Smooth(1f, 0.9f, d);
                float tail = fades ? (float)Math.Pow(u, 1.4) : 1f;
                return new Color32(255, 255, 255, B(255 * across * tail));
            });
            return px;
        }

        /// <summary>
        /// A spark in flight, for a quad stretched along its velocity (v runs
        /// tail to head): a hot thin core, brightest at the head, tapering to
        /// nothing down a long tail, with a soft glow round it.
        /// </summary>
        public static Pixels Streak(int size)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = Math.Abs(u * 2 - 1);
                // Along: a short rise at the head (v = 1), a long fall to the tail.
                float along = v > 0.86f ? Smooth(1f, 0.86f, v) : (float)Math.Pow(v / 0.86f, 1.6);
                float width = 0.18f + 0.3f * along;
                float core = Smooth(width, width * 0.35f, x);
                float glow = 0.35f * (float)Math.Exp(-(x / (width * 2f)) * (x / (width * 2f)));
                return new Color32(255, 255, 255, B(255 * Math.Min(1f, (core + glow) * along)));
            });
            return px;
        }

        /// <summary>A four-point sparkle with a soft core: the glints a pocket burst throws.</summary>
        public static Pixels Sparkle(int size)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = Math.Abs(u * 2 - 1), y = Math.Abs(v * 2 - 1);
                float r = (float)Math.Sqrt(x * x + y * y);
                // Two thin crossed rays, tapering to the tips, over a round glow.
                float rays = Math.Max(Smooth(0.09f, 0f, y) * Smooth(1f, 0.1f, x), Smooth(0.09f, 0f, x) * Smooth(1f, 0.1f, y));
                float core = (float)Math.Exp(-r * r * 22f);
                float k = Math.Min(1f, rays * 0.9f + core);
                return new Color32(255, 255, 255, B(255 * k));
            });
            return px;
        }

        /// <summary>
        /// A thin, crisp ring of light at <paramref name="at"/> of the half-size,
        /// with a faint inner wash: the pocket flash, swelling out of the hole.
        /// </summary>
        public static Pixels FlashRing(int size, float at = 0.84f, float width = 0.06f)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float ring = Smooth(width, width * 0.3f, Math.Abs(r - at));
                // A short glow either side of the line, so it reads as light, not paint.
                float halo = 0.35f * (float)Math.Exp(-Math.Pow((r - at) / (width * 2.2f), 2));
                float wash = 0.12f * Smooth(at, at * 0.55f, r) * Smooth(0.2f, at * 0.7f, r);
                return new Color32(255, 255, 255, B(255 * Math.Min(1f, ring + halo + wash) * Smooth(1f, 0.97f, r)));
            });
            return px;
        }

        /// <summary>
        /// Carrom powder knocked off the board: a ring of fine grains round a
        /// small bright core, sharp-edged, not a cloud.
        /// </summary>
        public static Pixels Dust(int size, int seed)
        {
            var px = new Pixels(size);
            var n = new Noise(seed);
            var rng = new System.Random(seed);
            var data = px.Data;
            // A faint core.
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                // Only a trace of a core: a bright disc read as a stain left on the board.
                float core = (float)Math.Exp(-r * r * 30f) * 0.16f;
                float ring = (float)Math.Exp(-Math.Pow((r - 0.62f) / 0.16f, 2)) * 0.18f * (0.6f + 0.8f * n.Fbm(u * 9, v * 9, 2));
                return new Color32(255, 253, 246, B(255 * Math.Min(1f, core + ring)));
            });
            // Grains: small hard dots, thickest on the ring.
            for (int i = 0; i < 140; i++)
            {
                double a = rng.NextDouble() * Math.PI * 2;
                double rr = 0.62 + (rng.NextDouble() + rng.NextDouble() - 1) * 0.3;
                float gx = (float)(0.5 + Math.Cos(a) * rr * 0.5), gy = (float)(0.5 + Math.Sin(a) * rr * 0.5);
                float gr = (0.006f + (float)rng.NextDouble() * 0.01f) * size;
                int x0 = (int)(gx * size - gr - 1), x1 = (int)(gx * size + gr + 1);
                int y0 = (int)(gy * size - gr - 1), y1 = (int)(gy * size + gr + 1);
                for (int y = Math.Max(0, y0); y <= Math.Min(size - 1, y1); y++)
                for (int x = Math.Max(0, x0); x <= Math.Min(size - 1, x1); x++)
                {
                    float d = (float)Math.Sqrt((x + 0.5f - gx * size) * (x + 0.5f - gx * size) + (y + 0.5f - gy * size) * (y + 0.5f - gy * size));
                    float k = Smooth(gr, gr - 1f, d) * 0.85f;
                    var c = data[y * size + x];
                    data[y * size + x] = new Color32(255, 253, 246, (byte)Math.Max(c.a, B(255 * k)));
                }
            }
            return px;
        }

        /// <summary>
        /// The turn glow: a thin bright ring hugging the striker's edge
        /// (at <paramref name="at"/> of the half-size) with a short soft falloff outside it.
        /// </summary>
        public static Pixels RimGlow(int size, float at)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float ring = Smooth(0.035f, 0.012f, Math.Abs(r - at));
                float outer = r > at ? (float)Math.Exp(-Math.Pow((r - at) / 0.07f, 2)) * 0.45f : 0f;
                return new Color32(255, 255, 255, B(255 * Math.Min(1f, ring + outer) * Smooth(1f, 0.94f, r)));
            });
            return px;
        }

        /// <summary>A puff of carrom powder: a soft, lumpy cloud.</summary>
        public static Pixels Puff(int size, int seed)
        {
            var px = new Pixels(size);
            var n = new Noise(seed);
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = (float)Math.Sqrt(x * x + y * y);
                float lump = 0.75f + 0.45f * n.Fbm(u * 5, v * 5, 4);
                float k = Smooth(1f, 0.15f, r / Math.Max(0.4f, lump));
                return new Color32(255, 252, 244, B(255 * k * k));
            });
            return px;
        }
    }
}
