// The aim guide's prediction (AimGuide): one contact is all it models, so the
// struck coin's line is marked unsure, and drawn faint, when that coin already
// touches another coin or a cushion (155 of the 156 guide errors over 10° in
// the physics investigation, October 2026). Engine-free: also run by
// dotnet/Carrom.Game.Tests.
using Carrom.Core;
using Carrom.Game.Play;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class AimGuideTests
    {
        static readonly ShotInput StraightUp = new ShotInput { Place = 0, DirX = 0, DirY = 100_000, Power = 500 };

        /// <summary>A board with only <paramref name="coins"/> on it, at board millimetres.</summary>
        static GameState Board(params (int id, double x, double y)[] coins)
        {
            var s = new GameState(new GameConfig(Mode.Freestyle, 2));
            for (int id = 1; id < Layout.BodyCount; id++) s.Pieces[id].OnBoard = false;
            foreach (var (id, x, y) in coins)
                s.Pieces[id] = new Piece { X = (long)(x * Fixed.UnitsPerMm), Y = (long)(y * Fixed.UnitsPerMm), OnBoard = true };
            return s;
        }

        [Test]
        public void TheGuideIsSureOfALoneCoin()
        {
            var line = AimGuide.Predict(Board((1, 0, 0)), StraightUp);
            Assert.That(line.HasValue && line.Value.Hit == 1, Is.True, "a straight shot up the middle meets the lone coin");
            Assert.That(line.Value.DeflectTo.HasValue, Is.True, "and the guide shows where it goes");
            Assert.That(line.Value.Unsure, Is.False, "a coin touching nothing goes where one contact sends it: drawn in full");
        }

        [Test]
        public void TheGuideDimsTheDeflectionWhenTheStruckCoinTouchesAnother()
        {
            double touching = (Params.CoinRadius * 2 + Fixed.Mm(1)) / (double)Fixed.UnitsPerMm;
            var line = AimGuide.Predict(Board((1, 0, 0), (2, 0, touching)), StraightUp);
            Assert.That(line.HasValue && line.Value.Hit == 1, Is.True, "the near coin is struck");
            Assert.That(line.Value.Unsure, Is.True, "with a coin against it the single-contact line is a guess: drawn faint");

            Assert.That(AimGuide.Predict(new GameState(new GameConfig(Mode.Freestyle, 2)), StraightUp).Value.Unsure, Is.True,
                "the opening pack's coins all touch: the break's deflection is a guess");
        }

        [Test]
        public void TheGuideDimsTheDeflectionWhenTheStruckCoinTouchesACushion()
        {
            double edge = (Params.BoardHalf - Params.CoinRadius - Fixed.Mm(1)) / (double)Fixed.UnitsPerMm;
            var line = AimGuide.Predict(Board((1, 0, edge)), StraightUp);
            Assert.That(line.HasValue && line.Value.Hit == 1, Is.True, "a coin on the far cushion is struck");
            Assert.That(line.Value.Unsure, Is.True, "against the cushion the single-contact line is a guess: drawn faint");
        }
    }
}
