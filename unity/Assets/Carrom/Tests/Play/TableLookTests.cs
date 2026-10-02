// The rules the table's look depends on: the framing contract, cosmetics
// that always resolve to a look, and markings painted where the physics
// says they are.
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Carrom.Core;
using Carrom.Game.Art;
using Carrom.Game.Play;
using NUnit.Framework;
using UnityEngine;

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
        public void EveryThemePaintsItsOwnCentreDesignInItsOwnColours()
        {
            const int size = 512;
            foreach (var theme in BoardThemes.All)
            {
                var px = ProceduralTextures.BoardSurface(size, theme, null);
                int accent = 0, second = 0, total = 0;
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float mx = ((x + 0.5f) / size - 0.5f) * 740f, my = ((y + 0.5f) / size - 0.5f) * 740f;
                    float r = Mathf.Sqrt(mx * mx + my * my);
                    if (r < 24f || r > 72f) continue;
                    total++;
                    var c = px.Data[y * size + x];
                    if (Near(c, theme.Accent)) accent++;
                    if (Near(c, theme.Accent2)) second++;
                }
                Assert.That(accent + second, Is.GreaterThan(total / 10), $"{theme.Id}: its centre design ({theme.Motif}) is painted in its accents");
                if (theme.Motif != Motif.Rosette)
                    Assert.That(second, Is.GreaterThan(total / 50), $"{theme.Id}: the {theme.Motif} uses the theme's second accent");
            }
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
    }
}
