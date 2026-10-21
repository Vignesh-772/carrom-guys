// The C# twin against the Rust authority. Every case in
// conformance/corpus.json is replayed here and must match bit for bit:
// the outcome, the state hash after every shot, and the final state.
//
// If this fails after a Rust change, port the change into Carrom.Core.
// If it fails after a C# change, the C# change is wrong — the server will
// disagree with every phone about where the coins stopped.
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public static class Repo
    {
        /// <summary>Walks up from the working directory to the repo root (the folder holding conformance/).</summary>
        public static string Root()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            var probe = dir;
            while (probe != null)
            {
                if (File.Exists(Path.Combine(probe.FullName, "conformance", "corpus.json"))) return probe.FullName;
                probe = probe.Parent;
            }
            var asm = new DirectoryInfo(Path.GetDirectoryName(typeof(Repo).Assembly.Location) ?? ".");
            while (asm != null)
            {
                if (File.Exists(Path.Combine(asm.FullName, "conformance", "corpus.json"))) return asm.FullName;
                asm = asm.Parent;
            }
            throw new FileNotFoundException("conformance/corpus.json not found above " + dir.FullName);
        }

        public static JObject Corpus() => JObject.Parse(File.ReadAllText(Path.Combine(Root(), "conformance", "corpus.json")));
    }

    public class ConformanceTests
    {
        [Test]
        public void TuningConstantsMatchTheRustAuthority()
        {
            var expected = Repo.Corpus()["params"];
            var actual = CoreJson.ParamsJson();
            Assert.That(JToken.DeepEquals(expected, actual), Is.True,
                $"Params.cs drifted from core-rs params.rs.\nRust: {expected}\nC#:   {actual}");
        }

        [Test]
        public void TheRulesVersionMatchesTheRustAuthority()
        {
            var rust = (int?)Repo.Corpus()["rules_version"];
            Assert.That(rust, Is.EqualTo(Params.RulesVersion),
                $"Params.RulesVersion is {Params.RulesVersion} but core-rs RULES_VERSION is {rust}: the phone would " +
                "tell the server it plays rules it does not");
        }

        [Test]
        public void TheOpeningLayoutMatchesTheRustAuthority()
        {
            var corpus = Repo.Corpus();
            var opening = new GameState(new GameConfig(Mode.Freestyle, 2));
            Assert.That(StateHash.Of(opening), Is.EqualTo((string)corpus["opening_hash"]), "opening hash differs");
            Assert.That(JToken.DeepEquals(corpus["opening_state"], CoreJson.ToJson(opening)), Is.True,
                "opening state JSON differs from Rust's");
        }

        [Test]
        public void EveryRecordedShotReplaysExactly()
        {
            var corpus = Repo.Corpus();
            int shots = 0;
            foreach (var c in corpus["cases"])
            {
                string name = (string)c["name"];
                var state = new GameState(new GameConfig(CoreJson.ParseMode((string)c["mode"]), (int)c["players"]));
                int i = 0;
                foreach (var step in c["steps"])
                {
                    var shot = CoreJson.ShotFrom(step["shot"]);
                    var error = state.Validate(shot);
                    Assert.That(error, Is.Null, $"{name} shot {i}: C# rejected ({error}) a shot Rust played");
                    var outcome = Rules.ApplyShot(state, shot);
                    var got = CoreJson.ToJson(outcome);
                    Assert.That(JToken.DeepEquals(step["outcome"], got), Is.True,
                        $"{name} shot {i}: outcome differs.\nRust: {step["outcome"]}\nC#:   {got}");
                    Assert.That(StateHash.Of(state), Is.EqualTo((string)step["hash"]), $"{name} shot {i}: state hash differs");
                    i++;
                    shots++;
                }
                Assert.That(JToken.DeepEquals(c["final_state"], CoreJson.ToJson(state)), Is.True, $"{name}: final state differs");
            }
            Assert.That(shots, Is.GreaterThan(100), "the corpus should hold a meaningful number of shots");
        }

        [Test]
        public void StateJsonRoundTrips()
        {
            foreach (var c in Repo.Corpus()["cases"])
            {
                var state = CoreJson.StateFrom(c["final_state"]);
                Assert.That(JToken.DeepEquals(c["final_state"], CoreJson.ToJson(state)), Is.True,
                    $"{c["name"]}: reading then writing a state must not change it");
                Assert.That(StateHash.Of(state), Is.EqualTo((string)c["steps"].Last()["hash"]),
                    $"{c["name"]}: a parsed state must hash like the original");
            }
        }
    }
}
