// Notices a frozen game. Unity's main thread is not Android's, so Android
// never calls a stuck frame an ANR: the screen just stops answering and the
// player kills the app, leaving nothing behind. A background thread watches
// the beat TelemetryLoop gives every frame; when the app has focus and no
// frame has finished for HangSeconds, it reports a MainThreadHang non-fatal
// itself, through the sink's direct path (the queue drains on the very thread
// that is stuck), with the screen and the last breadcrumbs. On the iPhone,
// Unity's main thread is UIKit's, so a stuck frame freezes the screen just the
// same, and iOS's own watchdog only judges launches.
//
// The direct path calls JNI from this thread: AndroidTelemetrySink attaches it
// to the JVM first and reuses the bridge class the main thread looked up. An
// attached thread must never end undetached, so this one never ends.
using System;
using System.Diagnostics;
using System.Threading;

namespace Carrom.Game
{
    public static class MainThreadWatchdog
    {
        public const double HangSeconds = 6;
        const int MaxReports = 2;

        static long _beat;
        static volatile bool _focused = true, _armed;
        static Thread _thread;

        public static void Start()
        {
            if (_thread != null) return;
            try
            {
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "Carrom watchdog",
                    Priority = ThreadPriority.BelowNormal,
                };
                _thread.Start();
            }
            catch (Exception)
            {
                // No watchdog: hangs go unreported, nothing else changes.
            }
        }

        /// <summary>A frame finished. Main thread.</summary>
        public static void Beat()
        {
            Interlocked.Exchange(ref _beat, Stopwatch.GetTimestamp());
            _armed = true;
        }

        /// <summary>
        /// The app gained or lost focus. In the background Unity stops its frames on purpose;
        /// coming back starts the clock again, so the pause is not taken for a hang.
        /// </summary>
        public static void Focus(bool focused)
        {
            _focused = focused;
            Beat();
        }

        static void Run()
        {
            int reports = 0;
            bool reportedThisHang = false;
            while (reports < MaxReports)
            {
                Thread.Sleep(500);
                if (!_armed || !_focused) continue;
                double seconds = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _beat)) / (double)Stopwatch.Frequency;
                if (seconds < 1)
                {
                    reportedThisHang = false;
                    continue;
                }
                if (seconds < HangSeconds || reportedThisHang) continue;
                reportedThisHang = true;
                reports++;
                try
                {
                    var report = Crash.Build("MainThreadHang", $"no frame for {seconds:0.0} s; last: {Crash.LastBreadcrumb}", null, "watchdog",
                        ("seconds", Math.Round(seconds, 1)), ("in_match", GameEvents.InMatch),
                        ("breadcrumbs", string.Join(" | ", Crash.RecentBreadcrumbs(6))));
                    Telemetry.SendNow(report);
                }
                catch (Exception)
                {
                    // Decoration.
                }
            }
            // Parked, never returned from: SendNow attached this thread to the JVM, JNI says an
            // attached thread must detach before it exits, and ART can abort the process when
            // one does not ("Native thread exited without calling DetachCurrentThread"). A
            // parked background thread costs nothing and goes with the process.
            Thread.Sleep(Timeout.Infinite);
        }
    }
}
