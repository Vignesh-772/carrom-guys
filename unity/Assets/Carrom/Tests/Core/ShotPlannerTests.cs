using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class ShotPlannerTests
    {
        [Test]
        public void EveryPlannedShotIsLegalAtEveryStrengthAndStyle()
        {
            // Each recorded position is planned twice, at strengths walking up and
            // down the ladder, so every strength and every style meets many positions.
            foreach (var c in Repo.Corpus()["cases"])
            {
                var state = new GameState(new GameConfig(CoreJson.ParseMode((string)c["mode"]), (int)c["players"]));
                int i = 0;
                foreach (var step in c["steps"].Take(12))
                {
                    foreach (int strength in new[] { 1 + i % 10, 10 - i % 10 })
                    {
                        string style = PlannerPositions.Styles[(i + strength) % PlannerPositions.Styles.Length];
                        var shot = ShotPlanner.Plan(state, strength, seed: i * 10 + strength, style);
                        Assert.That(state.Validate(shot), Is.Null,
                            $"{c["name"]} shot {i} strength {strength} {style ?? "null"}: planner produced an illegal shot");
                    }
                    Rules.ApplyShot(state, CoreJson.ShotFrom(step["shot"]));
                    i++;
                }
            }
        }

        [Test]
        public void EveryPlanIsLegalAndCleanWhenOnlyANarrowGapOnTheBaselineIsFree()
        {
            // Coins sit along the shooter's baseline with one gap 3 mm wide, between
            // every spot the planner samples for aimed shots and every spot its
            // old fallbacks tried. The striker fits nowhere else.
            var state = new GameState(new GameConfig(Mode.Freestyle, 2)) { ShotNumber = 9 };
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            long reach = Params.StrikerRadius + Params.CoinRadius, step = 2 * reach - Fixed.Mm(1);
            long gapMid = Params.BaselineHalf / 16, halfGap = Fixed.Mm(3) / 2;
            int next = 1;
            for (long x = gapMid + halfGap + reach; x - reach < Params.BaselineHalf; x += step)
                state.Pieces[next++] = new Piece { X = x, Y = -Params.BaselineOffset, OnBoard = true };
            for (long x = gapMid - halfGap - reach; x + reach > -Params.BaselineHalf; x -= step)
                state.Pieces[next++] = new Piece { X = x, Y = -Params.BaselineOffset, OnBoard = true };

            Assert.That(state.CheckPlacement(gapMid), Is.Null, "the striker should fit in the gap");
            var sampled = Enumerable.Range(0, 15).Select(k => -Params.BaselineHalf + 2 * Params.BaselineHalf * k / 14)
                .Concat(Enumerable.Range(-8, 17).Select(k => k * Params.BaselineHalf / 8));
            Assert.That(sampled.Where(p => state.CheckPlacement(p) == null), Is.Empty,
                "every coarsely sampled spot should be blocked, or this test proves nothing");
            var tap = new ShotInput { Place = gapMid, DirX = 0, DirY = 1000, Power = 40 };
            Assert.That(Rules.ApplyShot(state.Clone(), tap).Foul, Is.False, "a tap from the gap should be clean");

            foreach (string style in PlannerPositions.Styles)
            {
                for (int strength = AiLevel.Weakest; strength <= AiLevel.Strongest; strength++)
                {
                    var plan = ShotPlanner.Decide(state, strength, seed: strength, style);
                    string who = $"{style ?? "null"} strength {strength}";
                    Assert.That(state.Validate(plan.Intended), Is.Null, $"{who}: the planned shot must be legal");
                    Assert.That(state.Validate(plan.Played), Is.Null, $"{who}: the played shot must be legal");
                    Assert.That(plan.Simulated, Is.GreaterThan(0), $"{who}: the planner should simulate shots from the gap, not guess");
                    Assert.That(plan.IntendedFoul || Rules.ApplyShot(state.Clone(), plan.Intended).Foul, Is.False,
                        $"{who}: a clean shot exists, so the planner must not intend a foul");
                }
            }
        }

        [Test]
        public void StrengthsNineAndTenSinkASittingCoin()
        {
            var state = new GameState(new GameConfig(Mode.Freestyle, 2)) { ShotNumber = 5 };
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            // A white coin a hand's width short of the far-left pocket, on its diagonal.
            var hole = Layout.Pockets()[3];
            state.Pieces[1] = new Piece { X = hole.X + Fixed.Mm(90), Y = hole.Y - Fixed.Mm(90), OnBoard = true };
            state.Pieces[19] = new Piece { X = Fixed.Mm(150), Y = 0, OnBoard = true };

            foreach (int strength in new[] { 9, 10 })
            {
                int sunk = 0;
                for (int seed = 0; seed < 10; seed++)
                {
                    var trial = state.Clone();
                    var shot = ShotPlanner.Plan(trial, strength, seed);
                    var outcome = Rules.ApplyShot(trial, shot);
                    if (outcome.Pocketed.Contains(1)) sunk++;
                }
                Assert.That(sunk, Is.GreaterThanOrEqualTo(7), $"strength {strength} should sink an easy coin most of the time; sank {sunk}/10");
            }
        }

        [Test]
        public void ComputerVersusComputerFinishesAGameInEveryStyle()
        {
            var games = new[]
            {
                (Mode.Freestyle, "aggressive", "defensive"),
                (Mode.Classic, "trickster", "steady"),
                (Mode.DiscPool, (string)null, "aggressive"),
            };
            foreach (var (mode, first, second) in games)
            {
                var state = new GameState(new GameConfig(mode, 2));
                int shots = 0;
                while (!state.Status.Over && shots < 600)
                {
                    bool firstToPlay = state.Turn == 0;
                    var shot = ShotPlanner.Plan(state, firstToPlay ? 7 : 5, seed: shots, firstToPlay ? first : second);
                    Rules.ApplyShot(state, shot);
                    shots++;
                }
                Assert.That(state.Status.Over, Is.True,
                    $"{mode}: two computers ({first ?? "null"}, {second}) should finish within 600 shots (took {shots})");
            }
        }

        [Test]
        public void ThreeComputersFinishAFreestyleGameAndEverySeatPlaysLegally()
        {
            // Against the computer, three-player Freestyle puts computers on the
            // right and top seats: each must plan from its own baseline.
            string[] styles = { "steady", "aggressive", "defensive" };
            var shotsBy = new int[4];
            for (int game = 0; game < 3; game++)
            {
                var state = new GameState(new GameConfig(Mode.Freestyle, 3));
                int shots = 0;
                while (!state.Status.Over && shots < 600)
                {
                    int p = state.Turn;
                    var shot = ShotPlanner.Plan(state, 2 + 3 * ((p + game) % 3), seed: game * 1000 + shots, styles[p]);
                    Assert.That(state.Validate(shot), Is.Null,
                        $"game {game} shot {shots}: the computer in seat {state.SeatOf(p)} planned an illegal shot");
                    Rules.ApplyShot(state, shot);
                    shotsBy[state.SeatOf(p)]++;
                    shots++;
                }
                Assert.That(state.Status.Over, Is.True, $"game {game}: three computers should finish within 600 shots (took {shots})");
                Assert.That(state.Status.Winners.All(w => w < 3), Is.True, $"game {game}: only one of the three players can win");
            }
            Assert.That(shotsBy.Take(3).All(n => n > 0), Is.True,
                $"bottom, right and top should all shoot; shots by seat {string.Join(",", shotsBy)}");
            Assert.That(shotsBy[3], Is.Zero, "nobody plays from the empty left side");
        }
    }

    /// <summary>Mid-game positions from seeded computer games, shared by the planner tests.</summary>
    internal static class PlannerPositions
    {
        /// <summary>Every style the planner knows, and null, which plays steady.</summary>
        public static readonly string[] Styles = { null, "aggressive", "defensive", "trickster", "steady" };

        public static readonly string[] NamedStyles = { "steady", "aggressive", "defensive", "trickster" };

        static readonly Lazy<List<GameState>> All = new Lazy<List<GameState>>(Build);

        /// <summary>
        /// Up to six positions from each of 12 games (Classic, Freestyle and Disc
        /// Pool in turn), taken from the opening to late in the game.
        /// </summary>
        public static List<GameState> MidGame => All.Value.Select(s => s.Clone()).ToList();

        static List<GameState> Build()
        {
            int[] snapshots = { 4, 10, 17, 24, 32, 40 };
            var modes = new[] { Mode.Classic, Mode.Freestyle, Mode.DiscPool };
            var perGame = new List<GameState>[12];
            Parallel.For(0, perGame.Length, g =>
            {
                var list = new List<GameState>();
                var state = new GameState(new GameConfig(modes[g % modes.Length], 2));
                for (int shot = 0; shot <= snapshots[snapshots.Length - 1] && !state.Status.Over; shot++)
                {
                    if (snapshots.Contains(shot)) list.Add(state.Clone());
                    Rules.ApplyShot(state, ShotPlanner.Plan(state, 4, g * 1000 + shot));
                }
                perGame[g] = list;
            });
            return perGame.SelectMany(list => list).ToList();
        }

        /// <summary>Whether the striker touched a cushion before it touched any piece.</summary>
        public static bool CushionFirst(GameState state, ShotInput shot)
        {
            var trial = state.Clone();
            Rules.ApplyShot(trial, shot, out var sim);
            foreach (var e in sim.Events)
            {
                if (e.A != Layout.Striker) continue;
                if (e.Kind == EventKind.Hit) return false;
                if (e.Kind == EventKind.Cushion) return true;
            }
            return false;
        }
    }
}
