// Frame times, summed without allocating: a histogram over the buckets below,
// the slow frames against the frame rate asked for, and the worst one. What a
// player calls lag is the slow share (over 1.5 frames of the target); a
// visible stutter is jank (100 ms or more); a frozen frame is over 700 ms.
//
// Pure managed code; one instance belongs to one thread (the main one).
using System;

namespace Carrom.Game
{
    public sealed class FrameTimes
    {
        /// <summary>Bucket upper edges in ms; the last bucket is everything above 700.</summary>
        public static readonly float[] Edges = { 20, 33, 50, 100, 250, 700 };
        public const float JankMs = 100;
        public const float FrozenMs = 700;

        public readonly int[] Buckets = new int[Edges.Length + 1];
        public int Frames { get; private set; }
        public double TotalMs { get; private set; }
        public float WorstMs { get; private set; }
        public int Slow { get; private set; }
        public int Jank { get; private set; }
        public int Frozen { get; private set; }

        float _slowMs = 25;

        /// <summary>The frame rate asked for; a frame slower than 1.5 of its frames is slow.</summary>
        public void Target(int fps) => _slowMs = 1.5f * 1000f / (fps > 0 ? fps : 60);

        public void Add(float ms)
        {
            if (float.IsNaN(ms) || ms < 0) return;
            int b = 0;
            while (b < Edges.Length && ms >= Edges[b]) b++;
            Buckets[b]++;
            Frames++;
            TotalMs += ms;
            if (ms > WorstMs) WorstMs = ms;
            if (ms >= _slowMs) Slow++;
            if (ms >= JankMs) Jank++;
            if (ms >= FrozenMs) Frozen++;
        }

        public void Clear()
        {
            Array.Clear(Buckets, 0, Buckets.Length);
            Frames = 0;
            TotalMs = 0;
            WorstMs = 0;
            Slow = Jank = Frozen = 0;
        }

        public double AverageFps => TotalMs > 0 ? Frames * 1000.0 / TotalMs : 0;
        public double SlowPercent => Frames > 0 ? 100.0 * Slow / Frames : 0;

        /// <summary>The summary every perf event carries.</summary>
        public (string, object)[] Summary() => new (string, object)[]
        {
            ("frames", Frames),
            ("secs", Math.Round(TotalMs / 1000.0, 1)),
            ("fps_avg", Math.Round(AverageFps, 1)),
            ("slow_pct", Math.Round(SlowPercent, 1)),
            ("jank", Jank),
            ("frozen", Frozen),
            ("worst_ms", (long)WorstMs),
        };

        /// <summary>The histogram as parameters: ms_lt20, ms_20_33 … ms_gt700.</summary>
        public (string, object)[] Histogram()
        {
            var p = new (string, object)[Buckets.Length];
            for (int i = 0; i < Buckets.Length; i++)
            {
                string name = i == 0 ? $"ms_lt{(int)Edges[0]}" : i == Edges.Length ? $"ms_gt{(int)Edges[Edges.Length - 1]}" : $"ms_{(int)Edges[i - 1]}_{(int)Edges[i]}";
                p[i] = (name, Buckets[i]);
            }
            return p;
        }
    }
}
