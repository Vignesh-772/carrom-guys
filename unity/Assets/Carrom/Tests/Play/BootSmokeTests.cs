// Play-mode smoke tests: the game boots itself from an empty scene, and two
// computers can play animated shots on the real table. These catch the
// things a compile check cannot — a missing shader, a null camera, a UI
// that never builds, a session that never animates.
using System.Collections;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class BootSmokeTests
    {
        static IEnumerator Boot()
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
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
    }
}
