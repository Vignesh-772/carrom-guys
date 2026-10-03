// Play-mode smoke tests for progression on the real table: the services are
// installed before the first scene, a Journey stage started through
// App.StartStage animates on the board and is cleared by its own solution,
// and a career match starts against the round's opponent. These catch what
// the EditMode tests cannot: the mirrored stage state going through the
// renderer, the HUD and the result screen.
using System.Collections;
using System.IO;
using System.Linq;
using Carrom.Game;
using Carrom.Game.Career;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class ProgressionSmokeTests
    {
        // The services installed at start-up keep the developer's own progress and talk to
        // their server. These tests swap in services over a scratch directory and a server
        // that is never reached, so nothing a test plays is saved over that progress or
        // sent to an account; the start-up ones come back afterwards.
        string _dir;
        bool _installedAtStart;

        [OneTimeSetUp]
        public void UseScratchServices()
        {
            _installedAtStart = Progress.Service is ProgressionService && CareerMode.Service is CareerService && App.StartStage != null;
            _dir = Path.Combine(Application.temporaryCachePath, "progression-smoke-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            ProgressionBoot.Install(ProgressApi.Unreachable, _dir);
        }

        [OneTimeTearDown]
        public void PutTheStartUpServicesBack()
        {
            ProgressionBoot.Install(ProgressApi.Shared, Application.persistentDataPath);
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        static IEnumerator Boot()
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator TheServicesAreInstalledBeforeTheFirstScene()
        {
            yield return Boot();
            Assert.That(_installedAtStart, Is.True, "the real progression and career services and App.StartStage are installed at start-up");
            Assert.That(Progress.Service, Is.InstanceOf<ProgressionService>(), "the real progression service is installed at start-up");
            Assert.That(CareerMode.Service, Is.InstanceOf<CareerService>(), "the real career service is installed at start-up");
            Assert.That(App.StartStage, Is.Not.Null, "App can start a Journey stage");
            Assert.That(Progress.Service.Chapters.Count, Is.GreaterThan(0), "the Journey's chapters are loaded");
            Assert.That(CareerMode.Service.Tiers.Count, Is.GreaterThan(0), "the career's tiers are loaded");
        }

        [UnityTest]
        public IEnumerator AJourneyStageAnimatesOnTheTableAndItsSolutionClearsIt()
        {
            yield return Boot();
            var app = Object.FindAnyObjectByType<App>();
            App.StartStage(app, "1-1");
            var session = app.Match.Session as IChallengeSession;
            Assert.That(session, Is.Not.Null, "App.StartStage puts a challenge session on the table");
            Assert.That(session.StageId, Is.EqualTo("1-1"), "for the stage asked for");
            GameOverInfo ended = null;
            session.Ended += i => ended = i;

            var stage = GameData.FromResources().Journey.Stage("1-1");
            foreach (var shot in stage.Solution)
            {
                int before = session.ShotsUsed;
                session.SubmitShot(shot);
                Assert.That(session.ShotsUsed, Is.EqualTo(before + 1), "each strike of the solution is played");
                // Let the table animate it before the next.
                for (int f = 0; f < 30; f++) yield return null;
            }
            Assert.That(ended, Is.Not.Null, "the solution clears the stage");
            Assert.That(ended.Stars, Is.EqualTo(3), "with three stars, as journey.json's solution is the three-star line");
            // The animation finishes and the result shows, with nothing logged as an error.
            for (float t = 0; t < 4f; t += Time.unscaledDeltaTime) yield return null;
            var cleared = Progress.Service.Chapters[0].Stages[0];
            Assert.That(cleared.Stars, Is.GreaterThan(0), "the stage's stars are on the map at once");
            var service = (ProgressionService)Progress.Service;
            Assert.That(service.Pending.Any(q => q.Type == ReportType.Stage && q.StageId == "1-1"), Is.True,
                "the stage's report waits in the scratch queue: no server was reached");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator ACareerMatchStartsAgainstTheRoundsOpponent()
        {
            yield return Boot();
            var app = Object.FindAnyObjectByType<App>();
            CareerMode.Service.Play("street-1");
            var session = app.Match.Session as ICareerSession;
            Assert.That(session, Is.Not.Null, "Play puts a career session on the table");
            Assert.That(session.EventId, Is.EqualTo("street-1"), "for the event asked for");
            Assert.That(session.Seats[1].Kind, Is.EqualTo(SeatKind.Computer), "against the computer");
            Assert.That(session.Seats[1].CharacterId, Is.EqualTo("tea_stall_sekar"), "playing the round's opponent");
            for (int i = 0; i < 10; i++) yield return null;
            app.GoHome();
        }
    }
}
