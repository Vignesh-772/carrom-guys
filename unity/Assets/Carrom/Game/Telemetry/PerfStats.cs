// Where the game is slow, from frame times: per screen (perf_frames, sent when
// the app goes to the background), per match (in match_end), and single
// frames over 700 ms (perf_hitch, with the last breadcrumb, which says what
// the game was doing). Only the share of installs Remote Config samples
// (perf_sample_percent) sends the perf_* events; match_end always has its
// frame summary.
//
// Main thread only (TelemetryLoop feeds it).
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game
{
    public static class PerfStats
    {
        /// <summary>A screen needs this many frames before its times say anything.</summary>
        public const int MinFrames = 120;
        public const int MaxHitches = 3;
        public const int MaxScreenReports = 40;

        static readonly Dictionary<string, FrameTimes> Screens = new Dictionary<string, FrameTimes>();
        static FrameTimes _match;
        static int _hitches, _screenReports;

        public static void Frame(float ms)
        {
            int fps = Application.targetFrameRate;
            FrameTimes times = _match;
            if (times == null)
            {
                string screen = Analytics.CurrentScreen ?? "start";
                if (!Screens.TryGetValue(screen, out times))
                {
                    times = new FrameTimes();
                    Screens[screen] = times;
                }
            }
            times.Target(fps);
            times.Add(ms);
            if (ms >= FrameTimes.FrozenMs && _hitches < MaxHitches && Telemetry.PerfSampled)
            {
                _hitches++;
                Analytics.Event(EventNames.PerfHitch, ("ms", (long)ms), ("screen", Analytics.CurrentScreen ?? "start"),
                    ("in_match", _match != null), ("last", Crash.LastBreadcrumb ?? ""));
            }
            if (ms >= FrameTimes.FrozenMs) Crash.Log($"frame took {(long)ms} ms");
        }

        /// <summary>A match's frames are its own from here until <see cref="EndMatch"/>.</summary>
        public static void BeginMatch()
        {
            _match = new FrameTimes();
            _match.Target(Application.targetFrameRate);
        }

        /// <summary>The match's frame times (null when none was begun); frames go back to the screens.</summary>
        public static FrameTimes EndMatch()
        {
            var m = _match;
            _match = null;
            return m;
        }

        /// <summary>One perf_frames per screen with enough frames since the last report; then they start again.</summary>
        public static void ReportScreens()
        {
            if (!Telemetry.PerfSampled)
            {
                Screens.Clear();
                return;
            }
            foreach (var kv in Screens) Report(kv.Key, null, kv.Value);
            Screens.Clear();
        }

        /// <summary>A finished or abandoned match's frames as one perf_frames (screen "match", with its kind).</summary>
        public static void ReportMatch(string kind, FrameTimes frames)
        {
            if (Telemetry.PerfSampled && frames != null) Report("match", kind, frames);
        }

        static void Report(string screen, string kind, FrameTimes times)
        {
            if (times.Frames < MinFrames || _screenReports >= MaxScreenReports) return;
            _screenReports++;
            var p = new List<(string, object)> { ("screen", screen), ("kind", kind), ("target_fps", Application.targetFrameRate) };
            p.AddRange(times.Summary());
            p.AddRange(times.Histogram());
            Analytics.Event(EventNames.PerfFrames, p.ToArray());
        }
    }
}
