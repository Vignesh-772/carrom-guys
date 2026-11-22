// Keeps ClientConfig.Current up to date from Firebase Remote Config, through
// Assets/Plugins/Android/RemoteConfig.androidlib on Android and
// Assets/Plugins/iOS/CarromFirebase.mm on the iPhone: the settings the app
// last adopted (kept in PlayerPrefs, so even App.Awake's frame rate and
// quality read them) before the first scene, then what the SDK activated last
// time, then a fetch. Every failure is quiet and leaves the app on what it
// last knew, else the compiled defaults. Anywhere but an Android or iPhone
// player there is no Remote Config and the defaults stand.
using System.Collections.Generic;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading;
using UnityEngine.Scripting;
#elif UNITY_IOS && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

namespace Carrom.Game.Services
{
    public static class ClientConfigLoader
    {
        const string CacheKey = "client_config";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void LoadCache()
        {
            string raw = PlayerPrefs.GetString(CacheKey, "");
            if (!string.IsNullOrEmpty(raw)) ClientConfig.Adopt(ClientConfig.FromJson(raw));
        }

        // Once per process, not per scene load: tests load the scene over and over. After the
        // first frame: starting the SDK is JNI work on this thread, and the cached settings
        // adopted above are all the first frames need.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FetchAtStart()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AfterFirstFrame.Run("Remote Config", () => AndroidRemoteConfig.Start(Adopt));
#elif UNITY_IOS && !UNITY_EDITOR
            AfterFirstFrame.Run("Remote Config", () => IosRemoteConfig.Start(Adopt));
#endif
        }

        /// <summary>The JSON object of published values, as the bridge hands it over.</summary>
        public static void Adopt(string values)
        {
            var refused = new List<string>();
            ClientConfig.Adopt(ClientConfig.FromJson(values, refused));
            if (refused.Count > 0) Debug.LogWarning("[carrom] Remote Config values refused, defaults kept: " + string.Join(", ", refused));
            PlayerPrefs.SetString(CacheKey, values);
            PlayerPrefs.Save();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        static class AndroidRemoteConfig
        {
            const string BridgeClass = "in.vickyapp.carromguys.remoteconfig.RemoteConfigBridge";

            public static void Start(Action<string> adopt)
            {
                // A development build fetches at every launch, so a console change can be
                // tried at once; a release asks at most hourly, well inside Remote Config's
                // quotas.
                long minimumIntervalSeconds = Debug.isDebugBuild ? 0 : 3600;
                try
                {
                    using var bridge = new AndroidJavaClass(BridgeClass);
                    bridge.CallStatic("start", minimumIntervalSeconds, new Callback(SynchronizationContext.Current, adopt));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[carrom] Remote Config bridge missing: " + e.Message);
                    // What an R8-stripped Java class looks like from here (it happened to voice once).
                    Crash.Report(e, "bridge.remote_config");
                }
            }

            /// <summary>
            /// RemoteConfigBridge.Callback, called on Android's main thread, which is not
            /// Unity's: each answer is posted to the context Start ran on.
            /// </summary>
            [Preserve]
            sealed class Callback : AndroidJavaProxy
            {
                readonly SynchronizationContext _context;
                readonly Action<string> _adopt;

                public Callback(SynchronizationContext context, Action<string> adopt) : base(BridgeClass + "$Callback")
                {
                    _context = context;
                    _adopt = adopt;
                }

                // Dispatched here rather than left to AndroidJavaProxy's reflection, which never
                // matches a call with a null in it, and every answer has one.
                public override AndroidJavaObject Invoke(string methodName, object[] args)
                {
                    if (methodName != "onValues" || args == null || args.Length != 2) return base.Invoke(methodName, args);
                    if (args[0] is string values)
                    {
                        if (_context != null) _context.Post(_ => _adopt(values), null);
                        else _adopt(values);
                    }
                    else Debug.Log("[carrom] Remote Config: " + (args[1] as string));
                    return null;
                }
            }
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        /// <summary>
        /// Remote Config through CarromFirebase.mm. The plugin answers as RemoteConfigBridge does on
        /// Android (what the last fetch activated, then a fetch), and this side reads the answers
        /// once a frame on the main thread, as it does Sign in with Apple's: nothing calls back
        /// into managed code.
        /// </summary>
        static class IosRemoteConfig
        {
            [DllImport("__Internal")] static extern int CarromRemoteConfigStart(double minimumFetchIntervalSeconds);
            [DllImport("__Internal")] static extern string CarromRemoteConfigTake();

            /// <summary>How long it reads answers for; Firebase gives a fetch up well before.</summary>
            const float PatienceSeconds = 120;

            public static void Start(Action<string> adopt)
            {
                // As on Android: every launch in a development build, at most hourly in a release.
                double minimumIntervalSeconds = Debug.isDebugBuild ? 0 : 3600;
                int started;
                try
                {
                    started = CarromRemoteConfigStart(minimumIntervalSeconds);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[carrom] Remote Config plugin missing: " + e.Message);
                    Crash.Report(e, "bridge.remote_config");
                    return;
                }
                if (started != 1)
                {
                    Debug.Log("[carrom] Remote Config: Firebase is not in this build");
                    return;
                }
                Read(adopt).Forget("remote_config.ios");
            }

            static async Awaitable Read(Action<string> adopt)
            {
                float until = Time.realtimeSinceStartup + PatienceSeconds;
                int answers = 0;
                while (answers < 2 && Time.realtimeSinceStartup < until)
                {
                    await Awaitable.NextFrameAsync();
                    string answer;
                    while ((answer = CarromRemoteConfigTake()) != null)
                    {
                        answers++;
                        if (answer.StartsWith("v\t", StringComparison.Ordinal)) adopt(answer.Substring(2));
                        else Debug.Log("[carrom] Remote Config: " + (answer.Length > 2 ? answer.Substring(2) : answer));
                    }
                }
            }
        }
#endif
    }
}
