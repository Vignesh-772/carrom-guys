// How long a launch takes, phase by phase. Every build keeps the marks: the
// staged launch (App) marks each of its steps, telemetry marks what comes
// before App (the first script, the scene) and the frames around home, and
// the launch ends (App, once the home screen is revealed) with one log line,
//
//   [carrom] launch: app_awake 812 ms, first_frame 1020 ms, ... ready 2410 ms
//
// so `adb logcat | grep -E "Fully drawn|\[carrom\] launch"` gives numbers on
// any phone, with or without analytics. Where telemetry runs, the same end
// sends one startup_timing event with every mark, plus the time Android
// spent before Unity existed (process start to the first script, Firebase's
// and Play Games' providers included).
//
// A launch that never gets there leaves its last checkpoint in a small file;
// the next launch finds it and reports startup_incomplete (and, when
// Crashlytics saw no crash, a StartupIncomplete non-fatal): the trace of a
// white screen or a hang the player gave up on.
//
// The one start-up clock: perf-lite's launch marks and telemetry's timings
// were two at first, and a phase timed twice would read two ways.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Carrom.Game.Net;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Carrom.Game
{
    public static class StartupTimings
    {
        /// <summary>startup_timing carries six parameters besides the marks, and GA4 takes 25.</summary>
        public const int MaxMarks = 19;
        const string MarkerName = "launch_phase";
        const string BuildKey = "telemetry.last_build";

        static readonly object Gate = new object();
        static readonly List<KeyValuePair<string, long>> Marks = new List<KeyValuePair<string, long>>();
        static Stopwatch _clock;
        static double _unityMsAtBegin;
        static long _preUnityMs = -1;
        static Func<long> _processUptime;
        static Func<bool> _crashedLastRun;
        static bool _sent, _finished, _backgrounded, _homeShown;
        static int _framesSinceHome;
        static string _phase = "scripts";

        /// <summary>Milliseconds since the engine started; null is the launch's own clock. Tests set it.</summary>
        public static Func<double> Clock;

        /// <summary>The marks so far: phase and ms since Unity started, in order.</summary>
        public static IReadOnlyList<KeyValuePair<string, long>> Recorded
        {
            get
            {
                lock (Gate) return Marks.ToArray();
            }
        }

        /// <summary>
        /// Records <paramref name="phase"/> (snake_case) the first time it is reached: a scene
        /// that loads again (the tests load it for every test) is not a second launch. Any
        /// thread once the clock runs (it starts with the first script). Where telemetry runs,
        /// a launch that stops here is remembered as stopping here when
        /// <paramref name="checkpoint"/> (main thread only: it writes a small file).
        /// </summary>
        public static void Mark(string phase, bool checkpoint = false)
        {
            if (string.IsNullOrEmpty(phase) || !Analytics.IsValidParameterName(phase + "_ms")) return;
            long? now = Now();
            if (now == null) return;
            lock (Gate)
            {
                if (Marks.Count >= MaxMarks) return;
                foreach (var m in Marks)
                    if (m.Key == phase) return;
                Marks.Add(new KeyValuePair<string, long>(phase, now.Value));
            }
            if (checkpoint && Telemetry.Active) WriteMarker(phase);
        }

        /// <summary>The time of <paramref name="phase"/>, or -1 if it was never reached.</summary>
        public static long At(string phase)
        {
            lock (Gate)
                foreach (var m in Marks)
                    if (m.Key == phase) return m.Value;
            return -1;
        }

        /// <summary>The marks as one line: "launch: app_awake 812 ms, first_frame 1020 ms".</summary>
        public static string Summary()
        {
            var b = new StringBuilder("launch:");
            var marks = Recorded;
            for (int i = 0; i < marks.Count; i++)
                b.Append(i == 0 ? " " : ", ").Append(marks[i].Key).Append(' ').Append(marks[i].Value).Append(" ms");
            return b.ToString();
        }

        /// <summary>
        /// The launch is over (App, once the home screen is revealed): the one log line, and
        /// where telemetry runs the startup_timing event. Once per process. Main thread.
        /// </summary>
        public static void Finish(string note = null)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log("[carrom] " + Summary() + (string.IsNullOrEmpty(note) ? "" : " (" + note + ")"));
            if (Telemetry.Active) Send();
        }

        /// <summary>Forget every mark (tests only); the clock is left as it is.</summary>
        public static void Reset()
        {
            lock (Gate) Marks.Clear();
            _sent = _finished = _backgrounded = _homeShown = false;
            _framesSinceHome = 0;
            _phase = "scripts";
        }

        static long? Now()
        {
            var clock = Clock;
            if (clock != null) return (long)clock();
            if (_clock == null)
            {
                try
                {
                    StartClock();
                }
                catch (Exception)
                {
                    // Unity's time is the main thread's to read: a mark from elsewhere before the
                    // first script waits for the clock.
                    return null;
                }
            }
            return (long)(_unityMsAtBegin + _clock.Elapsed.TotalMilliseconds);
        }

        // On every platform, so the launch line has a clock where no telemetry starts it.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void StartClock()
        {
            lock (Gate)
            {
                if (_clock != null) return;
                _unityMsAtBegin = Time.realtimeSinceStartupAsDouble * 1000.0;
                _clock = Stopwatch.StartNew();
            }
        }

        /// <summary>The first script code (SubsystemRegistration), where telemetry runs.</summary>
        internal static void Begin(Func<long> processUptimeMs, Func<bool> crashedLastRun)
        {
            if (_processUptime != null) return;
            StartClock();
            _processUptime = processUptimeMs;
            _crashedLastRun = crashedLastRun;
            Mark("scripts");
        }

        /// <summary>BeforeSceneLoad: reads what the last launch left behind and starts this one's trace.</summary>
        internal static void BeforeScene()
        {
            if (!Telemetry.Active) return;
            Mark("before_scene");
            try
            {
                long process = _processUptime?.Invoke() ?? -1;
                if (process > 0) _preUnityMs = Math.Max(0, process - (long)(Time.realtimeSinceStartupAsDouble * 1000.0));
            }
            catch (Exception)
            {
            }
            string last = ReadMarker();
            if (last != null) ReportIncomplete(last);
            WriteMarker("before_scene");
        }

        /// <summary>
        /// The end of every frame's scripts (TelemetryLoop). The first is the first frame; the
        /// second after home was built is the one that follows its drawing (under the loading
        /// view: what the player sees is the reveal).
        /// </summary>
        internal static void FrameDone(long frame)
        {
            if (_sent || !Telemetry.Active) return;
            if (frame == 1) Mark("first_frame", checkpoint: true);
            if (_homeShown && ++_framesSinceHome == 2) Mark("home_drawn");
        }

        /// <summary>The app lost focus before the launch was over: a launch the player left is not a broken one.</summary>
        internal static void Backgrounded()
        {
            if (_sent || !Telemetry.Active) return;
            _backgrounded = true;
            WriteMarker(_phase);
        }

        /// <summary>The first home screen was built (UiRoot).</summary>
        public static void Home()
        {
            if (_homeShown) return;
            _homeShown = true;
            Mark("home");
        }

        static void Send()
        {
            if (_sent) return;
            _sent = true;
            DeleteMarker();
            try
            {
                var p = new List<(string, object)>();
                if (_preUnityMs >= 0) p.Add(("pre_unity_ms", _preUnityMs));
                foreach (var m in Recorded) p.Add((m.Key + "_ms", m.Value));
                // What the player waits for: the home screen on show, or drawn where the launch had no reveal.
                long shown = At("ready");
                if (shown < 0) shown = At("home_drawn");
                if (_preUnityMs >= 0 && shown >= 0) p.Add(("total_ms", _preUnityMs + shown));
                string build = ServerConfig.Build.ToString();
                bool firstRun = PlayerPrefs.GetString(BuildKey, "") != build;
                if (firstRun)
                {
                    PlayerPrefs.SetString(BuildKey, build);
                    PlayerPrefs.Save();
                }
                // The first run of a new build unpacks IL2CPP's metadata; it is slow on purpose.
                p.Add(("first_run", firstRun));
                p.Add(("backgrounded", _backgrounded));
                p.Add(("gfx_api", SystemInfo.graphicsDeviceType.ToString()));
                p.Add(("ram_mb", SystemInfo.systemMemorySize));
                Analytics.Event(EventNames.StartupTiming, p.ToArray());
                Crash.Log($"home on show after {shown} ms");
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        static void ReportIncomplete(string marker)
        {
            string[] parts = marker.Split('|');
            string phase = parts[0];
            bool backgrounded = parts.Length > 1 && parts[1] == "bg";
            bool crashed = false;
            try
            {
                crashed = _crashedLastRun?.Invoke() ?? false;
            }
            catch (Exception)
            {
            }
            Analytics.Event(EventNames.StartupIncomplete, ("last_phase", phase), ("backgrounded", backgrounded), ("crashed", crashed));
            if (!crashed && !backgrounded)
                Crash.Failure("StartupIncomplete", $"the last launch stopped after {phase} and never showed home", "startup", ("last_phase", phase));
        }

        static string MarkerPath => Path.Combine(Application.persistentDataPath, MarkerName);

        static string ReadMarker()
        {
            try
            {
                string path = MarkerPath;
                return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        static void WriteMarker(string phase)
        {
            if (_sent) return;
            _phase = phase;
            try
            {
                File.WriteAllText(MarkerPath, _backgrounded ? phase + "|bg" : phase);
            }
            catch (Exception)
            {
                // A full disk costs the trace, nothing else.
            }
        }

        static void DeleteMarker()
        {
            try
            {
                string path = MarkerPath;
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
            }
        }
    }
}
