// The contact rules, mirrored from core-rs physics.rs's tests. The corpus
// already holds the twin to Rust bit for bit; these state the rules by name
// on the C# side, where the aim guide and the computer's planning live.
using System;
using System.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class PhysicsTests
    {
        static Body At(long x, long y) => new Body { Pos = new V2(x, y), OnBoard = true };

        /// <summary>How far <paramref name="v"/> is turned from <paramref name="towards"/>, in millionths of a radian.</summary>
        static long TurnedMicroradians(V2 v, V2 towards)
        {
            decimal cross = Math.Abs((decimal)v.X * towards.Y - (decimal)v.Y * towards.X);
            decimal lengths = (decimal)Fixed.Isqrt(v.Len2) * Fixed.Isqrt(towards.Len2);
            return (long)(cross * 1_000_000 / lengths);
        }

        [Test]
        public void ACutLeavesAlongTheLineOfCentresAtFullPower()
        {
            // The struck coin leaves along the line of centres at the moment of
            // touch, which is the line the aim guide draws, wherever in a step
            // the touch falls. The normal taken after the step's overlap thinned
            // these cuts by up to 6.6° (striker) and 10.2° (coin).
            long fastestCoin = Params.MaxSpeed * 65 / 48;
            foreach (var (shooter, speed) in new[] { (Layout.Striker, Params.MaxSpeed), (2, fastestCoin) })
            {
                long reach = Layout.Radius(shooter) + Layout.Radius(1);
                foreach (int percent in new[] { 0, 25, 50, 75, 90, 95, 99 })
                {
                    long offset = reach * percent / 100;
                    var normal = new V2(offset, Fixed.Isqrt(reach * reach - offset * offset));
                    for (int phase = 0; phase < 40; phase++)
                    {
                        var b = new Body[Layout.BodyCount];
                        b[shooter] = At(0, -Fixed.Mm(200));
                        b[shooter].Vel = new V2(0, speed);
                        b[1] = At(offset, phase * Fixed.Mm(7) / 40);
                        var result = new SimResult();
                        int step = 0;
                        while (b[1].Vel.IsZero)
                        {
                            step++;
                            Assert.That(step, Is.LessThan(1000), $"shooter {shooter} never reached the coin");
                            Physics.Advance(b, step, result);
                        }
                        long error = TurnedMicroradians(b[1].Vel, normal);
                        Assert.That(error, Is.LessThanOrEqualTo(175),
                            $"shooter {shooter}, offset {percent}% of reach, phase {phase}: the coin left {error * 0.0000573:F4}° off the line of centres at touch (allowed 0.01°)");
                    }
                }
            }
        }

        [Test]
        public void RelabellingTheCoinsDoesNotChangeTheBreak()
        {
            // Every coin is the same disc, so which id sits where must not decide
            // where they go: contacts resolve earliest touch first, and ids break
            // only exact ties. In id order, 77% of these breaks changed.
            var opening = new GameState(new GameConfig(Mode.Freestyle, 2));
            int breaks = 0, differ = 0;
            for (long place = -100; place <= 100; place += 25)
            {
                for (long dirX = -140; dirX <= 140; dirX += 35)
                {
                    var b = opening.Launch(new ShotInput { Place = Fixed.Mm(place), DirX = dirX, DirY = 1000, Power = 1000 });
                    var relabelled = (Body[])b.Clone();
                    for (int id = 1; id < Layout.BodyCount; id++) relabelled[Layout.BodyCount - id] = b[id];
                    var fell = Physics.Simulate(b).Pocketed.Select(id => id == 0 ? 0 : Layout.BodyCount - id).OrderBy(id => id);
                    var fellRelabelled = Physics.Simulate(relabelled).Pocketed.OrderBy(id => id);
                    breaks++;
                    if (!fell.SequenceEqual(fellRelabelled)) differ++;
                }
            }
            Assert.That(differ * 100, Is.LessThanOrEqualTo(breaks * 5),
                $"relabelling the coins changed what {differ} of {breaks} full-power breaks pocketed (allowed 5%, from exact ties): the contact order depends on ids");
        }

        [Test]
        public void ABankReboundsFromWhereItMetTheCushion()
        {
            // Whatever part of a step the cushion hit fell in, the rebound line
            // passes through the point where the incoming line met the cushion
            // line. Stopping the piece on the cushion instead moved banks by up to 3 mm.
            long line = Params.BoardHalf - Params.StrikerRadius;
            foreach (var (vx, vy) in new[] { (1_210_000L, 213_000L), (1_064_000L, 614_000L), (868_000L, 868_000L) })
            {
                for (int phase = 0; phase < 50; phase++)
                {
                    var b = new Body[Layout.BodyCount];
                    b[Layout.Striker] = At(phase * Fixed.Mm(5) / 50, -Fixed.Mm(200));
                    b[Layout.Striker].Vel = new V2(vx, vy);
                    var result = new SimResult();
                    for (int step = 1; ; step++)
                    {
                        Assert.That(step, Is.LessThan(1000), "the striker never reached the cushion");
                        Body before = b[Layout.Striker];
                        Physics.Advance(b, step, result);
                        Body after = b[Layout.Striker];
                        if (after.Vel.X >= 0) continue;
                        decimal met = before.Pos.Y + (decimal)before.Vel.Y * (line - before.Pos.X) / before.Vel.X;
                        decimal left = after.Pos.Y + (decimal)after.Vel.Y * (line - after.Pos.X) / after.Vel.X;
                        Assert.That(Math.Abs(met - left), Is.LessThanOrEqualTo(Fixed.Mm(1) / 100m),
                            $"phase {phase}, velocity ({vx}, {vy}): the rebound line crosses the cushion {Math.Abs(met - left) / 256:F0} µm from where the striker met it (allowed 10 µm)");
                        break;
                    }
                }
            }
        }
    }
}
