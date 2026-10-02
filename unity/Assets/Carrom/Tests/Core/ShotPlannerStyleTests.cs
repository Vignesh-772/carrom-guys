using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class ShotPlannerStyleTests
    {
        [Test]
        public void EveryStyleAndStrengthRefusesASimulatedFoulWhenACleanShotExists()
        {
            var positions = PlannerPositions.MidGame.Where((_, i) => i % 5 == 0).ToList();
            int contested = 0, checkedPlans = 0;
            var failures = new List<string>();
            var gate = new object();
            Parallel.For(0, positions.Count, p =>
            {
                var state = positions[p];
                foreach (string style in PlannerPositions.NamedStyles)
                {
                    for (int strength = AiLevel.Weakest; strength <= AiLevel.Strongest; strength++)
                    {
                        var plan = ShotPlanner.Decide(state, strength, seed: p * 100 + strength, style);
                        bool cleanExists = plan.Simulated > plan.Fouls;
                        // An independent replay of what it meant to play, not the planner's own word.
                        var replay = state.Clone();
                        bool intendedFouls = Rules.ApplyShot(replay, plan.Intended).Foul;
                        lock (gate)
                        {
                            checkedPlans++;
                            if (cleanExists && plan.Fouls > 0) contested++;
                            if (cleanExists && (plan.IntendedFoul || intendedFouls))
                                failures.Add($"position {p} ({state.Config.Mode}, shot {state.ShotNumber}), {style} strength {strength}: "
                                             + $"chose a simulated foul with {plan.Simulated - plan.Fouls} clean shots found");
                        }
                    }
                }
            });
            TestContext.Progress.WriteLine($"foul refusal: {checkedPlans} plans, {contested} with both fouls and clean shots on the table");
            Assert.That(failures, Is.Empty, "the planner must never play a shot it simulated to be a foul when it found a clean one");
            Assert.That(contested, Is.GreaterThan(0), "the positions should include some where a foul was on offer, or this test proves nothing");
        }

        [Test]
        public void AggressiveHitsHarderThanDefensiveOnAverage()
        {
            var positions = PlannerPositions.MidGame;
            double aggressive = AveragePower(positions, "aggressive");
            double defensive = AveragePower(positions, "defensive");
            TestContext.Progress.WriteLine($"average power over {positions.Count} positions: aggressive {aggressive:F0}, defensive {defensive:F0}");
            Assert.That(aggressive, Is.GreaterThan(defensive),
                $"aggressive should play harder than defensive on average: {aggressive:F0} vs {defensive:F0}");
        }

        [Test]
        public void TricksterPlaysMoreCushionFirstShotsThanSteady()
        {
            var positions = PlannerPositions.MidGame;
            int trickster = CushionFirstShots(positions, "trickster");
            int steady = CushionFirstShots(positions, "steady");
            TestContext.Progress.WriteLine($"cushion-first shots over {positions.Count} positions: trickster {trickster}, steady {steady}");
            Assert.That(trickster, Is.GreaterThan(steady),
                $"trickster should send the striker off a cushion first more often than steady: {trickster} vs {steady}");
        }

        [Test]
        public void UnknownOrMissingStylePlaysSteady()
        {
            var state = PlannerPositions.MidGame[3];
            var steady = ShotPlanner.Plan(state, 5, 11, "steady");
            foreach (var style in new[] { null, "", "Steady", "showboat" })
                Assert.That(ShotPlanner.Plan(state, 5, 11, style), Is.EqualTo(steady), $"style \"{style ?? "null"}\" should play exactly as steady");
            Assert.That(AiStyles.Parse(" Trickster "), Is.EqualTo(AiStyle.Trickster), "style names should ignore case and spaces");
        }

        [Test]
        public void PlanIsDeterministicForTheSameSeed()
        {
            var positions = new List<GameState> { new GameState(new GameConfig(Mode.Classic, 2)) };
            positions.AddRange(PlannerPositions.MidGame.Where((_, i) => i % 9 == 1).Take(4));
            var mismatches = new List<string>();
            var gate = new object();
            Parallel.For(0, positions.Count, p =>
            {
                foreach (string style in PlannerPositions.NamedStyles)
                {
                    foreach (int strength in new[] { 2, 6, 10 })
                    {
                        var first = ShotPlanner.Decide(positions[p].Clone(), strength, 4242, style);
                        var second = ShotPlanner.Decide(positions[p].Clone(), strength, 4242, style);
                        if (!first.Played.Equals(second.Played) || !first.Intended.Equals(second.Intended))
                            lock (gate) mismatches.Add($"position {p}, {style} strength {strength}");
                    }
                }
            });
            Assert.That(mismatches, Is.Empty, "the same position, strength, style and seed must give the same shot");

            // And the seed is what varies it: a weak computer's error differs between seeds.
            var state = positions[1];
            var shots = Enumerable.Range(0, 10).Select(seed => ShotPlanner.Plan(state, 1, seed)).Distinct().Count();
            Assert.That(shots, Is.GreaterThan(1), "different seeds should give a weak computer different shots");
        }

        static double AveragePower(List<GameState> positions, string style)
        {
            var power = new int[positions.Count];
            Parallel.For(0, positions.Count, i => power[i] = ShotPlanner.Plan(positions[i], 7, i, style).Power);
            return power.Average();
        }

        static int CushionFirstShots(List<GameState> positions, string style)
        {
            var bank = new bool[positions.Count];
            Parallel.For(0, positions.Count, i =>
            {
                var shot = ShotPlanner.Plan(positions[i], 7, i, style);
                bank[i] = PlannerPositions.CushionFirst(positions[i], shot);
            });
            return bank.Count(b => b);
        }
    }
}
