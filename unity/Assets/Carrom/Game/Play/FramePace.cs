// How often the table is drawn. A turn-based game spends most of its time
// with nothing moving: between shots, while the computer thinks or an online
// opponent aims, in every menu. Drawing those frames at the full rate cost as
// much as playing a shot, and heated old phones until they throttled. So
// while nothing moves and no finger is down, only every second update is
// drawn (ClientConfig.IdleFrameRate, 30); the moment anything moves (a touch,
// a tween, a piece, an effect) every update is drawn again. Update and input
// keep running at the full rate, so a touch is never missed and the first
// frame after it is at most one idle frame late.
//
// Whatever moves says so here (Poke): the touch layer, tweens and scrolling,
// the board's pieces and flights, effects, the camera's shake, a shot being
// played. A source that forgets is drawn at the idle rate, which shows as
// judder, never as a wrong picture.
//
// It also measures. During play, on a phone left on Auto, a median frame that
// stays slow for step_down_after_seconds steps the tier down once
// (QualityTier), put in force when no match is on screen.
//
// Off in the editor unless a test turns it on: tests and captures read frames
// they did not ask Unity to skip.
using System;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Game.Play
{
    public sealed class FramePace : MonoBehaviour
    {
        static double _busyUntil;
        static int _fingers;
        static double _lastPointer;

        /// <summary>Pace frames in the editor too (tests of the pacing itself).</summary>
        public static bool InEditor;

        /// <summary>Every update is being drawn (something moved lately, or a finger is down).</summary>
        public static bool Busy => _fingers > 0 || Now < _busyUntil;

        /// <summary>The render interval in force (1: every update is drawn).</summary>
        public static int Interval { get; private set; } = 1;

        static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>Something moved, or is about to: draw every update for at least <paramref name="seconds"/>.</summary>
        public static void Poke(float seconds = Linger)
        {
            double until = Now + seconds;
            if (until > _busyUntil) _busyUntil = until;
        }

        /// <summary>
        /// How long the full rate outlasts the last movement: long enough that a tween's gaps
        /// between steps or a coin's last creep never drop a frame, short enough to be idle
        /// again almost as soon as the table is still.
        /// </summary>
        public const float Linger = 0.25f;

        /// <summary>A finger touched the screen: every update is drawn until it lifts.</summary>
        public static void PointerDown()
        {
            _fingers++;
            _lastPointer = Now;
            Poke(0.5f);
        }

        /// <summary>A finger moved: aiming or scrolling.</summary>
        public static void PointerMove()
        {
            _lastPointer = Now;
            Poke(0.5f);
        }

        public static void PointerUp()
        {
            _fingers = Math.Max(0, _fingers - 1);
            _lastPointer = Now;
            // A released fling and the shot a release fires both start now.
            Poke(0.5f);
        }

        /// <summary>
        /// How many updates per drawn frame: 1 while <paramref name="busy"/>, otherwise as many
        /// as bring <paramref name="target"/> frames a second down to about <paramref name="idle"/>.
        /// An idle rate at or above the target (or none) never slows anything.
        /// </summary>
        public static int IntervalFor(bool busy, int target, int idle)
        {
            if (busy || idle <= 0 || target <= 0 || idle >= target) return 1;
            return Math.Max(1, (int)Math.Round(target / (double)idle));
        }

        /// <summary>A frame of play at or above this many milliseconds is slow.</summary>
        public static float SlowFrameMs(ClientConfig c) =>
            Math.Max(c.StepDownSlowFrameMs, 1500f / Math.Max(1, c.TargetFrameRate));

        readonly SlowFrames _slow = new SlowFrames();
        bool _drewLast = true;

        static bool Paced => !Application.isEditor || InEditor;

        void OnDisable()
        {
            // A scene load must not leave the next scene drawing at the idle rate, or a pointer counted down.
            OnDemandRendering.renderFrameInterval = 1;
            Interval = 1;
            _fingers = 0;
        }

        // After every Update and coroutine of the frame, so whatever moved this frame counts.
        void LateUpdate()
        {
            // A lift the touch layer never heard (the app paused mid-drag) must not hold the full rate for ever.
            if (_fingers > 0 && Now - _lastPointer > 10) _fingers = 0;

            var c = ClientConfig.Current;
            bool busy = Busy;
            int interval = Paced ? IntervalFor(busy, c.TargetFrameRate, c.IdleFrameRate) : 1;
            if (OnDemandRendering.renderFrameInterval != interval) OnDemandRendering.renderFrameInterval = interval;
            Interval = interval;

            var app = App.Instance;
            bool playing = app != null && app.Match != null && app.Match.InMatch && app.Rig != null && !app.Rig.Covered;
            // Only frames drawn back to back say how fast this phone draws the table.
            if (playing && interval == 1 && _drewLast)
            {
                _slow.SlowMs = SlowFrameMs(c);
                _slow.WindowSeconds = c.StepDownAfterSeconds;
                if (_slow.Add(Time.unscaledDeltaTime * 1000f)) QualityTier.StepDown();
            }
            _drewLast = interval == 1;
            if (!playing && QualityTier.Pending) QualityTier.Refresh();
        }
    }

    /// <summary>
    /// Frame times of play in windows of <see cref="WindowSeconds"/>: a window whose median
    /// frame is at or above <see cref="SlowMs"/> is slow. A median, so a hitch (a texture
    /// arriving, a long shot recorded) never decides on its own; and a frame over a quarter of
    /// a second is not a frame rate at all (the app was paused, a scene loaded) and is not
    /// counted. Allocates nothing per frame.
    /// </summary>
    public sealed class SlowFrames
    {
        const int MaxMs = 250;
        readonly int[] _bins = new int[MaxMs + 1];
        int _count;
        double _seconds;

        public float SlowMs = 25f;
        /// <summary>0 never decides.</summary>
        public float WindowSeconds = 20f;

        /// <summary>Count one frame of play; true when it closes a window that was slow.</summary>
        public bool Add(float ms)
        {
            if (WindowSeconds <= 0 || ms <= 0 || ms > MaxMs || float.IsNaN(ms)) return false;
            _bins[(int)ms]++;
            _count++;
            _seconds += ms / 1000.0;
            if (_seconds < WindowSeconds) return false;
            int median = Median();
            Clear();
            return median >= SlowMs;
        }

        /// <summary>The median frame of the window so far, whole milliseconds.</summary>
        public int Median()
        {
            int half = (_count + 1) / 2, seen = 0;
            for (int i = 0; i <= MaxMs; i++)
            {
                seen += _bins[i];
                if (seen >= half && seen > 0) return i;
            }
            return 0;
        }

        public void Clear()
        {
            Array.Clear(_bins, 0, _bins.Length);
            _count = 0;
            _seconds = 0;
        }
    }
}
