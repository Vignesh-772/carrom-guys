// Motion for the interface, driven by each element's own scheduler (so a
// tween stops when its element leaves the screen, and needs no MonoBehaviour).
// Timings follow docs/design/overhaul.md section 3: popups 180 ms from 0.85
// with ease-out-back, buttons press to 0.96, counters tick over 600 ms,
// stars pop 150 ms apart.
//
// One tween runs per element and channel ("scale", "opacity", ...): starting
// another on the same channel replaces it, so rapid taps never fight.
//
// A tween keeps every frame drawn while it runs (FramePace); the endless
// loops (a pulse, a spin) do not, and are drawn at the idle rate between
// touches. Those loops move their element on the GPU (DynamicTransform):
// otherwise UI Toolkit re-transforms the element's whole subtree on the CPU
// at every step.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Carrom.Game.Play;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Ease
    {
        public static float Linear(float t) => t;
        public static float OutQuad(float t) => 1 - (1 - t) * (1 - t);
        public static float OutCubic(float t) => 1 - Mathf.Pow(1 - t, 3);
        public static float InCubic(float t) => t * t * t;
        public static float InOutCubic(float t) => t < 0.5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) / 2;

        public static float OutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1;
            return 1 + c3 * Mathf.Pow(t - 1, 3) + c1 * Mathf.Pow(t - 1, 2);
        }

        public static float OutElastic(float t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return Mathf.Pow(2, -10 * t) * Mathf.Sin((t * 10 - 0.75f) * (2 * Mathf.PI / 3)) + 1;
        }
    }

    public static class Tween
    {
        public const int PopupMs = 180, PressMs = 90, CountMs = 600, StarGapMs = 150, ScreenMs = 220;

        // Real time, not the panel scheduler's clock: that clock follows game time,
        // which Unity clamps per frame, so on a slow frame (a busy phone, or a batch
        // capture) every tween would run slow instead of skipping ahead.
        static long Now => (long)(Time.realtimeSinceStartupAsDouble * 1000);

        static readonly ConditionalWeakTable<VisualElement, Dictionary<string, IVisualElementScheduledItem>> Running =
            new ConditionalWeakTable<VisualElement, Dictionary<string, IVisualElementScheduledItem>>();

        /// <summary>
        /// Run <paramref name="step"/> with eased progress 0..1 over <paramref name="ms"/>,
        /// after <paramref name="delayMs"/>. The last step is always exactly 1.
        /// </summary>
        public static IVisualElementScheduledItem Run(VisualElement e, string channel, int ms, Action<float> step,
            Func<float, float> ease = null, int delayMs = 0, Action done = null)
        {
            ease ??= Ease.OutCubic;
            var table = Running.GetOrCreateValue(e);
            if (table.TryGetValue(channel, out var old)) old.Pause();
            FramePace.Poke((delayMs + Math.Max(0, ms)) / 1000f + FramePace.Linger);
            long start = -1;
            bool finished = false;
            step(ease(0));
            IVisualElementScheduledItem item = null;
            start = Now + delayMs;
            item = e.schedule.Execute(() =>
            {
                if (finished) return;
                long now = Now;
                if (now < start) return;
                float t = ms <= 0 ? 1 : Mathf.Clamp01((now - start) / (float)ms);
                step(ease(t));
                if (t >= 1)
                {
                    finished = true;
                    item?.Pause();
                    if (table.TryGetValue(channel, out var current) && current == item) table.Remove(channel);
                    done?.Invoke();
                }
            }).Every(16);
            table[channel] = item;
            return item;
        }

        public static void Stop(VisualElement e, string channel)
        {
            if (Running.TryGetValue(e, out var table) && table.TryGetValue(channel, out var item))
            {
                item.Pause();
                table.Remove(channel);
            }
        }

        public static IVisualElementScheduledItem Scale(VisualElement e, float from, float to, int ms, Func<float, float> ease = null, int delayMs = 0, Action done = null) =>
            Run(e, "scale", ms, t =>
            {
                float s = Mathf.LerpUnclamped(from, to, t);
                e.style.scale = new Scale(new Vector3(s, s, 1));
            }, ease, delayMs, done);

        public static IVisualElementScheduledItem Fade(VisualElement e, float from, float to, int ms, Func<float, float> ease = null, int delayMs = 0, Action done = null) =>
            Run(e, "opacity", ms, t => e.style.opacity = Mathf.Lerp(from, to, t), ease ?? Ease.Linear, delayMs, done);

        public static IVisualElementScheduledItem Move(VisualElement e, Vector2 from, Vector2 to, int ms, Func<float, float> ease = null, int delayMs = 0, Action done = null) =>
            Run(e, "translate", ms, t =>
            {
                var p = Vector2.LerpUnclamped(from, to, t);
                e.style.translate = new Translate(p.x, p.y);
            }, ease, delayMs, done);

        public static IVisualElementScheduledItem Rotate(VisualElement e, float fromDeg, float toDeg, int ms, Func<float, float> ease = null, int delayMs = 0, Action done = null) =>
            Run(e, "rotate", ms, t => e.style.rotate = new Rotate(new Angle(Mathf.LerpUnclamped(fromDeg, toDeg, t))), ease ?? Ease.Linear, delayMs, done);

        /// <summary>Blend any colour property (pass a setter, e.g. c => label.style.color = c).</summary>
        public static IVisualElementScheduledItem Colour(VisualElement e, Color from, Color to, int ms, Action<Color> apply, int delayMs = 0, Action done = null) =>
            Run(e, "colour", ms, t => apply(Color.Lerp(from, to, t)), Ease.OutQuad, delayMs, done);

        /// <summary>Count a number up (or down) on a label over 600 ms by default.</summary>
        public static IVisualElementScheduledItem Count(Label label, long from, long to, Func<long, string> format = null, int ms = CountMs, int delayMs = 0, Action done = null)
        {
            format ??= v => v.ToString("N0");
            return Run(label, "count", ms, t => label.text = format((long)Math.Round(from + (to - from) * (double)t)), Ease.OutCubic, delayMs, done);
        }

        // ---- the house motions -------------------------------------------------------

        /// <summary>A popup arriving: scale 0.85 → 1 and fade in, 180 ms, ease-out-back.</summary>
        public static void PopIn(VisualElement e, int delayMs = 0)
        {
            e.style.opacity = 0;
            Scale(e, 0.85f, 1f, PopupMs, Ease.OutBack, delayMs);
            Fade(e, 0f, 1f, PopupMs, Ease.OutQuad, delayMs);
        }

        /// <summary>A star, badge or reward bursting in from nothing.</summary>
        public static void Burst(VisualElement e, int delayMs = 0, int ms = 320)
        {
            e.style.scale = new Scale(Vector3.zero);
            Scale(e, 0f, 1f, ms, Ease.OutBack, delayMs);
        }

        /// <summary>A screen arriving: fade in while rising 36 px.</summary>
        public static void ScreenIn(VisualElement e, int delayMs = 0)
        {
            e.style.opacity = 0;
            Fade(e, 0f, 1f, ScreenMs, Ease.OutQuad, delayMs);
            Move(e, new Vector2(0, 36), Vector2.zero, ScreenMs + 60, Ease.OutCubic, delayMs);
        }

        /// <summary>A bottom sheet sliding up from below the screen.</summary>
        public static void SlideUp(VisualElement e, float distance = 900, int delayMs = 0)
        {
            Move(e, new Vector2(0, distance), Vector2.zero, 300, Ease.OutCubic, delayMs);
        }

        /// <summary>Children arriving one after another (cards on a screen).</summary>
        public static void Stagger(VisualElement parent, int gapMs = 50, int delayMs = 40)
        {
            int i = 0;
            foreach (var child in parent.Children())
            {
                if (child.name == Kit.SkinLayer) continue;
                child.style.opacity = 0;
                Fade(child, 0f, 1f, 200, Ease.OutQuad, delayMs + i * gapMs);
                Move(child, new Vector2(0, 40), Vector2.zero, 320, Ease.OutCubic, delayMs + i * gapMs);
                i++;
            }
        }

        /// <summary>A slow breathing scale, for whatever wants a tap (a claimable reward).</summary>
        public static void Pulse(VisualElement e, float amount = 0.05f, int periodMs = 1100)
        {
            long start = -1;
            Loops(e);
            var table = Running.GetOrCreateValue(e);
            if (table.TryGetValue("pulse", out var old)) old.Pause();
            var item = e.schedule.Execute(() =>
            {
                if (start < 0) start = Now;
                // A press (or any other scale tween) owns the scale while it runs, so a
                // breathing Claim button still dips to 0.96 under a finger.
                if (table.ContainsKey("scale")) return;
                float phase = (Now - start) % periodMs / (float)periodMs;
                float s = 1 + amount * 0.5f * (1 - Mathf.Cos(phase * 2 * Mathf.PI));
                e.style.scale = new Scale(new Vector3(s, s, 1));
            }).Every(16);
            table["pulse"] = item;
        }

        /// <summary>Endless rotation (victory rays).</summary>
        public static void Spin(VisualElement e, float degreesPerSecond)
        {
            long start = -1;
            Loops(e);
            var table = Running.GetOrCreateValue(e);
            if (table.TryGetValue("spin", out var old)) old.Pause();
            var item = e.schedule.Execute(() =>
            {
                if (start < 0) start = Now;
                e.style.rotate = new Rotate(new Angle((Now - start) / 1000f * degreesPerSecond));
            }).Every(16);
            table["spin"] = item;
        }

        /// <summary>Press feedback: scale to 0.96 while held, spring back on release.</summary>
        public static void Pressable(VisualElement e, float pressed = 0.96f)
        {
            e.RegisterCallback<PointerDownEvent>(_ => Scale(e, CurrentScale(e), pressed, PressMs, Ease.OutQuad), TrickleDown.TrickleDown);
            EventCallback<EventBase> release = _ => Scale(e, CurrentScale(e), 1f, 200, Ease.OutBack);
            e.RegisterCallback<PointerUpEvent>(ev => release(ev), TrickleDown.TrickleDown);
            e.RegisterCallback<PointerLeaveEvent>(ev => release(ev));
            e.RegisterCallback<PointerCancelEvent>(ev => release(ev));
            // A list that starts scrolling takes the pointer away: spring back then too.
            e.RegisterCallback<PointerCaptureOutEvent>(ev => release(ev));
        }

        /// <summary>
        /// <paramref name="e"/> moves for as long as it is on screen: its transform goes to the
        /// GPU. Only for loops; a one-off tween's element would keep the hint (and the batch it
        /// breaks) for nothing after a fraction of a second.
        /// </summary>
        public static void Loops(VisualElement e)
        {
            if ((e.usageHints & (UsageHints.DynamicTransform | UsageHints.GroupTransform)) == 0)
                e.usageHints |= UsageHints.DynamicTransform;
        }

        static float CurrentScale(VisualElement e)
        {
            var s = e.resolvedStyle.scale.value;
            return s.x <= 0 ? 1 : s.x;
        }
    }
}
