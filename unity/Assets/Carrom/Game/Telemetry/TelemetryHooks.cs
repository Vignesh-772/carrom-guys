// Starts telemetry in an Android or iPhone player: the Firebase sink, the
// hooks that turn every exception and error Unity logs (and the ones nobody
// awaited or observed) into non-fatals, the per-frame loop that drains the
// queue, the watchdog, and the player's consent. Anywhere else (the editor,
// the compile harness, the tests) nothing starts and every telemetry call
// stops at Telemetry.Active.
//
// The hooks only queue: they never log (a log line would come straight back
// here) and never throw.
using System;
using System.Threading.Tasks;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game
{
    public static class TelemetryHooks
    {
        const string AgeKey = "telemetry.age_bracket";
        const string UserKey = "telemetry.user_id";
        const string BucketKey = "telemetry.bucket";

        static float _lastLowMemory = -1000;

        // Before anything else of the game's runs, so a failure in the earliest start-up
        // code is caught too; once per process (tests load the scene again and again).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Install()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (Telemetry.Active) return;
#if UNITY_ANDROID
            var sink = AndroidTelemetrySink.TryCreate();
#else
            var sink = IosTelemetrySink.TryCreate();
#endif
            if (sink == null) return;
            Telemetry.Install(sink);
            StartupTimings.Begin(sink.ProcessUptimeMs, sink.CrashedLastRun);
            Hook();
            TelemetryLoop.Install();
            MainThreadWatchdog.Start();
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Configure()
        {
            if (!Telemetry.Active) return;
            // Each step on its own: a consent never decided would hold every report all session.
            Try(() => Telemetry.PerfBucket = Bucket());
            Try(() =>
            {
                ClientConfig.Changed -= OnClientConfig;
                ClientConfig.Changed += OnClientConfig;
                OnClientConfig(ClientConfig.Current);
            });
            Try(Listen);
            Try(() =>
            {
                var session = Session.Shared;
                session.SignedIn -= OnSignedIn;
                session.SignedIn += OnSignedIn;
                session.SignedOut -= OnSignedOut;
                session.SignedOut += OnSignedOut;
            });
            Try(ApplyConsent);
            Try(SessionKeys);
            Try(StartupTimings.BeforeScene);
            // Again, after whatever else changed the player loop since SubsystemRegistration.
            Try(TelemetryLoop.Install);
        }

        /// <summary>
        /// What other parts of the game report through events of their own, without knowing
        /// telemetry: every Play Games step (SignInLog), every link-code and Sign in with Apple
        /// step (AccountLog), every rewarded-ad step (AdFunnel), and the graphics tier changing
        /// (QualityTier). Idempotent.
        /// </summary>
        public static void Listen()
        {
            SignInLog.Reported -= OnSignInStep;
            SignInLog.Reported += OnSignInStep;
            AccountLog.Reported -= OnAccount;
            AccountLog.Reported += OnAccount;
            Services.Online.AdFunnel.Step -= OnAdStep;
            Services.Online.AdFunnel.Step += OnAdStep;
            QualityTier.Changed -= OnTier;
            QualityTier.Changed += OnTier;
        }

        // After the scene loads, not before: the tier is worked out once, from Remote Config's
        // cut-offs, which are adopted before the scene; asked any earlier it could be decided
        // on the compiled ones. Still before the first frame, as App's own asking is.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void TierKeys()
        {
            if (!Telemetry.Active) return;
            Try(() => OnTier(QualityTier.Current));
        }

        static void OnTier(Quality tier)
        {
            try
            {
                string name = Analytics.Snake(tier.ToString());
                Crash.Key("tier", name);
                Crash.Key("tier_auto", Analytics.Snake(QualityTier.Detected.ToString()));
                Analytics.UserProperty("device_tier", name);
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        static void OnAdStep(Services.Online.AdFunnelStep step)
        {
            try
            {
                GameEvents.AdStep(step);
            }
            catch (Exception)
            {
                // AdFunnel would log a listener that threw, and the log would come back here.
            }
        }

        static void Try(Action step)
        {
            try
            {
                step();
            }
            catch (Exception)
            {
                // Telemetry never stops a launch.
            }
        }

        /// <summary>The log, unobserved-task and unhandled-exception hooks, and the app's focus. Idempotent.</summary>
        public static void Hook()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
            TaskScheduler.UnobservedTaskException += OnUnobserved;
            Application.lowMemory -= OnLowMemory;
            Application.lowMemory += OnLowMemory;
            Application.focusChanged -= OnFocus;
            Application.focusChanged += OnFocus;
        }

        /// <summary>
        /// Decides again what may be sent: the Settings toggle, Remote Config's switch, the
        /// player's age bracket, the build. Main thread.
        /// </summary>
        public static void ApplyConsent()
        {
            if (!Telemetry.Active) return;
            TelemetryConsent consent;
            try
            {
                consent = Telemetry.Decide(Settings.ShareUsage, ClientConfig.Current.AnalyticsEnabled,
                    PlayerPrefs.GetString(AgeKey, ""), Debug.isDebugBuild, Settings.DevAnalytics, UserId());
            }
            catch (Exception)
            {
                // The player's wishes are unknown: send nothing rather than guess.
                consent = new TelemetryConsent(false, false, null);
            }
            Telemetry.Consent(consent);
        }

        static string UserId() => Session.Shared.User?.Id ?? PlayerPrefs.GetString(UserKey, "");

        /// <summary>
        /// The age gate's answer, before the server has heard it: an under-13 player's
        /// analytics stop at once. The server's own word replaces it at the next sign-in.
        /// </summary>
        public static void AgeBracketChosen(string bracket)
        {
            if (string.IsNullOrEmpty(bracket)) return;
            PlayerPrefs.SetString(AgeKey, bracket);
            ApplyConsent();
        }

        static void OnClientConfig(ClientConfig c)
        {
            Crash.SessionCap = c.NonfatalSessionCap;
            Telemetry.PerfPercent = c.PerfSamplePercent;
            ApplyConsent();
        }

        static void OnSignedIn(UserInfo user)
        {
            if (user == null) return;
            if (!string.IsNullOrEmpty(user.AgeBracket)) PlayerPrefs.SetString(AgeKey, user.AgeBracket);
            if (!string.IsNullOrEmpty(user.Id)) PlayerPrefs.SetString(UserKey, user.Id);
            ApplyConsent();
            Analytics.UserProperty("account", Session.Shared.PlayGamesLinked ? "play_games" : user.Guest ? "guest" : "account");
        }

        // Every Play Games step SignInLog reports (launch, button, the game's sign-in, link, switch).
        static void OnSignInStep(SignInOutcome outcome)
        {
            try
            {
                GameEvents.PlayGamesStep(outcome);
            }
            catch (Exception)
            {
                // SignInLog would log a listener that threw, and the log would come back here.
            }
        }

        // AccountLog shapes its events as Analytics.Event takes them, and never puts a code,
        // token, nonce or device id in one.
        static void OnAccount(AccountEvent e)
        {
            try
            {
                Analytics.Event(e.Name, e.Parameters);
            }
            catch (Exception)
            {
                // AccountLog would log a listener that threw, and the log would come back here.
            }
        }

        static void OnSignedOut()
        {
            PlayerPrefs.DeleteKey(UserKey);
            ApplyConsent();
            Analytics.UserProperty("account", "none");
        }

        /// <summary>This install's fixed place in 0–99, for sampling performance events.</summary>
        static int Bucket()
        {
            int bucket = PlayerPrefs.GetInt(BucketKey, -1);
            if (bucket >= 0 && bucket < 100) return bucket;
            bucket = new System.Random().Next(100);
            PlayerPrefs.SetInt(BucketKey, bucket);
            PlayerPrefs.Save();
            return bucket;
        }

        /// <summary>The keys every report of this launch carries, and the user properties GA4 splits by.</summary>
        static void SessionKeys()
        {
            Crash.Key("build", ServerConfig.Build);
            Crash.Key("version", Application.version);
            Crash.Key("dev_build", Debug.isDebugBuild);
            // What must match the server (docs/api.md, Rules versions); the wire has no version of its own.
            Crash.Key("rules", Carrom.Core.Params.RulesVersion);
            Crash.Key("unity", Application.unityVersion);
            Crash.Key("quality", Settings.Quality.ToString());
            Crash.Key("server", string.IsNullOrEmpty(Settings.ServerOverride) ? "production" : "override");
            Crash.Key("gfx_api", SystemInfo.graphicsDeviceType.ToString());
            Crash.Key("gpu", SystemInfo.graphicsDeviceName);
            Crash.Key("ram_mb", SystemInfo.systemMemorySize);
            Crash.Key("cpu_cores", SystemInfo.processorCount);
            Crash.Key("in_match", false);
            Analytics.UserProperty("quality", Analytics.Snake(Settings.Quality.ToString()));
            Analytics.UserProperty("rules", Carrom.Core.Params.RulesVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Analytics.UserProperty("gfx_api", SystemInfo.graphicsDeviceType.ToString());
            Analytics.UserProperty("ram_band", RamBand(SystemInfo.systemMemorySize));
            Analytics.UserProperty("perf_sampled", Telemetry.PerfSampled ? "yes" : "no");
        }

        /// <summary>Phones by memory, in the bands the quality cut-offs use.</summary>
        public static string RamBand(int mb) => mb <= 0 ? "unknown" : mb < 2500 ? "2gb" : mb < 3500 ? "3gb" : mb < 4500 ? "4gb" : mb < 7000 ? "6gb" : "8gb_plus";

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            try
            {
                switch (type)
                {
                    case LogType.Exception:
                        Crash.FromLog(condition, stackTrace, exception: true);
                        break;
                    case LogType.Error:
                    case LogType.Assert:
                        Crash.FromLog(condition, stackTrace, exception: false);
                        Crash.Log("E " + condition);
                        break;
                    case LogType.Warning:
                        Crash.Log("W " + condition);
                        break;
                    default:
                        // The game's own lines ([carrom], [net], [progress]) say what it was doing.
                        if (condition != null && condition.StartsWith("[", StringComparison.Ordinal)) Crash.Log(condition);
                        break;
                }
            }
            catch (Exception)
            {
                // A hook that throws would be logged, and come back here.
            }
        }

        static void OnUnhandled(object sender, UnhandledExceptionEventArgs args)
        {
            try
            {
                if (!(args.ExceptionObject is Exception e)) return;
                if (!args.IsTerminating)
                {
                    // Unity logs it too; reported as the log hook would, so the two are one.
                    Crash.Report(e, "log");
                    return;
                }
                // The process is going: no frame will drain the queue, so send it from here.
                var report = Crash.Build(e.GetType().FullName, e.Message, ManagedStack.Parse(e.StackTrace), "log", ("terminating", true));
                Telemetry.SendNow(report);
            }
            catch (Exception)
            {
            }
        }

        static void OnUnobserved(object sender, UnobservedTaskExceptionEventArgs args)
        {
            try
            {
                args.SetObserved();
                Crash.Report(args.Exception, "task.unobserved");
            }
            catch (Exception)
            {
            }
        }

        static void OnLowMemory()
        {
            try
            {
                // Android repeats the warning while memory stays short; once a minute is plenty.
                if (Time.realtimeSinceStartup - _lastLowMemory < 60) return;
                _lastLowMemory = Time.realtimeSinceStartup;
                long heapMb = GC.GetTotalMemory(false) / (1024 * 1024);
                Crash.Log($"low memory: managed heap {heapMb} MB");
                Analytics.Event(EventNames.LowMemory, ("screen", Analytics.CurrentScreen ?? "none"), ("in_match", GameEvents.InMatch), ("heap_mb", heapMb),
                    ("ram_mb", SystemInfo.systemMemorySize));
            }
            catch (Exception)
            {
            }
        }

        static void OnFocus(bool focused)
        {
            try
            {
                MainThreadWatchdog.Focus(focused);
                if (focused) return;
                StartupTimings.Backgrounded();
                PerfStats.ReportScreens();
                // The app may not come back: send what is queued while it still can.
                Telemetry.Drain();
            }
            catch (Exception)
            {
            }
        }
    }
}
