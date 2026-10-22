using System;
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
        public void NoStylePlaysASimulatedFoulWhenOnlyItsExtraPowerFouls()
        {
            // Every pot the aggressive player lines up here follows the coin in
            // when hit at its extra power, and the nine spots the old straight
            // fallbacks used are all blocked, yet the same pots at the power
            // they need are clean, and so is a tap from a free spot.
            var state = new GameState(new GameConfig(Mode.Classic, 4)) { Turn = 2, ShotNumber = 40 };
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            // A coin on each of those spots, 37.67 mm off the baseline: each blocks the
            // stretch it did with 36 mm coins 32 mm off it, so the same gaps stay free.
            var pieces = new (int id, long x, long y)[]
            {
                (3, -14263143, 74154449), (5, -55443517, 54869551), (6, -27456572, 54869551),
                (8, 41899901, 74154449), (11, -42164711, 74154449), (12, 13571240, 74154449),
                (13, 55903004, 74154449), (15, 27181745, 74154449), (17, 647586, 74154449),
                (19, 86831722, 77576031),
            };
            foreach (var (id, x, y) in pieces) state.Pieces[id] = new Piece { X = x, Y = y, OnBoard = true };
            var tap = new ShotInput { Place = -49113600, DirX = 0, DirY = 1000, Power = 30 };
            Assert.That(state.Validate(tap), Is.Null, "the tap that proves a clean shot exists should be legal");
            Assert.That(Rules.ApplyShot(state.Clone(), tap).Foul, Is.False, "a straight tap from a free spot should be clean here");

            var failures = new List<string>();
            var gate = new object();
            Parallel.For(AiLevel.Weakest, AiLevel.Strongest + 1, strength =>
            {
                foreach (string style in PlannerPositions.NamedStyles)
                {
                    foreach (int seed in new[] { 0, 1, 2, 3, 54339 })
                    {
                        var plan = ShotPlanner.Decide(state, strength, seed, style);
                        bool fouls = Rules.ApplyShot(state.Clone(), plan.Intended).Foul;
                        if (plan.IntendedFoul || fouls)
                            lock (gate) failures.Add($"{style} strength {strength} seed {seed}: intended a foul ({plan.Simulated} simulated, {plan.Fouls} fouled)");
                    }
                }
            });
            Assert.That(failures, Is.Empty, "a style's taste must never make the planner play a simulated foul while a clean shot exists");
        }

        [Test]
        public void AggressiveTurnsDownAHardPotWhoseNearMissesSinkTheStriker()
        {
            // Freestyle, three coins left. The hard pot below is clean when played
            // exactly, but turned by the aim error of a strength 7-10 player, or
            // hit with its power error, the striker follows the coin in.
            var state = new GameState(new GameConfig(Mode.Freestyle, 2)) { Turn = 0, ShotNumber = 12, Queen = Queen.Covered(1) };
            state.Scores[0] = 3;
            state.Scores[1] = 27;
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            state.Pieces[1] = new Piece { X = 64076766, Y = -71268271, OnBoard = true };
            state.Pieces[9] = new Piece { X = -72256482, Y = 68217077, OnBoard = true };
            state.Pieces[15] = new Piece { X = 65488068, Y = 46763857, OnBoard = true };
            var fragile = new ShotInput { Place = 15744000, DirX = -137096, DirY = 199795, Power = 368 };
            Assert.That(Rules.ApplyShot(state.Clone(), fragile).Foul, Is.False, "the fragile pot should be clean when played exactly");

            foreach (int strength in new[] { 7, 9, 10 })
            {
                var lv = AiLevel.For(strength);
                Assert.That(NearMissFouls(state, fragile, lv), Is.GreaterThanOrEqualTo(2),
                    $"strength {strength}: the fragile pot's near misses should sink the striker, or this test proves nothing");
                foreach (int seed in new[] { 0, 1, 2 })
                {
                    var plan = ShotPlanner.Decide(state, strength, seed, "aggressive");
                    Assert.That(plan.Intended, Is.Not.EqualTo(fragile),
                        $"strength {strength} seed {seed}: aggressive chose the pot that scratches on a near miss");
                    Assert.That(NearMissFouls(state, plan.Intended, lv), Is.Zero,
                        $"strength {strength} seed {seed}: aggressive's pick should survive its own aim and power error");
                }
            }
        }

        /// <summary>How many of a shot's near misses (aim turned by the level's aim error either way, or power up by its power error) foul.</summary>
        static int NearMissFouls(GameState state, ShotInput shot, AiLevel lv)
        {
            int fouls = 0;
            foreach (var (angle, scale) in new[] { (lv.AimNoise, 1.0), (-lv.AimNoise, 1.0), (0.0, 1 + lv.PowerNoise) })
            {
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                var miss = new ShotInput
                {
                    Place = shot.Place,
                    DirX = (long)Math.Round(shot.DirX * cos - shot.DirY * sin),
                    DirY = Math.Max(0, (long)Math.Round(shot.DirX * sin + shot.DirY * cos)),
                    Power = Math.Min(GameState.MaxPower, (int)Math.Round(shot.Power * scale)),
                };
                if (state.Validate(miss) == null && Rules.ApplyShot(state.Clone(), miss).Foul) fouls++;
            }
            return fouls;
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
