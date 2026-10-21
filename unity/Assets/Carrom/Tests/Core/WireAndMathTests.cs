using System.IO;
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
