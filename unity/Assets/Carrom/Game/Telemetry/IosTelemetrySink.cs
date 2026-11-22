// Firebase Analytics and Crashlytics on the iPhone, through
// Plugins/iOS/CarromFirebase.mm: that file is the whole native side, and this
// the whole C# side (no Firebase Unity SDK), as AndroidTelemetrySink is for
// Android. A frame's calls are gathered into one TelemetryBatch, the same JSON
// TelemetryBridge.java reads, and cross [DllImport("__Internal")] as one
// string on Unity's main thread (Telemetry.Drain). SendNow is the exception:
// the watchdog and a dying thread call it, and on iOS any thread may call the
// plugin, so nothing needs attaching first.
#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Carrom.Game
{
    sealed class IosTelemetrySink : ITelemetrySink, IDirectTelemetrySink
    {
        [DllImport("__Internal")] static extern int CarromFirebaseAvailable();
        [DllImport("__Internal")] static extern void CarromTelemetryApply(string batch);
        [DllImport("__Internal")] static extern long CarromTelemetryProcessUptimeMs();
        [DllImport("__Internal")] static extern int CarromTelemetryCrashedLastRun();

        readonly TelemetryBatch _batch = new TelemetryBatch();

        IosTelemetrySink()
        {
        }

        /// <summary>
        /// The sink, or null when Firebase is not in this build (an export without its packages or
        /// GoogleService-Info.plist). Main thread: asking starts Firebase if UIKit has not yet.
        /// </summary>
        public static IosTelemetrySink TryCreate()
        {
            try
            {
                if (CarromFirebaseAvailable() == 1) return new IosTelemetrySink();
                // Nothing is hooked yet, so this warning cannot loop back.
                Debug.LogWarning("[carrom] Firebase is not in this build; no Analytics or Crashlytics");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] telemetry plugin missing; no Analytics or Crashlytics: " + e.Message);
            }
            return null;
        }

        /// <summary>Milliseconds since iOS started this process (before Unity existed); -1 when unknown.</summary>
        public long ProcessUptimeMs()
        {
            try { return CarromTelemetryProcessUptimeMs(); }
            catch (Exception) { return -1; }
        }

        /// <summary>Whether Crashlytics recorded a crash in the last run.</summary>
        public bool CrashedLastRun()
        {
            try { return CarromTelemetryCrashedLastRun() == 1; }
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
            if (json != null) CarromTelemetryApply(json);
        }

        public void SendNow(NonFatalReport report)
        {
            if (report != null) CarromTelemetryApply(TelemetryBatch.Single(report));
        }
    }
}
#endif
