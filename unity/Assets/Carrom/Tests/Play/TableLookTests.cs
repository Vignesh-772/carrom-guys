// The rules the table's look depends on: the framing contract, cosmetics
// that always resolve to a look, markings painted where the physics says
// they are, themes that look like themselves, light kept off the lacquer,
// and effects that clean up after themselves.
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Art;
using Carrom.Game.Effects;
using Carrom.Game.Play;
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
            Assert.That(ebony.BrassRim && ebony.BrassBand && ebony.CornerInlay, Is.True, "Ebony Gold has its gold: brass rims, bead and corner bosses");
        }

        static int Distance(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

        [Test]
        public void TheFrameStainBringsTheScanToTheThemesColour()
        {
            var mean = new Vector3(0.1151f, 0.0256f, 0.0094f);
            var target = new Color32(0x7A, 0x3E, 0x26, 255);
            var tint = BoardView.Stain(target, mean).linear;
            var got = new Color(mean.x * tint.r, mean.y * tint.g, mean.z * tint.b).gamma;
            var want = (Color)target;
            Assert.That(Mathf.Abs(got.r - want.r) + Mathf.Abs(got.g - want.g) + Mathf.Abs(got.b - want.b), Is.LessThan(0.01f),
                $"the stained scan averages the theme's frame colour (got {got}, want {want})");
        }

        static IEnumerator BootApp(System.Action<App> got)
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static uint LayersOf(Transform root, string name)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.gameObject.name == name) return r.renderingLayerMask;
            Assert.Fail($"the table has a {name}");
            return 0;
        }

        [UnityTest]
        public IEnumerator TheLampLightsTheTableAndThePiecesButNeverTheLacquer()
        {
            App app = null;
            yield return BootApp(a => app = a);
            var board = app.Board.transform;
            uint lamp = Lighting.TableLayer | Lighting.PieceLayer;
            Assert.That(LayersOf(board, "Surface") & lamp, Is.EqualTo(0u), "the board's lacquer is out of the lamp's layers: its reflection blotted out the centre design");
            Assert.That(LayersOf(board, "Frame") & lamp, Is.EqualTo(0u), "so are the rails: the lamp glared along their inner slopes");
            Assert.That(LayersOf(board, "Table") & Lighting.TableLayer, Is.Not.EqualTo(0u), "the table is in the lamp's pool");
            Assert.That(app.Board.Piece(Layout.Queen).GetComponent<MeshRenderer>().renderingLayerMask & Lighting.PieceLayer, Is.Not.EqualTo(0u), "the pieces catch the glint");
            foreach (var (light, layers) in Lighting.Layered)
            {
                Assert.That(light, Is.Not.Null, "the lamp and the glint exist");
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
