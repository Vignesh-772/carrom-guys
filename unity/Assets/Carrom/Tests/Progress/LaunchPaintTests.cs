// The painter-thread versions of what used to be main-thread work at launch:
// the arena's half floats, the veneer's bytes and the table's sprites. The
// painter may only run pure managed code (Mathf's half and gamma conversions
// are engine calls), so these say the managed versions give what the engine
// would have.
using Carrom.Game.Art;
using Carrom.Game.Play;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class LaunchPaintTests
    {
        [Test]
        public void TheArenaHalfFloatsMatchTheEnginesConversion()
        {
            foreach (float f in new[] { 0f, 1f, 0.5f, 0.25f, 0.0031308f, 0.18f, 0.7353f, 2.2f, 0.004f, 65504f, -2f, 0.000061035156f })
            {
                ushort mine = Arena.ToHalf(f);
                Assert.That(Mathf.HalfToFloat(mine), Is.EqualTo(Mathf.HalfToFloat(Mathf.FloatToHalf(f))).Within(Mathf.Abs(f) * 1e-3f + 1e-7f),
                    $"{f} becomes the same half float on the painter's thread as through Mathf.FloatToHalf (an engine call the painter may not make)");
            }
            Assert.That(Arena.ToHalf(1f), Is.EqualTo(0x3C00), "1 is 0x3C00");
            Assert.That(Arena.ToHalf(-2f), Is.EqualTo(0xC000), "-2 is 0xC000");
            Assert.That(Arena.ToHalf(1e9f), Is.EqualTo(0x7C00), "too large is infinity");
            Assert.That(Arena.ToHalf(5.9604645e-8f), Is.EqualTo(0x0001), "the smallest half, kept rather than flushed");
        }

        [Test]
        public void TheArenaIsPaintedForTheTextureItGoesInto()
        {
            var theme = BoardThemes.Get(BoardThemes.Default);
            var halves = Arena.PaintFor(theme, graded: true, half: true) as ushort[];
            Assert.That(halves, Is.Not.Null, "half floats for an RGBAHalf texture");
            Assert.That(halves.Length, Is.EqualTo(Arena.Width * Arena.Height * 4), "four channels a texel");
            var texels = Arena.PaintFor(theme, graded: true, half: false) as Color32[];
            Assert.That(texels, Is.Not.Null, "8-bit texels where the phone has no half floats");
            Assert.That(texels.Length, Is.EqualTo(Arena.Width * Arena.Height));
            var data = Arena.Paint(theme, true);
            int mid = (Arena.Height / 2 * Arena.Width + Arena.Width / 2) * 4;
            Assert.That(Mathf.HalfToFloat(halves[mid]), Is.EqualTo(data[mid]).Within(data[mid] * 1e-3f + 1e-6f), "the same arena in both");
            Assert.That(texels[mid / 4].r, Is.EqualTo((byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(data[mid]) * 255f)).Within(1),
                "the 8-bit arena is sRGB, as the main thread used to encode it");
        }

        [Test]
        public void TheVeneersBytesBecomeOpaqueTexelsOnThePainter()
        {
            var rgb = new byte[] { 10, 20, 30, 40, 50, 60 };
            var px = ArtCache.Expand(rgb, 2, 3);
            Assert.That(px, Is.EqualTo(new[] { new Color32(10, 20, 30, 255), new Color32(40, 50, 60, 255) }), "RGB24, as the veneer is imported");
            var rgba = new byte[] { 1, 2, 3, 0, 4, 5, 6, 9 };
            Assert.That(ArtCache.Expand(rgba, 2, 4), Is.EqualTo(new[] { new Color32(1, 2, 3, 255), new Color32(4, 5, 6, 255) }), "RGBA32 too, opaque");
        }

        [Test]
        public void EverySpriteTheTableAndItsEffectsUseIsPaintedInTheLaunchJob()
        {
            var sheet = TableSprites.Paint(graded: true);
            foreach (var name in new[]
            {
                "PocketFloor", "ContactShadow", "TurnHalo", "SoftLine", "GlowLine", "Dot", "PowerGradient", "ShotArrow",
                "FxRing", "FxStar", "FxSpark", "FxDust", "FxSparkle", "FxFlake", "FxRibbon", "FxRibbonCore", "FxThread", "FxGhostRing",
            })
                Assert.That(sheet.Has(name), Is.True, $"{name} comes from the painter's launch job, not a main-thread paint");
            Assert.That(sheet.PowerScale, Is.GreaterThanOrEqualTo(1f), "the power ring's tint restores what its paint divided out");
            Assert.That(sheet.ArrowScale, Is.GreaterThanOrEqualTo(1f), "the shot arrow's too");
        }
    }
}
