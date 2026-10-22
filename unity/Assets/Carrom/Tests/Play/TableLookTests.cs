// The rules the table's look depends on: the framing contract, a thin rail
// that leaves the surface and pieces big, cosmetics that always resolve to a
// look, markings painted where the physics says they are, themes that are
// arenas of their own, light kept off the lacquer, and effects that clean up
// after themselves.
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Art;
using Carrom.Game.Effects;
using Carrom.Game.Play;
using Carrom.Game.Services;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class TableLookTests
    {
        static float Span => CameraRig.BoardSpan;

        [Test]
        public void OnTheReferencePhoneTheBoardSpansTheWidthLessGuttersCentredAt47Percent()
        {
            var f = CameraRig.Fit(1080, 2400, CameraRig.FieldOfView, Span);
            Assert.That(f.BoardPixels, Is.EqualTo(1080 - 2 * 16).Within(0.5f), "board width = screen width less two 16 px gutters");
            Assert.That(f.CentreFromTopPixels, Is.EqualTo(0.47f * 2400).Within(0.5f), "board centre at 47% of the height");
            Assert.That(f.CentreFromTopPixels - f.BoardPixels / 2, Is.GreaterThanOrEqualTo(300f), "the top band (300 px) never covers the board");
            Assert.That(2400 - (f.CentreFromTopPixels + f.BoardPixels / 2), Is.GreaterThanOrEqualTo(360f), "the bottom band (360 px) never covers the board");
        }

        [Test]
        public void TallerOrShorterPhonesChangeTheBandsNeverTheBoard()
        {
            var reference = CameraRig.Fit(1080, 2400, CameraRig.FieldOfView, Span);
            foreach (var h in new[] { 1920f, 2160f, 2340f, 2640f })
            {
                var f = CameraRig.Fit(1080, h, CameraRig.FieldOfView, Span);
                Assert.That(f.BoardPixels, Is.EqualTo(reference.BoardPixels).Within(0.5f), $"1080×{h}: the board keeps its width");
                Assert.That(f.CentreFromTopPixels - f.BoardPixels / 2, Is.GreaterThanOrEqualTo(300f - 0.5f), $"1080×{h}: top band clear");
                Assert.That(h - (f.CentreFromTopPixels + f.BoardPixels / 2), Is.GreaterThanOrEqualTo(360f - 0.5f), $"1080×{h}: bottom band clear");
            }
        }

        [Test]
        public void OnATabletTheBoardShrinksToFitBetweenTheBands()
        {
            var f = CameraRig.Fit(1536, 2048, CameraRig.FieldOfView, Span);
            float unit = 1536f / 1080f;
            Assert.That(f.BoardPixels, Is.LessThanOrEqualTo(2048 - (300 + 360) * unit + 0.5f), "the board fits between the bands");
            Assert.That(f.CentreFromTopPixels - f.BoardPixels / 2, Is.GreaterThanOrEqualTo(300 * unit - 0.5f), "top band clear");
        }

        [Test]
        public void TheCameraDistanceShowsTheBoardAtExactlyItsFramedSize()
        {
            var f = CameraRig.Fit(1080, 2400, CameraRig.FieldOfView, Span);
            float visible = 2 * f.Distance * Mathf.Tan(CameraRig.FieldOfView * Mathf.Deg2Rad / 2);
            Assert.That(Span / visible * 2400, Is.EqualTo(f.BoardPixels).Within(0.5f), "board metres over visible metres times the screen height is the framed width");
        }

        [Test]
        public void UnknownCosmeticIdsFallBackToTheClassicLook()
        {
            Assert.That(Skins.Striker("striker.from_the_future").Id, Is.EqualTo(Skins.DefaultStriker), "an unknown striker is the classic striker");
            Assert.That(Skins.Coins(null).Id, Is.EqualTo(Skins.DefaultCoins), "no coin set is the classic set");
            Assert.That(BoardThemes.Get("board.nowhere").Id, Is.EqualTo(BoardThemes.Default), "an unknown board is the classic board");
        }

        [Test]
        public void EveryBoardStrikerAndCoinSetTheGameCanGrantHasALook()
        {
            var ids = new HashSet<string>();
            // Resources paths have no extension.
            foreach (var file in new[] { "Carrom/Data/progression", "Carrom/Data/career" })
            {
                var text = Resources.Load<TextAsset>(file);
                Assert.That(text, Is.Not.Null, $"{file} ships in Resources");
                foreach (Match m in Regex.Matches(text.text, "\"((?:striker|coins|board)\\.[a-z0-9_]+)\""))
                    ids.Add(m.Groups[1].Value);
            }
            Assert.That(ids, Is.Not.Empty, "the data names some cosmetics");
            foreach (var id in ids)
            {
                if (id.StartsWith("striker.")) Assert.That(Skins.HasStriker(id), Is.True, $"{id} has a striker skin in Art/Skins.cs");
                else if (id.StartsWith("coins.")) Assert.That(Skins.HasCoinSet(id), Is.True, $"{id} has a coin set in Art/Skins.cs");
                else if (id.StartsWith("board.")) Assert.That(BoardThemes.Has(id), Is.True, $"{id} has a theme in Art/BoardThemes.cs");
            }
        }

        [Test]
        public void TheChapterAndShopThemesTheDesignNamesExist()
        {
            foreach (var id in new[]
                     {
                         "board.classic", "board.chennai", "board.tamilnadu", "board.india", "board.mumbai", "board.kolkata", "board.goa",
                         "board.jaipur", "board.kerala", "board.teak", "board.rosewood", "board.ebony", "board.royal",
                     })
                Assert.That(BoardThemes.Has(id), Is.True, $"{id} is a board theme");
            foreach (var id in new[]
                     {
                         "striker.classic", "striker.copper", "striker.ruby", "striker.sapphire", "striker.gold", "striker.diamond",
                         "striker.district", "striker.state", "striker.national", "striker.champion",
                     })
                Assert.That(Skins.HasStriker(id), Is.True, $"{id} is a striker skin");
            foreach (var id in new[] { "coins.classic", "coins.sandalwood", "coins.marble" })
                Assert.That(Skins.HasCoinSet(id), Is.True, $"{id} is a coin set");
        }

        [Test]
        public void TheBaselineCircleIsPaintedWhereTheStrikerMaySitAtItsExtreme()
        {
            var theme = BoardThemes.Get(BoardThemes.Default);
            var px = ProceduralTextures.BoardSurface(1024, theme, null);
            // Seat 0's right-hand baseline circle: its centre is the striker's extreme position.
            var at = Layout.StrikerPosition(0, Params.BaselineHalf);
            float u = (float)(at.X / (2.0 * Params.BoardHalf) + 0.5), v = (float)(at.Y / (2.0 * Params.BoardHalf) + 0.5);
            var c = px.Data[(int)(v * 1024) * 1024 + (int)(u * 1024)];
            Assert.That(Mathf.Abs(c.r - theme.Accent.r) + Mathf.Abs(c.g - theme.Accent.g) + Mathf.Abs(c.b - theme.Accent.b), Is.LessThan(60),
                $"the accent circle is painted at the striker's extreme placement (got {c})");
            // Between the two baselines, midway along, is bare wood.
            var mid = Layout.StrikerPosition(0, Params.BaselineHalf / 2);
            u = (float)(mid.X / (2.0 * Params.BoardHalf) + 0.5);
            v = (float)(mid.Y / (2.0 * Params.BoardHalf) + 0.5);
            var w = px.Data[(int)(v * 1024) * 1024 + (int)(u * 1024)];
            Assert.That(w.r, Is.GreaterThan(140), $"the striker's lane between the lines is unpainted wood (got {w})");
        }

        [Test]
        public void CoinAndStrikerMapsAreAtLeast512PixelsSoNoPixelShowsOnAPhone()
        {
            var coin = ProceduralTextures.Coin(512, Skins.Coins(Skins.DefaultCoins), Kind.Queen, 9);
            Assert.That(coin.Albedo.Size, Is.GreaterThanOrEqualTo(512), "coin albedo");
            Assert.That(coin.Normal.Size, Is.GreaterThanOrEqualTo(512), "coin normal map");
            Assert.That(coin.Normal.Linear && coin.Gloss.Linear, Is.True, "normal and gloss maps are linear data");
            var striker = ProceduralTextures.Striker(512, Skins.Striker("striker.champion"));
            Assert.That(striker.Albedo.Size, Is.GreaterThanOrEqualTo(512), "striker albedo");
            int metal = 0;
            foreach (var g in striker.Gloss.Data) if (g.r > 90) metal++;
            Assert.That(metal, Is.GreaterThan(512 * 512 / 50), "the champion striker's foil print is metallic in its gloss map");
        }

        [Test]
        public void PaintedNormalMapsCarryXInAlphaSoTheyReadUnderEveryPhoneEncoding()
        {
            // Android here decodes normal maps as AG (DXT5nm-style); with A = 1 every
            // coin's normal would lie on its side and the coins would mirror the room.
            var coin = ProceduralTextures.Coin(512, Skins.Coins(Skins.DefaultCoins), Kind.White, 3);
            int s = coin.Normal.Size;
            foreach (var (x, y) in new[] { (s / 2, s / 2), (s * 3 / 4, s / 2), (s / 2, s / 5), (s / 10, s / 2) })
            {
                var n = coin.Normal.Data[y * s + x];
                Assert.That(n.a, Is.EqualTo(n.r), $"normal map at ({x},{y}): X is in alpha as well as red (got {n})");
            }
            var centre = coin.Normal.Data[(s / 2) * s + s / 2];
            Assert.That(Mathf.Abs(centre.a - 128) <= 2 && Mathf.Abs(centre.g - 128) <= 2, Is.True, $"the middle of a coin faces straight up (got {centre})");
        }

        [Test]
        public void PassAndPlaySnapsStraightToTheNextSeatAndLooksStraightDown()
        {
            var go = new GameObject("TestCamera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rig = go.AddComponent<CameraRig>();
                rig.Attach(cam);
                foreach (int seat in new[] { 1, 2, 3, 0 })
                {
                    rig.FaceSeat(seat);
                    var e = cam.transform.rotation.eulerAngles;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(e.x, 90f)), Is.LessThan(0.01f), $"seat {seat}: the camera looks straight down");
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(e.y, -90f * seat)), Is.LessThan(0.01f),
                        $"seat {seat}: the view is already square to the new seat, with no turn in between (yaw {e.y})");
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void EveryThemePaintsItsCentreDesignInItsOwnColoursWithTheGrainShowingThrough()
        {
            const int size = 512;
            var queen = Skins.Coins(Skins.DefaultCoins).Queen;
            foreach (var theme in BoardThemes.All)
            {
                var px = ProceduralTextures.BoardSurface(size, theme, null);
                // The centre is drawn at the 6 October sizes, grown with the opening.
                float k = ProceduralTextures.CentreScale;
                // Bare wood: the band between the design (72 mm) and the inner circle (80.5 mm).
                var wood = Median(px, size, 74f * k, 78.5f * k);
                int tinted = 0, solid = 0, total = 0, centre = 0, queenLike = 0;
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float mx = ((x + 0.5f) / size - 0.5f) * 740f, my = ((y + 0.5f) / size - 0.5f) * 740f;
                    float r = Mathf.Sqrt(mx * mx + my * my);
                    var c = px.Data[y * size + x];
                    if (r < 10f * k)
                    {
                        centre++;
                        if (Near(c, queen)) queenLike++;
                    }
                    if (r < 24f * k || r > 72f * k) continue;
                    total++;
                    foreach (var accent in new[] { theme.Accent, theme.Accent2 })
                    {
                        float a = Toward(c, wood, accent, out float off);
                        if (Near(c, accent) || (off < 45f && a > 0.15f))
                        {
                            tinted++;
                            if (a > 0.85f) solid++;
                            break;
                        }
                    }
                }
                Assert.That(tinted, Is.GreaterThan(total / 10), $"{theme.Id}: its centre design ({theme.Motif}) is painted in its accents");
                if (!theme.InlayMarkings)
                    Assert.That(solid, Is.LessThan(tinted / 5),
                        $"{theme.Id}: the design is printed thin, the grain showing through ({solid} of {tinted} texels solid): opaque, it was the loudest thing on the board");
                Assert.That(queenLike, Is.LessThan(centre / 10),
                    $"{theme.Id}: nothing at the centre spot is a solid disc of the queen's red ({queenLike} of {centre} texels): it read as the queen sitting there");
            }
        }

        /// <summary>How far <paramref name="c"/> lies from <paramref name="wood"/> toward <paramref name="ink"/> (0 wood, 1 ink), and how far off that line (sum of channels).</summary>
        static float Toward(Color32 c, Color32 wood, Color32 ink, out float off)
        {
            var w = new Vector3(wood.r, wood.g, wood.b);
            var d = new Vector3(ink.r, ink.g, ink.b) - w;
            var p = new Vector3(c.r, c.g, c.b) - w;
            float a = d.sqrMagnitude > 1f ? Vector3.Dot(p, d) / d.sqrMagnitude : 0f;
            var rest = p - d * a;
            off = Mathf.Abs(rest.x) + Mathf.Abs(rest.y) + Mathf.Abs(rest.z);
            return a;
        }

        static Color32 Median(Pixels px, int size, float fromMm, float toMm)
        {
            var rs = new List<byte>();
            var gs = new List<byte>();
            var bs = new List<byte>();
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float mx = ((x + 0.5f) / size - 0.5f) * 740f, my = ((y + 0.5f) / size - 0.5f) * 740f;
                float r = Mathf.Sqrt(mx * mx + my * my);
                if (r < fromMm || r > toMm) continue;
                var c = px.Data[y * size + x];
                rs.Add(c.r);
                gs.Add(c.g);
                bs.Add(c.b);
            }
            rs.Sort();
            gs.Sort();
            bs.Sort();
            return new Color32(rs[rs.Count / 2], gs[gs.Count / 2], bs[bs.Count / 2], 255);
        }

        [Test]
        public void APocketIsASmoothGradientGreyInTheMiddleNearBlackAtTheRim()
        {
            const int n = 128;
            var px = ProceduralTextures.PocketNet(n);
            var mid = px.Data[(n / 2) * n + n / 2];
            var rim = px.Data[(n / 2) * n + 1];
            Assert.That(mid.r, Is.LessThanOrEqualTo(0x30), $"the middle of the hole is no lighter than #303030 (got {mid})");
            Assert.That(rim.r, Is.LessThanOrEqualTo(0x0A), $"its rim is near black (got {rim})");
            int last = 255;
            for (int x = n / 2; x < n; x++)
            {
                int v = px.Data[(n / 2) * n + x].r;
                Assert.That(v, Is.LessThanOrEqualTo(last + 2), $"it darkens smoothly toward the rim, with no cords or streaks (at {x}: {v} after {last})");
                last = Mathf.Min(last, v);
            }
        }

        [Test]
        public void EveryCoinIsAGlossyButtonItsUpperHalfBrighterThanItsLower()
        {
            const int n = 128;
            foreach (var set in Skins.CoinSets)
            foreach (var kind in new[] { Kind.White, Kind.Black, Kind.Queen })
            {
                var albedo = ProceduralTextures.Coin(n, set, kind, 3).Albedo;
                float upper = 0, lower = 0;
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fx = (x + 0.5f) / n * 2 - 1, fy = (y + 0.5f) / n * 2 - 1;
                    if (fx * fx + fy * fy > 0.97f * 0.97f) continue;
                    float l = Luma(albedo.Data[y * n + x]);
                    if (fy > 0) upper += l;
                    else lower += l;
                }
                Assert.That(upper / lower, Is.GreaterThan(1.06f),
                    $"{set.Id} {kind}: the upper half (up the screen) is clearly brighter than the lower ({upper / lower:F3}): an even face read as a flat disc");
            }
        }

        [Test]
        public void TheShotArrowRunsRedThroughOrangeToYellowWithAGoldHead()
        {
            var px = ProceduralTextures.AimArrow(128, 32, graded: false, out _);
            int n = px.Size, row = n / 4;
            var tail = px.Data[row * n + 2];
            var middle = px.Data[row * n + n * 42 / 100];
            var neck = px.Data[row * n + n * 78 / 100];
            var head = px.Data[row * n + n * 90 / 100];
            Assert.That(tail.r > 190 && tail.g < 90, Is.True, $"the tail is red (got {tail})");
            Assert.That(middle.r > 200 && middle.g > 80 && middle.g < 160, Is.True, $"the middle is orange (got {middle})");
            Assert.That(neck.r > 220 && neck.g > 170, Is.True, $"it turns yellow toward the head (got {neck})");
            Assert.That(head.r > 220 && head.g > 150 && head.g < 215 && head.b < 80, Is.True, $"the head is gold, #FBBD01 (got {head})");
        }

        static bool Near(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 70;

        [Test]
        public void PaintedMipChainsGoDownToOnePixel()
        {
            var px = ProceduralTextures.Glow(64);
            px.BuildMips();
            Assert.That(px.Mips.Length, Is.EqualTo(6), "64 → 32, 16, 8, 4, 2, 1");
            Assert.That(px.Mips[px.Mips.Length - 1].Length, Is.EqualTo(1), "the last level is one pixel");
        }

        [Test]
        public void TheGalleryThemesEachHaveTheirOwnSurfaceMarkingsAndCoins()
        {
            var classic = BoardThemes.Get("board.classic");
            foreach (var id in new[] { "board.chennai", "board.goa", "board.india", "board.ebony" })
            {
                var t = BoardThemes.Get(id);
                Assert.That(Distance(t.SurfaceTint, classic.SurfaceTint), Is.GreaterThan(20), $"{id}: its surface is not the classic maple's colour");
                Assert.That(Distance(t.Ink, classic.Ink) + Distance(t.Accent, classic.Accent), Is.GreaterThan(60), $"{id}: its markings are not the classic ones");
                Assert.That(t.CoinSet, Is.Not.EqualTo(classic.CoinSet), $"{id}: it comes with its own coins");
                Assert.That(Skins.Coins(t.CoinSet).Id, Is.EqualTo(t.CoinSet), $"{id}: its coin set {t.CoinSet} exists");
            }
            var ebony = BoardThemes.Get("board.ebony");
            Assert.That(ebony.BrassRim && ebony.InlayMarkings && ebony.Cap == Metal.Gold, Is.True, "Ebony Gold has its gold: brass rims, inlaid gold markings and gold caps");
        }

        static int Distance(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

        [Test]
        public void TheRailIsAThinFrameAbout2Point5PercentOfTheBoardAndThePlayingSurfaceIsParams()
        {
            float outer = 2f * FrameShape.OuterHalf;
            Assert.That(FrameShape.RailWidth / outer, Is.InRange(0.02f, 0.03f),
                "the rail is about 2.5% of the board's outer width, as the leading games draw it: an ICF-thick frame (9%) shrank the surface and pieces on a phone");
            Assert.That(FrameShape.SurfaceHalf, Is.EqualTo(BoardView.Half).Within(1e-6f), "the frame is decoration: the surface inside it is Params' board");
            Assert.That(CameraRig.BoardSpan, Is.EqualTo(outer).Within(1e-6f), "the camera frames the board's outer edge");
            Assert.That(FrameShape.CapLength / outer, Is.InRange(0.08f, 0.12f), "the corner caps run about 10% along each side");
        }

        [Test]
        public void OnTheReferencePhoneCoinsAndTheStrikerReadAsPiecesNotDots()
        {
            var f = CameraRig.Fit(1080, 2400, CameraRig.FieldOfView, Span);
            float perMetre = f.BoardPixels / Span;
            float coin = 2f * BoardView.CoinRadius * perMetre, striker = 2f * BoardView.StrikerRadius * perMetre;
            // 40 mm of a 779 mm board drawn 1048 px wide: 53.8 px. ICF's 31.8 mm drew 42.8 px, which the
            // owner found too small to play: 36 mm (48.4 px) on 6 October 2026, then 40 mm on 22 October,
            // as the board already filled the width. The striker went from 41.3 to 46 to 51.1 mm.
            Assert.That(coin, Is.GreaterThan(53.5f), $"a coin is {coin:F1} px across at 1080 wide");
            Assert.That(striker, Is.GreaterThan(68.5f), $"the striker is {striker:F1} px across at 1080 wide");
        }

        [Test]
        public void TheOpeningSitsInTheCentreCircleAtAnyCoinSize()
        {
            // The corner coins of the opening reach a little past the circle's line, as they did at the
            // 6 October sizes (5.4 mm, under a third of a coin's radius). Grow the coins without the
            // circle and the opening spills over the design printed for it.
            float coin = (float)(Params.CoinRadius / (double)Fixed.UnitsPerMm);
            float over = ProceduralTextures.OpeningRimMm - ProceduralTextures.CentreCircleMm;
            Assert.That(over, Is.LessThan(coin / 3f),
                $"the opening's corner coins reach {over:F1} mm past the {ProceduralTextures.CentreCircleMm:F1} mm centre circle");
        }

        [Test]
        public void TheArenaReachesPastEveryScreensEdges()
        {
            foreach (var (w, h) in new[] { (1080f, 2400f), (1080f, 1920f), (1080f, 2640f), (1536f, 2048f) })
            {
                var f = CameraRig.Fit(w, h, CameraRig.FieldOfView, Span);
                // Seen from the camera, the arena lies a little further off than the board.
                float depth = f.Distance + BoardView.FrameTop - BoardView.TableLevel;
                float tall = 2f * depth * Mathf.Tan(CameraRig.FieldOfView * Mathf.Deg2Rad / 2f);
                float wide = tall * w / h;
                float centre = (f.CentreFromTopPixels / h - 0.5f) * tall;
                Assert.That(Arena.Right, Is.GreaterThan(wide / 2f), $"{w}×{h}: the arena reaches the screen's sides");
                Assert.That(Arena.Top, Is.GreaterThan(tall / 2f + centre), $"{w}×{h}: the arena reaches the screen's top");
                Assert.That(-Arena.Bottom, Is.GreaterThan(tall / 2f - centre), $"{w}×{h}: the arena reaches the screen's bottom");
            }
        }

        [Test]
        public void EachThemeIsItsOwnArenaAGlowFallingToADarkEdge()
        {
            var seen = new List<BoardTheme>();
            foreach (var theme in BoardThemes.All)
            {
                var glow = Arena.At(theme, Arena.GlowCentre);
                var edge = Arena.At(theme, new Vector2(0.5f, -1.0f));
                float lg = Luma(glow), le = Luma(edge);
                Assert.That(le, Is.LessThan(lg * 0.6f), $"{theme.Id}: the arena falls from its lamp's glow ({glow}) to a dark edge ({edge}), at least 40% darker");
                var under = Arena.At(theme, new Vector2(0f, -FrameShape.OuterHalf - 0.01f));
                var beside = Arena.At(theme, new Vector2(0f, -FrameShape.OuterHalf - 0.15f));
                Assert.That(Luma(under), Is.LessThan(Luma(beside)), $"{theme.Id}: the board casts a drop shadow on the arena just below it");
                foreach (var other in seen)
                    Assert.That(Distance(theme.Glow, other.Glow) + Distance(theme.Rail, other.Rail), Is.GreaterThan(40),
                        $"{theme.Id} and {other.Id} are different arenas: their glow and rail are not the same");
                seen.Add(theme);
            }
        }

        static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        [Test]
        public void TheRailIsWarmLacquerNeverAChromeWhiteStripe()
        {
            foreach (var theme in BoardThemes.All)
            {
                var rail = ProceduralTextures.Rail(256, theme, graded: false);
                var lum = new List<float>();
                foreach (var c in rail.Data)
                {
                    float l = Luma(c);
                    lum.Add(l);
                    // The brightest lacquer is the theme's colour warmed, never a white highlight.
                    if (l > 0.55f)
                        Assert.That(Mathf.Max(c.r, Mathf.Max(c.g, c.b)) - Mathf.Min(c.r, Mathf.Min(c.g, c.b)), Is.GreaterThan(30),
                            $"{theme.Id}: a bright rail texel ({c}) keeps its colour: a chrome-white stripe read as plastic");
                }
                lum.Sort();
                Assert.That(lum[lum.Count - 1], Is.LessThan(0.9f), $"{theme.Id}: no rail texel is near white");
            }
            var classic = ProceduralTextures.Rail(256, BoardThemes.Get("board.classic"), graded: false);
            var mid = classic.Data[(256 / 8) * 256 + 128];
            Assert.That(mid.r, Is.InRange(0x30, 0x70), $"the classic rail is a deep walnut, not mahogany (middle texel {mid})");
            Assert.That(mid.r - mid.b, Is.GreaterThan(12), $"and warm, not neutral (middle texel {mid})");
        }

        [Test]
        public void TheCornerCapsAreBevelledMetalNotFlatPaint()
        {
            var caps = ProceduralTextures.CornerCaps(256, Metal.Gold, graded: false);
            float lo = 1f, hi = 0f;
            int covered = 0;
            foreach (var c in caps.Data)
            {
                if (c.a < 250) continue;
                covered++;
                float l = Luma(c);
                lo = Mathf.Min(lo, l);
                hi = Mathf.Max(hi, l);
            }
            Assert.That(covered, Is.GreaterThan(256 * 256 / 20), "the four caps cover their corners");
            Assert.That(hi - lo, Is.GreaterThan(0.35f), $"a cap shades from its dark edge to its lit bevel (luma {lo:F2}–{hi:F2}): flat yellow read as plastic");
        }

        [Test]
        public void GoldCapsShowAsGoldOnScreenRedAheadOfGreenAndReachingFullBrightness()
        {
            float scale = ProceduralTextures.CapScale(Metal.Gold, graded: true);
            var caps = ProceduralTextures.CornerCaps(256, Metal.Gold, graded: true);
            int greenish = 0, covered = 0;
            float brightest = 0;
            var quarter = new float[4];
            var count = new int[4];
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                var c = caps.Data[y * 256 + x];
                if (c.a < 250) continue;
                covered++;
                // What the screen shows: the texel, scaled back up by the tint, through the grade.
                var shown = Grade.Display(Grade.Forward(Grade.Linear(c) * scale));
                if (shown.g >= shown.r) greenish++;
                brightest = Mathf.Max(brightest, shown.r);
                int q = (y >= 128 ? 2 : 0) + (x >= 128 ? 1 : 0);
                quarter[q] += Luma(shown);
                count[q]++;
            }
            Assert.That(covered, Is.GreaterThan(256 * 256 / 20), "the four caps cover their corners");
            Assert.That(greenish, Is.EqualTo(0), $"{greenish} cap pixels show green as strong as red: clipped at scene white, gold went lime");
            Assert.That(brightest * 255f, Is.GreaterThanOrEqualTo(245f), $"the caps' glint reaches full brightness (brightest red {brightest * 255f:F0}): without headroom it stopped at 220");
            float topLeft = quarter[2] / count[2], bottomRight = quarter[1] / count[1];
            Assert.That(topLeft, Is.GreaterThan(bottomRight * 1.04f),
                $"all four caps are lit from the upper left, so the top-left one is brighter than the bottom-right ({topLeft:F3} against {bottomRight:F3}): highlights mirrored with each corner read as stickers");
        }

        [Test]
        public void TheStrikersRibbonIsInTheSkinColourThatStandsOutOnTheBoard()
        {
            var classic = Skins.Striker("striker.classic");
            Assert.That(Skins.TrailColour(classic), Is.EqualTo((Color)classic.Print),
                "the classic striker's ribbon is its navy print: its pale gold glow laid over gold maple could not be seen");
            var maple = new Color(0.78f, 0.62f, 0.41f);
            foreach (var skin in Skins.Strikers)
            {
                var c = Skins.TrailColour(skin);
                float apart = Mathf.Abs(c.r - maple.r) + Mathf.Abs(c.g - maple.g) + Mathf.Abs(c.b - maple.b);
                Assert.That(apart, Is.GreaterThan(0.25f), $"{skin.Id}: its ribbon's hue ({c}) differs from the maple it is drawn over");
                Color.RGBToHSV(Fx.Luminous(c), out _, out _, out float v);
                Assert.That(v, Is.GreaterThan(0.95f), $"{skin.Id}: its ribbon is drawn bright: a navy ribbon over maple read as a dark wedge, a shadow, not a trail");
            }
        }

        [UnityTest]
        public IEnumerator ThePocketRimsArePaintedSoNoExtraLightIsInEveryPixelsLoop()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            Assert.That(lights.Length, Is.LessThanOrEqualTo(3),
                "the key, the fill and the glint: URP evaluates every extra directional light in every lit pixel, and two rail lights for a 3 px ring cost the whole board");
            foreach (var (light, layers) in Lighting.Layered)
            {
                if (layers != Lighting.PieceLayer) continue;
                Assert.That(light.type, Is.EqualTo(LightType.Directional), "the glint is a far light from one side");
                Assert.That(Vector3.Angle(light.transform.forward, Vector3.down), Is.GreaterThan(20f),
                    "the glint comes in from the side: from overhead it put a white blob on the middle of every striker's design");
            }
            Assert.That(RendererOf(app.Board.transform, "PocketRim").sharedMaterial.shader.name, Does.Contain("Unlit"),
                "the rims' bead is painted (ProceduralTextures.PocketBead), lit from the screen's upper left as the rail is");
            Assert.That(LayersOf(app.Board.transform, "Frame") & Lighting.PieceLayer, Is.EqualTo(0u),
                "the rails are painted, not lit: lit, a thin rail mirrored a light as a chrome-white stripe");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator LowDrawsWithTheKeyLightAloneAndNoHdrOrMsaaTarget()
        {
            var chosen = Settings.Quality;
            App app = null;
            yield return BootApp(a => app = a);
            try
            {
                var seats = new[] { new SeatInfo { Name = "A", Kind = SeatKind.Local }, new SeatInfo { Name = "B", Kind = SeatKind.Local } };
                app.StartSession(new LocalSession(new GameConfig(Mode.Freestyle, 2), seats));
                Settings.Quality = Quality.Low;
                for (int i = 0; i < 3; i++) yield return null;
                Assert.That(QualityTier.Current, Is.EqualTo(Quality.Low), "a pick in Settings is the tier in force");
                var cam = app.Rig.Camera;
                Assert.That(cam.cullingMask, Is.Not.EqualTo(0), "a match is on: the table is drawn");
                Assert.That(cam.allowHDR, Is.False, "Low has no HDR target: without one URP can draw straight to the screen");
                Assert.That(cam.allowMSAA, Is.False, "Low has no MSAA");
                int on = 0;
                foreach (var (light, _) in Lighting.Layered)
                    if (light != null && light.enabled) on++;
                Assert.That(on, Is.EqualTo(1), "Low lights the table with the key light alone: no lit pixel loops over extra lights");
            }
            finally
            {
                Settings.Quality = chosen;
            }
            yield return null;
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator APocketBurstIsDrawnOverTheRailsSoTheFrameNeverCutsItOff()
        {
            App app = null;
            yield return BootApp(a => app = a);
            float crown = FrameShape.Top;
            app.Board.Fx.PocketBurst(BoardView.PocketWorld(2), BurstKind.Queen);
            yield return null;
            int over = 0;
            foreach (Transform t in app.Board.transform)
            {
                if (t.name != "Fx" || !t.gameObject.activeSelf || t.localScale == Vector3.zero) continue;
                // Everything but the glow down the hole, which only shows through it.
                if (t.localPosition.y < 0) continue;
                Assert.That(t.localPosition.y, Is.GreaterThan(crown), "every flash, ring and spark is drawn above the rails and caps");
                over++;
            }
            Assert.That(over, Is.GreaterThan(10), "the queen's burst throws a star, rings and a spray of sparks");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator WinConfettiFallsFromAboveTheTopOfTheScreenAndClearsAway()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var cam = app.Rig.Camera;
            app.Board.Fx.Confetti(Vector3.zero);
            yield return null;
            var flakes = new List<Transform>();
            foreach (Transform t in app.Board.transform)
                if (t.name == "Confetti") flakes.Add(t);
            Assert.That(flakes.Count, Is.GreaterThan(60), "a win throws a screenful of confetti");
            foreach (var f in flakes)
                Assert.That(cam.WorldToViewportPoint(f.position).y, Is.GreaterThan(0.99f), "it starts above the screen's top edge, not lying on the board");
            float t0 = 0;
            while (t0 < 1.6f)
            {
                t0 += Time.unscaledDeltaTime;
                yield return null;
            }
            int onScreen = 0;
            foreach (var f in flakes)
            {
                if (f == null || !f.gameObject.activeSelf) continue;
                var v = cam.WorldToViewportPoint(f.position);
                if (v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1) onScreen++;
            }
            Assert.That(onScreen, Is.GreaterThan(30), "and falls down across the screen");
            // Game time (which the confetti runs on) may lag the clock on a slow machine.
            while (t0 < 8f && app.Board.Fx.ActiveEffects > 0)
            {
                t0 += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.Fx.ActiveEffects, Is.EqualTo(0), "it is all gone within about five seconds");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheStrikerIsLiftedOffTheBoardOnceAShotHasSpentIt()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var opening = new GameState(new GameConfig(Mode.Freestyle, 2));
            // A shot in which the striker stops early and a coin rolls on a while: the
            // striker, three times a coin's weight, straight into one coin, or a break.
            var single = new GameState(new GameConfig(Mode.Freestyle, 2));
            int white = -1;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (white < 0 && Layout.KindOf(id) == Kind.White) white = id;
                single.Pieces[id] = id == white ? new Piece { X = 0, Y = Fixed.Mm(-150), OnBoard = true } : new Piece { OnBoard = false };
            }
            ShotPlayer.Recording rec = null;
            GameState from = null;
            float after = -1;
            foreach (var (state, power, dx) in new[] { (single, 500, 0), (single, 700, 0), (opening, 1000, 0), (opening, 750, -120), (opening, 750, 120) })
            {
                var r = ShotPlayer.Record(state, new ShotInput { Place = 0, DirX = dx, DirY = 1000, Power = power });
                if (r.StrikerRestFrame < 0) continue;
                float rolls = (r.Frames.Count - r.StrikerRestFrame) * 4f / 1000f;
                if (rolls > after)
                {
                    after = rolls;
                    rec = r;
                    from = state;
                }
            }
            // 0.3 s of rolling past the lift is plenty to see it: since top speed came down to
            // 4.8 m/s (6 October 2026) the longest of these rolls on 0.72 s after the striker stops,
            // and 0.75 s with touch-time contacts and 40 mm coins (22 October).
            Assume.That(after, Is.GreaterThan(ShotPlayer.LiftAfter + 0.3f), "one of the shots stops the striker while a coin rolls on");
            app.Board.ShowState(from);
            var player = new ShotPlayer(app.Board, null, app.Rig);
            bool done = false;
            app.StartCoroutine(player.Play(rec, 1f, app, () => done = true));
            float t = 0;
            while (!done && t < 30f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(done, Is.True, "the shot plays out");
            Assert.That(app.Board.Piece(Layout.Striker).gameObject.activeSelf, Is.False,
                "the spent striker is lifted off while the coins still roll: left on the board it read as a piece in play while the next player thought");
            app.GoHome();
        }

        static IEnumerator BootApp(System.Action<App> got)
        {
            yield return TestBoot.Main();
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static MeshRenderer RendererOf(Transform root, string name)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.gameObject.name == name) return r;
            Assert.Fail($"the table has a {name}");
            return null;
        }

        static uint LayersOf(Transform root, string name)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.gameObject.name == name) return r.renderingLayerMask;
            Assert.Fail($"the table has a {name}");
            return 0;
        }

        [UnityTest]
        public IEnumerator NoLightHangsOverTheBoardSoTheLacquerShowsNoHotspot()
        {
            App app = null;
            yield return BootApp(a => app = a);
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                Assert.That(light.type, Is.EqualTo(LightType.Directional),
                    $"{light.name} is a far light: a lamp over the board blew a white blot on the lacquer and the centre design");
            Assert.That(app.Board.Piece(Layout.Queen).GetComponent<MeshRenderer>().renderingLayerMask & Lighting.PieceLayer, Is.Not.EqualTo(0u), "the pieces catch the glint");
            Assert.That(LayersOf(app.Board.transform, "Surface") & Lighting.PieceLayer, Is.EqualTo(0u), "the surface does not: the glint is for the pieces' gloss");
            foreach (var (light, layers) in Lighting.Layered)
            {
                Assert.That(light, Is.Not.Null, "the key, the fill and the glint exist");
                Assert.That((uint)light.renderingLayerMask, Is.EqualTo(layers), $"{light.name} lights only its own layers");
            }
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator APieceDroppingIntoAPocketStaysOnTheBoardIfItIsPutBack()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var opening = new GameState(new GameConfig(Mode.Freestyle, 2));
            app.Board.ShowState(opening);
            app.StartCoroutine(app.Board.Drop(1, 0));
            yield return null;
            // A new game (or the server's state) arrives while the drop is still falling.
            app.Board.ShowState(opening);
            float t = 0;
            while (t < 0.6f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            var piece = app.Board.Piece(1);
            Assert.That(piece.gameObject.activeSelf, Is.True, "the drop gave up instead of hiding a coin that was put back");
            Assert.That(piece.localScale, Is.EqualTo(Vector3.one), "and the coin is its full size, upright");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator APocketedCoinSinksSolidAndSmallerAndThePocketBurstsAsItGoes()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var opening = new GameState(new GameConfig(Mode.Freestyle, 2));
            app.Board.ShowState(opening);
            var piece = app.Board.Piece(1);
            float burstScale = -1f;
            void OnBurst(Vector3 at, BurstKind kind) => burstScale = piece.gameObject.activeSelf ? piece.localScale.x : 0f;
            app.Board.Fx.Burst += OnBurst;
            app.StartCoroutine(app.Board.Pocket(1, 0, BurstKind.Coin));
            yield return null;
            yield return null;
            Assert.That(piece.gameObject.activeSelf, Is.True, "the coin is still there, sinking");
            Assert.That(piece.localScale.x, Is.InRange(0.6f, 1f), "it shrinks into the hole rather than fading at full size");
            float t = 0;
            while (burstScale < 0 && t < 1f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            app.Board.Fx.Burst -= OnBurst;
            Assert.That(burstScale, Is.GreaterThanOrEqualTo(0f), "the pocket bursts");
            Assert.That(burstScale, Is.LessThan(0.8f), $"only once the hole has all but swallowed the coin (it was at {burstScale:F2} of its size)");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator NoEffectIsLeftOnTheTableHalfASecondAfterTheShot()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var fx = app.Board.Fx;
            foreach (BurstKind kind in System.Enum.GetValues(typeof(BurstKind)))
                fx.PocketBurst(BoardView.PocketWorld(0), kind);
            fx.Puff(Vector3.zero, 1f);
            Assert.That(fx.ActiveEffects, Is.GreaterThan(0), "the bursts and the powder are drawn");
            float t = 0;
            while (t < 0.6f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(fx.ActiveEffects, Is.EqualTo(0), "every flash, spark and grain of powder is gone: left over, they read as dirt on the board");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator APocketedCoinFliesToTheScorersPanelAndIsCountedInOnLanding()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var cam = app.Rig.Camera;
            bool arrived = false;
            app.Board.FlyCoin(1, 0, new Vector2(cam.pixelWidth * 0.2f, cam.pixelHeight - 60f), cam, () => arrived = true);
            Assert.That(app.Board.transform.Find("FlyingCoin"), Is.Not.Null, "a copy of the coin takes off");
            float t = 0;
            while (t < 1f && !arrived)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(arrived, Is.True, "the panel hears the coin land within a second, to count it in");
            yield return null;
            Assert.That(app.Board.transform.Find("FlyingCoin"), Is.Null, "and the copy is gone once it has landed");
            app.GoHome();
        }
    }
}
