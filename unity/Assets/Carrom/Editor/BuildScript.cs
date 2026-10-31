// Command-line builds. Everything a release depends on is set here from
// arguments and environment, not left to whatever the editor last had
// selected, so a CI build and a laptop build are the same build.
//
//   Unity -batchmode -quit -projectPath unity -executeMethod Carrom.Editor.BuildScript.AndroidDev \
//         -output ../build/carrom-dev.apk
//   Unity -batchmode -quit -projectPath unity -executeMethod Carrom.Editor.BuildScript.AndroidRelease \
//         -versionCode 7 -versionName 0.1.0 -output ../build/carrom.aab
//   Unity -batchmode -quit -buildTarget iOS -projectPath unity -executeMethod Carrom.Editor.BuildScript.IOSRelease \
//         -buildNumber 7 -versionName 0.1.0 -output ../build/ios
//
// Release signing comes from CARROM_KEYSTORE, CARROM_KEYSTORE_PASS,
// CARROM_KEY_ALIAS and CARROM_KEY_PASS. A release build without them fails
// rather than quietly producing a debug-signed bundle Play would reject.
//
// iOS builds export an Xcode project, which xcodebuild archives, signs and
// uploads (tool/unity.sh ios-upload, docs/ios-release.md). Signing is Xcode's
// automatic signing for the team in CARROM_APPLE_TEAM_ID; a release without
// it fails. They start the editor on the iOS target (-buildTarget iOS): the
// Xcode post-process (IosBuild) compiles only there, and switching targets
// inside the run comes too late for it.
//
// Every build sets the app icon from Assets/Carrom/Icons (painted from the
// game's art by dotnet/Carrom.ArtPreview, "icon").
//
// The AdMob app id comes from -admobAppId or CARROM_ADMOB_APP_ID, and for an
// iPhone build CARROM_ADMOB_APP_ID_IOS (AdMobBuild). A release without one
// carries the owner's (each platform its own app's); an empty one builds with
// no ads; one with Google's sample id, or the other platform's, fails.
//
// What a launch needs is set here too, so no build can lose it: the launch
// colour behind Android's splash (LoadingScreen.Colour; the iOS launch screen's
// is in ProjectSettings), the Vulkan filter that keeps risky phones on GLES3
// (VulkanFilters), Android game data compressed with LZ4HC, which loads faster
// than the default ZIP, and no stack traces on a release build's ordinary log
// lines.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Carrom.Game.UI;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using DebugSymbolFormat = Unity.Android.Types.DebugSymbolFormat;
using DebugSymbolLevel = Unity.Android.Types.DebugSymbolLevel;

namespace Carrom.Editor
{
    public static class BuildScript
    {
        public const string ApplicationId = "in.vickyapp.carromguys";

        public const string IconPath = "Assets/Carrom/Icons/icon-1024.png";
        public const string IconBackgroundPath = "Assets/Carrom/Icons/icon-background-1024.png";
        public const string IconForegroundPath = "Assets/Carrom/Icons/icon-foreground-1024.png";

        [MenuItem("Carrom/Build Android dev APK")]
        public static void AndroidDev()
        {
            Configure(development: true);
            EditorUserBuildSettings.buildAppBundle = false;
            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.Android.minifyRelease = false;
            UserBuildSettings.DebugSymbols.level = DebugSymbolLevel.None;
            // Not minified, so no mapping to file: the library's default Crashlytics id will do.
            CrashlyticsBuildId.Pending = null;
            Build(Arg("-output") ?? "../build/carrom-dev.apk", BuildOptions.Development);
        }

        public static void AndroidRelease()
        {
            Configure(development: false);
            // Refused before the long build, as missing signing is.
            AdMobBuild.Resolve(development: false);
            var code = Arg("-versionCode") ?? throw new ArgumentException("-versionCode is required for a release");
            PlayerSettings.Android.bundleVersionCode = int.Parse(code);
            PlayerSettings.bundleVersion = Arg("-versionName") ?? PlayerSettings.bundleVersion;
            EditorUserBuildSettings.buildAppBundle = true;
            // Play's crash and ANR reports are unreadable without these. R8 writes its
            // mapping into the bundle, and the IL2CPP symbol table rides along too;
            // Play strips both from what players download.
            PlayerSettings.Android.minifyRelease = true;
            UserBuildSettings.DebugSymbols.level = DebugSymbolLevel.SymbolTable;
            UserBuildSettings.DebugSymbols.format = DebugSymbolFormat.IncludeInBundle;
            Sign();
            string output = Arg("-output") ?? "../build/carrom.aab";
            // Crashlytics files this build's R8 mapping under its own id; the same id goes
            // next to the bundle for tool/crashlytics_upload.sh.
            CrashlyticsBuildId.Pending = Guid.NewGuid().ToString("N");
            string idFile = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".", "crashlytics-build-id.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(idFile) ?? ".");
            File.WriteAllText(idFile, CrashlyticsBuildId.Xml(CrashlyticsBuildId.Pending));
            Debug.Log($"[carrom-build] Crashlytics build id {CrashlyticsBuildId.Pending} ({idFile})");
            try
            {
                Build(output, BuildOptions.None);
            }
            finally
            {
                CrashlyticsBuildId.Pending = null;
            }
        }

        static void Configure(bool development)
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            PlayerSettings.productName = "Carrom Guys";
            PlayerSettings.companyName = "vickyapp";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, ApplicationId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7;
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)26;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)36;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.SplashScreen.show = false;
            // Android's static splash and its Android 12 splash take this colour; the loading
            // view that follows them is the same, so the hand-over shows nothing.
            PlayerSettings.SplashScreen.backgroundColor = LoadingScreen.Colour;
            VulkanFilters.Apply();
            PlayerSettings.Android.forceInternetPermission = true;
            // Dev builds talk to a laptop server over plain HTTP (http://10.0.2.2:8080
            // from the emulator); release builds only ever use HTTPS.
            PlayerSettings.insecureHttpOption = development ? InsecureHttpOption.DevelopmentOnly : InsecureHttpOption.NotAllowed;
            EditorUserBuildSettings.development = development;
            SetIcons(NamedBuildTarget.Android);
        }

        static void Sign()
        {
            string store = Environment.GetEnvironmentVariable("CARROM_KEYSTORE");
            if (string.IsNullOrEmpty(store) || !File.Exists(store))
                throw new InvalidOperationException("Release builds must be signed: set CARROM_KEYSTORE (and its passwords).");
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = store;
            PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("CARROM_KEYSTORE_PASS");
            PlayerSettings.Android.keyaliasName = Environment.GetEnvironmentVariable("CARROM_KEY_ALIAS");
            PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("CARROM_KEY_PASS");
        }

        static void Build(string output, BuildOptions options, BuildTarget target = BuildTarget.Android)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) throw new InvalidOperationException("No scenes in the build settings");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".");
            // An Xcode export starts clean, so nothing from the last one (or a hand edit) rides along.
            if (target == BuildTarget.iOS && Directory.Exists(Path.Combine(output, "Unity-iPhone.xcodeproj"))) Directory.Delete(output, true);
            // Set for this build only: the editor's console reads the same setting.
            var quiet = QuietLogs(options);
            var kept = quiet.Select(PlayerSettings.GetStackTraceLogType).ToArray();
            BuildReport report;
            try
            {
                foreach (var type in quiet) PlayerSettings.SetStackTraceLogType(type, StackTraceLogType.None);
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = output,
                    target = target,
                    // Android's default is ZIP, its slowest to load; an Xcode export keeps Unity's own.
                    options = target == BuildTarget.Android ? Compressed(options) : options,
                });
            }
            finally
            {
                for (int i = 0; i < quiet.Length; i++) PlayerSettings.SetStackTraceLogType(quiet[i], kept[i]);
            }
            var summary = report.summary;
            Debug.Log($"[carrom-build] {summary.result}: {output} ({summary.totalSize / (1024 * 1024)} MB, {summary.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>
        /// An Xcode project for a phone, or with -iosSdk simulator for the Simulator (which needs
        /// no signing). -buildNumber defaults to 1.
        /// </summary>
        [MenuItem("Carrom/Export iOS dev Xcode project")]
        public static void IOSDev()
        {
            ConfigureIos(development: true, Arg("-buildNumber") ?? "1");
            bool simulator = Arg("-iosSdk") == "simulator";
            PlayerSettings.iOS.sdkVersion = simulator ? iOSSdkVersion.SimulatorSDK : iOSSdkVersion.DeviceSDK;
            // LiveKit ships its Simulator library for Apple silicon only (IosBuild links it in).
            if (simulator) PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
            Build(Arg("-output") ?? "../build/ios-dev", BuildOptions.Development, BuildTarget.iOS);
        }

        /// <summary>The App Store's Xcode project: -buildNumber (CFBundleVersion, the server's build gate) is required.</summary>
        public static void IOSRelease()
        {
            ConfigureIos(development: false, Arg("-buildNumber") ?? throw new ArgumentException("-buildNumber is required for a release"));
            // Refused before the long export, as missing signing is.
            AdMobBuild.Resolve(Carrom.Game.Services.Online.AdPlatform.Ios, development: false);
            PlayerSettings.bundleVersion = Arg("-versionName") ?? PlayerSettings.bundleVersion;
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            Build(Arg("-output") ?? "../build/ios", BuildOptions.None, BuildTarget.iOS);
        }

        static void ConfigureIos(bool development, string buildNumber)
        {
            if (!IosBuild.PostProcessCompiled)
                throw new InvalidOperationException("Start Unity with -buildTarget iOS (tool/unity.sh ios): the Xcode post-process compiles only for the iOS target.");
            // CFBundleVersion is what the server's version gate reads (ServerConfig.Build): a whole number, rising.
            if (!int.TryParse(buildNumber, NumberStyles.None, CultureInfo.InvariantCulture, out int build) || build < 1)
                throw new ArgumentException($"-buildNumber must be a positive whole number, not '{buildNumber}'");
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.iOS, BuildTarget.iOS);
            PlayerSettings.productName = "Carrom Guys";
            PlayerSettings.companyName = "vickyapp";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, ApplicationId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(NamedBuildTarget.iOS, 1); // ARM64
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.iOS, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.iOS, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.iOS.buildNumber = build.ToString(CultureInfo.InvariantCulture);
            // iPhone only for v1 (owner): no iPad screenshots, and the layout is phone-shaped.
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneOnly;
            PlayerSettings.iOS.targetOSVersionString = IosBuild.MinimumIos;
            PlayerSettings.iOS.requiresFullScreen = true;
            // Aiming is a drag that may start at the screen's edge: the first swipe there is the
            // game's, a second one opens Notification Centre or goes home.
            PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.TopEdge | UnityEngine.iOS.SystemGestureDeferMode.BottomEdge;
            PlayerSettings.iOS.microphoneUsageDescription = IosBuild.MicrophoneUsage;
            PlayerSettings.iOS.cameraUsageDescription = IosBuild.CameraUsage;
            PlayerSettings.statusBarHidden = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.SplashScreen.show = false;
            // Dev builds may talk to a laptop server over plain HTTP; release builds only use HTTPS (no ATS exceptions).
            PlayerSettings.insecureHttpOption = development ? InsecureHttpOption.DevelopmentOnly : InsecureHttpOption.NotAllowed;
            EditorUserBuildSettings.development = development;
            // Xcode signs, automatically, for the owner's team: nothing secret is in the project.
            string team = Environment.GetEnvironmentVariable("CARROM_APPLE_TEAM_ID");
            PlayerSettings.iOS.appleEnableAutomaticSigning = true;
            if (!string.IsNullOrEmpty(team)) PlayerSettings.iOS.appleDeveloperTeamID = team;
            else if (!development) throw new InvalidOperationException("Release builds must be signed: set CARROM_APPLE_TEAM_ID (developer.apple.com, Membership details).");
            SetIcons(NamedBuildTarget.iOS);
        }

        /// <summary>
        /// The painted icon on every icon slot of the platform, and as the default icon: Unity
        /// scales the 1024 px image to each size. Android's adaptive slots take their two layers
        /// (background, then foreground).
        /// </summary>
        static void SetIcons(NamedBuildTarget target)
        {
            var icon = LoadIcon(IconPath);
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(target))
            {
                var slots = PlayerSettings.GetPlatformIcons(target, kind);
                foreach (var slot in slots)
                {
                    if (slot.maxLayerCount >= 2) slot.SetTextures(LoadIcon(IconBackgroundPath), LoadIcon(IconForegroundPath));
                    else slot.SetTexture(icon);
                }
                PlayerSettings.SetPlatformIcons(target, kind, slots);
            }
        }

        static Texture2D LoadIcon(string path) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new FileNotFoundException("The app icon is missing; paint it with: dotnet run --project dotnet/Carrom.ArtPreview -c Release -- icon", path);

        /// <summary>
        /// Game data compressed with LZ4HC (LZ4 for development builds, which build faster):
        /// Unity's default for Android is ZIP, the slowest of its options to load. The bundle
        /// keeps data.unity3d uncompressed itself, so this is what a phone reads.
        /// </summary>
        public static BuildOptions Compressed(BuildOptions options)
        {
            options &= ~(BuildOptions.CompressWithLz4 | BuildOptions.CompressWithLz4HC);
            return options | ((options & BuildOptions.Development) != 0 ? BuildOptions.CompressWithLz4 : BuildOptions.CompressWithLz4HC);
        }

        /// <summary>
        /// The log types a build of <paramref name="options"/> records no stack trace for. A
        /// release walks no stack for ordinary lines and warnings: dozens at launch, each a
        /// stack walk on a slow phone's main thread. Errors and exceptions keep theirs, and
        /// development builds keep them all.
        /// </summary>
        public static LogType[] QuietLogs(BuildOptions options) =>
            (options & BuildOptions.Development) != 0 ? Array.Empty<LogType>() : new[] { LogType.Log, LogType.Warning };

        internal static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
