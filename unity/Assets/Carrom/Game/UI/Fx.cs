// Celebration effects drawn with plain elements: a confetti burst, sparkles
// twinkling round something precious, and coins flying to the coin counter.
// Everything here ignores touches and removes itself when done, so an effect
// can be fired and forgotten over any screen.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Fx
    {
        /// <summary>The coin counter on the top bar (coins fly to it).</summary>
        public const string CoinTarget = "topbar-coins";

        static readonly Color[] ConfettiColours =
        {
            Ui.Hex("#ffd257"), Ui.Hex("#ff6aa8"), Ui.Hex("#5ab8ff"), Ui.Hex("#7ae07a"), Ui.Hex("#ffffff"), Ui.Hex("#ff8a3a"),
        };

        static long Now => (long)(Time.realtimeSinceStartupAsDouble * 1000);

        /// <summary>
        /// A burst of confetti from a point near the top of <paramref name="host"/>: pieces fly up
        /// and out, tumble, and fall away over about two and a half seconds.
        /// </summary>
        public static void Confetti(VisualElement host, int count = 60, float originY = 0.22f, int delayMs = 0, int seed = 7)
        {
            if (host == null) return;
            var layer = new VisualElement { pickingMode = PickingMode.Ignore, name = "fx-confetti" }.Fill();
            host.Add(layer);
            var rng = new System.Random(seed);
            var pieces = new (VisualElement e, Vector2 v, float spin, float rot, float wobble)[count];
            for (int i = 0; i < count; i++)
            {
                var p = new VisualElement { pickingMode = PickingMode.Ignore };
                float w = 14 + (float)rng.NextDouble() * 12, h = w * (0.4f + (float)rng.NextDouble() * 0.3f);
                p.Size(w, h);
                p.style.position = Position.Absolute;
                p.style.backgroundColor = ConfettiColours[rng.Next(ConfettiColours.Length)];
                p.style.borderTopLeftRadius = p.style.borderTopRightRadius = p.style.borderBottomLeftRadius = p.style.borderBottomRightRadius = 2;
                p.style.opacity = 0;
                layer.Add(p);
                float angle = Mathf.Lerp(-150f, -30f, (float)rng.NextDouble()) * Mathf.Deg2Rad;
                float speed = 900 + (float)rng.NextDouble() * 1100;
                pieces[i] = (p, new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed, (float)(rng.NextDouble() * 720 - 360), (float)rng.NextDouble() * 360, (float)rng.NextDouble() * 6);
            }
            long start = Now + delayMs;
            const float life = 2.6f, gravity = 1900f, drag = 1.6f;
            Play.FramePace.Poke(delayMs / 1000f + life);
            IVisualElementScheduledItem tick = null;
            tick = layer.schedule.Execute(() =>
            {
                float t = (Now - start) / 1000f;
                if (t < 0) return;
                float w = layer.layout.width, hgt = layer.layout.height;
                if (float.IsNaN(w) || w <= 0) return;
                var origin = new Vector2(w / 2, hgt * originY);
                // Drag slows the burst; gravity takes over; pieces flutter side to side.
                float k = (1 - Mathf.Exp(-drag * t)) / drag;
                for (int i = 0; i < pieces.Length; i++)
                {
                    var (e, v, spin, rot, wobble) = pieces[i];
                    var pos = origin + v * k + new Vector2(Mathf.Sin(t * 5 + wobble) * 18, 0.5f * gravity * t * t * 0.35f);
                    e.style.left = pos.x;
                    e.style.top = pos.y;
                    e.style.rotate = new Rotate(new Angle(rot + spin * t));
                    e.style.scale = new Scale(new Vector3(Mathf.Cos(t * 7 + wobble), 1, 1));
                    e.style.opacity = Mathf.Clamp01(t * 8) * Mathf.Clamp01((life - t) * 2);
                }
                if (t >= life)
                {
                    tick?.Pause();
                    layer.RemoveFromHierarchy();
                }
            }).Every(16);
        }

        /// <summary>Sparkles that twinkle in turn round a point of <paramref name="host"/>, for a while.</summary>
        public static void Sparkles(VisualElement host, Vector2 centre, float radius, int count = 6, int seconds = 6, int seed = 3)
        {
            if (host == null) return;
            var rng = new System.Random(seed);
            for (int i = 0; i < count; i++)
            {
                float a = (float)(i / (double)count * Math.PI * 2 + rng.NextDouble() * 0.6);
                float r = radius * (0.65f + (float)rng.NextDouble() * 0.45f);
                float size = 34 + (float)rng.NextDouble() * 34;
                var s = Kit.ImageWidth("fx_sparkle", size);
                s.pickingMode = PickingMode.Ignore;
                s.style.position = Position.Absolute;
                s.style.left = centre.x + Mathf.Cos(a) * r - size / 2;
                s.style.top = centre.y + Mathf.Sin(a) * r - size / 2;
                s.style.opacity = 0;
                host.Add(s);
                int phase = rng.Next(900);
                long start = Now;
                IVisualElementScheduledItem tick = null;
                tick = s.schedule.Execute(() =>
                {
                    long t = Now - start;
                    float cycle = ((t + phase) % 1300) / 1300f;
                    float on = Mathf.Clamp01(1 - Mathf.Abs(cycle - 0.5f) * 3.2f);
                    s.style.opacity = on;
                    s.style.scale = new Scale(Vector3.one * (0.5f + on * 0.7f));
                    s.style.rotate = new Rotate(new Angle(cycle * 90));
                    if (t > seconds * 1000)
                    {
                        tick?.Pause();
                        s.RemoveFromHierarchy();
                    }
                }).Every(16);
            }
        }

        /// <summary>
        /// Coins fly from <paramref name="fromWorld"/> to the coin counter (or toward the top bar's
        /// place if it is not on screen), one after another, and the counter bumps as each lands.
        /// </summary>
        public static void FlyCoins(UiRoot ui, Vector2 fromWorld, int count = 8, int delayMs = 120)
        {
            var overlay = ui?.Overlay;
            if (overlay == null || overlay.panel == null) return;
            // Each coin starts 70 ms after the last and flies for 720.
            Play.FramePace.Poke((delayMs + count * 70 + 720) / 1000f);
            var layer = new VisualElement { pickingMode = PickingMode.Ignore, name = "fx-coins" }.Fill();
            overlay.Add(layer);
            var target = overlay.Q(CoinTarget);
            var from = layer.WorldToLocal(fromWorld);
            var rng = new System.Random(11);
            int landed = 0;
            for (int i = 0; i < count; i++)
            {
                var coin = Kit.ImageWidth("icon_coin", 76);
                coin.pickingMode = PickingMode.Ignore;
                coin.style.position = Position.Absolute;
                coin.style.opacity = 0;
                layer.Add(coin);
                var spread = new Vector2((float)rng.NextDouble() * 160 - 80, (float)rng.NextDouble() * 120 - 60);
                long start = Now + delayMs + i * 70;
                const float ms = 720;
                IVisualElementScheduledItem tick = null;
                tick = coin.schedule.Execute(() =>
                {
                    float t = (Now - start) / ms;
                    if (t < 0) return;
                    Vector2 to = target != null && target.panel != null && target.resolvedStyle.visibility == Visibility.Visible
                        ? layer.WorldToLocal(new Vector2(target.worldBound.xMin + 40, target.worldBound.center.y))
                        : new Vector2(layer.layout.width * 0.42f, 90);
                    float u = Mathf.Clamp01(t);
                    float e = u * u * (3 - 2 * u);
                    var start2 = from + spread * Mathf.Clamp01(u * 4);
                    var mid = (start2 + to) / 2 + new Vector2(0, -220);
                    var p = (1 - e) * (1 - e) * start2 + 2 * e * (1 - e) * mid + e * e * to;
                    coin.style.left = p.x - 38;
                    coin.style.top = p.y - 38;
                    coin.style.opacity = Mathf.Clamp01(u * 6);
                    coin.style.scale = new Scale(Vector3.one * Mathf.Lerp(1.1f, 0.6f, e));
                    if (u >= 1)
                    {
                        tick?.Pause();
                        coin.RemoveFromHierarchy();
                        landed++;
                        if (target != null && target.panel != null) Tween.Scale(target, 1.12f, 1f, 200, Ease.OutBack);
                        if (landed >= count) layer.RemoveFromHierarchy();
                    }
                }).Every(16);
            }
        }
    }
}
