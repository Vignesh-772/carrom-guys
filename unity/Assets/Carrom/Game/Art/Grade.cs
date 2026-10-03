// The table camera's colour grade as numbers, so painted things (the arena
// glow, the corner caps, the aim overlay, the effects) can be drawn in the
// exact colour they should show on screen. Unlit colours still pass through
// the grade, and on the High and Medium tiers that moves them; Low has no
// post-processing and shows them as they are.
//
// This is URP's own HDR grading path, step for step (LutBuilderHdr and the
// Neutral tonemapper in the core shader library): post-exposure, contrast
// in LogC round the ACEScc mid-grey, saturation round Rec.709 luminance,
// then the Neutral curve. Neutral is per channel, so with saturation at or
// above zero every display colour has a scene colour that shows as it. The
// ACES look we used before could not show a saturated gold at all: it
// rolled #FEE82E to cream, which is why the effects read as milky.
//
// Pure arithmetic: safe on the painter thread.
using System;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class Grade
    {
        /// <summary>Post-exposure in stops, applied before the curve.</summary>
        public const float PostExposure = 0.35f;
        /// <summary>URP ColorAdjustments contrast (-100..100).</summary>
        public const float Contrast = 8f;
        /// <summary>URP ColorAdjustments saturation (-100..100). Never below zero, or saturated paints become unreachable.</summary>
        public const float Saturation = 6f;
        /// <summary>Scene brightness above which bloom starts: only deliberate glows (sparks, flashes) pass it.</summary>
        public const float BloomThreshold = 2.6f;

        static bool _active = true;

        /// <summary>The grade is in force (High and Medium). Low draws scene colours straight to the screen.</summary>
        public static bool Active => _active;

        /// <summary>Raised when the grade turns on or off: whoever painted with <see cref="Paint"/> paints again.</summary>
        public static event Action Changed;

        public static void SetActive(bool on)
        {
            if (_active == on) return;
            _active = on;
            Changed?.Invoke();
        }

        const float MidGrey = 0.4135884f;
        const float LogA = 5.555556f, LogB = 0.047996f, LogC = 0.244161f, LogD = 0.386036f;
        const float Na = 0.2f, Nb = 0.29f, Nc = 0.24f, Nd = 0.272f, Ne = 0.02f, Nf = 0.3f, WhiteLevel = 5.3f;
        static readonly float WhiteScale = 1f / Curve(WhiteLevel);

        static float Curve(float x) => (x * (Na * x + Nc * Nb) + Nd * Ne) / (x * (Na * x + Nb) + Nd * Nf) - Ne / Nf;

        /// <summary>The inverse of <see cref="Curve"/> for y ≥ 0: a quadratic in x.</summary>
        static float CurveInverse(float y)
        {
            // (a x² + c b x + d e) = (y + e/f)(a x² + b x + d f)
            float k = y + Ne / Nf;
            float qa = Na - k * Na, qb = Nc * Nb - k * Nb, qc = Nd * Ne - k * Nd * Nf;
            if (Mathf.Abs(qa) < 1e-7f) return -qc / qb;
            float disc = Mathf.Max(0f, qb * qb - 4f * qa * qc);
            float s = Mathf.Sqrt(disc);
            float x1 = (-qb + s) / (2f * qa), x2 = (-qb - s) / (2f * qa);
            // The branch that is non-negative and on the rising part of the curve.
            if (x1 >= 0f && (x2 < 0f || x1 < x2)) return x1;
            return Mathf.Max(0f, x2);
        }

        static float ToLog(float x) => LogC * Mathf.Log10(Mathf.Max(LogA * x + LogB, 1e-9f)) + LogD;
        static float FromLog(float x) => (Mathf.Pow(10f, (x - LogD) / LogC) - LogB) / LogA;

        static float Luma(Vector3 c) => 0.2126729f * c.x + 0.7151522f * c.y + 0.0721750f * c.z;

        /// <summary>A linear scene colour to the linear colour the screen shows (grade in force).</summary>
        public static Vector3 Forward(Vector3 scene)
        {
            float exposure = Mathf.Pow(2f, PostExposure), contrast = 1f + Contrast / 100f, saturation = 1f + Saturation / 100f;
            var c = scene * exposure;
            for (int i = 0; i < 3; i++)
            {
                float x = Mathf.Min(c[i], 58.85f);
                c[i] = Mathf.Max(0f, FromLog((ToLog(x) - MidGrey) * contrast + MidGrey));
            }
            float l = Luma(c);
            c = new Vector3(l, l, l) + (c - new Vector3(l, l, l)) * saturation;
            for (int i = 0; i < 3; i++) c[i] = Mathf.Clamp01(Curve(Mathf.Max(0f, c[i]) * WhiteScale) * WhiteScale);
            return c;
        }

        /// <summary>The linear scene colour that the grade shows as <paramref name="display"/> (linear, 0–1).</summary>
        public static Vector3 Inverse(Vector3 display)
        {
            float exposure = Mathf.Pow(2f, PostExposure), contrast = 1f + Contrast / 100f, saturation = 1f + Saturation / 100f;
            var c = display;
            // Display white is the curve's white level; keep a hair below it.
            for (int i = 0; i < 3; i++) c[i] = CurveInverse(Mathf.Clamp(c[i], 0f, 0.999f) / WhiteScale) / WhiteScale;
            // Saturation keeps luminance, so the luminance after it is the one before.
            float l = Luma(c);
            c = new Vector3(l, l, l) + (c - new Vector3(l, l, l)) / saturation;
            for (int i = 0; i < 3; i++)
            {
                float x = Mathf.Max(0f, c[i]);
                c[i] = Mathf.Max(0f, FromLog((ToLog(x) - MidGrey) / contrast + MidGrey)) / exposure;
            }
            return c;
        }

        static float ToLinear(float s) => s <= 0.04045f ? s / 12.92f : Mathf.Pow((s + 0.055f) / 1.055f, 2.4f);
        static float ToSrgb(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * Mathf.Pow(l, 1f / 2.4f) - 0.055f;

        /// <summary>
        /// The scene colour (linear) that shows on screen as the sRGB colour
        /// <paramref name="display"/> under the tier in force: graded on High
        /// and Medium, as is on Low.
        /// </summary>
        public static Vector3 Scene(Color display) => Scene(display, _active);

        /// <summary><see cref="Scene(Color)"/> for a stated tier: painters on another thread pass what the tier was when they were asked.</summary>
        public static Vector3 Scene(Color display, bool graded)
        {
            var d = new Vector3(ToLinear(display.r), ToLinear(display.g), ToLinear(display.b));
            return graded ? Inverse(d) : d;
        }

        /// <summary>
        /// The material colour (sRGB-encoded, over 1 where the scene needs it,
        /// as Material.SetColor takes it) for an unlit material that should
        /// show as <paramref name="display"/>, with <paramref name="display"/>'s alpha.
        /// </summary>
        public static Color Paint(Color display)
        {
            var s = Scene(display);
            return new Color(Encode(s.x), Encode(s.y), Encode(s.z), display.a);
        }

        /// <summary>
        /// <see cref="Paint(Color)"/> made <paramref name="boost"/> times
        /// brighter in the scene: a sprite whose texture holds brightness (1 in
        /// its core, less at its edge) shows its core white-hot and its edge in
        /// <paramref name="display"/>.
        /// </summary>
        public static Color Paint(Color display, float boost)
        {
            var s = Scene(display) * boost;
            return new Color(Encode(s.x), Encode(s.y), Encode(s.z), display.a);
        }

        /// <summary>Linear to sRGB, extended above 1 the way Unity decodes HDR material colours (a power curve).</summary>
        static float Encode(float l) => l <= 1f ? ToSrgb(l) : Mathf.Pow(l, 1f / 2.2f);

        /// <summary><see cref="Paint"/> for an sRGB hex colour.</summary>
        public static Color Paint(uint rgb, float alpha = 1f) => Paint(Hex(rgb, alpha));

        public static Color Hex(uint rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

        /// <summary>
        /// For painted textures: the scene colour of <paramref name="display"/>
        /// divided by <paramref name="scale"/> (a material tint that carries
        /// the part over 1), as an 8-bit sRGB texel.
        /// </summary>
        public static Color32 Texel(Color display, bool graded, float scale = 1f)
        {
            var s = Scene(display, graded) / scale;
            return new Color32(Byte(ToSrgb(Mathf.Clamp01(s.x))), Byte(ToSrgb(Mathf.Clamp01(s.y))), Byte(ToSrgb(Mathf.Clamp01(s.z))), Byte(display.a));
        }

        /// <summary>The material tint that scales a texture painted with <see cref="Texel"/> back up by <paramref name="scale"/>.</summary>
        public static Color Scale(float scale) { float e = Encode(scale); return new Color(e, e, e, 1f); }

        /// <summary>sRGB display colour to linear (0–1).</summary>
        public static Vector3 Linear(Color display) => new Vector3(ToLinear(display.r), ToLinear(display.g), ToLinear(display.b));

        /// <summary>Linear (0–1) to an sRGB display colour.</summary>
        public static Color Display(Vector3 linear, float alpha = 1f) =>
            new Color(ToSrgb(Mathf.Clamp01(linear.x)), ToSrgb(Mathf.Clamp01(linear.y)), ToSrgb(Mathf.Clamp01(linear.z)), alpha);

        static byte Byte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
    }
}
