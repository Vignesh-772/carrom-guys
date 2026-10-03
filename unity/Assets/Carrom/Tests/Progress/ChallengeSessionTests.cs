// A Journey stage as a session: replaying a stage's own solution from
// journey.json through the session the table plays must win it, with the
// stars the core (and so the server) gives, and hand exactly those strikes to
// the progression service. Every strike must also replay on the table's
// match state, which is how the renderer draws it.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class ChallengeSessionTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        static GameData Data => GameData.FromResources();

        [Test]
        public void EveryStageIsWonByReplayingItsSolutionAndReportsItsStars()
        {
            int stages = 0;
            foreach (var stage in Data.Journey.AllStages())
            {
                var expected = Challenge.Replay(stage, stage.Solution).Status;
                Assert.That(expected.Phase, Is.EqualTo(ChallengePhase.Won), $"{stage.Id}: journey.json's solution must win it in the core");

                var progress = new RecordingProgression();
                var session = new ChallengeSession(stage, progress, "Tester");
                var resolved = new List<ResolvedShot>();
                var turns = new List<int>();
                GameOverInfo ended = null;
                session.ShotResolved += resolved.Add;
                session.TurnStarted += (p, ms) => turns.Add(p);
                session.Ended += i =>
                {
                    Assert.That(ended, Is.Null, $"{stage.Id}: Ended is raised once");
                    ended = i;
                };

                Assert.That(session.Brief, Is.EqualTo(stage.Brief), $"{stage.Id}: the brief");
                Assert.That(session.ShotsAllowed, Is.EqualTo(stage.Shots), $"{stage.Id}: the strike limit");
                Assert.That(session.StarThresholds, Is.EqualTo(stage.Stars), $"{stage.Id}: the star thresholds");
                Assert.That(session.Seats.Length, Is.EqualTo(1), $"{stage.Id}: a stage is played alone");
                session.Tick(0);
                Assert.That(turns, Is.EqualTo(new[] { 0 }), $"{stage.Id}: the player is to move at once");

                foreach (var shot in stage.Solution) session.SubmitShot(shot);

                Assert.That(ended, Is.Not.Null, $"{stage.Id}: the solution ends the stage");
                Assert.That(ended.StageId, Is.EqualTo(stage.Id), $"{stage.Id}: the result names the stage");
                Assert.That(ended.Stars, Is.EqualTo(expected.Stars), $"{stage.Id}: the result has the core's stars");
                Assert.That(ended.Winners, Is.EqualTo(new[] { 0 }), $"{stage.Id}: a cleared stage is a win");
                Assert.That(session.ShotsUsed, Is.EqualTo(stage.Solution.Count), $"{stage.Id}: every strike is counted");
                Assert.That(progress.Stages.Count, Is.EqualTo(1), $"{stage.Id}: the win is reported once");
                Assert.That(progress.Stages[0].StageId, Is.EqualTo(stage.Id), $"{stage.Id}: the report names the stage");
                Assert.That(progress.Stages[0].Stars, Is.EqualTo(expected.Stars), $"{stage.Id}: the report carries the stars");
                Assert.That(progress.Stages[0].Shots, Is.EqualTo(stage.Solution), $"{stage.Id}: the report carries the exact strikes");

                Assert.That(resolved.Count, Is.EqualTo(stage.Solution.Count), $"{stage.Id}: one resolved shot per strike");
                foreach (var r in resolved)
                {
                    Assert.That(r.RulesFree, Is.True, $"{stage.Id}: stage shots are not match-rules shots");
                    Assert.That(r.Before.Turn, Is.EqualTo(0), $"{stage.Id}: struck from seat 0");
                    var replay = r.Before.Clone();
                    Assert.DoesNotThrow(() => Rules.ApplyShot(replay, r.Shot),
                        $"{stage.Id}: the table replays each strike from Before to draw it");
                }
                Assert.That(session.State.Status.Over, Is.True, $"{stage.Id}: the table's state ends with the stage");
                stages++;
            }
            Assert.That(stages, Is.GreaterThan(0), "journey.json has stages");
        }

        [Test]
        public void TheGoalProgressReadsForTheHud()
        {
            var stage = Data.Journey.Stage("1-1");
            var session = new ChallengeSession(stage, new RecordingProgression(), "Tester");
            Assert.That(session.ProgressText, Is.EqualTo("0 / 1 white"), "1-1 asks for its one white");
            foreach (var shot in stage.Solution) session.SubmitShot(shot);
            Assert.That(session.ProgressText, Is.EqualTo("1 / 1 white"), "and counts it once potted");
        }

        [Test]
        public void RunningOutOfStrikesFailsTheStageWithoutAReport()
        {
            var stage = Data.Journey.Stage("1-1");
            var progress = new RecordingProgression();
            var session = new ChallengeSession(stage, progress, "Tester");
            GameOverInfo ended = null;
            session.Ended += i => ended = i;
            var tap = new ShotInput { Place = 0, DirX = 0, DirY = 1000, Power = 1 };
            for (int i = 0; i < stage.Shots; i++)
            {
                Assert.That(ended, Is.Null, "the stage goes on while strikes remain");
                session.SubmitShot(tap);
            }
            Assert.That(ended, Is.Not.Null, "the last strike ends the stage");
            Assert.That(ended.Stars, Is.EqualTo(0), "a failed stage has no stars");
            Assert.That(ended.StageId, Is.EqualTo("1-1"), "and still names the stage, for Retry");
            Assert.That(ended.Reason, Is.EqualTo("out_of_shots"), "and says why");
            Assert.That(ended.Winners, Is.Empty, "a failed stage has no winner");
            Assert.That(progress.Stages, Is.Empty, "nothing is reported for a failed stage");
            session.SubmitShot(tap);
            Assert.That(session.ShotsUsed, Is.EqualTo(stage.Shots), "a strike after the end is ignored");
        }

        [Test]
        public void AWonStageReachesTheProgressionMapAtOnce()
        {
            using var dir = new TempDir();
            var progress = new ProgressionService(Data, new FakeServer { Online = false }.Api, dir.Path, () => Now);
            try
            {
                var stage = Data.Journey.Stage("1-1");
                GameOverInfo ended = null;
                var session = new ChallengeSession(stage, progress, "Tester");
                session.Ended += i =>
                {
                    ended = i;
                    Assert.That(progress.Chapters[0].Stages[0].Stars, Is.EqualTo(i.Stars),
                        "the map already holds the stars when the result is shown");
                };
                foreach (var shot in stage.Solution) session.SubmitShot(shot);
                Assert.That(ended?.Stars, Is.GreaterThan(0), "the stage was won");
                Assert.That(progress.Pending.Single().Type, Is.EqualTo(ReportType.Stage), "journey/verify is queued with the strikes");
            }
            finally
            {
                progress.Dispose();
            }
        }
    }
}
