// Firebase Analytics and Crashlytics on Android, through
// Assets/Plugins/Android/Telemetry.androidlib: TelemetryBridge.java is the
// whole Android side, and this the whole C# side (no Firebase Unity SDK). A
// frame's calls are gathered into one TelemetryBatch and cross JNI as one
// string, on Unity's main thread (Telemetry.Drain). SendNow is the exception:
// the watchdog and a dying thread call it, so it attaches its thread to the
// JVM first and uses the bridge class the main thread already looked up (a
// thread attached from native code cannot find the app's classes itself).
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game
{
    sealed class AndroidTelemetrySink : ITelemetrySink, IDirectTelemetrySink
    {
        const string BridgeClass = "in.vickyapp.carromguys.telemetry.TelemetryBridge";

        readonly AndroidJavaClass _bridge;
        readonly TelemetryBatch _batch = new TelemetryBatch();
        [ThreadStatic] static bool _attached;

        AndroidTelemetrySink(AndroidJavaClass bridge) => _bridge = bridge;

        /// <summary>The sink, or null when the bridge is missing from this build (R8, or no androidlib).</summary>
        public static AndroidTelemetrySink TryCreate()
        {
            try
            {
                // Kept for the life of the process: the watchdog's thread reuses it.
                var bridge = new AndroidJavaClass(BridgeClass);
                bridge.CallStatic<long>("processUptimeMs");
                return new AndroidTelemetrySink(bridge);
            }
            catch (Exception e)
            {
                // Nothing is hooked yet, so this warning cannot loop back.
                Debug.LogWarning("[carrom] telemetry bridge missing; no Analytics or Crashlytics: " + e.Message);
                return null;
            }
        }

        /// <summary>Milliseconds since Android started this process (before Unity existed).</summary>
        public long ProcessUptimeMs()
        {
            try { return _bridge.CallStatic<long>("processUptimeMs"); }
            catch (Exception) { return -1; }
        }

        /// <summary>Whether Crashlytics recorded a crash in the last run.</summary>
        public bool CrashedLastRun()
        {
            try { return _bridge.CallStatic<bool>("didCrashOnPreviousExecution"); }
            catch (Exception) { return false; }
        }

        public void Configure(bool analytics, bool crashes, string userId) => _batch.Configure(analytics, crashes, userId);
        public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters) => _batch.Event(name, parameters);
        public void UserProperty(string name, string value) => _batch.UserProperty(name, value);
        public void Key(string key, string value) => _batch.Key(key, value);
        public void Log(string line) => _batch.Log(line);
        public void NonFatal(NonFatalReport report) => _batch.NonFatal(report);

        public void Flush()
        {
            string json = _batch.Take();
            if (json != null) _bridge.CallStatic("apply", json);
        }

        public void SendNow(NonFatalReport report)
        {
            if (report == null) return;
            if (!_attached)
            {
                AndroidJNI.AttachCurrentThread();
                _attached = true;
            }
            _bridge.CallStatic("apply", TelemetryBatch.Single(report));
        }
    }
}
#endif
