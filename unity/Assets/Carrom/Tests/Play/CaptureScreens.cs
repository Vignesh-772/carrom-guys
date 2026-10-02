// Renders the real game to PNGs in build/screens: the home screen, aiming,
// a game after the break and in the middle, a coin going in with its burst,
// and a gallery of board themes and strikers. It is how the look of the game
// is reviewed without a person at the editor, and the source of store
// screenshots. The 3D view and the UI are rendered to separate textures and
// composited here, so the result does not depend on the order Unity draws
// them in. The phone's quality level (Mobile pipeline asset) is used, so the
// captures show what a device renders, not the editor's PC settings.
using System.Collections;
using System.IO;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Effects;
using Carrom.Game.Play;
using Carrom.Game.Services;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class CaptureScreens
    {
        const int Width = 1080, Height = 2400; // a 20:9 phone

        static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/screens"));

        RenderTexture _world, _ui;
        int _quality;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _quality = QualitySettings.GetQualityLevel();
            int mobile = System.Array.IndexOf(QualitySettings.names, "Mobile");
            if (mobile >= 0) QualitySettings.SetQualityLevel(mobile, true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            QualitySettings.SetQualityLevel(_quality, true);
            if (_world != null) _world.Release();
            if (_ui != null) _ui.Release();
            yield return null;
        }

        IEnumerator Boot(System.Action<App> got)
        {
            Directory.CreateDirectory(OutDir);
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");

            _world = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _ui = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            app.Rig.Camera.targetTexture = _world;
            app.Ui.Panel.targetTexture = _ui;
            app.Ui.Panel.clearColor = true;
            app.Ui.Panel.colorClearValue = new Color(0, 0, 0, 0);
            yield return WaitForTextures(app);
            got(app);
        }

        static IEnumerator WaitForTextures(App app)
        {
            float waited = 0;
            // Generous: the painter runs on one low-priority thread, and a busy build
            // machine can slow it tenfold.
            while (!app.Board.TexturesReady && waited < 600f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.TexturesReady, Is.True, "painted textures arrive within 600 s");
        }

        void Release(App app)
        {
            app.Rig.Camera.targetTexture = null;
            app.Ui.Panel.targetTexture = null;
            app.GoHome();
        }

        [UnityTest, Category("Capture"), Timeout(1800000)]
        public IEnumerator CaptureHomeAndAGame()
        {
            App app = null;
            yield return Boot(a => app = a);
            yield return Wait(0.5f);
            yield return Save("01-home.png");

            var seats = new[]
            {
                new SeatInfo { Name = "Guddu (5)", Kind = SeatKind.Computer, Level = 5 },
                new SeatInfo { Name = "Chotu (3)", Kind = SeatKind.Computer, Level = 3 },
            };
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), seats);
            bool burst = false;
            float burstAt = 0;
            void OnBurst(Vector3 at, BurstKind kind)
            {
                if (burst) return;
                burst = true;
                burstAt = Time.unscaledTime;
            }
            app.Board.Fx.Burst += OnBurst;
            app.StartSession(session);

            yield return WaitFor(() => session.State.ShotNumber >= 1, 30f);
            yield return Wait(0.4f);
            yield return Save("03-after-break.png");

            // The first coin to go in, caught while its burst is at its brightest.
            yield return WaitFor(() => burst, 120f);
            if (burst)
            {
                yield return WaitFor(() => Time.unscaledTime - burstAt > 0.06f, 1f);
                yield return Save("05-pocketing.png");
            }
            app.Board.Fx.Burst -= OnBurst;

            // Mid-game: a few shots in, pieces at rest, the game still on (a strong
            // computer can clear the board in one long turn, so not much later).
            yield return WaitFor(() => session.State.ShotNumber >= 3 || session.State.Status.Over, 90f);
            yield return Wait(1.6f);
            yield return Save("04-mid-game.png");
            Release(app);
        }

        [UnityTest, Category("Capture"), Timeout(1800000)]
        public IEnumerator CaptureAimingAndThemes()
        {
            App app = null;
            yield return Boot(a => app = a);

            // Aiming: a person to move, the striker on the baseline, a pull drawn back from it.
            var seats = new[]
            {
                new SeatInfo { Name = "You", Kind = SeatKind.Local },
                new SeatInfo { Name = "Chotu (3)", Kind = SeatKind.Computer, Level = 3 },
            };
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), seats);
            app.StartSession(session);
            yield return WaitFor(() => app.Match.Aim.Enabled, 10f);
            yield return Wait(0.6f);
            var cam = app.Rig.Camera;
            var striker = BoardView.ToWorld(Layout.StrikerPosition(0, app.Match.Aim.Place));
            var target = BoardView.ToWorld(Layout.HexToBoard(1, 0));
            var dir = (target - striker).normalized;
            app.Match.Aim.PointerDown(cam.WorldToScreenPoint(striker - dir * 0.06f));
            app.Match.Aim.PointerMove(cam.WorldToScreenPoint(striker - dir * 0.075f));
            yield return Wait(0.5f);
            yield return Save("02-aiming.png");
            app.GoHome();
            yield return Wait(0.3f);

            // The board-theme gallery, on the opening position with a striker on the baseline.
            var gallery = new[]
            {
                ("board.classic", "striker.classic", "06-theme-classic.png"),
                ("board.chennai", "striker.district", "07-theme-chennai.png"),
                ("board.goa", "striker.sapphire", "08-theme-goa.png"),
                ("board.india", "striker.national", "09-theme-india-national.png"),
                ("board.ebony", "striker.gold", "10-theme-ebony-gold.png"),
            };
            app.Board.ShowState(Showcase());
            foreach (var (board, skin, file) in gallery)
            {
                app.Board.ApplyTheme(board);
                app.Board.SetStrikerSkin(skin);
                app.Board.ShowStriker(Layout.StrikerPosition(0, 0), true);
                yield return WaitForTextures(app);
                yield return Wait(0.4f);
                yield return Save(file, withUi: false);
            }
            // Every striker skin side by side on the classic board.
            app.Board.ApplyTheme("board.classic");
            var empty = new GameState(new GameConfig(Mode.Freestyle, 2));
            for (int id = 1; id < Layout.BodyCount; id++) empty.Pieces[id] = new Piece { OnBoard = false };
            app.Board.ShowState(empty);
            app.Board.HideStrikerHalo();
            var clones = new System.Collections.Generic.List<GameObject>();
            var skins = Carrom.Game.Art.Skins.Strikers;
            for (int i = 0; i < skins.Count; i++)
            {
                app.Board.SetStrikerSkin(skins[i].Id);
                app.Board.Place(Layout.Striker, 0, 0, true);
                yield return WaitForTextures(app);
                var piece = app.Board.Piece(Layout.Striker).gameObject;
                var clone = Object.Instantiate(piece, piece.transform.parent);
                var r = clone.GetComponent<MeshRenderer>();
                r.sharedMaterial = new Material(r.sharedMaterial);
                int col = i % 4, row = i / 4;
                clone.transform.localPosition = BoardView.ToWorld(Fixed.Mm(-195 + col * 130), Fixed.Mm(205 - row * 130));
                clones.Add(clone);
            }
            app.Board.Place(Layout.Striker, 0, 0, false);
            yield return Wait(0.3f);
            yield return Save("11-strikers.png", withUi: false);
            foreach (var c in clones) Object.Destroy(c);

            app.Board.SetStrikerSkin("striker.classic");
            yield return WaitForTextures(app);

            // The framing contract on other screen shapes: a short 16:9 phone and a 4:3 tablet.
            app.Board.ShowState(Showcase());
            app.Board.ShowStriker(Layout.StrikerPosition(0, 0), true);
            foreach (var (w, h, file) in new[] { (1080, 1920, "12-framing-16x9.png"), (1536, 2048, "13-framing-tablet.png") })
            {
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                app.Rig.Camera.targetTexture = rt;
                yield return Wait(0.3f);
                var tex = Read(rt);
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++) px[i].a = 255;
                tex.SetPixels32(px);
                File.WriteAllBytes(Path.Combine(OutDir, file), tex.EncodeToPNG());
                Object.Destroy(tex);
                app.Rig.Camera.targetTexture = _world;
                rt.Release();
            }

            // The Low tier: no post-processing or real-time shadows, the contact
            // shadows standing in. It must still look finished.
            var quality = Settings.Quality;
            Settings.Quality = Quality.Low;
            yield return Wait(1.5f);
            yield return Save("14-quality-low.png", withUi: false);
            Settings.Quality = quality;
            yield return Wait(1.2f);
            Release(app);
        }

        /// <summary>A game some way in, with the centre clear, so each theme's centre design shows.</summary>
        static GameState Showcase()
        {
            var state = new GameState(new GameConfig(Mode.Freestyle, 2));
            var whites = new[] { (-150, 120), (210, -60), (-60, -175), (95, 232), (-262, -40), (168, 138), (285, -268) };
            var blacks = new[] { (-120, -95), (60, -122), (250, 222), (-210, 232), (128, 40), (-28, 152) };
            int w = 0, b = 0;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                (int x, int y)? at = null;
                switch (Layout.KindOf(id))
                {
                    case Kind.White: if (w < whites.Length) at = whites[w++]; break;
                    case Kind.Black: if (b < blacks.Length) at = blacks[b++]; break;
                    case Kind.Queen: at = (-98, 58); break;
                }
                state.Pieces[id] = at.HasValue
                    ? new Piece { X = Fixed.Mm(at.Value.x), Y = Fixed.Mm(at.Value.y), OnBoard = true }
                    : new Piece { OnBoard = false };
            }
            return state;
        }

        static IEnumerator Wait(float seconds)
        {
            float t = 0;
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float timeout)
        {
            float t = 0;
            while (!condition() && t < timeout)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        IEnumerator Save(string name, bool withUi = true)
        {
            // One ordinary frame, not WaitForEndOfFrame: in a batchmode editor
            // there is no game view to repaint and that yield never resumes.
            // The camera and panel render into their textures every frame anyway.
            yield return null;
            var world = Read(_world);
            var a = world.GetPixels32();
            if (withUi)
            {
                var ui = Read(_ui);
                var b = ui.GetPixels32();
                for (int i = 0; i < a.Length; i++)
                {
                    float alpha = b[i].a / 255f;
                    a[i] = new Color32(
                        (byte)(a[i].r + (b[i].r - a[i].r) * alpha),
                        (byte)(a[i].g + (b[i].g - a[i].g) * alpha),
                        (byte)(a[i].b + (b[i].b - a[i].b) * alpha),
                        255);
                }
                Object.Destroy(ui);
            }
            else
            {
                for (int i = 0; i < a.Length; i++) a[i].a = 255;
            }
            world.SetPixels32(a);
            File.WriteAllBytes(Path.Combine(OutDir, name), world.EncodeToPNG());
            Object.Destroy(world);
        }

        static Texture2D Read(RenderTexture rt)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            return tex;
        }
    }
}
