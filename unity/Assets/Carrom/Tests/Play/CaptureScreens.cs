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
            while (!app.Board.TexturesReady && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.TexturesReady, Is.True, "painted textures arrive within 120 s");
        }

        void Release(App app)
        {
            app.Rig.Camera.targetTexture = null;
            app.Ui.Panel.targetTexture = null;
            app.GoHome();
        }

        [UnityTest, Category("Capture")]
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

            yield return WaitFor(() => session.State.ShotNumber >= 6, 90f);
            yield return Wait(1.5f);
            yield return Save("04-mid-game.png");
            Release(app);
        }

        [UnityTest, Category("Capture")]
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
            foreach (var (board, skin, file) in gallery)
            {
                app.Board.ApplyTheme(board);
                app.Board.SetStrikerSkin(skin);
                app.Board.ShowStriker(Layout.StrikerPosition(0, 0), true);
                yield return WaitForTextures(app);
                yield return Wait(0.4f);
                yield return Save(file, withUi: false);
            }
            app.Board.ApplyTheme("board.classic");
            app.Board.SetStrikerSkin("striker.classic");
            yield return WaitForTextures(app);
            Release(app);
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
