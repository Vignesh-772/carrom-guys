using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class ShotPlannerStrengthTests
    {
        [Test]
        public void OldLevelsAreOddStrengthsAndEvenStrengthsSitBetweenThem()
        {
            // The five settings players already knew, as strengths 1, 3, 5, 7 and 9.
            var old = new[]
            {
                (4, 0.060, 0.16, 0.50),
                (10, 0.034, 0.10, 0.30),
                (24, 0.018, 0.06, 0.15),
                (48, 0.009, 0.035, 0.05),
                (90, 0.004, 0.015, 0.0),
            };
            for (int k = 0; k < old.Length; k++)
            {
                var lv = AiLevel.For(2 * k + 1);
                var (candidates, aim, power, settle) = old[k];
                Assert.That((lv.Candidates, lv.AimNoise, lv.PowerNoise, lv.SettleRate), Is.EqualTo((candidates, aim, power, settle)),
                    $"strength {2 * k + 1} should play exactly as old level {k + 1}");
                Assert.That(lv.Lookahead, Is.Zero, $"strength {2 * k + 1} should not look ahead");
            }
            for (int s = 2; s <= 8; s += 2)
            {
                AiLevel below = AiLevel.For(s - 1), lv = AiLevel.For(s), above = AiLevel.For(s + 1);
                Assert.That(lv.Candidates, Is.InRange(below.Candidates + 1, above.Candidates - 1), $"strength {s}: candidates between its neighbours");
                Assert.That(lv.AimNoise, Is.LessThan(below.AimNoise).And.GreaterThan(above.AimNoise), $"strength {s}: aim noise between its neighbours");
                Assert.That(lv.PowerNoise, Is.LessThan(below.PowerNoise).And.GreaterThan(above.PowerNoise), $"strength {s}: power noise between its neighbours");
                Assert.That(lv.SettleRate, Is.LessThan(below.SettleRate).And.GreaterThan(above.SettleRate), $"strength {s}: settle rate between its neighbours");
            }
        }

        [Test]
        public void StrengthTenOutdoesNineOnEveryLeverAndLooksAhead()
        {
            AiLevel nine = AiLevel.For(9), ten = AiLevel.For(10);
            Assert.That(ten.Candidates, Is.GreaterThan(nine.Candidates), "strength 10 should search more candidates than 9");
            Assert.That(ten.AimNoise, Is.LessThan(nine.AimNoise), "strength 10 should aim more truly than 9");
            Assert.That(ten.PowerNoise, Is.LessThan(nine.PowerNoise), "strength 10 should judge power better than 9");
            Assert.That(ten.SettleRate, Is.LessThanOrEqualTo(nine.SettleRate), "strength 10 should never settle more than 9");
            Assert.That(ten.Lookahead * ten.FollowUps, Is.GreaterThan(0), "strength 10 should look one shot past a pot");
        }

        [Test]
        public void StrengthOutsideOneToTenIsClamped()
        {
            Assert.That(AiLevel.For(0).Candidates, Is.EqualTo(AiLevel.For(1).Candidates), "strength 0 should play as 1");
            Assert.That(AiLevel.For(-3).AimNoise, Is.EqualTo(AiLevel.For(1).AimNoise), "a negative strength should play as 1");
            Assert.That(AiLevel.For(11).Candidates, Is.EqualTo(AiLevel.For(10).Candidates), "strength 11 should play as 10");
        }

        [Test]
        public void StrengthIsMonotonic_NineBeatsTwoInMostOf40SeededGames()
        {
            const int games = 40;
            var won = new bool[games];
            var clock = Stopwatch.StartNew();
            Parallel.For(0, games, g =>
            {
                int strongSeat = g % 2; // take turns breaking
                var state = new GameState(new GameConfig(Mode.Classic, 2));
                for (int shot = 0; shot < 600 && !state.Status.Over; shot++)
                {
                    int strength = state.Turn == strongSeat ? 9 : 2;
                    Rules.ApplyShot(state, ShotPlanner.Plan(state, strength, g * 7919 + shot));
                }
                won[g] = state.Status.Over && state.Status.Winners.Contains(strongSeat);
            });
            int wins = won.Count(w => w);
            TestContext.Progress.WriteLine($"strength 9 beat strength 2 in {wins}/{games} Classic games ({clock.ElapsedMilliseconds} ms)");
            Assert.That(wins, Is.GreaterThanOrEqualTo(30), $"strength 9 should beat strength 2 in most games (at least 30 of {games}); won {wins}");
        }

        [Test]
        public void StrengthTenPlansAMidGamePositionUnder400Ms()
        {
            var positions = PlannerPositions.MidGame.Where(s => s.ShotNumber >= 10).Take(12).ToList();
            ShotPlanner.Plan(positions[0], 10, 0); // JIT warm-up
            // CPU time is the budget: wall time also counts whatever else this
            // machine is busy with, which says nothing about the planner. Plans
            // run one at a time here, so the process's CPU time is the plan's.
            var process = Process.GetCurrentProcess();
            var cpu = new List<double>();
            var wall = new List<double>();
            foreach (var style in new[] { "steady", "aggressive" })
            {
                for (int i = 0; i < positions.Count; i++)
                {
                    process.Refresh();
                    var cpuBefore = process.TotalProcessorTime;
                    var clock = Stopwatch.StartNew();
                    ShotPlanner.Plan(positions[i], 10, i, style);
                    wall.Add(clock.Elapsed.TotalMilliseconds);
                    process.Refresh();
                    cpu.Add((process.TotalProcessorTime - cpuBefore).TotalMilliseconds);
                }
            }
            cpu.Sort();
            wall.Sort();
            double median = cpu[cpu.Count / 2];
            TestContext.Progress.WriteLine(
                $"strength 10 mid-game plan over {cpu.Count} plans: CPU median {median:F0} ms, worst {cpu[cpu.Count - 1]:F0} ms; "
                + $"wall median {wall[wall.Count / 2]:F0} ms, worst {wall[wall.Count - 1]:F0} ms");
#if UNITY_EDITOR
            // The editor runs Mono with debug code generation, which says nothing
            // about IL2CPP on a phone; the budget is held by the .NET test run.
            Assert.Pass($"strength 10 median plan {median:F0} ms of CPU in the editor (budget is checked by dotnet test)");
#else
            Assert.That(median, Is.LessThan(400), $"strength 10 must stay quick enough for a phone: median plan {median:F0} ms of CPU (budget 400 ms)");
#endif
        }
    }
}
