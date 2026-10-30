// The launch's rules that need no scene: when the loading view gives way,
// and how the start-up marks are kept.
using System.Collections.Generic;
using System.Linq;
using Carrom.Game;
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
            StartupTimings.Reset();
            StartupTimings.Clock = null;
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
            StartupTimings.Reset();
            StartupTimings.Clock = () => now;
            StartupTimings.Mark("app_awake");
            now = 250;
            StartupTimings.Mark("first_frame");
            now = 900;
            StartupTimings.Mark("app_awake");
            Assert.That(StartupTimings.At("app_awake"), Is.EqualTo(100), "a scene loaded again is not a second launch");
            Assert.That(StartupTimings.At("first_frame"), Is.EqualTo(250));
            Assert.That(StartupTimings.At("home"), Is.EqualTo(-1), "a phase never reached has no time");
            Assert.That(StartupTimings.Recorded.Select(m => m.Key), Is.EqualTo(new[] { "app_awake", "first_frame" }), "each phase once, in the order reached");
            Assert.That(StartupTimings.Summary(), Is.EqualTo("launch: app_awake 100 ms, first_frame 250 ms"),
                "one line a device log can be grepped for");
        }

        [Test]
        public void TheLaunchStepsAndTelemetrysPhasesShareOneClockThatFitsOneAnalyticsEvent()
        {
            StartupTimings.Reset();
            StartupTimings.Clock = () => 1;
            // Everything a launch marks today: telemetry's phases around App, then App's own steps.
            var phases = new[]
            {
                "scripts", "before_scene", "after_scene", "app_awake", "first_frame",
                "lighting", "camera", "board", "table_drawn", "sound", "match", "home",
                "home_drawn", "board_art", "reveal", "ready",
            };
            foreach (var phase in phases) StartupTimings.Mark(phase);
            Assert.That(StartupTimings.Recorded.Count, Is.EqualTo(phases.Length),
                "every phase of a launch fits under MaxMarks: a mark past it is lost from the log line and the event");
            Assert.That(StartupTimings.MaxMarks + 6, Is.LessThanOrEqualTo(25),
                "startup_timing carries six parameters besides the marks, and GA4 drops an event with more than 25");
        }
    }
}
