// The phone's half of rules versions (docs/api.md, Rules versions): the app
// names its version wherever the contract says, a Journey claim keeps the
// version it was played on, a claim the server cannot replay yet is held
// rather than lost, and every refusal that names two versions tells the player
// which side has to update.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class RulesVersionTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
        static GameData Data => GameData.FromResources();

        TempDir _dir;
        AppConfig _served;
        readonly List<IDisposable> _services = new List<IDisposable>();

        [SetUp]
        public void SetUp()
        {
            _dir = new TempDir();
            _served = AppConfig.Current;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var s in _services) s.Dispose();
            _services.Clear();
            _dir.Dispose();
            AppConfig.Adopt(_served);
        }

        ProgressionService Service(FakeServer server)
        {
            var s = new ProgressionService(Data, server.Api, _dir.Path, () => Now);
            _services.Add(s);
            return s;
        }

        static StageResult Solved(string stageId)
        {
            var stage = Data.Journey.Stage(stageId);
            return new StageResult { StageId = stageId, Shots = stage.Solution.ToList(), Stars = Challenge.Replay(stage, stage.Solution).Status.Stars };
        }

        static void Serve(string json) => AppConfig.Adopt(AppConfig.From(JToken.Parse(json)));

        [Test]
        public void TheSocketAndEveryRequestNameThisAppsRulesVersion()
        {
            Assert.That(RulesVersions.Mine, Is.EqualTo(Params.RulesVersion), "the version sent is the core's own");
            Assert.That(ServerConfig.SocketUrl("tok"), Does.EndWith("&rules=" + Params.RulesVersion),
                "the socket names the version everything on it is played on (absent would mean 1)");
            Assert.That(Api.ClientHeaders(), Does.Contain(("x-client-rules", Params.RulesVersion.ToString())),
                "every request names it too: a room takes it, and joining one must match");
        }

        [Test]
        public void AJourneyClaimKeepsTheVersionItWasPlayedOnThroughARestart()
        {
            var server = new FakeServer { Online = false };
            var p = Service(server);
            p.ReportStage(Solved("1-1"));
            Assert.That(p.Pending.Single().Rules, Is.EqualTo(Params.RulesVersion), "a win is stamped with the version it was played on");
            p.Dispose();

            var again = Service(server);
            Assert.That(again.Pending.Single().Rules, Is.EqualTo(Params.RulesVersion), "the stamp is saved with the claim, so an update cannot change it");
            server.Online = true;
            again.Refresh();
            var verify = server.Requests.Single(r => r.Path == "/journey/verify");
            Assert.That((int)verify.Body["rules"], Is.EqualTo(Params.RulesVersion), "the claim's body carries its version for the server's replay");

            var old = QueuedReport.From(JObject.Parse("{\"type\":\"stage\",\"local_id\":\"x\",\"stage_id\":\"1-1\",\"shots\":[],\"stars\":3}"));
            Assert.That(old.Rules, Is.EqualTo(1), "a claim saved by a build before versions was played on rules 1");
        }

        [Test]
        public void AClaimIsHeldWhileTheServerDoesNotPlayItsVersionAndTheRestStillGo()
        {
            Serve("{\"flags\":{}}");
            Assert.That(AppConfig.Current.PlaysRules(1) && !AppConfig.Current.PlaysRules(Params.RulesVersion), Is.True,
                "a server document without rules is a server before versions, which plays only 1");
            var server = new FakeServer();
            var p = Service(server);
            server.Online = false;
            p.ReportStage(Solved("1-1"));
            p.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 4, ShotsTaken = 20, ComputerLevel = 3 });
            server.Online = true;
            p.Refresh();
            Assert.That(server.Count("/journey/verify"), Is.EqualTo(0),
                "a server that would replay the claim on another version's physics must not get it: it would refuse the win and the stars would be lost");
            Assert.That(server.Count("/games/report"), Is.EqualTo(1), "the reports after a held claim are not held up for it");
            Assert.That(p.Pending.Select(q => q.Type), Is.EqualTo(new[] { ReportType.Stage }), "the claim is kept");

            Serve("{\"rules\":[1," + Params.RulesVersion + "]}");
            p.OnServerConfig();
            Assert.That(server.Count("/journey/verify"), Is.EqualTo(1), "once the server lists the version, the claim goes");
            Assert.That(p.Pending, Is.Empty);
        }

        [Test]
        public void BeforeAnyServerHasAnsweredNothingIsHeld()
        {
            AppConfig.Adopt(AppConfig.Defaults);
            Assert.That(AppConfig.Current.Rules, Is.Null, "the compiled defaults know nothing of the server's versions");
            Assert.That(AppConfig.Current.PlaysRules(Params.RulesVersion), Is.True, "and so hold nothing back");
            Assert.That(AppConfig.From(JToken.Parse("{\"rules\":[2,1,2]}")).Rules, Is.EqualTo(new[] { 1, 2 }), "the served list, ascending, once each");
            Assert.That(AppConfig.From(JToken.Parse("{\"rules\":[\"2\"]}")).Rules, Is.EqualTo(new[] { 1 }), "a list of the wrong shape reads as absent: 1");
        }

        [Test]
        public void AClaimOnAVersionTheServerNoLongerPlaysIsDroppedAndToldWhileOneItHasNotReachedIsKept()
        {
            var server = new FakeServer();
            var p = Service(server);
            var told = new List<string>();
            p.Told += told.Add;
            server.Refuse["/journey/verify"] = Api.ParseError(409, "{\"error\":\"rules_mismatch\",\"message\":\"x\",\"required\":" + (Params.RulesVersion + 1) + ",\"yours\":" + Params.RulesVersion + "}", null);
            p.ReportStage(Solved("1-1"));
            Assert.That(p.Pending, Is.Empty, "a version older than any the server plays can never be replayed: the claim goes");
            Assert.That(told, Is.EqualTo(new[] { RulesVersions.ClaimDropped("1-1") }), "and the player is told why its stars went");

            server.Refuse["/journey/verify"] = Api.ParseError(409, "{\"error\":\"rules_mismatch\",\"message\":\"x\",\"required\":1,\"yours\":" + Params.RulesVersion + "}", null);
            p.ReportStage(Solved("1-2"));
            Assert.That(p.Pending.Select(q => q.StageId), Is.EqualTo(new[] { "1-2" }), "a server behind the claim is still being deployed: keep it");
            Assert.That(told.Count, Is.EqualTo(1), "and nothing is said about a claim that is only waiting");
            Assert.That(p.Offline, Is.False, "the server answered; it is not offline");
        }

        [Test]
        public void ARefusalThatNamesTwoVersionsSaysWhichSideMustUpdate()
        {
            var behind = RulesVersions.FromCloseReason("{\"required\":2,\"yours\":1}");
            Assert.That(behind, Is.EqualTo(new RulesRefusal(2, 1)), "4006's close reason carries both numbers");
            Assert.That(behind.Value.AppBehind, Is.True, "yours below required: this app must update");
            Assert.That(RulesVersions.FromCloseReason("{\"required\":1,\"yours\":2}").Value.AppBehind, Is.False, "yours above required: the server is behind");
            Assert.That(RulesVersions.FromCloseReason("bye"), Is.Null, "a reason that is not the contract's names nothing");
            Assert.That(RulesVersions.FromCloseReason(null), Is.Null);

            var join = Api.ParseError(409, "{\"error\":\"rules_mismatch\",\"message\":\"m\",\"required\":1,\"yours\":2}", null);
            Assert.That(RulesVersions.FromError(join), Is.EqualTo(new RulesRefusal(1, 2)), "a 409 rules_mismatch keeps its numbers");
            Assert.That(RulesVersions.FromError(Api.ParseError(409, "{\"error\":\"room_full\"}", null)), Is.Null, "other refusals are not about versions");

            Assert.That(RulesVersions.RoomMessage(new RulesRefusal(1, 2)),
                Is.EqualTo("This room is on version 1 of the game rules; you have 2. Ask the host to update the app."),
                "a room made by an older app: the host updates");
            Assert.That(RulesVersions.RoomMessage(new RulesRefusal(3, 2)),
                Is.EqualTo("This room is on version 3 of the game rules; you have 2. Update the app to join."),
                "a room made by a newer app: this player updates");
        }

        [Test]
        public void AMatchOnAnotherRulesVersionShowsTheServersStatesUnanimated()
        {
            var start = new GameState(new GameConfig(Mode.Freestyle, 2));
            var session = OnlineSession.FromMatchFound(new MatchSocket(() => Task.FromResult("ws://127.0.0.1:9/ws"), null), new ServerMsg.MatchFound
            {
                MatchId = "m1", You = 0, Players = new List<PlayerView>(), State = start, TurnSeconds = 20,
            });
            try
            {
                Assert.That(session.RulesVersion, Is.EqualTo(1), "a server before versions sends none, and plays 1");
                Assert.That(session.PlaysOtherRules, Is.EqualTo(Params.RulesVersion != 1), "which this core does not");
                int animated = 0, shown = 0;
                session.ShotResolved += _ => animated++;
                session.StateReplaced += _ => shown++;
                var shot = new ShotInput { Place = 0, DirX = 0, DirY = 1000, Power = 700 };
                var after = start.Clone();
                var outcome = Rules.ApplyShot(after, shot);
                session.Handle(new ServerMsg.ShotResult { Turn = 0, Player = 0, Shot = shot, Outcome = outcome, State = after, Hash = "0000000000000000" });
                Assert.That(animated, Is.EqualTo(0), "this phone's physics would play the shot differently, so it is not animated");
                Assert.That(shown, Is.EqualTo(1), "the server's result is shown as it is");
                Assert.That(session.Desyncs, Is.EqualTo(0), "a known difference of version is not a desync");
            }
            finally
            {
                session.Dispose();
            }
        }
    }
}
