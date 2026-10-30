// The painted parts of the table that are drawn unlit, in the colours they
// must show on screen (Grade turns a display colour into the scene colour
// that the camera's grade shows as it): the rail, the corner caps, the turn
// halo, the power gauge's gradient and the effects' crisp shapes.
//
// They are painted, not lit, on purpose. From straight above, a lit rail
// 26 px wide either mirrored a light as a chrome-white stripe or went flat;
// the leading games paint theirs, and so do we: a rounded lacquer lit from
// the upper left of the screen, its grain, a dark outline on both edges and
// a fine bright line where the cushion's lip catches the light.
using System;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static partial class ProceduralTextures
    {
        /// <summary>How much rail one width of the rail texture covers, metres (a rail between caps is about 0.7 m).</summary>
        public const float RailTile = 0.8f;

        /// <summary>Screen sides, in the order of the rail texture's bands: bottom, right, top, left.</summary>
        static readonly Vector2[] Outward = { new Vector2(0, -1), new Vector2(1, 0), new Vector2(0, 1), new Vector2(-1, 0) };

        /// <summary>Where the painted light comes from: the upper left of the screen, as the key light does.</summary>
        static Vector3 PaintLight(float elevationDegrees)
        {
            float el = elevationDegrees * Mathf.Deg2Rad;
            var l2 = new Vector2(-1f, 1f).normalized;
            return new Vector3(l2.x * Mathf.Cos(el), l2.y * Mathf.Cos(el), Mathf.Sin(el));
        }

        static float Clamp01(float x) => x < 0 ? 0 : x > 1 ? 1 : x;

        static Vector3 Mix(Vector3 a, Vector3 b, float t) => a + (b - a) * Clamp01(t);

        /// <summary>
        /// The rail's colour, as four bands across the texture (v): one per
        /// screen side, bottom, right, top, left, so each rail is lit from the
        /// upper left whichever way it runs. Across a band (0 at the cushion, 1
        /// outside): the dark outline, the bright bead, the rounded lacquer,
        /// the dark outline. Along (u): <see cref="RailTile"/> metres of grain.
        /// </summary>
        public static Pixels Rail(int size, BoardTheme theme, bool graded)
        {
            var px = new Pixels(size);
            var n = new Noise(77);
            var light = PaintLight(48f);
            float flat = light.z;
            var baseColour = Grade.Linear(theme.Rail);
            var bead = Grade.Linear(theme.Bead);
            // The lacquer's highlight: the wood's own colour warmed toward the bead, never white.
            var sheen = Mix(baseColour, bead, 0.8f) * 1.25f;
            var outline = baseColour * 0.3f;
            int band = size / 4;
            float outlineT = FrameShape.Outline / FrameShape.RailWidth;
            float beadT = FrameShape.BeadWidth / FrameShape.RailWidth;
            // About a third of a screen pixel, in t: crisp, but never stair-stepped.
            const float aa = 0.012f;

            // The lacquer at (band b, across t, along x), before any calibration.
            Vector3 Lacquer(int b, float t, int x, out float lambertOut)
            {
                float s = 2f * t - 1f;
                // Rounded right across (a 26 px rail with a flat crown read as a flat strip),
                // leaning hardest over the round-overs at both edges.
                float lean = Mathf.Clamp(0.62f * s * s * s + 0.36f * s, -0.97f, 0.97f);
                var o = Outward[b];
                var normal = new Vector3(lean * o.x, lean * o.y, Mathf.Sqrt(Mathf.Max(0f, 1f - lean * lean)));
                float lambert = Mathf.Max(0f, Vector3.Dot(normal, light)) / flat;
                lambertOut = lambert;
                float shade = 0.34f + 0.66f * lambert;
                // The highlight from the light as this rail's cross-section sees it: from the
                // diagonal, a rail rounded only across its width never mirrored it at all.
                float lo = light.x * o.x + light.y * o.y;
                var seen = new Vector3(o.x * lo, o.y * lo, light.z).normalized;
                var railHalf = (seen + new Vector3(0, 0, 1)).normalized;
                float nh = Mathf.Max(0f, Vector3.Dot(normal, railHalf));
                // A soft sheen over the slope that faces the light and a crisp stripe on it,
                // both in the warmed lacquer colour, not a wash over the crown.
                float spec = Clamp01(0.22f * Mathf.Pow(nh, 12f) + 0.5f * Mathf.Pow(nh, 120f));
                float edge = Mathf.Min(t - outlineT - beadT, 1f - outlineT - t);
                float ao = 0.84f + 0.16f * Smooth(0f, 0.1f, edge);
                float across = t * FrameShape.RailWidth;
                float along = ((x + 0.5f) / size - 0.5f) * RailTile;
                float warp = n.Fbm(along * 2.5f + b * 7.1f, across * 25f, 2) * 3f;
                float streak = n.Fbm(along * 16f + b * 13.3f, across * 420f + warp, 3);
                float fine = n.Fbm(along * 90f + b * 3.7f, across * 1500f, 2);
                float drift = 1f + 0.06f * n.Fbm(along * 1.6f + b * 3.3f, 0.5f, 2);
                float grain = (1f + 0.15f * streak + 0.05f * fine) * drift;
                return Mix(baseColour * (shade * grain * ao), sheen, spec);
            }

            static float Luminance(Vector3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;

            // Calibrate each band so the middle of the rail shows the theme's colour as its median.
            var gain = new float[4];
            var samples = new System.Collections.Generic.List<float>();
            for (int b = 0; b < 4; b++)
            {
                samples.Clear();
                for (int i = 0; i < 24; i++)
                for (int x = 0; x < size; x += 13)
                    samples.Add(Luminance(Lacquer(b, 0.25f + 0.5f * i / 23f, x, out _)));
                samples.Sort();
                gain[b] = Luminance(baseColour) / Mathf.Max(1e-5f, samples[samples.Count / 2]);
            }

            for (int y = 0; y < size; y++)
            {
                int b = Math.Min(3, y / band);
                float t = (y - b * band + 0.5f) / band;
                float inner = Smooth(outlineT + aa, outlineT - aa, t);
                float outer = Smooth(1f - outlineT - aa, 1f - outlineT + aa, t);
                float beadMask = Smooth(outlineT - aa, outlineT + aa, t) * Smooth(outlineT + beadT + aa, outlineT + beadT - aa, t);
                for (int x = 0; x < size; x++)
                {
                    var c = Lacquer(b, t, x, out float lambert) * gain[b];
                    c = Mix(c, bead * (0.9f + 0.2f * lambert), beadMask);
                    c = Mix(c, outline, Mathf.Max(inner, outer));
                    px.Data[y * size + x] = Grade.Texel(Grade.Display(c), graded);
                }
            }
            return px;
        }

        /// <summary>
        /// The colour a pocket rim shows before its paint arrives: the theme's brass, or
        /// its turned wood a shade lighter than the hole so the black hole never runs into
        /// a black rim.
        /// </summary>
        public static Color RimColour(BoardTheme theme) =>
            theme.BrassRim ? (Color)theme.Rim : Color.Lerp(theme.Rim, theme.Bead, 0.4f);

        /// <summary>
        /// The turned ring round a pocket, painted for its mesh (ProceduralMeshes.PocketRim,
        /// from FrameShape.RimShape: u round the hole from screen-right, counter-clockwise;
        /// v across it, 0 at the outer edge, 1 down at the hole), lit from the upper left of the screen as the
        /// rail and caps are. Every slope that faces the light is bright and the rest falls
        /// away, so the 3 px ring reads as a ring; brass glints warm, lacquer barely.
        /// It used to be lit by two extra directional lights, which every lit pixel of the
        /// board paid for. The rim turns with the view, so its light stays upper left.
        /// </summary>
        public static Pixels PocketBead(int size, BoardTheme theme, bool graded)
        {
            var px = new Pixels(size);
            var light = PaintLight(55f);
            var half = (light + new Vector3(0f, 0f, 1f)).normalized;
            var baseColour = Grade.Linear(RimColour(theme));
            bool brass = theme.BrassRim;
            // Brass mirrors the room in its own colour; lacquer gives back a little warm light.
            var specColour = brass ? baseColour * 1.7f + new Vector3(0.08f, 0.07f, 0.05f) : Grade.Linear(new Color(1f, 0.86f, 0.66f)) * 0.35f;
            float power = brass ? 24f : 40f;
            var normals = FrameShape.RimNormals();
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                var profile = FrameShape.RimNormal(v, normals);
                // Where it turns down into the hole the well's dark creeps up the lip.
                float hole = 1f - 0.55f * Smooth(0.75f, 1f, v);
                for (int x = 0; x < size; x++)
                {
                    float a = (x + 0.5f) / size * Mathf.PI * 2f;
                    // In screen space (x right, y up, z toward the viewer): the slope leans
                    // toward the hole's centre by its inward share.
                    var normal = new Vector3(-Mathf.Cos(a) * profile.x, -Mathf.Sin(a) * profile.x, profile.y);
                    float lambert = Mathf.Max(0f, Vector3.Dot(normal, light)) / light.z;
                    float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(normal, half)), power);
                    var c = baseColour * ((0.3f + 0.7f * lambert) * hole) + specColour * (spec * hole);
                    px.Data[y * size + x] = Grade.Texel(Grade.Display(c), graded);
                }
            }
            return px;
        }

        /// <summary>Signed distance to a rounded box (negative inside).</summary>
        static float RoundBox(Vector2 p, Vector2 centre, Vector2 halfSize, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x - centre.x) - halfSize.x + radius, Mathf.Abs(p.y - centre.y) - halfSize.y + radius);
            var outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f));
            return outside.magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        /// <summary>The square a corner cap's cell covers, in board metres from the centre along both axes (for the top-right cap; the others mirror it).</summary>
        public static float CapLow => FrameShape.OuterHalf - FrameShape.CapLength - CapMargin;
        public static float CapHigh => FrameShape.OuterHalf + CapMargin;
        const float CapMargin = 0.003f;

        /// <summary>
        /// Signed distance (metres, negative inside) to the board's outer
        /// silhouette: a square rounded at the corners by the caps.
        /// </summary>
        public static float Silhouette(Vector2 p) =>
            RoundBox(p, Vector2.zero, new Vector2(FrameShape.OuterHalf, FrameShape.OuterHalf), FrameShape.CapCornerRadius);

        /// <summary>Signed distance to the top-right cap: an L along the two rails, its outer corner rounded with the silhouette.</summary>
        static float Cap(Vector2 p)
        {
            float oh = FrameShape.OuterHalf, sh = FrameShape.SurfaceHalf, len = FrameShape.CapLength, r = FrameShape.CapEndRadius;
            float along = oh - len / 2f, across = (sh + oh) / 2f;
            var armSize = new Vector2(len / 2f, (oh - sh) / 2f);
            float h = RoundBox(p, new Vector2(along, across), armSize, r);
            float v = RoundBox(p, new Vector2(across, along), new Vector2(armSize.y, armSize.x), r);
            return Mathf.Max(Mathf.Min(h, v), Silhouette(p));
        }

        /// <summary>
        /// What the caps' texture is painted down by, for the material's tint
        /// (<see cref="Grade.Scale"/>) to restore: their glint is brighter than
        /// the scene white the grade shows (about 220 of 255), and painted
        /// without headroom every channel stopped there, red level with green:
        /// gold went lime and read as yellow plastic.
        /// </summary>
        public static float CapScale(Metal metal, bool graded)
        {
            float max = 1f;
            foreach (Color c in new[] { metal.Light, metal.Mid, metal.Edge, CapShine(metal) })
            {
                var s = Grade.Scene(c, graded);
                max = Mathf.Max(max, Mathf.Max(s.x, Mathf.Max(s.y, s.z)));
            }
            return max * 1.01f;
        }

        static Color32 CapShine(Metal metal) =>
            metal.Shine.a > 0 ? metal.Shine : (Color32)Color.Lerp(metal.Light, Color.white, 0.5f);

        /// <summary>
        /// The four corner caps, one per quarter of the texture, each painted
        /// for its corner of the screen (the quarter at u, v is the cap at the
        /// screen's left/right, bottom/top). Everything is lit in screen space,
        /// from the upper left, so the four agree on where the light is: an L
        /// of polished metal over the rails, a rounded bevel (the slopes toward
        /// the light bright, those away from it falling to the metal's dark
        /// edge and mirroring the dark room), a window's reflection on the
        /// slopes that face the upper left, a glint where one faces the light
        /// squarely, a thin dark edge, and a faint shadow where it sits on the
        /// rail. The top-left cap is the brightest and the bottom-right the
        /// dimmest, as on a real board under one lamp. Alpha is its coverage;
        /// colour is divided by <see cref="CapScale"/>.
        /// </summary>
        public static Pixels CornerCaps(int size, Metal metal, bool graded)
        {
            var px = new Pixels(size);
            int cell = size / 2;
            float lo = CapLow, span = CapHigh - CapLow, texel = span / cell;
            var light = Grade.Linear(metal.Light);
            var mid = Grade.Linear(metal.Mid);
            var edge = Grade.Linear(metal.Edge);
            var shine = Grade.Linear(CapShine(metal));
            float scale = CapScale(metal, graded);
            var sun = PaintLight(48f);
            var half = (sun + new Vector3(0, 0, 1)).normalized;
            // What the metal mirrors: a long window up and to the left of the board, from
            // straight up the screen round to straight left, 30–50° above the table.
            // A bar's slope that faces it shows it as one crisp bright streak.
            float halfWidth = FrameShape.RailWidth / 2f;
            const float edgeWidth = 0.0008f;
            float step = texel * 0.5f;
            for (int cy = 0; cy < 2; cy++)
            for (int cx = 0; cx < 2; cx++)
            {
                // This cell's corner of the screen: the shape is the top-right cap mirrored.
                float sx = cx == 0 ? -1f : 1f, sy = cy == 0 ? -1f : 1f;
                // One lamp, over the top of the board and a little to the left (where the
                // arena glows): the caps nearer it are a touch brighter, the bottom-right
                // one the dimmest. A light at infinity lit all four the same.
                float lamp = 1f - 0.04f * (sx + 1f) / 2f - 0.06f * (1f - sy) / 2f;
                for (int y = 0; y < cell; y++)
                for (int x = 0; x < cell; x++)
                {
                    // Local (top-right) coordinates; the cell's texels run outward from the board in u and v.
                    float lx = cx == 1 ? lo + (x + 0.5f) * texel : CapHigh - (x + 0.5f) * texel;
                    float ly = cy == 1 ? lo + (y + 0.5f) * texel : CapHigh - (y + 0.5f) * texel;
                    var p = new Vector2(lx, ly);
                    float d = Cap(p);
                    float cover = Clamp01(0.5f - d / texel);
                    float shadow = d > 0 ? 0.38f * (1f - Smooth(0f, 0.0018f, d)) : 0f;
                    int at = (cy * cell + y) * size + cx * cell + x;
                    if (cover <= 0f && shadow <= 0f)
                    {
                        px.Data[at] = new Color32(0, 0, 0, 0);
                        continue;
                    }
                    float inside = Mathf.Max(0f, -d);
                    // The bevel's slope, from the shape's outward direction, mirrored back to the screen.
                    var g = new Vector2(Cap(p + new Vector2(step, 0)) - Cap(p - new Vector2(step, 0)), Cap(p + new Vector2(0, step)) - Cap(p - new Vector2(0, step)));
                    g = g.sqrMagnitude > 1e-12f ? g.normalized : Vector2.zero;
                    g = new Vector2(g.x * sx, g.y * sy);
                    float k = Clamp01(inside / halfWidth);
                    // A half-round bar: the slope runs right up to the crown, so the metal
                    // shades across its whole width (a flat crown read as yellow plastic).
                    float lean = 0.96f * (float)Math.Pow(1f - k, 0.85f);
                    var normal = new Vector3(g.x * lean, g.y * lean, Mathf.Sqrt(Mathf.Max(0f, 1f - lean * lean)));
                    float facing = Vector3.Dot(normal, sun);
                    var c = MetalRamp(facing, edge, mid, light, shine);
                    // Polished metal mirrors the dark room low on the slope turned from the light.
                    float away = Clamp01(-(g.x * sun.x + g.y * sun.y) / Mathf.Max(1e-4f, new Vector2(sun.x, sun.y).magnitude));
                    float horizon = (float)Math.Exp(-Math.Pow((lean - 0.6f) / 0.16f, 2)) * away;
                    c *= 1f - 0.34f * horizon;
                    // The window, where the view mirrored off the metal meets it.
                    var mirrored = new Vector3(2f * normal.z * normal.x, 2f * normal.z * normal.y, 2f * normal.z * normal.z - 1f);
                    float elevation = Mathf.Asin(Mathf.Clamp(mirrored.z, -1f, 1f)) * Mathf.Rad2Deg;
                    float azimuth = Mathf.Atan2(mirrored.y, mirrored.x) * Mathf.Rad2Deg;
                    if (azimuth < -90f) azimuth += 360f;
                    float win = Smooth(27f, 34f, elevation) * Smooth(55f, 47f, elevation) * Smooth(62f, 88f, azimuth) * Smooth(208f, 182f, azimuth);
                    // Polished: the crown mirrors the room, a little darker than the shoulders' colour.
                    c *= Mathf.Lerp(1f, 0.9f, Smooth(0.55f, 1f, k));
                    c = Mix(c, shine, 0.85f * win);
                    float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(normal, half)), 160f);
                    c = Mix(c, shine, 0.95f * spec);
                    c = Mix(c, edge, Smooth(edgeWidth + texel, edgeWidth - texel, inside)) * lamp;
                    var paint = Grade.Texel(Grade.Display(c), graded, scale);
                    float alpha = cover + (1f - cover) * shadow;
                    float k2 = alpha > 0 ? cover / alpha : 0;
                    px.Data[at] = new Color32(B(paint.r * k2), B(paint.g * k2), B(paint.b * k2), B(alpha * 255f));
                }
            }
            return px;
        }

        /// <summary>
        /// Polished metal by how directly a point faces the light
        /// (<paramref name="d"/>, −1 to 1): the dark edge colour turned away,
        /// the mid tone on the shoulders, the light colour facing it and a
        /// near-white glint only where it faces it squarely.
        /// </summary>
        static Vector3 MetalRamp(float d, Vector3 edge, Vector3 mid, Vector3 light, Vector3 shine)
        {
            if (d < 0.3f) return Mix(edge * 0.8f, Mix(edge, mid, 0.45f), Smooth(-0.3f, 0.3f, d));
            if (d < 0.72f) return Mix(Mix(edge, mid, 0.45f), mid, Smooth(0.3f, 0.72f, d));
            if (d < 0.93f) return Mix(mid, light, Smooth(0.72f, 0.93f, d));
            return Mix(light, Mix(light, shine, 0.75f), Smooth(0.93f, 0.995f, d));
        }

        /// <summary>
        /// The turn halo under the striker, white for the material to tint
        /// (gold on your turn, red on a spot you may not use): a solid ring
        /// just outside the striker's edge, a soft glow beyond it, and four
        /// notches pointing in at north, east, south and west. The sprite's
        /// half-size is 1.5 striker radii.
        /// </summary>
        public static Pixels TurnHalo(int size)
        {
            var px = new Pixels(size);
            float texel = 2f / size;
            const float r0 = 0.705f, r1 = 0.83f;
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = (float)Math.Sqrt(x * x + y * y);
                float ring = Smooth(r0 - texel, r0 + texel, r) * Smooth(r1 + texel, r1 - texel, r);
                float glow = r > r1 ? 0.45f * (float)Math.Exp(-Math.Pow((r - r1) / 0.06f, 2)) : 0f;
                // Notches: triangles on the four axes, tip in toward the striker.
                float notch = 0;
                float ax = Math.Abs(x), ay = Math.Abs(y);
                float along = Math.Max(ax, ay), side = Math.Min(ax, ay);
                if (along > r1 - 0.01f && along < 0.985f)
                {
                    float w = 0.085f * Clamp01((along - (r1 - 0.01f)) / (0.985f - r1 + 0.01f));
                    notch = Smooth(w + texel, w - texel, side) * Smooth(0.985f + texel, 0.985f - texel, along);
                }
                float a = Math.Min(1f, Math.Max(Math.Max(ring, notch), glow));
                // The ring's inner edge is the brightest; the glow a touch dimmer.
                float bright = 0.86f + 0.14f * Smooth(r1, r0, r);
                return new Color32(B(255 * bright), B(255 * bright), B(255 * bright), B(255 * a));
            });
            return px;
        }

        /// <summary>The power gauge's gradient, along u: green, yellow, red (display colours), divided by <paramref name="scale"/> for the material's tint to restore.</summary>
        public static Pixels PowerGradient(int size, bool graded, out float scale)
        {
            var stops = new[] { Grade.Hex(0x3DDC5A), Grade.Hex(0xFFD23C), Grade.Hex(0xFF3B30) };
            Color At(float u) => u < 0.5f ? Color.Lerp(stops[0], stops[1], u * 2f) : Color.Lerp(stops[1], stops[2], u * 2f - 1f);
            float max = 1f;
            for (int i = 0; i <= 16; i++)
            {
                var s = Grade.Scene(At(i / 16f), graded);
                max = Mathf.Max(max, Mathf.Max(s.x, Mathf.Max(s.y, s.z)));
            }
            scale = max;
            var px = new Pixels(size);
            float m = max;
            px.Fill((u, v) => Grade.Texel(At(u), graded, m));
            return px;
        }

        /// <summary>A crisp ring of light at <paramref name="at"/> of the half-size, a short glow either side and nothing inside: a burst's ring.</summary>
        public static Pixels CrispRing(int size, float at = 0.88f, float width = 0.045f)
        {
            var px = new Pixels(size);
            float texel = 2f / size;
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float d = Math.Abs(r - at);
                float line = Smooth(width / 2 + texel, width / 2 - texel, d);
                float halo = 0.22f * (float)Math.Exp(-Math.Pow(d / (width * 1.6f), 2));
                return new Color32(255, 255, 255, B(255 * Math.Min(1f, line + halo) * Smooth(1f, 0.96f, r)));
            });
            return px;
        }

        /// <summary>A star flash: four long thin rays and four short ones round a small hot core.</summary>
        public static Pixels Star(int size)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = (float)Math.Sqrt(x * x + y * y);
                float Ray(float a, float b, float reach, float width) =>
                    Smooth(width * (1f - Math.Abs(a) / reach), 0f, Math.Abs(b)) * Smooth(reach, reach * 0.2f, Math.Abs(a));
                float main = Math.Max(Ray(x, y, 1f, 0.07f), Ray(y, x, 1f, 0.07f));
                float dx = (x + y) * 0.70710678f, dy = (x - y) * 0.70710678f;
                float minor = Math.Max(Ray(dx, dy, 0.55f, 0.05f), Ray(dy, dx, 0.55f, 0.05f));
                float core = (float)Math.Exp(-r * r * 40f);
                return new Color32(255, 255, 255, B(255 * Math.Min(1f, main + 0.8f * minor + core)));
            });
            return px;
        }

        // ------------------------------------------------------------------
        // Effects that read on any background. Each is drawn alpha-blended with
        // an HDR tint: its RGB is brightness (1 in the core, lower at the edge),
        // so one sprite shows a white-hot core and a saturated edge in the
        // tint's colour, on pale maple as on the dark rail and arena. Additive
        // light laid over pale maple only whitened it, and a cream glow is
        // what covered the corner. The edge is stored at 1 / HotBoost (linear),
        // so a tint of HotBoost times the colour shows the edge as the colour.

        /// <summary>The tint boost the hot sprites are painted for.</summary>
        public const float HotBoost = 2.6f;

        /// <summary>The sRGB level whose linear value is 1 / <see cref="HotBoost"/>.</summary>
        static readonly float HotEdge = Mathf.Pow(1f / HotBoost, 1f / 2.2f);

        static Color32 Hot(float core, float alpha)
        {
            float b = HotEdge + (1f - HotEdge) * Clamp01(core);
            return new Color32(B(255 * b), B(255 * b), B(255 * b), B(255 * alpha));
        }

        /// <summary>A crisp ring: a hot line at <paramref name="at"/> of the half-size, its coloured edge a little wider, nothing inside.</summary>
        public static Pixels HotRing(int size, float at = 0.86f, float width = 0.05f)
        {
            var px = new Pixels(size);
            float texel = 2f / size;
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float d = Math.Abs(r - at);
                float edge = Smooth(width + texel, width - texel, d);
                float core = Smooth(width * 0.45f + texel, width * 0.45f - texel, d);
                float halo = 0.3f * (float)Math.Exp(-Math.Pow(d / (width * 1.8f), 2));
                return Hot(core, Math.Min(1f, edge + halo) * Smooth(1f, 0.96f, r));
            });
            return px;
        }

        /// <summary>A spark in flight, for a quad stretched along its velocity (v runs tail to head): a white-hot head and core, a coloured edge, a long tapering tail.</summary>
        public static Pixels HotStreak(int size)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = Math.Abs(u * 2 - 1);
                float along = v > 0.84f ? Smooth(1f, 0.84f, v) : (float)Math.Pow(v / 0.84f, 1.3);
                float width = 0.2f + 0.42f * along;
                float body = Smooth(width, width * 0.5f, x);
                float core = Smooth(width * 0.5f, width * 0.12f, x) * along;
                return Hot(core, Math.Min(1f, body * (0.25f + 0.75f * along)));
            });
            return px;
        }

        /// <summary>A star flash: four long rays and four short ones round a small core, hot in the middle and along each ray's spine.</summary>
        public static Pixels HotStar(int size)
        {
            var px = new Pixels(size);
            px.Fill((u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1;
                float r = (float)Math.Sqrt(x * x + y * y);
                float Ray(float a, float b, float reach, float width) =>
                    Smooth(width * (1f - Math.Abs(a) / reach), 0f, Math.Abs(b)) * Smooth(reach, reach * 0.15f, Math.Abs(a));
                float main = Math.Max(Ray(x, y, 1f, 0.09f), Ray(y, x, 1f, 0.09f));
                float spine = Math.Max(Ray(x, y, 0.85f, 0.035f), Ray(y, x, 0.85f, 0.035f));
                float dx = (x + y) * 0.70710678f, dy = (x - y) * 0.70710678f;
                float minor = Math.Max(Ray(dx, dy, 0.5f, 0.06f), Ray(dy, dx, 0.5f, 0.06f));
                float core = Smooth(0.2f, 0.06f, r);
                return Hot(spine + core + 0.5f * minor, Math.Min(1f, main + 0.85f * minor + core));
            });
            return px;
        }

        /// <summary>A round white dot with a fine dark rim, so it reads on pale maple: the striker's onward path.</summary>
        public static Pixels Dot(int size)
        {
            var px = new Pixels(size);
            float texel = 2f / size;
            px.Fill((u, v) =>
            {
                float r = (float)Math.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                float white = Smooth(0.62f + texel * 2, 0.62f - texel * 2, r);
                float rim = Smooth(0.9f + texel * 2, 0.9f - texel * 2, r);
                float a = Math.Max(white, 0.45f * rim);
                float bright = a > 0 ? white / a : 0;
                return new Color32(B(255 * bright), B(255 * bright), B(255 * bright), B(255 * a));
            });
            return px;
        }

        /// <summary>
        /// The shot arrow's paint (u along it, v across): red at the tail
        /// through orange to yellow over the shaft (u 0–0.8), a gold head
        /// (#FBBD01) beyond, shaded across like a rounded bar with a bright
        /// line down its middle. Display colours divided by
        /// <paramref name="scale"/> for the material's tint to restore.
        /// </summary>
        public static Pixels AimArrow(int width, int height, bool graded, out float scale)
        {
            var stops = new[] { (0f, Grade.Hex(0xE8301C)), (0.42f, Grade.Hex(0xFF7A12)), (0.8f, Grade.Hex(0xFFD23A)), (0.801f, Grade.Hex(0xFBBD01)), (1f, Grade.Hex(0xFFCC26)) };
            Color Along(float u)
            {
                for (int i = 1; i < stops.Length; i++)
                    if (u <= stops[i].Item1)
                        return Color.Lerp(stops[i - 1].Item2, stops[i].Item2, (u - stops[i - 1].Item1) / (stops[i].Item1 - stops[i - 1].Item1));
                return stops[stops.Length - 1].Item2;
            }
            var lin = new Vector3[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height, across = 2f * v - 1f;
                // A rounded bar: brighter down the middle, darker to its edges, a fine bright line.
                float shade = 0.74f + 0.3f * (1f - across * across);
                float line = (float)Math.Exp(-Math.Pow(across / 0.16f, 2)) * 0.45f;
                for (int x = 0; x < width; x++)
                {
                    var c = Grade.Linear(Along((x + 0.5f) / width)) * shade;
                    c = Mix(c, Vector3.one, line);
                    lin[y * width + x] = c;
                }
            }
            float max = 1f;
            foreach (var c in lin)
            {
                var sc = Grade.Scene(Grade.Display(c), graded);
                max = Mathf.Max(max, Mathf.Max(sc.x, Mathf.Max(sc.y, sc.z)));
            }
            scale = max;
            var px = new Pixels(Math.Max(width, height));
            // Square storage: rows past the arrow's height repeat its last row (clamped UVs never reach them).
            int n = px.Size;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int sx = Math.Min(width - 1, x * width / n), sy = Math.Min(height - 1, y * height / n);
                px.Data[y * n + x] = Grade.Texel(Grade.Display(lin[sy * width + sx]), graded, max);
            }
            return px;
        }
    }
}
