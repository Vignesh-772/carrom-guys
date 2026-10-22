// The player-count rule, mirrored from core-rs rules.rs's tests. The corpus
// holds real three-player games; these state the rule itself by name.
using System;
using System.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class RulesTests
    {
        /// <summary>Settles a shot in which exactly <paramref name="pocketed"/> fell and nothing else moved.</summary>
        static ShotOutcome SettleFake(GameState state, params int[] pocketed)
        {
            var bodies = state.Pieces.Select(p => new Body { Pos = p.Pos, OnBoard = p.OnBoard }).ToArray();
            var sim = new SimResult();
            foreach (int id in pocketed)
            {
                bodies[id].OnBoard = false;
                sim.Pocketed.Add(id);
            }
            return state.Settle(bodies, sim);
        }

        [Test]
        public void ThreePlayersAreFreestyleOnly()
        {
            var table = new (Mode mode, int players, bool ok)[]
            {
                (Mode.Freestyle, 2, true), (Mode.Freestyle, 3, true), (Mode.Freestyle, 4, true),
                (Mode.Classic, 2, true), (Mode.Classic, 3, false), (Mode.Classic, 4, true),
                (Mode.DiscPool, 3, false), (Mode.DiscPool, 4, true),
                (Mode.Freestyle, 1, false), (Mode.Freestyle, 5, false),
            };
            foreach (var (mode, players, ok) in table)
                Assert.That(new GameConfig(mode, players).IsSupported, Is.EqualTo(ok),
                    $"{mode} with {players}: white against black needs 2 or 4; only Freestyle takes 3");
        }

        [Test]
        public void ThreePlayerClassicAndDiscPoolAreRefused()
        {
            foreach (var mode in new[] { Mode.Classic, Mode.DiscPool })
                Assert.Throws<ArgumentException>(() => new GameState(new GameConfig(mode, 3)),
                    $"{mode} with 3 would be two against one; the core must refuse it as core-rs does");
            Assert.DoesNotThrow(() => new GameState(new GameConfig(Mode.Freestyle, 3)), "Freestyle takes 3");
        }

        [Test]
        public void ThreePlayerFreestyleTurnsGoRoundThreeSides()
        {
            var g = new GameState(new GameConfig(Mode.Freestyle, 3));
            Assert.That(new[] { g.SeatOf(0), g.SeatOf(1), g.SeatOf(2) }, Is.EqualTo(new[] { 0, 1, 2 }),
                "three players sit bottom, right and top; the left side stays empty");
            foreach (int expected in new[] { 1, 2, 0 })
            {
                SettleFake(g);
                Assert.That(g.Turn, Is.EqualTo(expected), "a miss passes the turn round three seats");
            }
            SettleFake(g);
            SettleFake(g);
            g.SkipTurn();
            Assert.That(g.Turn, Is.EqualTo(0), "a timed-out third player passes back to the first");
        }

        [Test]
        public void ThreePlayerFreestyleIsWonByTheBestOfTheThree()
        {
            var g = new GameState(new GameConfig(Mode.Freestyle, 3)) { Scores = new[] { 60, 150, 90, 0 }, Turn = 1 };
            SettleFake(g, 2);
            Assert.That(g.Status.Over && g.Status.Winners.SequenceEqual(new[] { 1 }), Is.True,
                "the second player reaches 160 first and wins alone");

            // A cleared board with a tie: both leaders win, and the empty fourth
            // side never counts, whatever its (unreachable) score says.
            g = new GameState(new GameConfig(Mode.Freestyle, 3)) { Queen = Queen.Covered(2), Scores = new[] { 40, 60, 80, 500 } };
            for (int id = 3; id < Layout.BodyCount; id++) g.Pieces[id].OnBoard = false;
            SettleFake(g, 1, 2);
            Assert.That(g.Status.Over && g.Status.Winners.SequenceEqual(new[] { 0, 2 }), Is.True,
                $"a cleared board goes to the best of the three seats, ties sharing; got {string.Join(",", g.Status.Winners)}");
        }
    }
}
