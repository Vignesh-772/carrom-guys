// What the table costs to draw when the player cannot see it move: nothing at
// all under an opaque page, and every second frame while nothing moves.
using System.Collections;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class RenderCostTests
    {
        static IEnumerator Boot(System.Action<App> got)
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static IEnumerator Until(System.Func<bool> done, float seconds)
        {
            float t = 0;
            while (!done() && t < seconds)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        static LocalSession PassAndPlay() =>
            new LocalSession(new GameConfig(Mode.Freestyle, 2), new[]
            {
                new SeatInfo { Name = "A", Kind = SeatKind.Local },
                new SeatInfo { Name = "B", Kind = SeatKind.Local },
            });

        [UnityTest]
        public IEnumerator AFullScreenPageLeavesTheTableCameraDrawingNothing()
        {
            App app = null;
            yield return Boot(a => app = a);
            var cam = app.Rig.Camera;
            yield return Until(() => app.Ui.TableCovered, 3f);
            Assert.That(app.Ui.TableCovered, Is.True, "the lobby stands on an opaque wall that spans the screen");
            Assert.That(cam.cullingMask, Is.EqualTo(0),
                "behind it the camera culls everything: the table was drawn in full (shadows, HDR, MSAA, bloom) under menus that hid every pixel of it");
            Assert.That(cam.allowHDR || cam.allowMSAA, Is.False, "and renders straight to the screen, with no HDR or MSAA target to fill and resolve");

            // A match: the HUD is not opaque, and the table is drawn again before the frame is.
            app.StartSession(PassAndPlay());
            Assert.That(app.Ui.TableCovered, Is.False, "the lobby went: nothing covers the table any more");
            Assert.That(cam.cullingMask, Is.Not.EqualTo(0), "the table is drawn on the very frame the match opens, never a frame of nothing");

            // A page over the match covers it again, once it is fully shown.
            var page = Page.Build("Covered", () => { });
            app.Ui.Show(page.Screen);
            yield return Until(() => app.Ui.TableCovered, 3f);
            Assert.That(cam.cullingMask, Is.EqualTo(0), "every page stands on the same wall");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator APageHalfFadedOrSlidAsideLeavesTheTableDrawn()
        {
            App app = null;
            yield return Boot(a => app = a);
            app.StartSession(PassAndPlay());
            yield return null;
            // A screen standing on the wall, held where an entrance passes through.
            var screen = new UnityEngine.UIElements.VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            screen.Add(HomeScreen.Backdrop());
            screen.style.opacity = 0.5f;
            app.Ui.Show(screen);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(app.Ui.TableCovered, Is.False, "half faded in, the table shows through it and is still drawn");
            screen.style.opacity = 1f;
            screen.style.translate = new UnityEngine.UIElements.Translate(0, 400);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(app.Ui.TableCovered, Is.False, "slid part way up, the table shows above it and is still drawn");
            screen.style.translate = new UnityEngine.UIElements.Translate(0, 0);
            yield return Until(() => app.Ui.TableCovered, 3f);
            Assert.That(app.Ui.TableCovered, Is.True, "fully in, it hides the table, and the table is not drawn");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AnIdleTableRendersEverySecondFrame()
        {
            var countdown = MatchController.CountdownSeconds;
            FramePace.InEditor = true;
            try
            {
                App app = null;
                yield return Boot(a => app = a);
                var c = ClientConfig.Current;
                Assume.That(c.TargetFrameRate, Is.EqualTo(2 * c.IdleFrameRate), "the shipped rates: 60 while moving, 30 idle");
                MatchController.CountdownSeconds = 0f;
                app.StartSession(PassAndPlay());
                // The opening settles: the HUD's entrance, the striker set on its line.
                yield return Until(() => !FramePace.Busy, 5f);
                yield return null;
                yield return null;
                Assert.That(FramePace.Busy, Is.False, "between shots, with no finger down, nothing on the table moves");
                Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(2),
                    "so only every second update is drawn: a full-rate idle table heated old phones until they throttled");

                FramePace.PointerDown();
                yield return null;
                Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(1), "a finger on the screen (aiming) is drawn at the full rate at once");
                FramePace.PointerUp();

                yield return Until(() => !FramePace.Busy, 3f);
                yield return null;
                Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(2), "idle again once the finger lifts and nothing moves");
                app.Board.Fx.PocketBurst(BoardView.PocketWorld(0), Carrom.Game.Effects.BurstKind.Coin);
                // The effect reports itself in its Update and the pace is set after it.
                yield return null;
                yield return null;
                Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(1), "a burst on the table is drawn at the full rate");
                app.GoHome();
            }
            finally
            {
                MatchController.CountdownSeconds = countdown;
                FramePace.InEditor = false;
                OnDemandRendering.renderFrameInterval = 1;
            }
        }
    }
}
