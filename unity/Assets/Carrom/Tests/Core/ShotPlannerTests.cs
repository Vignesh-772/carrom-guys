using System.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class ShotPlannerTests
    {
        [Test]
        public void EveryPlannedShotIsLegalAtEveryLevel()
        {
            foreach (var c in Repo.Corpus()["cases"])
            {
                var state = new GameState(new GameConfig(CoreJson.ParseMode((string)c["mode"]), (int)c["players"]));
                int i = 0;
                foreach (var step in c["steps"].Take(12))
                {
                    for (int level = 1; level <= 5; level++)
                    {
                        var shot = ShotPlanner.Plan(state, level, seed: i * 10 + level);
                        Assert.That(state.Validate(shot), Is.Null,
                            $"{c["name"]} shot {i} level {level}: planner produced an illegal shot");
                    }
                    Rules.ApplyShot(state, CoreJson.ShotFrom(step["shot"]));
                    i++;
                }
            }
        }

        [Test]
        public void TheStrongestLevelSinksASittingCoin()
        {
            var state = new GameState(new GameConfig(Mode.Freestyle, 2)) { ShotNumber = 5 };
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            // A white coin a hand's width short of the far-left pocket, on its diagonal.
            var hole = Layout.Pockets()[3];
            state.Pieces[1] = new Piece { X = hole.X + Fixed.Mm(90), Y = hole.Y - Fixed.Mm(90), OnBoard = true };
            state.Pieces[19] = new Piece { X = Fixed.Mm(150), Y = 0, OnBoard = true };

            int sunk = 0;
            for (int seed = 0; seed < 10; seed++)
            {
                var trial = state.Clone();
                var shot = ShotPlanner.Plan(trial, 5, seed);
                var outcome = Rules.ApplyShot(trial, shot);
                if (outcome.Pocketed.Contains(1)) sunk++;
            }
            Assert.That(sunk, Is.GreaterThanOrEqualTo(7), $"level 5 should sink an easy coin most of the time; sank {sunk}/10");
        }

        [Test]
        public void ComputerVersusComputerFinishesAGame()
        {
            foreach (var mode in new[] { Mode.Freestyle, Mode.Classic, Mode.DiscPool })
            {
                var state = new GameState(new GameConfig(mode, 2));
                int shots = 0;
                while (!state.Status.Over && shots < 600)
                {
                    var shot = ShotPlanner.Plan(state, state.Turn == 0 ? 4 : 3, seed: shots);
                    Rules.ApplyShot(state, shot);
                    shots++;
                }
                Assert.That(state.Status.Over, Is.True, $"{mode}: two computers should finish within 600 shots (took {shots})");
            }
        }
    }
}
