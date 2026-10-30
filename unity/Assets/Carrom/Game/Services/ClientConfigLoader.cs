// Keeps ClientConfig.Current up to date from Firebase Remote Config, through
// Assets/Plugins/Android/RemoteConfig.androidlib: the settings the app last
// adopted (kept in PlayerPrefs, so even App.Awake's frame rate and quality
// read them) before the first scene, then what the SDK activated last time,
// then a fetch. Every failure is quiet and leaves the app on what it last
// knew, else the compiled defaults. Anywhere but an Android player there is no
// Remote Config and the defaults stand.
using System.Collections.Generic;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading;
using UnityEngine.Scripting;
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
    }
}
