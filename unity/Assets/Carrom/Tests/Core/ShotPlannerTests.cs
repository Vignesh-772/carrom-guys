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
