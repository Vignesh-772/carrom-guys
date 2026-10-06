// Aiming (AimSteering), after the owner found it too sensitive (6 October
// 2026): the first point of a drag aims, then the aim turns at half the
// finger's turn, so a few pixels on a short pull no longer swing it by degrees;
// and it never points back at the player.
using System;
using Carrom.Game.Play;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class AimSteeringTests
    {
        static double Deg(double d) => d * Math.PI / 180;
        static double ToDeg(double r) => r * 180 / Math.PI;

        [Test]
        public void TheDragAimsWhereItStartsThenTurnsAtHalfTheFingersTurn()
        {
            var steer = new AimSteering();
            Assert.That(ToDeg(steer.Next(Deg(90))), Is.EqualTo(90).Within(1e-9), "a fresh drag points straight where it is pulled");
            Assert.That(ToDeg(steer.Next(Deg(100))), Is.EqualTo(95).Within(1e-9), "ten degrees of finger turn five of aim");
            Assert.That(ToDeg(steer.Next(Deg(80))), Is.EqualTo(85).Within(1e-9), "and back again the same way");
            steer.Reset();
            Assert.That(ToDeg(steer.Next(Deg(60))), Is.EqualTo(60).Within(1e-9), "the next drag starts afresh");
        }

        [Test]
        public void TheAimNeverPointsBackwards()
        {
            var steer = new AimSteering();
            Assert.That(ToDeg(steer.Next(Deg(-120))), Is.EqualTo(180).Within(0.01), "pulled toward the opponent on the left, it starts sideways left");
            steer.Reset();
            Assert.That(ToDeg(steer.Next(Deg(-30))), Is.EqualTo(0).Within(0.01), "and on the right, sideways right");
            steer.Reset();
            steer.Next(Deg(10));
            Assert.That(ToDeg(steer.Next(Deg(-60))), Is.GreaterThan(0), "turning on past sideways stops at sideways");
        }

        [Test]
        public void AFingerCrossingBehindThePivotDoesNotFlipTheAim()
        {
            var steer = new AimSteering();
            steer.Next(Deg(175));
            double aim = ToDeg(steer.Next(Deg(-175)));
            Assert.That(aim, Is.GreaterThan(175).And.LessThanOrEqualTo(180),
                "-175° is ten degrees on from 175°, not 350 back: the wrap is taken the short way");
        }
    }
}
