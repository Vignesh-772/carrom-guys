using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class WireTests
    {
        [Test]
        public void EveryGoldenMessageRoundTripsUnchanged()
        {
            var dir = Path.Combine(Repo.Root(), "conformance", "wire");
            var files = Directory.GetFiles(dir, "*.json");
            Assert.That(files.Length, Is.GreaterThan(20), "golden messages exist — run cargo run --example gen_wire_golden");
            foreach (var file in files)
            {
                var original = JObject.Parse(File.ReadAllText(file));
                var name = Path.GetFileName(file);
                JObject written;
                if (name.StartsWith("client_"))
                {
                    var msg = Wire.ParseClient(original);
                    Assert.That(msg, Is.Not.Null, $"{name}: C# does not know this client message");
                    written = Wire.ToJson(msg);
                }
                else
                {
                    var msg = Wire.ParseServer(original);
                    Assert.That(msg, Is.Not.Null, $"{name}: C# does not know this server message");
                    written = Wire.ToJson(msg);
                }
                Assert.That(JToken.DeepEquals(original, written), Is.True, $"{name}: round trip changed it.\nRust: {original}\nC#:   {written}");
            }
        }

        [Test]
        public void UnknownServerMessagesAreIgnoredNotFatal()
        {
            Assert.That(Wire.ParseServer("{\"t\":\"from_the_future\",\"x\":1}"), Is.Null,
                "a newer server must never break an older client");
        }

        static JObject Golden(string name) =>
            JObject.Parse(File.ReadAllText(Path.Combine(Repo.Root(), "conformance", "wire", name)));

        [Test]
        public void AnOlderServersMatchHasNoKindAndNoRulesVersion()
        {
            foreach (var name in new[] { "server_match_found.json", "server_state_resume.json" })
            {
                var frame = Golden(name);
                Assert.That(frame["kind"], Is.Not.Null, $"{name}: the golden should carry a kind, or this test proves nothing");
                frame.Remove("kind");
                frame.Remove("rules");
                var msg = Wire.ParseServer(frame);
                var (kind, rules) = msg switch
                {
                    ServerMsg.MatchFound m => (m.Kind, m.Rules),
                    ServerMsg.StateResume r => (r.Kind, r.Rules),
                    _ => throw new AssertionException($"{name} parsed as {msg?.GetType().Name}"),
                };
                Assert.That(kind, Is.Null, $"{name}: no kind from a server that predates kinds");
                Assert.That(rules, Is.Null, $"{name}: no rules version means the server plays rules 1, not this build's");
                var written = Wire.ToJson(msg);
                Assert.That(written.ContainsKey("kind") || written.ContainsKey("rules"), Is.False,
                    $"{name}: absent fields stay absent when written back, as the server's serde leaves them");
            }
        }

        [Test]
        public void AMatchKindThisBuildDoesNotKnowReadsAsAbsent()
        {
            var frame = Golden("server_match_found.json");
            frame["kind"] = "league";
            var msg = (ServerMsg.MatchFound)Wire.ParseServer(frame);
            Assert.That(msg.Kind, Is.Null, "a newer server's kind must not break this build's match_found");
            Assert.That(msg.Rules, Is.EqualTo(Params.RulesVersion), "the rest of the frame still reads");
        }

        [Test]
        public void ARoomStartWithoutAModeIsWrittenAsBeforeModes()
        {
            var json = Wire.ToJson(new ClientMsg.RoomStart { RoomId = "r1" });
            Assert.That(JToken.DeepEquals(json, JObject.Parse("{\"t\":\"room_start\",\"room_id\":\"r1\"}")), Is.True,
                $"no mode is left out, so a server before modes plays the room's own: {json}");
            var asked = Wire.ToJson(new ClientMsg.RoomStart { RoomId = "r1", Mode = Mode.Freestyle });
            Assert.That((string)asked["mode"], Is.EqualTo("freestyle"), "a host starting 3 of 4 seats asks for Freestyle");
        }

        [Test]
        public void AnOlderServersRoomUpdateIsAFriendlyRoomAndItsPlayersHaveNoTrophies()
        {
            var frame = Golden("server_room_update.json");
            Assert.That(frame["seats"][0]["player"]["tournament_trophies"], Is.Not.Null, "the golden should carry trophies, or this proves nothing");
            frame.Remove("kind");
            ((JObject)frame["seats"][0]["player"]).Remove("tournament_trophies");
            var room = (ServerMsg.RoomUpdate)Wire.ParseServer(frame);
            Assert.That(room.Kind, Is.Null, "no kind is a server before tournament rooms: the room is friendly");
            Assert.That(room.Seats[0].Player.TournamentTrophies, Is.EqualTo(0), "no trophies field means none won");
            Assert.That(JToken.DeepEquals(Wire.ToJson(room), frame), Is.True,
                "absent kind and zero trophies stay absent when written back, as the server's serde leaves them");
        }

        [Test]
        public void ATournamentUpdateNamesEveryMatchBySeedWithItsGateAndWatchers()
        {
            var t = ((ServerMsg.TournamentUpdate)Wire.ParseServer(Golden("server_tournament_update.json"))).Tournament;
            Assert.That(t.Status, Is.EqualTo(TournamentStatus.Running));
            Assert.That(t.Rounds.Select(r => r.Count), Is.EqualTo(new[] { 4, 2, 1 }), "six players fill a bracket of eight: three rounds");
            Assert.That(t.Entrants.Select(e => e.Seed), Is.EqualTo(Enumerable.Range(1, 6)), "entrants come in seed order");
            var bye = t.Rounds[0][0];
            Assert.That((bye.Status, bye.B, bye.Result.How, bye.Result.Winner), Is.EqualTo(((MatchStatus?)MatchStatus.Done, (int?)null, (Decided?)Decided.Bye, (int?)1)),
                "a bye has one side and goes to its player");
            var gate = t.Rounds[1][0];
            Assert.That(gate.Status, Is.EqualTo(MatchStatus.ReadyCheck), "a semi-final waiting at its gate");
            Assert.That(gate.MatchId, Is.Not.Null.And.Not.Empty, "a gate names the match tournament_ready answers");
            Assert.That(gate.Ready, Is.EqualTo(new[] { 1 }), "seed 1 has said ready");
            Assert.That(gate.RemainingMs, Is.GreaterThan(0), "the gate's time left");
            var live = t.Rounds[1][1];
            Assert.That((live.Status, live.Watchers), Is.EqualTo(((MatchStatus?)MatchStatus.Playing, 3)), "players see how many watch");
            Assert.That(t.Entrants[5].Left, Is.True, "an entrant who left is marked");
            Assert.That((t.Champion, t.Standings.Count), Is.EqualTo(((int?)null, 0)), "no champion or places while running");
        }

        [Test]
        public void AFinishedTournamentHasAChampionAndEveryonesPlace()
        {
            var t = ((ServerMsg.TournamentUpdate)Wire.ParseServer(Golden("server_tournament_update_finished.json"))).Tournament;
            Assert.That(t.Status, Is.EqualTo(TournamentStatus.Finished));
            Assert.That(t.Round, Is.Null, "no round is being played once it is over");
            Assert.That(t.Standings.Count, Is.EqualTo(t.Entrants.Count), "everyone has a place");
            Assert.That((t.Standings[0].Seed, t.Standings[0].Place), Is.EqualTo((t.Champion.Value, 1)), "the champion is first");
            var final = t.Rounds.Last().Single();
            Assert.That(final.Result.Score.Count, Is.EqualTo(2), "a played match's score is A's then B's");
            Assert.That(final.Result.Winner, Is.EqualTo(t.Champion), "the final's winner is the champion");
        }

        [Test]
        public void ASpectatedEventIsThePlayersOwnMessageTaggedWithItsMatch()
        {
            var shot = (ServerMsg.Spectated)Wire.ParseServer(Golden("server_spectated.json"));
            Assert.That(shot.MatchId, Is.Not.Null.And.Not.Empty, "every watched frame names its match, so a stale one can be dropped");
            Assert.That(shot.Event, Is.TypeOf<ServerMsg.ShotResult>(), "the event reads with the players' own parser");
            var over = (ServerMsg.Spectated)Wire.ParseServer(Golden("server_spectated_game_over.json"));
            var gameOver = (ServerMsg.GameOver)over.Event;
            Assert.That((gameOver.RewardCoins, gameOver.Grants.Count), Is.EqualTo(((long?)null, 0)), "a tournament match pays nobody, watchers included");

            var future = Golden("server_spectated.json");
            future["event"] = JObject.Parse("{\"t\":\"from_the_future\"}");
            var unknown = (ServerMsg.Spectated)Wire.ParseServer(future);
            Assert.That(unknown, Is.Not.Null, "an event this build does not know must not lose the frame");
            Assert.That(unknown.Event, Is.Null, "the unknown event itself reads as nothing, to be ignored");
        }

        [Test]
        public void TournamentNamesThisBuildDoesNotKnowReadAsAbsent()
        {
            var frame = Golden("server_tournament_update.json");
            frame["tournament"]["status"] = "paused";
            frame["tournament"]["rounds"][1][0]["status"] = "coin_toss";
            frame["tournament"]["rounds"][0][1]["result"]["how"] = "dice";
            frame["tournament"]["prize"] = "glory";
            var t = ((ServerMsg.TournamentUpdate)Wire.ParseServer(frame)).Tournament;
            Assert.That((t.Status, t.Rounds[1][0].Status, t.Rounds[0][1].Result.How), Is.EqualTo(((TournamentStatus?)null, (MatchStatus?)null, (Decided?)null)),
                "a newer server's status or result must not break this build's bracket");
            Assert.That(t.Rounds[1][1].Watchers, Is.EqualTo(3), "the rest of the frame still reads");

            var room = Golden("server_room_update_tournament.json");
            room["kind"] = "league";
            Assert.That(((ServerMsg.RoomUpdate)Wire.ParseServer(room)).Kind, Is.Null, "an unknown room kind reads as absent");
            var end = Golden("server_spectate_end.json");
            end["reason"] = "meteor";
            Assert.That(((ServerMsg.SpectateEnd)Wire.ParseServer(end)).Reason, Is.Null, "an unknown reason still ends the watch");
        }

        [Test]
        public void TheTournamentMessagesThisAppSendsAreWrittenAsTheServerReadsThem()
        {
            var cases = new (ClientMsg msg, string json)[]
            {
                (new ClientMsg.TournamentReady { MatchId = "m1" }, "{\"t\":\"tournament_ready\",\"match_id\":\"m1\"}"),
                (new ClientMsg.Spectate { MatchId = "m2" }, "{\"t\":\"spectate\",\"match_id\":\"m2\"}"),
                (new ClientMsg.SpectateStop(), "{\"t\":\"spectate_stop\"}"),
            };
            foreach (var (msg, json) in cases)
                Assert.That(JToken.DeepEquals(Wire.ToJson(msg), JObject.Parse(json)), Is.True, $"{msg.GetType().Name}: {Wire.ToJson(msg)}");
            Assert.That(ClientFeature.Tournaments, Is.EqualTo("tournaments"), "the name the server looks for in features");
        }
    }

    public class FixedTests
    {
        [Test]
        public void IsqrtIsTheExactFloorSquareRoot()
        {
            long[] extra = { (1L << 31) - 1, 1L << 40, (1L << 52) + 12345, 7_200_000_000_000_000, long.MaxValue };
            for (long n = 0; n < 10_000; n++) Check(n);
            foreach (var n in extra) Check(n);

            static void Check(long n)
            {
                long r = Fixed.Isqrt(n);
                Assert.That(r * r <= n, $"isqrt({n}) = {r} is too large");
                Assert.That((decimal)(r + 1) * (r + 1) > n, $"isqrt({n}) = {r} is too small");
            }
        }

        [Test]
        public void ScalingIsSymmetricUnderNegation()
        {
            foreach (long a in new long[] { -1_792_000, -12_345, -1, 1, 777, 1_792_000 })
            foreach (long q in new long[] { 1, 45_875, 58_982, Fixed.Q16 - 1 })
                Assert.That(Fixed.MulQ16(-a, q), Is.EqualTo(-Fixed.MulQ16(a, q)), "mirror shots must land mirrored");
        }
    }
}
