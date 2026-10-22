// The launch's rules that need no scene: when the loading view gives way,
// and how the start-up marks are kept.
using System.Collections.Generic;
using Carrom.Game.Services;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class LaunchTests
    {
        [TearDown]
        public void ForgetTheMarks()
        {
            StartupMarks.Reset();
            StartupMarks.Clock = () => Time.realtimeSinceStartupAsDouble * 1000.0;
        }

        [Test]
        public void TheHomeScreenWaitsUnderTheLoadingViewUntilItHasBeenDrawn()
        {
            Assert.That(LaunchGate.Reveal(homeBuilt: true, framesDrawn: 0, painted: true, waitedSeconds: 0f, timeoutSeconds: 6f), Is.False,
                "a home screen shown the frame it is built pops its pictures and text in late");
            Assert.That(LaunchGate.Reveal(true, LaunchGate.FramesUnderCover - 1, true, 0.1f, 6f), Is.False,
                "drawn once is not yet every picture uploaded");
            Assert.That(LaunchGate.Reveal(true, LaunchGate.FramesUnderCover, true, 0.1f, 6f), Is.True,
                "drawn under cover and painted: reveal it");
        }

        [Test]
        public void TheLoadingViewWaitsForTheArenaButNeverPastTheTimeout()
        {
            Assert.That(LaunchGate.Reveal(true, 30, painted: false, waitedSeconds: 5.9f, timeoutSeconds: 6f), Is.False,
                "the arena fills most of the screen round the board: worth a short wait");
            Assert.That(LaunchGate.Reveal(true, 30, painted: false, waitedSeconds: 6f, timeoutSeconds: 6f), Is.True,
                "a launch whose paint never comes is revealed at the timeout");
            Assert.That(LaunchGate.Reveal(homeBuilt: false, framesDrawn: 0, painted: false, waitedSeconds: 6f, timeoutSeconds: 6f), Is.True,
                "even a launch whose home screen failed to build lets go of the loading view: it must never hang");
        }

        [Test]
        public void TheLoadingBarOnlyGoesForwardAndKeepsItsLastStretchForThePaint()
        {
            float last = -1f;
            for (int done = 0; done <= 7; done++)
            {
                float p = LaunchGate.Progress(done, 7);
                Assert.That(p, Is.GreaterThan(last), "each step moves the bar on");
                last = p;
            }
            Assert.That(last, Is.LessThan(1f), "the bar is full only at the reveal");
        }

        [Test]
        public void AStartUpMarkCountsOnlyItsFirstTimeInOrder()
        {
            double now = 100;
            StartupMarks.Reset();
            StartupMarks.Clock = () => now;
            var heard = new List<string>();
            void Heard(string phase, long ms) => heard.Add($"{phase}@{ms}");
            StartupMarks.Marked += Heard;
            try
            {
                StartupMarks.Mark("app_awake");
                now = 250;
                StartupMarks.Mark("first_frame");
                now = 900;
                StartupMarks.Mark("app_awake");
            }
            finally
            {
                StartupMarks.Marked -= Heard;
            }
            Assert.That(StartupMarks.At("app_awake"), Is.EqualTo(100), "a scene loaded again is not a second launch");
            Assert.That(StartupMarks.At("first_frame"), Is.EqualTo(250));
            Assert.That(StartupMarks.At("home"), Is.EqualTo(-1), "a phase never reached has no time");
            Assert.That(heard, Is.EqualTo(new[] { "app_awake@100", "first_frame@250" }), "listeners hear each phase once, as it is reached");
            Assert.That(StartupMarks.Summary(), Is.EqualTo("launch: app_awake 100 ms, first_frame 250 ms"),
                "one line a device log can be grepped for");
        }
    }
}
