// What may take a report out of the queue, and what keeps it there. A report
// dropped by mistake is play the player has lost for good, so only the
// server's answer or one of the contract's refusals may remove one; and the
// saved queue must survive a crash mid-save and an odd file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Carrom.Progress.Tests
{
    public class ProgressQueueTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        static GameData Data => GameData.FromResources();

        TempDir _dir;
        readonly List<IDisposable> _services = new List<IDisposable>();

        [SetUp]
        public void SetUp() => _dir = new TempDir();

        [TearDown]
        public void TearDown()
        {
            foreach (var s in _services) s.Dispose();
            _services.Clear();
            _dir.Dispose();
        }

        ProgressionService Service(FakeServer server, Func<DateTime> clock = null)
        {
            var s = new ProgressionService(Data, server.Api, _dir.Path, clock ?? (() => Now));
            _services.Add(s);
            return s;
        }

        string StatePath => Path.Combine(_dir.Path, ProgressStore.FileName);

        static GameReport ComputerWin() => new GameReport
        {
            Kind = "computer", Won = true, PiecesPocketed = 5, QueensCovered = 1, ShotsTaken = 30, ComputerLevel = 4,
        };

        static StageResult Solved(string stageId)
        {
            var stage = Data.Journey.Stage(stageId);
            return new StageResult { StageId = stageId, Shots = stage.Solution.ToList(), Stars = Challenge.Replay(stage, stage.Solution).Status.Stars };
        }

        /// <summary>A computer win, street-1 and stage 1-1, queued offline; returns their local_ids.</summary>
        static List<string> QueueThree(ProgressionService p)
        {
            p.ReportGame(ComputerWin());
            p.ReportCareerWin("street-1");
            p.ReportStage(Solved("1-1"));
            return p.Pending.Select(q => q.LocalId).ToList();
        }

        // ---- what drops a report, and what does not ---------------------------------------------

        [Test]
        public void OnlyTheContractsRefusalsDropAReport()
        {
            var cases = new (string Path, Action<ProgressionService> Queue, ApiException Refusal)[]
            {
                ("/career/result", p => p.ReportCareerWin("street-1"), Api.ParseError(409, "{\"error\":\"locked\",\"needs\":\"street-0\"}", null)),
                ("/journey/verify", p => p.ReportStage(Solved("1-1")), Api.ParseError(404, "{\"error\":\"no_such_stage\"}", null)),
                ("/journey/verify", p => p.ReportStage(Solved("1-1")), Api.ParseError(422, "{\"error\":\"not_won\",\"reason\":\"x\"}", null)),
                ("/journey/verify", p => p.ReportStage(Solved("1-1")), Api.ParseError(422, "{\"error\":\"bad_shot\",\"index\":0}", null)),
                ("/games/report", p => p.ReportGame(ComputerWin()), Api.ParseError(400, "{\"error\":\"bad_report\",\"message\":\"no\"}", null)),
            };
            foreach (var (path, queue, refusal) in cases)
            {
                using var dir = new TempDir();
                var server = new FakeServer { Online = false };
                var p = new ProgressionService(Data, server.Api, dir.Path, () => Now);
                _services.Add(p);
                queue(p);
                server.Online = true;
                server.Refuse[path] = refusal;
                p.Refresh();
                Assert.That(p.Pending, Is.Empty, $"{path} answered {refusal.Status} {refusal.Code}, a refusal docs/api.md names, so the report is dropped");
                Assert.That(server.Paths.Last(), Is.EqualTo("/progress"), $"{path} {refusal.Code}: the queue goes on and the snapshot is fetched");
            }
        }

        [Test]
        public void AnAnswerThatIsNotARefusalKeepsTheWholeQueueInOrder()
        {
            var answers = new (string Why, Exception Error)[]
            {
                ("a route this server does not have yet (404, no body)", Api.ParseError(404, "", "Not Found")),
                ("a 404 with a code the contract does not name", Api.ParseError(404, "{\"error\":\"not_found\"}", null)),
                ("a body the server could not read (422, plain text)", Api.ParseError(422, "Failed to deserialize the JSON body", null)),
                ("a 409 with a code the contract does not name", Api.ParseError(409, "{\"error\":\"conflict\"}", null)),
                ("a 2xx that is not JSON (a captive portal)", new ApiException(200, "bad_response", "Unexpected character")),
                ("a 400 with no error body", Api.ParseError(400, "<html>Bad Request</html>", null)),
                ("the server in trouble", Api.ParseError(503, "{\"error\":\"maintenance\"}", null)),
            };
            foreach (var (why, error) in answers)
            {
                using var dir = new TempDir();
                var server = new FakeServer { Online = false, Progress = FakeServer.Snapshot() };
                var p = new ProgressionService(Data, server.Api, dir.Path, () => Now);
                _services.Add(p);
                var ids = QueueThree(p);
                long xp = p.View.XpTotal;
                server.Online = true;
                server.Refuse["/games/report"] = error;
                p.Refresh();
                Assert.That(p.Pending.Select(q => q.LocalId), Is.EqualTo(ids), $"{why}: every report stays queued, in order, with its local_id");
                Assert.That(server.Paths, Is.EqualTo(new[] { "/games/report" }), $"{why}: nothing after the head is sent out of order");
                Assert.That(p.View.CareerWon, Does.Contain("street-1"), $"{why}: the queued career win still shows");
                Assert.That(p.View.XpTotal, Is.EqualTo(xp), $"{why}: the queued XP still shows");
                Assert.That(p.Chapters[0].Stages[0].Stars, Is.GreaterThan(0), $"{why}: the queued stars still show");

                server.Refuse.Clear();
                p.Refresh();
                Assert.That(server.Paths.Skip(1), Is.EqualTo(new[] { "/games/report", "/career/result", "/journey/verify", "/progress" }),
                    $"{why}: once the server takes them, all three go, in order");
                Assert.That(p.Pending, Is.Empty, $"{why}: and leave the queue");
            }
        }

        [Test]
        public void AnAnswerWithoutProgressKeepsTheReportUntilOneHasIt()
        {
            var server = new FakeServer { Online = false, Progress = FakeServer.Snapshot() };
            var p = Service(server);
            p.ReportGame(ComputerWin());
            long xp = p.View.XpTotal;
            Assert.That(xp, Is.GreaterThan(0), "the game's XP shows offline");
            var raised = new List<Grant>();
            p.Granted += raised.Add;

            server.Online = true;
            server.GrantsFor["/games/report"] = new List<JObject> { FakeServer.Grant("match", "Win", xp: 75) };
            foreach (var answer in new Func<JToken>[] { () => null, () => new JObject { ["grants"] = new JArray() }, () => new JArray() })
            {
                server.AnswerWith["/games/report"] = answer;
                p.Refresh();
                Assert.That(p.Pending.Count, Is.EqualTo(1), "an answer with no progress confirms nothing, so the report stays");
                Assert.That(p.View.XpTotal, Is.EqualTo(xp), "and its XP stays shown");
            }
            Assert.That(raised, Is.Empty, "nothing is raised for an answer the report stays queued after");

            server.AnswerWith.Clear();
            p.Refresh();
            Assert.That(p.Pending, Is.Empty, "the first whole answer takes it out of the queue");
            Assert.That(raised.Select(g => g.Source), Is.EqualTo(new[] { "match" }), "and raises its grants once");
            Assert.That(server.Requests.Where(r => r.Path == "/games/report").Select(r => (string)r.Body["local_id"]).Distinct().Count(), Is.EqualTo(1),
                "every try sent the same local_id, so the server counts the game once");
        }

        [Test]
        public void AnOddGrantInAnAnswerDoesNotStopTheQueue()
        {
            var server = new FakeServer();
            server.GrantsFor["/games/report"] = new List<JObject>
            {
                new JObject { ["source"] = new JObject(), ["title"] = 5, ["reward"] = new JObject { ["coins"] = "lots", ["xp"] = new JArray(), ["items"] = new JArray(1, "board.chennai") } },
                FakeServer.Grant("match", "Win", xp: 75),
            };
            var p = Service(server);
            var raised = new List<Grant>();
            p.Granted += raised.Add;
            p.ReportGame(ComputerWin());
            Assert.That(p.Pending, Is.Empty, "an answer is read leniently, so an odd field never sends the same report again and again");
            Assert.That(raised.Count, Is.EqualTo(2), "both grants are raised");
            Assert.That(raised[0].Reward.Coins, Is.EqualTo(0), "an amount of the wrong shape reads as none");
            Assert.That(raised[0].Reward.Items, Is.EqualTo(new[] { "board.chennai" }), "items of the wrong shape are left out");
        }

        [Test]
        public void ATornDownRequestKeepsTheReportAndCountsNoFault()
        {
            var server = new FakeServer { Online = false };
            var p = Service(server);
            p.ReportGame(ComputerWin());
            server.Online = true;
            server.Refuse["/games/report"] = new OperationCanceledException();
            for (int i = 0; i < ProgressionService.MaxFaults + 1; i++) p.Refresh();
            Assert.That(p.Pending.Count, Is.EqualTo(1), "a request torn down mid-flight answered nothing, so the report waits");
            Assert.That(p.Pending[0].Faults, Is.EqualTo(0), "and it is never counted against the report");
        }

        [Test]
        public void AFaultOnThePhoneIsTriedAgainThenSetAsideSoTheRestStillGo()
        {
            var server = new FakeServer { Online = false };
            var p = Service(server);
            p.ReportStage(Solved("1-1"));
            p.ReportGame(ComputerWin());
            var stageId = p.Pending[0].LocalId;
            server.Online = true;
            server.Refuse["/journey/verify"] = new InvalidOperationException("cannot serialise");

            for (int i = 1; i < ProgressionService.MaxFaults; i++)
            {
                LogAssert.Expect(LogType.Exception, new Regex("cannot serialise"));
                p.Refresh();
                Assert.That(p.Pending.Select(q => q.LocalId).First(), Is.EqualTo(stageId), $"after {i} fault(s) the report is tried again later");
                Assert.That(p.Pending[0].Faults, Is.EqualTo(i), "each fault is counted");
                Assert.That(server.Count("/games/report"), Is.EqualTo(0), "nothing after it goes first");
            }
            var restarted = Service(server);
            Assert.That(restarted.Pending[0].Faults, Is.EqualTo(ProgressionService.MaxFaults - 1), "the count survives a restart");
            LogAssert.Expect(LogType.Exception, new Regex("cannot serialise"));
            LogAssert.Expect(LogType.Error, new Regex("setting it aside"));
            restarted.Refresh();
            Assert.That(restarted.Pending, Is.Empty, $"after {ProgressionService.MaxFaults} faults it is set aside, and the rest are sent");
            Assert.That(server.Count("/games/report"), Is.EqualTo(1), "the game behind it reached the server");
        }

        // ---- the day a report counts on ---------------------------------------------------------

        [Test]
        public void QueuedReportsCountAgainstTheDayTheyReachTheServer()
        {
            var clock = Now;
            var p = Service(new FakeServer { Online = false }, () => clock);
            var t = p.Table;
            for (int i = 0; i < 4; i++) p.ReportGame(ComputerWin());
            long capped = p.View.XpTotal;
            Assert.That(capped, Is.EqualTo(t.Xp.ComputerDailyCap), "four wins reach the computer's daily cap");

            clock = Now.AddDays(1);
            p.ReportGame(ComputerWin());
            p.ReportGame(ComputerWin());
            long expected = 0, today = 0;
            for (int i = 0; i < 6; i++)
            {
                long xp = t.GameXpFor(new ProgressionTable.GameXpInput
                {
                    Kind = ProgressionTable.GameKind.Computer, Won = true, OwnPieces = 5, Queens = 1, Shots = 30, ComputerXpToday = today,
                }).Total;
                today += xp;
                expected += xp;
            }
            Assert.That(p.View.XpTotal, Is.EqualTo(expected),
                "games/report carries no date, so the server caps every queued game on the day it arrives: one cap, not one per day played");
            Assert.That(p.View.XpTotal, Is.EqualTo(t.Xp.ComputerDailyCap), "the next day's games add nothing while yesterday's are still queued");

            var by = new Dictionary<string, int> { ["games"] = 6, ["wins"] = 6, ["pieces"] = 30, ["queens"] = 6 };
            foreach (var m in p.Missions)
            {
                var def = t.Mission(m.Id);
                int want = Math.Min(def.Target, by.TryGetValue(def.Metric, out int v) ? v : 0);
                Assert.That(m.Progress, Is.EqualTo(want), $"today's mission {m.Id} counts yesterday's queued games too, as the server will");
            }
        }

        // ---- a sign-in -----------------------------------------------------------------------------

        [Test]
        public void ASignInDuringTheServicesOwnRequestDoesNotSyncAgain()
        {
            var server = new FakeServer();
            var p = Service(server);
            // The service's own GET refreshes the token, and the session announces the sign-in mid-request.
            server.OnRequest = r => p.OnSignedIn();
            p.Refresh();
            Assert.That(server.Count("/progress"), Is.EqualTo(1), "one sync asks for the snapshot once, whatever the token does meanwhile");
        }

        [Test]
        public void ASignInAtRestSyncsOnlyWhenSomethingIsWaiting()
        {
            var server = new FakeServer();
            var p = Service(server);
            p.Refresh();
            int before = server.Requests.Count;
            p.OnSignedIn();
            Assert.That(server.Requests.Count, Is.EqualTo(before), "a token refresh with nothing queued and a snapshot in hand asks for nothing");

            server.Online = false;
            p.ReportGame(ComputerWin());
            server.Online = true;
            p.OnSignedIn();
            Assert.That(p.Pending, Is.Empty, "a sign-in with reports waiting sends them");
        }

        // ---- the saved queue ---------------------------------------------------------------------

        [Test]
        public void ASaveCutShortByACrashLosesNoQueuedReport()
        {
            var server = new FakeServer { Online = false };
            var first = Service(server);
            var ids = QueueThree(first);
            first.Dispose();
            Assert.That(File.Exists(StatePath + ".tmp"), Is.False, "a save that finishes leaves no side file");
            string whole = File.ReadAllText(StatePath);

            // Killed after the side file was written whole, mid-way through replacing the file.
            File.WriteAllText(StatePath + ".tmp", whole);
            File.WriteAllText(StatePath, whole.Substring(0, whole.Length / 2));
            var second = Service(server);
            Assert.That(second.Pending.Select(q => q.LocalId), Is.EqualTo(ids), "the whole side file is read when the file is cut short");
            second.Dispose();

            // Killed while the side file was being written: the file is still the last whole save.
            File.WriteAllText(StatePath, whole);
            File.WriteAllText(StatePath + ".tmp", whole.Substring(0, whole.Length / 3));
            var third = Service(server);
            Assert.That(third.Pending.Select(q => q.LocalId), Is.EqualTo(ids), "a side file cut short is passed over for the whole file");
        }

        [Test]
        public void AnOddlyShapedSaveNeverStopsTheServiceStarting()
        {
            var good = new QueuedReport
            {
                Type = ReportType.Game, LocalId = "keep-me", Day = 1, AtUtc = Now,
                Game = new GameReportBody { LocalId = "keep-me", Kind = "computer", Won = true, Pieces = 5, Shots = 30, ComputerLevel = 2 },
            };
            var file = new JObject
            {
                ["version"] = 1,
                ["progress"] = new JObject
                {
                    ["level"] = 5,
                    ["daily"] = new JObject { ["claims"] = "nine", ["next_at"] = new JObject() },
                    ["missions"] = new JObject { ["day"] = new JArray(), ["list"] = new JArray(3, new JObject { ["id"] = new JObject() }) },
                    ["journey"] = new JObject { ["stars"] = new JObject { ["1-1"] = "three", ["1-2"] = 2 }, ["checkpoints"] = new JArray(new JObject()) },
                    ["career"] = new JObject { ["won"] = new JArray(1, "street-1"), ["trophies"] = new JArray(7) },
                    ["ranked"] = new JObject { ["rating"] = "high", ["games"] = new JObject() },
                    ["badges"] = new JArray(4, new JObject { ["id"] = 9 }),
                    ["counters"] = new JObject { ["games"] = "x", ["wins"] = 3, ["huge"] = new JValue(1e30) },
                },
                ["queue"] = new JArray(5, "game", new JObject { ["type"] = "game" }, new JObject { ["type"] = "stage", ["local_id"] = "s", ["shots"] = new JArray(1) },
                    new JObject { ["type"] = new JArray(), ["local_id"] = "x" }, good.ToJson()),
            };
            File.WriteAllText(StatePath, file.ToString());

            ProgressionService p = null;
            Assert.DoesNotThrow(() => p = Service(new FakeServer { Online = false }), "an odd save must never stop the service starting");
            Assert.That(p.Pending.Select(q => q.LocalId), Is.EqualTo(new[] { "keep-me" }), "odd queue entries are skipped one by one; the whole one is kept");
            Assert.That(p.View.CareerWon, Is.EqualTo(new[] { "street-1" }), "the readable parts of the snapshot are kept");
            Assert.That(p.Chapters[0].Stages[1].Stars, Is.EqualTo(2), "readable stars are kept");
            Assert.That(p.Stats.Wins, Is.EqualTo(4), "readable counters are kept, and the queued game adds to them");
        }
    }
}
