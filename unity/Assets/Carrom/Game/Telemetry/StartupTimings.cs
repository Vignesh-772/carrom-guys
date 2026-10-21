// How long a launch takes, phase by phase, measured on players' phones: the
// time Android spent before Unity existed (process start to the first script,
// Firebase's and Play Games' providers included), then each mark since Unity
// started, up to the first frame that drew the home screen. One
// startup_timing event carries them all.
//
// A launch that never reaches home leaves its last phase in a small file; the
// next launch finds it and reports startup_incomplete (and, when Crashlytics
// saw no crash, a StartupIncomplete non-fatal): the trace of a white screen or
// a hang the player gave up on.
//
// Kept apart from any other start-up marks on purpose: Mark is public, so
// anything that wants a phase timed (App.Awake's start and end, a first
// paint) marks it here, and the marks travel in the same event.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game
{
    public static class StartupTimings
    {
        public const int MaxMarks = 16;
        const string MarkerName = "launch_phase";
        const string BuildKey = "telemetry.last_build";

        static readonly object Gate = new object();
        static readonly List<KeyValuePair<string, long>> Marks = new List<KeyValuePair<string, long>>();
        static Stopwatch _clock;
        static double _unityMsAtBegin;
        static long _preUnityMs = -1;
        static Func<long> _processUptime;
        static Func<bool> _crashedLastRun;
        static bool _sent, _backgrounded, _homeShown;
        static int _framesSinceHome;
        static string _phase = "scripts";

        /// <summary>The marks so far: phase and ms since Unity started, in order.</summary>
        public static IReadOnlyList<KeyValuePair<string, long>> Recorded
        {
            get
            {
                lock (Gate) return Marks.ToArray();
            }
        }

        /// <summary>
        /// Records <paramref name="phase"/> (snake_case) the first time it is reached, until the
        /// event is sent. Any thread. A launch that stops here is remembered as stopping here
        /// when <paramref name="checkpoint"/> (main thread only: it writes a small file).
        /// </summary>
        public static void Mark(string phase, bool checkpoint = false)
        {
            if (_clock == null || _sent || !Analytics.IsValidParameterName(phase + "_ms")) return;
            long ms = (long)(_unityMsAtBegin + _clock.Elapsed.TotalMilliseconds);
            lock (Gate)
            {
                if (Marks.Count >= MaxMarks) return;
                foreach (var m in Marks)
                    if (m.Key == phase) return;
                Marks.Add(new KeyValuePair<string, long>(phase, ms));
            }
            if (checkpoint) WriteMarker(phase);
        }

        /// <summary>The first script code (SubsystemRegistration). Starts the clock.</summary>
        internal static void Begin(Func<long> processUptimeMs, Func<bool> crashedLastRun)
        {
            if (_clock != null) return;
            _unityMsAtBegin = Time.realtimeSinceStartupAsDouble * 1000.0;
            _clock = Stopwatch.StartNew();
            _processUptime = processUptimeMs;
            _crashedLastRun = crashedLastRun;
            Mark("scripts");
        }

        /// <summary>BeforeSceneLoad: reads what the last launch left behind and starts this one's trace.</summary>
        internal static void BeforeScene()
        {
            if (_clock == null) return;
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
        /// The end of every frame's scripts (TelemetryLoop). The first is the first frame, with
        /// App's Awake and Start behind it; the second after home was shown is the one that
        /// follows its drawing, which sends startup_timing.
        /// </summary>
        internal static void FrameDone(long frame)
        {
            if (_sent || _clock == null) return;
            if (frame == 1) Mark("first_frame", checkpoint: true);
            if (_homeShown && ++_framesSinceHome == 2)
            {
                Mark("home_drawn");
                Send();
            }
        }

        /// <summary>The app lost focus before home: a launch the player left is not a broken one.</summary>
        internal static void Backgrounded()
        {
            if (_sent || _clock == null) return;
            _backgrounded = true;
            WriteMarker(_phase);
        }

        /// <summary>The first home screen was built (UiRoot); startup_timing goes once it has been drawn.</summary>
        public static void Home()
        {
            if (_sent || _homeShown || _clock == null || !Telemetry.Active) return;
            _homeShown = true;
            Mark("home");
        }

        static void Send()
        {
            _sent = true;
            DeleteMarker();
            try
            {
                var p = new List<(string, object)>();
                if (_preUnityMs >= 0) p.Add(("pre_unity_ms", _preUnityMs));
                long drawn = 0;
                foreach (var m in Recorded)
                {
                    p.Add((m.Key + "_ms", m.Value));
                    if (m.Key == "home_drawn") drawn = m.Value;
                }
                if (_preUnityMs >= 0) p.Add(("total_ms", _preUnityMs + drawn));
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
                Crash.Log($"home drawn after {drawn} ms");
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
                Crash.Failure("StartupIncomplete", $"the last launch stopped after {phase} and never drew home", "startup", ("last_phase", phase));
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
