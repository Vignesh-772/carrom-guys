// When the table is drawn at the idle rate, when a phone has played slowly
// enough to step down a tier, and where the safe area is once a tier renders
// below the screen's own size. Pure rules: no frame is drawn here.
using System.Collections.Generic;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class FramePaceTests
    {
        [Test]
        public void AnIdleTableIsDrawnEverySecondUpdateAndAnythingMovingIsDrawnEveryUpdate()
        {
            Assert.That(FramePace.IntervalFor(busy: false, target: 60, idle: 30), Is.EqualTo(2), "nothing moves: 30 of the 60 updates a second are drawn");
            Assert.That(FramePace.IntervalFor(busy: true, target: 60, idle: 30), Is.EqualTo(1), "a touch, a tween or a piece moving: every update is drawn");
            Assert.That(FramePace.IntervalFor(false, 120, 30), Is.EqualTo(4), "a 120 Hz target still idles at about 30");
            Assert.That(FramePace.IntervalFor(false, 60, 60), Is.EqualTo(1), "an idle rate at the target never slows anything");
            Assert.That(FramePace.IntervalFor(false, 30, 60), Is.EqualTo(1), "nor one above it");
            Assert.That(FramePace.IntervalFor(false, 60, 0), Is.EqualTo(1), "no idle rate is no slowing");
        }

        [Test]
        public void TheDefaultsIdleAt30AndAimAndShootAt60()
        {
            var c = ClientConfig.Defaults;
            Assert.That((c.TargetFrameRate, c.IdleFrameRate), Is.EqualTo((60, 30)), "the owner's call: idle 30 fps on every tier, aiming and shots 60");
        }

        [Test]
        public void AFrameIsSlowAtOneAndAHalfFramesOfTheTargetAtLeast()
        {
            var c = ClientConfig.Defaults;
            Assert.That(FramePace.SlowFrameMs(c), Is.EqualTo(25f).Within(0.01f), "at 60 fps a frame of 25 ms or more is slow: a phone that cannot keep 60 shows 33");
            var thirty = ClientConfig.From(new Dictionary<string, string> { ["target_frame_rate"] = "30" });
            Assert.That(FramePace.SlowFrameMs(thirty), Is.EqualTo(50f).Within(0.01f),
                "with the target turned down to 30 in the console, every frame takes 33 ms: that is the target, not a slow phone");
        }

        static bool Feed(SlowFrames w, float ms, float seconds)
        {
            bool slow = false;
            for (float t = 0; t < seconds; t += ms / 1000f) slow |= w.Add(ms);
            return slow;
        }

        [Test]
        public void TwentySecondsOfPlayAt30FpsStepsDownAndAt60DoesNot()
        {
            var w = new SlowFrames { SlowMs = 25f, WindowSeconds = 20f };
            Assert.That(Feed(w, 16.7f, 25f), Is.False, "a phone holding 60 fps never steps down");
            w.Clear();
            Assert.That(Feed(w, 33.3f, 19f), Is.False, "not before the window has filled: one slow stretch is not a slow phone");
            Assert.That(Feed(w, 33.3f, 2f), Is.True, "a full window of 33 ms frames is a phone that cannot draw this tier at 60");
        }

        [Test]
        public void HitchesAndPausesNeverDecideAStepDown()
        {
            var w = new SlowFrames { SlowMs = 25f, WindowSeconds = 20f };
            bool slow = false;
            // A smooth game with a long hitch every second (a texture arriving, a shot recorded).
            for (int s = 0; s < 25; s++)
            {
                for (int i = 0; i < 55; i++) slow |= w.Add(16.7f);
                slow |= w.Add(120f);
            }
            Assert.That(slow, Is.False, "the median decides, so hitches alone never step a phone down");
            Assert.That(w.Add(5000f), Is.False, "a five-second frame is the app coming back from the background, not a frame rate");
            var never = new SlowFrames { SlowMs = 25f, WindowSeconds = 0f };
            Assert.That(Feed(never, 40f, 60f), Is.False, "step_down_after_seconds 0 in the console turns the step-down off");
        }

        [Test]
        public void TheSafeAreaIsInTheRenderedPixelsWhenATierRendersSmallerThanTheScreen()
        {
            var inRender = new Rect(0, 60, 720, 1480);
            Assert.That(UiRoot.SafeInScreen(inRender, 720, 1600, 1080, 2400), Is.EqualTo(inRender),
                "a safe area the OS already gives in the rendered pixels is left alone");
            var native = new Rect(0, 90, 1080, 2220);
            var scaled = UiRoot.SafeInScreen(native, 720, 1600, 1080, 2400);
            Assert.That(scaled.yMin, Is.EqualTo(60f).Within(0.01f), "one given in the screen's own pixels is scaled to the render");
            Assert.That(scaled.xMax, Is.EqualTo(720f).Within(0.01f), "so the padding never pushes a screen off the edge");
            Assert.That(UiRoot.SafeInScreen(native, 1080, 2400, 1080, 2400), Is.EqualTo(native), "at the screen's own size nothing changes");
        }
    }
}
