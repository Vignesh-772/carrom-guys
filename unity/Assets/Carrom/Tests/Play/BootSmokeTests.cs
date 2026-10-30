// Play-mode smoke tests: the game boots itself from an empty scene, and two
// computers can play animated shots on the real table. These catch the
// things a compile check cannot — a missing shader, a null camera, a UI
// that never builds, a session that never animates.
//
// And the launch itself (owner, items 10 and 11): the branded loading view
// is the first thing drawn, nothing on screen is ever white while the game
// builds behind it, and the home screen shows only once it is ready, or
// once the timeout says to stop waiting.
using System.Collections;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class BootSmokeTests
    {
        static IEnumerator Boot()
        {
            yield return TestBoot.Main();
        }

        float _timeout;

        [SetUp]
        public void KeepTheLaunchSettings() => _timeout = App.RevealTimeoutSeconds;

        [TearDown]
        public void PutTheLaunchSettingsBack()
        {
            App.RevealTimeoutSeconds = _timeout;
            App.HoldReveal = null;
        }

        [UnityTest]
        public IEnumerator TheGameBootsToTheHomeScreenWithTheOpeningOnTheBoard()
        {
            yield return Boot();
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "Boot must create the App in whatever scene loads");
            Assert.That(app.Board.Piece(Layout.Queen).gameObject.activeSelf, Is.True, "the queen sits in the centre on the home screen");
            Assert.That(app.Board.Piece(Layout.Striker).gameObject.activeSelf, Is.False, "no striker until someone is to shoot");
            Assert.That(app.Rig.Camera, Is.Not.Null, "the camera rig has a camera");
        }

        [UnityTest]
        public IEnumerator TheLoadingViewIsTheFirstFrameAndNothingIsEverWhiteUntilHome()
        {
            var before = App.Instance;
            SceneManager.LoadScene("Main");
            App app = null;
            bool homeSeenUnderCover = false;
            float waited = 0f;
            while (waited < 60f)
            {
                yield return null;
                waited += Time.unscaledDeltaTime;
                var now = App.Instance;
                if (now == null || now == before) continue;
                app = now;
                if (app.Ready) break;
                Assert.That(app.Loading, Is.Not.Null, "the loading view stays up until the launch is over");
                Assert.That(app.Loading.Shown, Is.True, "the loading view is on the panel the whole launch");
                Assert.That(app.Loading.View.style.backgroundColor.value, Is.EqualTo(LoadingScreen.Colour),
                    "the loading view is the launch colour, as the splash before it, never white");
                var cam = Camera.main;
                Assert.That(cam, Is.Not.Null, "a camera from the first frame");
                Assert.That(cam.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor), "the camera clears to a colour, not the scene's sky");
                Assert.That(IsWhite(cam.backgroundColor), Is.False, "the camera never clears to white");
                if (app.Board != null) AssertNothingWhite(app.Board);
                if (app.OnHome) homeSeenUnderCover = true;
            }
            Assert.That(app, Is.Not.Null, "Boot creates the App when the scene loads");
            Assert.That(app.Ready, Is.True, "the launch is over within 60 s");
            Assert.That(app.LoadingOnFirstFrame, Is.True, "the first frame shows the loading view, with nothing of the table built yet");
            Assert.That(homeSeenUnderCover, Is.True, "the home screen is built and drawn under the loading view before it is revealed");
            Assert.That(app.Loading, Is.Null, "the loading view is gone once the launch is over");
            Assert.That(app.Ui.Root.Q(LoadingScreen.ViewName), Is.Null, "and nothing of it is left on the panel");
            Assert.That(app.OnHome, Is.True, "the launch ends on the home screen");
            AssertNothingWhite(app.Board);
        }

        [UnityTest]
        public IEnumerator TheHomeScreenIsRevealedOnceReadyNotBefore()
        {
            yield return Boot();
            var app = App.Instance;
            Assert.That(app.Ready, Is.True, "the launch finishes");
            Assert.That(app.RevealTimedOut || app.Board.ArenaPainted, Is.True,
                "the home screen is revealed once the table's launch paint is in, unless the timeout let it through");
            Assert.That(app.Board.Built, Is.True, "the table is fully built before the home screen shows");
        }

        [UnityTest]
        public IEnumerator ALaunchThatNeverGetsReadyIsRevealedByTheTimeout()
        {
            App.RevealTimeoutSeconds = 1f;
            App.HoldReveal = () => true;
            float started = Time.realtimeSinceStartup;
            yield return TestBoot.Main(timeoutSeconds: 60f);
            var app = App.Instance;
            Assert.That(app.Ready, Is.True, "a launch whose paint never comes still ends: the loading view can never hang");
            Assert.That(app.RevealTimedOut, Is.True, "it was the timeout that revealed it");
            Assert.That(Time.realtimeSinceStartup - started, Is.GreaterThanOrEqualTo(1f), "and not before the timeout");
            Assert.That(app.OnHome, Is.True, "on the home screen");
        }

        [UnityTest]
        public IEnumerator TwoComputersPlayAnimatedShots()
        {
            yield return Boot();
            var app = Object.FindAnyObjectByType<App>();
            var seats = new[]
            {
                new SeatInfo { Name = "A", Kind = SeatKind.Computer, Level = 5 },
                new SeatInfo { Name = "B", Kind = SeatKind.Computer, Level = 3 },
            };
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), seats);
            app.StartSession(session);
            float waited = 0;
            while (session.State.ShotNumber < 3 && waited < 90f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(session.State.ShotNumber, Is.GreaterThanOrEqualTo(3), "three shots should be planned, played and animated within 90 s");
            app.GoHome();
        }

        static bool IsWhite(Color c) => c.a > 0.05f && c.r > 0.97f && c.g > 0.97f && c.b > 0.97f;

        /// <summary>
        /// No part of the table shows plain white while its paint is on the way: an untextured
        /// unlit part is its theme's colour, or hidden (the caps). Lit pieces keep their near-final colours.
        /// </summary>
        static void AssertNothingWhite(BoardView board)
        {
            foreach (var r in board.GetComponentsInChildren<Renderer>(includeInactive: false))
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_BaseColor")) continue;
                    if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) continue;
                    Assert.That(IsWhite(m.GetColor("_BaseColor")), Is.False,
                        $"'{r.name}' is drawn plain white while its paint is on the way (a white frame round a slow phone's board)");
                }
            }
        }
    }
}
