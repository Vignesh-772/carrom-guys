// The hub every telemetry call goes through (Analytics, Crash). Calls from any
// thread are queued and handed to the sink on Unity's main thread only, once a
// frame (TelemetryLoop calls Drain), so JNI is only ever reached from a thread
// Unity attached. What may be sent is decided at drain time from the consent
// TelemetryBoot set: a call made before that is known waits rather than slips
// through.
//
// Telemetry is decoration. Nothing here throws into the game and nothing here
// logs: a log line would come straight back through the crash hook.
//
// Pure managed code with no Unity API, so the net check and the tests can run it.
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Carrom.Game
{
    /// <summary>What may be sent, and as whom (see <see cref="Telemetry.Decide"/>).</summary>
    public readonly struct TelemetryConsent
    {
        public readonly bool Analytics;
        public readonly bool Crashes;
        /// <summary>The server's opaque user id, or null to send none.</summary>
        public readonly string UserId;

        public TelemetryConsent(bool analytics, bool crashes, string userId)
        {
            Analytics = analytics;
            Crashes = crashes;
            UserId = string.IsNullOrEmpty(userId) ? null : userId;
        }

        public override string ToString() => $"analytics {(Analytics ? "on" : "off")}, crashes {(Crashes ? "on" : "off")}, {(UserId == null ? "no user id" : "user id")}";
    }

    public static class Telemetry
    {
        /// <summary>Calls held at most; past this they are counted and dropped (a sink that never drains must not grow without end).</summary>
        public const int MaxQueued = 2000;
        /// <summary>Calls one drain hands over at most; the rest wait a frame.</summary>
        public const int MaxPerDrain = 400;
        public const string UnderThirteen = "under_13";

        enum Kind : byte
        {
            Analytics,
            Crash,
        }

        readonly struct Op
        {
            public readonly Kind Kind;
            public readonly Action<ITelemetrySink> Run;

            public Op(Kind kind, Action<ITelemetrySink> run)
            {
                Kind = kind;
                Run = run;
            }
        }

        static volatile ITelemetrySink _sink = NullTelemetrySink.Instance;
        static readonly ConcurrentQueue<Op> Queue = new ConcurrentQueue<Op>();
        static readonly object Gate = new object();
        static int _queued, _dropped;
        static volatile bool _decided, _analytics, _crashes, _configPending;
        static string _userId;

        /// <summary>False until a real sink is installed (an Android or iPhone player, or a test): every facade stops here.</summary>
        public static bool Active => !(_sink is NullTelemetrySink);
        public static ITelemetrySink Sink => _sink;
        public static bool AnalyticsOn => _decided && _analytics;
        public static bool CrashesOn => _decided && _crashes;
        /// <summary>Calls dropped because the queue was full.</summary>
        public static int Dropped => _dropped;

        /// <summary>The share of installs (0–100) that send performance events; ClientConfig's perf_sample_percent.</summary>
        public static int PerfPercent = 100;
        /// <summary>This install's place in 0–99, fixed for the install.</summary>
        public static int PerfBucket;
        public static bool PerfSampled => PerfBucket < PerfPercent;

        /// <summary>
        /// The owner's rules (21 October 2026): nothing at all when the player turned sharing
        /// off; crash reports otherwise, with no user id for the under-13 bracket; analytics
        /// only when Remote Config has not switched them off, never for under-13s, and from a
        /// development build only when its debug toggle asks.
        /// </summary>
        public static TelemetryConsent Decide(bool shareUsage, bool analyticsSwitch, string ageBracket, bool developmentBuild, bool devAnalytics, string userId)
        {
            if (!shareUsage) return new TelemetryConsent(false, false, null);
            bool child = ageBracket == UnderThirteen;
            bool analytics = analyticsSwitch && !child && (!developmentBuild || devAnalytics);
            return new TelemetryConsent(analytics, true, child ? null : userId);
        }

        /// <summary>Installs the sink (null: none) and forgets anything queued for the last one.</summary>
        public static void Install(ITelemetrySink sink)
        {
            lock (Gate)
            {
                while (Queue.TryDequeue(out _)) { }
                _queued = 0;
                _dropped = 0;
                _decided = false;
                _configPending = false;
                _userId = null;
                _sink = sink ?? NullTelemetrySink.Instance;
            }
        }

        /// <summary>Sets what may be sent; the sink hears it at the next drain, before anything else.</summary>
        public static void Consent(TelemetryConsent consent)
        {
            lock (Gate)
            {
                if (_decided && _analytics == consent.Analytics && _crashes == consent.Crashes && _userId == consent.UserId) return;
                _analytics = consent.Analytics;
                _crashes = consent.Crashes;
                _userId = consent.UserId;
                _decided = true;
                _configPending = true;
            }
        }

        internal static void EnqueueAnalytics(Action<ITelemetrySink> run) => Enqueue(Kind.Analytics, run);
        internal static void EnqueueCrash(Action<ITelemetrySink> run) => Enqueue(Kind.Crash, run);

        static void Enqueue(Kind kind, Action<ITelemetrySink> run)
        {
            if (!Active || run == null) return;
            // Already decided against: no point holding it.
            if (_decided && (kind == Kind.Analytics ? !_analytics : !_crashes)) return;
            if (Interlocked.Increment(ref _queued) > MaxQueued)
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.Increment(ref _dropped);
                return;
            }
            Queue.Enqueue(new Op(kind, run));
        }

        /// <summary>
        /// Hands what is queued to the sink. Main thread only (it may call JNI). Waits, holding
        /// everything, until the consent is known. Returns how many calls reached the sink.
        /// </summary>
        public static int Drain()
        {
            var sink = _sink;
            if (sink is NullTelemetrySink || !_decided) return 0;
            int ran = 0;
            try
            {
                if (_configPending)
                {
                    bool analytics, crashes;
                    string user;
                    lock (Gate)
                    {
                        analytics = _analytics;
                        crashes = _crashes;
                        user = _userId;
                        _configPending = false;
                    }
                    sink.Configure(analytics, crashes, user);
                    ran++;
                }
                for (int n = 0; n < MaxPerDrain && Queue.TryDequeue(out var op); n++)
                {
                    Interlocked.Decrement(ref _queued);
                    if (op.Kind == Kind.Analytics ? !_analytics : !_crashes) continue;
                    try
                    {
                        op.Run(sink);
                        ran++;
                    }
                    catch (Exception)
                    {
                        // One bad call costs only itself.
                    }
                }
                if (ran > 0) sink.Flush();
            }
            catch (Exception)
            {
                // Decoration: a failing sink must never take the frame with it.
            }
            return ran;
        }

        /// <summary>
        /// Sends one report at once, from any thread, when the sink can (the watchdog, a dying
        /// thread). False when it went nowhere.
        /// </summary>
        public static bool SendNow(NonFatalReport report)
        {
            if (report == null || !CrashesOn || !(_sink is IDirectTelemetrySink direct)) return false;
            try
            {
                direct.SendNow(report);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
