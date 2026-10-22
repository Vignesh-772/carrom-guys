// The Journey twin against the Rust authority. Every case in
// conformance/journey_corpus.json is replayed here and must match bit for
// bit: the starting layout, the outcome and state hash after every strike,
// refused strikes, and the final status. The server grants stars only for a
// replay that wins in Rust, so a drift here means players win stages on the
// phone that the server then refuses.
//
// If this fails after a Rust change, port the change into Challenge.cs.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class ChallengeTests
    {
        static JourneyData Journey() => JourneyData.Parse(File.ReadAllText(
            Path.Combine(Repo.Root(), "unity", "Assets", "Carrom", "Resources", "Carrom", "Data", "journey.json")));

        static JObject Corpus() => JObject.Parse(File.ReadAllText(
            Path.Combine(Repo.Root(), "conformance", "journey_corpus.json")));

        [Test]
        public void EveryStrikeInTheJourneyCorpusReplaysExactly()
        {
            var journey = Journey();
            int strikes = 0;
            foreach (var c in Corpus()["cases"])
            {
                string name = (string)c["name"];
                var stage = c["stage_def"] != null ? JourneyData.StageFrom(c["stage_def"]) : journey.Stage((string)c["stage"]);
                Assert.That(stage, Is.Not.Null, $"{name}: journey.json has no stage {c["stage"]}");
                var state = new ChallengeState(stage);
                Assert.That(Challenge.Hash(state), Is.EqualTo((string)c["start_hash"]),
                    $"{name}: the starting layout differs from Rust's (piece ids or the ×2560 scaling)");
                int i = 0;
                foreach (var step in c["steps"])
                {
                    var shot = CoreJson.ShotFrom(step["shot"]);
                    var error = state.Validate(shot);
                    if (step["rejected"] != null)
                    {
                        Assert.That(error?.Code(), Is.EqualTo((string)step["rejected"]),
                            $"{name} strike {i}: Rust refused this strike");
                    }
                    else
                    {
                        Assert.That(error, Is.Null, $"{name} strike {i}: C# rejected ({error}) a strike Rust played");
                        var got = Challenge.ToJson(Challenge.ApplyShot(state, shot));
                        Assert.That(JToken.DeepEquals(step["outcome"], got), Is.True,
                            $"{name} strike {i}: outcome differs.\nRust: {step["outcome"]}\nC#:   {got}");
                    }
                    Assert.That(Challenge.Hash(state), Is.EqualTo((string)step["hash"]), $"{name} strike {i}: state hash differs");
                    i++;
                    strikes++;
                }
                Assert.That(JToken.DeepEquals(c["final_status"], Challenge.ToJson(state.Status)), Is.True,
                    $"{name}: final status differs.\nRust: {c["final_status"]}\nC#:   {Challenge.ToJson(state.Status)}");
            }
            Assert.That(strikes, Is.GreaterThanOrEqualTo(10), "the corpus should hold a real number of strikes");
        }

        [Test]
        public void EveryStageSolutionWinsWithThreeStars()
        {
            var stages = Journey().AllStages().ToList();
            Assert.That(stages.Count, Is.EqualTo(72), "six chapters of twelve stages");
            foreach (var stage in stages)
            {
                var end = Challenge.Replay(stage, stage.Solution);
                Assert.That(end.Status, Is.EqualTo(ChallengeStatus.Won(3)),
                    $"{stage.Id}: the tool's solution must win within s3 = {stage.Stars[0]} with no foul, got {end.Status}");
                Assert.That(end.ShotsUsed, Is.EqualTo(stage.Par), $"{stage.Id}: the solution takes par strikes");
            }
        }

        [Test]
        public void StageIdsFollowTheOrderOfAppearance()
        {
            var stage = JourneyData.StageFrom(JObject.Parse(
                @"{""id"":""t-1"",""name"":""t"",""brief"":""t"",""goal"":{""type"":""queen_cover""},""shots"":1,""stars"":[1,1,1],
                   ""pieces"":[{""kind"":""black"",""x"":100,""y"":-200},{""kind"":""white"",""x"":0,""y"":5000},
                               {""kind"":""queen"",""x"":0,""y"":0},{""kind"":""white"",""x"":-7000,""y"":9000}]}"));
            var state = new ChallengeState(stage);
            var on = Enumerable.Range(0, Layout.BodyCount).Where(id => state.Pieces[id].OnBoard).ToList();
            Assert.That(on, Is.EqualTo(new List<int> { 1, 2, 10, 19 }), "whites take 1.., blacks 10.., the queen 19");
            Assert.That(state.Pieces[10].Pos, Is.EqualTo(new V2(100 * 2560, -200 * 2560)),
                "positions are hundredths of a mm, ×2560 in fixed units");
            Assert.That(state.Placed, Is.EqualTo(state.Pieces.Select(p => p.OnBoard).ToArray()));
        }

        [Test]
        public void TheJourneyFileParsesEveryField()
        {
            var journey = Journey();
            var chapter = journey.Chapters[0];
            Assert.That((chapter.Number, chapter.Name, chapter.Board), Is.EqualTo((1, "Chennai Terrace", "board.chennai")));
            var s = journey.Stage("1-2");
            Assert.That(s.Goal.Type, Is.EqualTo(GoalType.PocketCount));
            Assert.That(s.Goal.Kinds, Is.EqualTo(new List<Kind> { Kind.Black }));
            Assert.That(s.Goal.Count, Is.EqualTo(2));
            Assert.That(s.Forbid, Is.EqualTo(new List<Kind> { Kind.White }), "1-2 forbids whites");
            Assert.That(s.Stars[2], Is.EqualTo(s.Shots), "s1 is the strike limit");
            Assert.That((s.Chapter, s.Number, s.IsCheckpoint), Is.EqualTo((1, 2, false)));
            Assert.That(journey.Stage("1-4").IsCheckpoint, Is.True, "stage 4 of a chapter is a checkpoint");
            Assert.That(s.Difficulty, Is.InRange(1, 100), "difficulty is read from the file");
            Assert.That(s.Robustness, Is.InRange(30, 100), "robustness is read from the file");
            Assert.That(s.Replay, Is.InRange(50, 100), "replay (plain wobbled replays that three-star the solution) is read from the file");
            Assert.That(s.Stars, Is.EqualTo(new[] { s.Par, s.Par + 1, s.Par + 2 }), "three stars at par, two at par + 1, one at the limit");
            Assert.That(journey.Chapters.Select(c => c.Board),
                Is.EqualTo(new[] { "board.chennai", "board.mumbai", "board.kolkata", "board.goa", "board.jaipur", "board.kerala" }),
                "each chapter is played on its own board");
        }

        [Test]
        public void ASlowDirectPotWithNoStrikerCushionEventIsNotACushionPot()
        {
            // A white 0.05 mm outside a pocket's capture circle, nudged in by a strike
            // too slow to record a Hit: no Cushion event either, so no cushion pot.
            var stage = JourneyData.StageFrom(JObject.Parse(
                @"{""id"":""t-1"",""name"":""t"",""brief"":""t"",""pieces"":[{""kind"":""white"",""x"":32254,""y"":32254}],
                   ""goal"":{""type"":""cushion_pot"",""count"":1},""shots"":3,""stars"":[1,2,3]}"));
            var state = new ChallengeState(stage);
            // Without this the case passes vacuously once a resize moves a pocket over
            // the white: it did, carrying numbers from before 6 October.
            var white = new V2(state.Pieces[1].X, state.Pieces[1].Y);
            Assert.That(Layout.Pockets().All(p => white.Sub(p).Len2 >= Params.PocketCapture * Params.PocketCapture), Is.True,
                "the white must start outside every pocket's capture circle; re-find the position after a resize");
            var shot = new ShotInput { Place = 13529600, DirX = 281640, DirY = 600000, Power = 277 };
            var o = Challenge.ApplyShot(state, shot, out var sim);
            Assert.That(sim.Pocketed, Is.EqualTo(new List<int> { 1 }), "the white falls");
            Assert.That(sim.FirstContact, Is.EqualTo(1), "the striker touched it");
            Assert.That(sim.Events.Any(e => (e.Kind == EventKind.Hit || e.Kind == EventKind.Cushion) && (e.A == Layout.Striker || (e.Kind == EventKind.Hit && e.B == Layout.Striker))),
                Is.False, "the case needs a strike that records no striker event");
            Assert.That(o.CushionFirst, Is.False, "a slow direct pot must not count as banking off a cushion first");
            Assert.That((state.CushionPots, state.Status), Is.EqualTo((0, ChallengeStatus.Playing)), "no cushion pot, so the stage goes on");
        }

        [Test]
        public void StrikeValuesBeyondAnyLimitAreRefusedNotThrown()
        {
            // Math.Abs(long.MinValue) throws; the Rust twin refuses the value, so C# must too.
            var stage = Journey().Stage("1-1");
            var state = new ChallengeState(stage);
            var ok = stage.Solution[0];
            foreach (long v in new[] { long.MinValue, long.MaxValue, long.MinValue + 1 })
            {
                var place = ok;
                place.Place = v;
                Assert.That(state.Validate(place), Is.EqualTo((ShotError?)ShotError.OffBaseline), $"place {v} is off the baseline");
                var dir = ok;
                dir.DirX = v;
                Assert.That(state.Validate(dir), Is.EqualTo((ShotError?)ShotError.BadDirection), $"dir_x {v} is out of range");
            }
        }

        [Test]
        public void AStrikeAfterTheEndIsRejected()
        {
            var stage = Journey().Stage("1-1");
            var state = Challenge.Replay(stage, stage.Solution);
            Assert.That(state.Status.IsOver, Is.True);
            string before = Challenge.Hash(state);
            var ex = Assert.Throws<ShotRejectedException>(() => Challenge.ApplyShot(state, stage.Solution[0]),
                "a finished stage takes no more strikes");
            Assert.That(ex.Error, Is.EqualTo(ShotError.GameOver));
            Assert.That(Challenge.Hash(state), Is.EqualTo(before), "a refused strike changes nothing");
        }
    }
}
