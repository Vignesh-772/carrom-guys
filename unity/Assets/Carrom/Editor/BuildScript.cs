// Command-line builds. Everything a release depends on is set here from
// arguments and environment, not left to whatever the editor last had
// selected, so a CI build and a laptop build are the same build.
//
//   Unity -batchmode -quit -projectPath unity -executeMethod Carrom.Editor.BuildScript.AndroidDev \
//         -output ../build/carrom-dev.apk
//   Unity -batchmode -quit -projectPath unity -executeMethod Carrom.Editor.BuildScript.AndroidRelease \
//         -versionCode 7 -versionName 0.1.0 -output ../build/carrom.aab
//
// Release signing comes from CARROM_KEYSTORE, CARROM_KEYSTORE_PASS,
// CARROM_KEY_ALIAS and CARROM_KEY_PASS. A release build without them fails
// rather than quietly producing a debug-signed bundle Play would reject.
//
// What a launch needs is set here too, so no build can lose it: the launch
// colour behind Android's splash (LoadingScreen.Colour), the Vulkan filter
// that keeps risky phones on GLES3 (VulkanFilters), game data compressed
// with LZ4HC, which loads faster than the default ZIP, and no stack traces
// on a release build's ordinary log lines.
using System;
using System.IO;
using System.Linq;
using Carrom.Game.UI;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using DebugSymbolFormat = Unity.Android.Types.DebugSymbolFormat;
using DebugSymbolLevel = Unity.Android.Types.DebugSymbolLevel;

namespace Carrom.Editor
{
    public static class BuildScript
    {
        public const string ApplicationId = "in.vickyapp.carromguys";

        [MenuItem("Carrom/Build Android dev APK")]
        public static void AndroidDev()
        {
            Configure(development: true);
            EditorUserBuildSettings.buildAppBundle = false;
            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.Android.minifyRelease = false;
            UserBuildSettings.DebugSymbols.level = DebugSymbolLevel.None;
            Build(Arg("-output") ?? "../build/carrom-dev.apk", BuildOptions.Development);
        }

        public static void AndroidRelease()
        {
            Configure(development: false);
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
            Build(Arg("-output") ?? "../build/carrom.aab", BuildOptions.None);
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

        static void Build(string output, BuildOptions options)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) throw new InvalidOperationException("No scenes in the build settings");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".");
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
                    target = BuildTarget.Android,
                    options = Compressed(options),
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

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
