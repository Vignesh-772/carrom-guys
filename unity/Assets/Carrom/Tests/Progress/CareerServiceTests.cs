// The career service: unlocks must follow CareerTable from the events won
// (the server's and this phone's unconfirmed ones), story beats must come
// once each in the order the story happens, and a career match must keep its
// best-of-3 score, its round and its result screen's words straight.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Career;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class CareerServiceTests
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

        static IEnumerable<string> Street => Enumerable.Range(1, 6).Select(i => $"street-{i}");

        static string[] Tournaments(CareerTable table, string tier) => table.FindTier(tier).Events.Select(e => e.Id).ToArray();

        /// <summary>Plays one board of an event's current run to the given result.</summary>
        static GameOverInfo Board(CareerService career, List<StubBoard> boards, string eventId, bool win, out CareerSession session)
        {
            session = career.BuildSession(eventId);
            Assert.That(session, Is.Not.Null, $"{eventId} should be playable");
            return boards.Last().Finish(win);
        }

        /// <summary>Wins every round and board of an event.</summary>
        static void WinEvent(CareerService career, List<StubBoard> boards, string eventId)
        {
            for (int guard = 0; guard < 20; guard++)
            {
                Board(career, boards, eventId, true, out var s);
                if (s.Result.Step == RunStep.EventWon) return;
            }
            Assert.Fail($"{eventId} was never won");
        }

        void AssertMatchesTable(CareerService career, string when)
        {
            var table = career.Table;
            var p = career.Won();
            foreach (var tier in career.Tiers)
            {
                Assert.That(tier.Unlocked, Is.EqualTo(table.IsTierUnlocked(tier.Id, p)), $"{when}: tier {tier.Id} unlocked");
                Assert.That(tier.Completed, Is.EqualTo(table.IsTierCompleted(tier.Id, p)), $"{when}: tier {tier.Id} completed");
                Assert.That(tier.TitlesWon, Is.EqualTo(table.Titles(tier.Id, p)), $"{when}: tier {tier.Id} titles");
                foreach (var e in tier.Events.Concat(tier.Championship == null ? new CareerEvent[0] : new[] { tier.Championship }))
                {
                    Assert.That(e.Unlocked, Is.EqualTo(table.IsUnlocked(e.Id, p)), $"{when}: {e.Id} unlocked");
                    Assert.That(e.Won, Is.EqualTo(p.Won.Contains(e.Id)), $"{when}: {e.Id} won");
                }
            }
            Assert.That(career.Current.Id, Is.EqualTo(table.CurrentTier(p).Id), $"{when}: the current tier");
        }

        [Test]
        public void UnlocksFollowCareerTableAndFiveTitlesOpenTheChampionship()
        {
            var (progress, career) = Services();
            AssertMatchesTable(career, "at the start");
            Assert.That(career.Tiers[0].Events[0].Unlocked && !career.Tiers[0].Events[1].Unlocked, Is.True, "only the first Street match is open");

            foreach (var id in Street) progress.ReportCareerWin(id);
            AssertMatchesTable(career, "after the Street");
            var district = career.Tiers.First(t => t.Id == "district");
            Assert.That(district.Unlocked, Is.True, "beating the Street boss opens the District");
            Assert.That(district.Events.All(e => e.Unlocked), Is.True, "every tournament of an open tier is open");

            var titles = Tournaments(career.Table, "district");
            for (int i = 0; i < 4; i++) progress.ReportCareerWin(titles[i]);
            AssertMatchesTable(career, "with 4 district titles");
            Assert.That(district.Championship.Unlocked, Is.False, "4 titles are not enough for the championship");
            Assert.That(career.BuildSession(district.Championship.Id), Is.Null, "a locked championship cannot be played");

            progress.ReportCareerWin(titles[4]);
            AssertMatchesTable(career, "with 5 district titles");
            Assert.That(district.TitlesWon, Is.EqualTo(5), "five titles are counted");
            Assert.That(district.Championship.Unlocked, Is.True, "the 5th title opens the championship");

            progress.ReportCareerWin(district.Championship.Id);
            AssertMatchesTable(career, "after the district championship");
            Assert.That(career.Current.Id, Is.EqualTo("state"), "the championship promotes to the State");
            Assert.That(career.Trophies.Select(t => t.EventId), Is.EqualTo(titles.Take(5).Concat(new[] { district.Championship.Id })),
                "titles and the championship fill the cabinet, in the order won; Street wins do not");
            Assert.That(career.Trophies.Last().Championship, Is.True, "the championship's trophy is marked as one");
        }

        [Test]
        public void TheServersWonEventsCountAsMuchAsLocalOnes()
        {
            _server.Online = true;
            _server.Progress = FakeServer.Snapshot(won: Street.Concat(new[] { "d1", "d2" }));
            var (progress, career) = Services();
            progress.Refresh();
            AssertMatchesTable(career, "after adopting the server's won set");
            Assert.That(career.Tiers.First(t => t.Id == "district").TitlesWon, Is.EqualTo(2), "the server's titles count");
        }

        [Test]
        public void RankedStandingAndBadgesComeFromTheSnapshot()
        {
            _server.Online = true;
            var snapshot = FakeServer.Snapshot(rating: 1350, won: Street);
            snapshot["ranked"]["division"] = "gold";
            snapshot["ranked"]["provisional"] = false;
            snapshot["badges"] = new JArray(new JObject { ["id"] = "online_debut", ["earned_at"] = "2026-09-01T10:00:00Z" });
            snapshot["counters"]["online_wins"] = 4;
            snapshot["counters"]["queens"] = 30;
            _server.Progress = snapshot;
            var (progress, career) = Services();
            progress.Refresh();

            Assert.That(career.Ranked.Rating, Is.EqualTo(1350), "the rating is the server's");
            Assert.That(career.Ranked.Division, Is.EqualTo("gold"), "the division is the server's");
            Assert.That(career.Ranked.DivisionName, Is.EqualTo("Gold"), "named from the table");
            Assert.That(career.Ranked.NextDivisionAt, Is.EqualTo(1600), "the next division starts where the table says");
            Assert.That(career.Ranked.Provisional, Is.False, "placement is over when the server says so");

            Badge B(string id) => career.Badges.First(b => b.Id == id);
            Assert.That(career.Badges.Select(b => b.Id), Is.EqualTo(progress.Table.Badges.Select(b => b.Id)), "every badge in the table, in its order");
            Assert.That(B("online_debut").Earned, Is.True, "a badge the server granted is earned");
            Assert.That(B("online_wins_10").Earned, Is.False, "4 of 10 wins is not");
            Assert.That(B("online_wins_10").Progress, Is.EqualTo(4), "progress comes from the counters");
            Assert.That(B("online_wins_10").Target, Is.EqualTo(10), "toward the table's target");
            Assert.That(B("queen_hunter").Progress, Is.EqualTo(25), "progress stops at the target");
            Assert.That(B("street_king").Earned, Is.True, "beating the Street boss earns its badge");
            Assert.That(B("division_gold").Earned && B("division_silver").Earned, Is.True, "gold earns every division up to it");
            Assert.That(B("division_platinum").Earned, Is.False, "but not above it");
        }

        [Test]
        public void PendingBeatsComeOnceEachInTheOrderTheStoryHappens()
        {
            var (_, career) = Services();
            var table = career.Table;
            Assert.That(Drain(career), Is.EqualTo(new[] { "intro", "street.start" }), "the first open shows the intro, then the Street's start");
            Assert.That(Drain(career), Is.Empty, "each beat comes once");

            for (int i = 1; i <= 5; i++) WinEvent(career, _boards, $"street-{i}");
            Assert.That(Drain(career), Is.Empty, "ordinary Street wins have no beat");
            WinEvent(career, _boards, "street-6");
            Assert.That(Drain(career), Is.EqualTo(new[] { "street.boss.after", "district.start" }),
                "beating the Street boss: its after beat, then the District's start");

            var district = Tournaments(table, "district");
            for (int i = 0; i < 4; i++) WinEvent(career, _boards, district[i]);
            Assert.That(Drain(career), Is.Empty, "titles before the 5th have no beat");
            WinEvent(career, _boards, district[4]);
            Assert.That(Drain(career), Is.EqualTo(new[] { "district.qualified" }), "the 5th title qualifies");

            var (_, again) = Services();
            Assert.That(again.TakePendingBeat(), Is.Null, "seen beats are remembered across restarts");
        }

        [Test]
        public void PendingBeatsCoverLossesChampionshipsAndTheEpilogue()
        {
            var (progress, career) = Services();
            var table = career.Table;
            Drain(career);
            foreach (var id in Street) progress.ReportCareerWin(id);
            foreach (var id in Tournaments(table, "district").Take(5)) progress.ReportCareerWin(id);
            Assert.That(Drain(career), Is.EqualTo(new[] { "street.boss.after", "district.start", "district.qualified" }),
                "wins earn their beats in story order, however they arrived");

            // The semi-final won, then the final lost 0–2.
            Board(career, _boards, "district-champ", true, out _);
            Board(career, _boards, "district-champ", false, out _);
            Board(career, _boards, "district-champ", false, out var lost);
            Assert.That(lost.Result.Step, Is.EqualTo(RunStep.Lost), "two boards lost lose the final");
            Assert.That(Drain(career), Is.EqualTo(new[] { "district.final.loss" }), "a lost final earns its loss beat");
            Assert.That(Drain(career), Is.Empty, "once");

            WinEvent(career, _boards, "district-champ");
            Assert.That(Drain(career), Is.EqualTo(new[] { "district.final.win", "state.start" }), "the championship's win beat, then the next tier's start");

            foreach (var id in Tournaments(table, "state").Take(5)) progress.ReportCareerWin(id);
            Assert.That(Drain(career), Is.EqualTo(new[] { "state.qualified" }), "5 state titles qualify");
            WinEvent(career, _boards, "state-champ");
            Assert.That(Drain(career), Is.EqualTo(new[] { "state.final.win", "national.start" }), "the state title, then the National");

            foreach (var id in Tournaments(table, "national").Take(5)) progress.ReportCareerWin(id);
            Assert.That(Drain(career), Is.EqualTo(new[] { "national.qualified" }), "5 national titles qualify");
            WinEvent(career, _boards, "national-champ");
            Assert.That(Drain(career), Is.EqualTo(new[] { "national.final.win", "epilogue" }),
                "the national title's beat, then the epilogue last of all");
        }

        [Test]
        public void ALossBeatStillWaitingGivesWayToTheWin()
        {
            var (progress, career) = Services();
            Drain(career);
            foreach (var id in Street) progress.ReportCareerWin(id);
            foreach (var id in Tournaments(career.Table, "district").Take(5)) progress.ReportCareerWin(id);
            Drain(career);
            Board(career, _boards, "district-champ", true, out _);
            Board(career, _boards, "district-champ", false, out _);
            Board(career, _boards, "district-champ", false, out _);
            WinEvent(career, _boards, "district-champ");
            Assert.That(Drain(career), Is.EqualTo(new[] { "district.final.win", "state.start" }),
                "a loss beat not yet shown is dropped once the title is won, so the story never runs backwards");
        }

        static List<string> Drain(CareerService career)
        {
            var got = new List<string>();
            for (string b = career.TakePendingBeat(); b != null; b = career.TakePendingBeat()) got.Add(b);
            return got;
        }
    }
}
