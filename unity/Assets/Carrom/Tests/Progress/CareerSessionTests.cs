// A career match board by board: the best-of-3 score, the round reached, the
// result screen's headline and continue label, and what is saved and reported
// when a run moves on, is lost, or is left.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Career;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class CareerSessionTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        static GameData Data => GameData.FromResources();

        TempDir _dir;
        FakeServer _server;
        readonly List<IDisposable> _services = new List<IDisposable>();
        readonly List<StubBoard> _boards = new List<StubBoard>();

        [SetUp]
        public void SetUp()
        {
            _dir = new TempDir();
            _server = new FakeServer { Online = false };
            _boards.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var s in _services) s.Dispose();
            _services.Clear();
            _dir.Dispose();
        }

        (ProgressionService Progress, CareerService Career) Services()
        {
            var progress = new ProgressionService(Data, _server.Api, _dir.Path, () => Now);
            var career = new CareerService(progress, _dir.Path);
            career.BoardFactory = (config, seats) =>
            {
                var b = new StubBoard(config, seats);
                _boards.Add(b);
                return b;
            };
            _services.Add(career);
            _services.Add(progress);
            return (progress, career);
        }

        static void Qualify(ProgressionService progress, string tier)
        {
            foreach (var id in Enumerable.Range(1, 6).Select(i => $"street-{i}")) progress.ReportCareerWin(id);
            if (tier == "street") return;
            foreach (var id in progress.CareerTable.FindTier("district").Events.Take(5)) progress.ReportCareerWin(id.Id);
        }

        CareerSession Next(CareerService career, string eventId)
        {
            var s = career.BuildSession(eventId);
            Assert.That(s, Is.Not.Null, $"{eventId} should be playable");
            return s;
        }

        [Test]
        public void ABestOfThreeFinalKeepsTheScoreAndSaysWhatComesNext()
        {
            var (progress, career) = Services();
            Qualify(progress, "district");

            var semi = Next(career, "district-champ");
            Assert.That(semi.Headline, Is.EqualTo("Chennai District Championship · Semi-final"), "the headline names the event and round");
            Assert.That(semi.Detail, Is.Empty, "a single board has no board line");
            Assert.That(semi.Seats[1].CharacterId, Is.EqualTo("revathi"), "the round's opponent sits in seat 1");
            var info = _boards.Last().Finish(true);
            Assert.That(info.ContinueLabel, Is.EqualTo("Play the final"), "winning the semi-final leads to the final");
            Assert.That(info.Headline, Is.EqualTo("Through to the final"), "and says so");

            var b1 = Next(career, "district-champ");
            Assert.That(b1.Headline, Is.EqualTo("Chennai District Championship · Final"), "the final's headline");
            Assert.That(b1.Detail, Is.EqualTo("Board 1 of 3"), "the first board of a best of 3");
            Assert.That(b1.Seats[1].Level, Is.EqualTo(6), "the computer plays at the round's strength");
            Assert.That(b1.Seats[1].Style, Is.EqualTo("steady"), "with the opponent's style");
            Assert.That(b1.Seats[1].CharacterId, Is.EqualTo("stanley"), "and the opponent's portrait");
            Assert.That(b1.Seats[0].Kind, Is.EqualTo(SeatKind.Local), "the player is seat 0");
            info = _boards.Last().Finish(true);
            Assert.That(info.ContinueLabel, Is.EqualTo("Next board"), "one board won is not the match");
            Assert.That(info.Headline, Is.EqualTo("You lead 1–0"), "the score so far");

            var b2 = Next(career, "district-champ");
            Assert.That(b2.Detail, Is.EqualTo("Board 2 of 3 · You lead 1–0"), "the second board carries the score");
            info = _boards.Last().Finish(false);
            Assert.That(info.ContinueLabel, Is.EqualTo("Next board"), "1–1 needs a decider");
            Assert.That(info.Headline, Is.EqualTo("All square 1–1"), "the score is level");

            var b3 = Next(career, "district-champ");
            Assert.That(b3.Detail, Is.EqualTo("Board 3 of 3 · All square 1–1"), "the decider");
            Assert.That(progress.Pending.Any(q => q.EventId == "district-champ"), Is.False, "nothing is reported before the title is won");
            info = _boards.Last().Finish(true);
            Assert.That(info.ContinueLabel, Is.EqualTo("Play again"), "a won championship can be replayed");
            Assert.That(info.Headline, Is.EqualTo("Chennai District Championship won!"), "the title is announced");
            Assert.That(b3.Result.Step, Is.EqualTo(RunStep.EventWon), "two boards of three win the final");

            Assert.That(progress.Pending.Count(q => q.Type == ReportType.Career && q.EventId == "district-champ"), Is.EqualTo(1),
                "the championship is queued as career/result once");
            Assert.That(career.Tiers.First(t => t.Id == "district").Completed, Is.True, "the title completes the tier at once");
            Assert.That(career.Tiers.First(t => t.Id == "state").Unlocked, Is.True, "and opens the next");

            WinAgain(career);
            Assert.That(progress.Pending.Count(q => q.Type == ReportType.Career && q.EventId == "district-champ"), Is.EqualTo(1),
                "a replayed title is not reported again");
        }

        void WinAgain(CareerService career)
        {
            Next(career, "district-champ");
            _boards.Last().Finish(true);
            Next(career, "district-champ");
            _boards.Last().Finish(true);
            Next(career, "district-champ");
            _boards.Last().Finish(true);
        }

        [Test]
        public void ATournamentRunResumesAfterARestartAndALossStartsItAgain()
        {
            var (progress, career) = Services();
            Qualify(progress, "street");

            var qf = Next(career, "d1");
            Assert.That(qf.Headline, Is.EqualTo("Royapuram Open · Quarter-final"), "a run starts at the quarter-final");
            Assert.That(qf.State.Config.Mode, Is.EqualTo(Mode.Classic), "a classic event plays Classic");
            var info = _boards.Last().Finish(true);
            Assert.That(info.ContinueLabel, Is.EqualTo("Next round"), "the quarter-final leads to the next round");
            Assert.That(info.Headline, Is.EqualTo("Through to the semi-final"), "and names it");
            Assert.That(career.Tiers[1].Events.First(e => e.Id == "d1").NextRound, Is.EqualTo(1), "the map shows the round reached");

            var (_, again) = Services();
            var sf = Next(again, "d1");
            Assert.That(sf.Headline, Is.EqualTo("Royapuram Open · Semi-final"), "the round reached survives a restart");
            Assert.That(again.Tiers[1].Events.First(e => e.Id == "d1").NextRound, Is.EqualTo(1), "and shows on the map");

            sf.Resign();
            Assert.That(sf.Result, Is.Null, "leaving a board is not a result");
            Assert.That(Next(again, "d1").Headline, Is.EqualTo("Royapuram Open · Semi-final"), "leaving keeps the round reached");

            info = _boards.Last().Finish(false);
            Assert.That(info.ContinueLabel, Is.EqualTo("Try again"), "a loss offers another go");
            Assert.That(info.Headline, Is.EqualTo("Knocked out of the Royapuram Open"), "and says what happened");
            Assert.That(Next(again, "d1").Headline, Is.EqualTo("Royapuram Open · Quarter-final"), "a loss starts the run again");
            Assert.That(again.Tiers[1].Events.First(e => e.Id == "d1").NextRound, Is.EqualTo(0), "the map shows the restart");
        }

        [Test]
        public void AStreetMatchPlaysItsModeAndLeadsToTheNextMatch()
        {
            var (progress, career) = Services();
            var first = Next(career, "street-1");
            Assert.That(first.State.Config.Mode, Is.EqualTo(Mode.Freestyle), "street-1 is freestyle in career.json");
            Assert.That(first.Headline, Is.EqualTo("Morning board"), "a Street match is its own round");
            Assert.That(first.Seats[1].Level, Is.EqualTo(1), "at its strength");
            Assert.That(first.Seats[1].CharacterId, Is.EqualTo("tea_stall_sekar"), "against its opponent");
            var info = _boards.Last().Finish(false);
            Assert.That(info.ContinueLabel, Is.EqualTo("Try again"), "a lost match offers another go");
            Assert.That(first.ContinueEventId, Is.EqualTo("street-1"), "on the same match");

            var second = Next(career, "street-1");
            info = _boards.Last().Finish(true);
            Assert.That(info.ContinueLabel, Is.EqualTo("Next match"), "a won Street match leads to the next");
            Assert.That(second.ContinueEventId, Is.EqualTo("street-2"), "which is street-2");
            Assert.That(info.Headline, Does.StartWith("You beat "), "the headline names the win");
            Assert.That(progress.Pending.Single(q => q.Type == ReportType.Career).EventId, Is.EqualTo("street-1"), "the win is queued as career/result");
            Assert.That(career.BuildSession("street-3"), Is.Null, "street-3 stays locked until street-2 is won");
        }

        [Test]
        public void TheContinueLabelsFollowTheRun()
        {
            var e = Data.Career.FindEvent("district-champ");
            var run = new CareerRun(e);
            var steps = new List<RunStep>();
            foreach (bool win in new[] { true, true, false, true })
                steps.Add(run.Record(win).Step);
            Assert.That(steps, Is.EqualTo(new[] { RunStep.NextRound, RunStep.NextBoard, RunStep.NextBoard, RunStep.EventWon }),
                "semi-final, then a final that goes to three boards");
            Assert.That(run.Fresh, Is.True, "a won event's run starts again from the first round");

            var saved = new CareerRun(e, round: 7, boardsWon: 1);
            Assert.That(saved.Fresh, Is.True, "a saved run that no longer fits the event starts again");
        }
    }
}
