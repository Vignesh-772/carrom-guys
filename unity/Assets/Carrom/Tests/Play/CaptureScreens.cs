// Renders the real game to PNGs in build/screens: the home screen, a game
// starting, mid-game and the top-down view. It is how the look of the game
// is reviewed without a person at the editor, and the source of store
// screenshots. The 3D view and the UI are rendered to separate textures and
// composited here, so the result does not depend on the order Unity draws
// them in.
using System.Collections;
using System.IO;
using Carrom.Core;
using Carrom.Game;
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

        [UnityTest, Category("Capture")]
        public IEnumerator CaptureHomeAndAGame()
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

            float waited = 0;
            while (!app.Board.TexturesReady && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.TexturesReady, Is.True, "procedural textures finish painting within 120 s");
            yield return Wait(0.5f);
            yield return Save("01-home.png");

            var seats = new[]
            {
                new SeatInfo { Name = "Guddu (5)", Kind = SeatKind.Computer, Level = 5 },
                new SeatInfo { Name = "Chotu (3)", Kind = SeatKind.Computer, Level = 3 },
            };
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), seats);
            app.StartSession(session);
            yield return Wait(1.2f);
            yield return Save("02-lining-up.png");

            yield return WaitFor(() => session.State.ShotNumber >= 1, 30f);
            yield return Wait(0.4f);
            yield return Save("03-after-break.png");

            yield return WaitFor(() => session.State.ShotNumber >= 6, 90f);
            yield return Wait(1.5f);
            yield return Save("04-mid-game.png");

            app.Match.TopDown = true;
            yield return Wait(1.2f);
            yield return Save("05-top-down.png");

            app.Rig.Camera.targetTexture = null;
            app.Ui.Panel.targetTexture = null;
            app.GoHome();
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

        IEnumerator Save(string name)
        {
            // One ordinary frame, not WaitForEndOfFrame: in a batchmode editor
            // there is no game view to repaint and that yield never resumes.
            // The camera and panel render into their textures every frame anyway.
            yield return null;
            var world = Read(_world);
            var ui = Read(_ui);
            var a = world.GetPixels32();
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
            world.SetPixels32(a);
            File.WriteAllBytes(Path.Combine(OutDir, name), world.EncodeToPNG());
            Object.Destroy(world);
            Object.Destroy(ui);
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
