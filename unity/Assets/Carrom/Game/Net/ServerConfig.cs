// Where the server is, and who this build says it is. The server's version
// gate reads Platform and Build on every request and on the socket, so both
// must be right: a wrong Build decides whether this client is "too old", and a
// wrong Platform compares it against the other store's floor.
//
// Build is read from the installed package, not compiled in: Play builds get
// their version code at build time (tool/unity.sh aab CODE) and App Store
// builds their CFBundleVersion (tool/unity.sh ios BUILD), so a constant would
// say 1 for every release and the server could never gate one. On iOS it is
// read through Plugins/iOS/CarromNative.mm: Application.version is the
// marketing version (CFBundleShortVersionString), not the build.
using System;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public static class ServerConfig
    {
        public const string ProductionHost = "https://api.vickyapp.in";
        public const string EditorHost = "http://localhost:8080";
        public const string AppPrefix = "/carrom/v1";

        /// <summary>
        /// The build number where the platform has none to read: the editor, the
        /// compile harness, and a phone whose package manager would not answer.
        /// </summary>
        public const int BuildNumber = 1;

        static int _build;

        /// <summary>
        /// This build's number, compared against the server's <c>min_supported_build</c>:
        /// on Android the installed APK's versionCode (what Play shows as the version
        /// code), on iOS the app's CFBundleVersion, read once and kept; elsewhere
        /// <see cref="BuildNumber"/>.
        /// </summary>
        public static int Build
        {
            get
            {
                if (_build == 0) _build = ReadBuild();
                return _build;
            }
        }

        static int ReadBuild()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return BuildFromBundleVersion(IosNative.BundleVersion());
#else
            return BuildFromVersionCode(ReadVersionCode());
#endif
        }

        /// <summary>
        /// The build number for an iOS CFBundleVersion: the plain positive integer the build
        /// script writes. Anything else ("1.0.3", empty, unreadable) reads as <see cref="BuildNumber"/>.
        /// </summary>
        public static int BuildFromBundleVersion(string bundleVersion) =>
            int.TryParse(bundleVersion?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) && n >= 1
                ? n
                : BuildNumber;

        // Read on the main thread before anything asks: JNI needs an attached thread,
        // and the socket builds its URL wherever its loop runs.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ReadAtStart() => Debug.Log($"[carrom] build {Build} on {Platform}");

        /// <summary>
        /// The build number for a package's long version code: its low 32 bits are the
        /// versionCode (the high ones are versionCodeMajor, which Play never sets for us).
        /// Anything that is not a positive versionCode reads as <see cref="BuildNumber"/>.
        /// </summary>
        public static int BuildFromVersionCode(long longVersionCode)
        {
            long code = longVersionCode & 0xFFFFFFFFL;
            return code >= 1 && code <= int.MaxValue ? (int)code : BuildNumber;
        }

        /// <summary>PackageManager's version code for this app; 0 when there is none to read.</summary>
        static long ReadVersionCode()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var packages = activity.Call<AndroidJavaObject>("getPackageManager");
                using var info = packages.Call<AndroidJavaObject>("getPackageInfo", activity.Call<string>("getPackageName"), 0);
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                // getLongVersionCode arrived in API 28; below it (minSdk is 26) only the int field exists.
                return version.GetStatic<int>("SDK_INT") >= 28 ? info.Call<long>("getLongVersionCode") : info.Get<int>("versionCode");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[carrom] could not read the version code, saying build {BuildNumber}: {e.Message}");
                // The server's update gate reads this number; a wrong one lets an old build in.
                Crash.Report(e, "server_config.version_code");
            }
#endif
            return 0;
        }

        /// <summary>"android", "ios" or "editor". The server gates only the first two.</summary>
        public static string Platform
        {
            get
            {
#if UNITY_EDITOR
                return "editor";
#else
                return Application.platform switch
                {
                    RuntimePlatform.Android => "android",
                    RuntimePlatform.IPhonePlayer => "ios",
                    _ => "editor",
                };
#endif
            }
        }

        /// <summary>Scheme and host, no trailing slash: Settings.ServerOverride, else the build's default.</summary>
        public static string Host
        {
            get
            {
                string over = Settings.ServerOverride?.Trim();
                if (!string.IsNullOrEmpty(over))
                {
                    over = over.TrimEnd('/');
                    // Tolerate an override pasted with the app prefix already on it.
                    if (over.EndsWith(AppPrefix, StringComparison.OrdinalIgnoreCase))
                        over = over.Substring(0, over.Length - AppPrefix.Length);
                    if (!over.Contains("://")) over = "http://" + over;
                    return over;
                }
#if UNITY_EDITOR
                return EditorHost;
#else
                return ProductionHost;
#endif
            }
        }

        /// <summary>The REST root, e.g. <c>https://api.vickyapp.in/carrom/v1</c>.</summary>
        public static string ApiRoot => Host + AppPrefix;

        /// <summary>The socket root: the API root with ws:// or wss://.</summary>
        public static string WsRoot => ToWs(ApiRoot);

        /// <summary>
        /// The full socket URL for an access token. It names the rules version too: everything
        /// the connection does (queues, rooms, matches) is played on that version's core, and a
        /// server that does not play it closes with 4006 (docs/api.md, Rules versions). And the
        /// features, so a tournament room's messages reach this socket.
        /// </summary>
        public static string SocketUrl(string accessToken) =>
            $"{WsRoot}/ws?token={Uri.EscapeDataString(accessToken ?? "")}" +
            $"&platform={Uri.EscapeDataString(Platform)}&build={Build}&features={Uri.EscapeDataString(Features)}&rules={RulesVersions.Mine}";

        /// <summary>
        /// What this build can show beyond what every build understood, comma-separated: the
        /// socket's &amp;features= and REST's x-client-features. Not the rules version, which says
        /// how a shot plays: a server sends tournament messages only to a socket that names
        /// tournaments (docs/api.md, Tournament rooms).
        /// </summary>
        public static string Features => Carrom.Core.ClientFeature.Tournaments;

        public static string ToWs(string httpUrl)
        {
            if (httpUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "wss://" + httpUrl.Substring(8);
            if (httpUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return "ws://" + httpUrl.Substring(7);
            return httpUrl;
        }
    }
}
