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
