// The AdMob app id goes into an Android build here, from the build itself:
// -admobAppId on the command line, else CARROM_ADMOB_APP_ID in the environment.
// A development build given none carries Google's sample id (test ads). A
// release given none carries the owner's (AdMobIds.OwnerAppIdAndroid); given an
// empty one (CARROM_ADMOB_APP_ID=), it is built without the ads SDK at all,
// because the SDK crashes the app at launch when the manifest has no id. A
// release refuses Google's sample. Ads.androidlib/build.gradle reads the
// Gradle property written here and leaves itself empty when it is blank.
//
// Every Android build passes through here, the build menu's included, so a
// build that skipped BuildScript still cannot ship Google's sample id.
//
// The iPhone's id is settled here too, by the same rules with its own
// environment variable (CARROM_ADMOB_APP_ID_IOS; -admobAppId still names the id
// of whichever build it is given to): Google's iOS sample in a development
// build, the owner's iOS app id in a release given none, no ads SDK at all
// given an empty one. IosBuild's Xcode post-process writes it into Info.plist
// and adds the ads SDK's Swift packages only when there is one.
using System;
using System.IO;
using System.Linq;
using Carrom.Game.Services.Online;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Carrom.Editor
{
    public sealed class AdMobBuild : IPreprocessBuildWithReport, IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 0;

        /// <summary>The id the build in progress carries ("" for none), settled before the build starts.</summary>
        static string _appId;

        /// <summary>The same for an iOS build, until its Xcode post-process takes it.</summary>
        static string _iosAppId;

        /// <summary>The app id this build was given, or null.</summary>
        public static string Given() => Given(AdPlatform.Android);

        /// <summary>The app id a build for this platform was given, or null.</summary>
        public static string Given(AdPlatform platform) =>
            BuildScript.Arg(AdMobIds.BuildArgument)
            ?? Environment.GetEnvironmentVariable(platform == AdPlatform.Ios ? AdMobIds.BuildEnvironmentIos : AdMobIds.BuildEnvironment);

        /// <summary>The id an Android build carries; throws when the one given must not be built.</summary>
        public static string Resolve(bool development) => Resolve(AdPlatform.Android, development);

        /// <summary>The id a build for this platform carries ("" for none); throws when the one given must not be built.</summary>
        public static string Resolve(AdPlatform platform, bool development)
        {
            string id = AdMobIds.ForBuild(platform, development, Given(platform) ?? (development ? null : AdMobIds.OwnerAppId(platform)), out string error);
            if (error != null) throw new BuildFailedException("AdMob: " + error);
            return id;
        }

        /// <summary>
        /// The id the iOS export in progress carries, for IosBuild's post-process: the one settled
        /// before the build, or, for an export that skipped that step, settled the same way now.
        /// </summary>
        public static string TakeIosAppId()
        {
            string id = _iosAppId ?? Resolve(AdPlatform.Ios, EditorUserBuildSettings.development);
            _iosAppId = null;
            return id;
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            var target = report.summary.platform;
            if (target != BuildTarget.Android && target != BuildTarget.iOS) return;
            var platform = target == BuildTarget.iOS ? AdPlatform.Ios : AdPlatform.Android;
            bool development = (report.summary.options & BuildOptions.Development) != 0;
            string id = Resolve(platform, development);
            if (platform == AdPlatform.Ios) _iosAppId = id;
            else _appId = id;
            string variable = platform == AdPlatform.Ios ? AdMobIds.BuildEnvironmentIos : AdMobIds.BuildEnvironment;
            if (id.Length == 0)
                Debug.LogWarning($"[carrom-build] no {platform} AdMob app id ({variable}): this build has no ads SDK and offers no ads");
            else
                Debug.Log($"[carrom-build] {platform} AdMob app id {id}" + (AdMobIds.IsSample(id) ? " (Google's sample: test ads only)" : ""));
        }

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // An export that skipped the preprocess step settles the id the same way.
            string id = _appId ?? Resolve(EditorUserBuildSettings.development);
            // path is unityLibrary; the root project's gradle.properties is read by every module.
            string file = Path.Combine(Path.GetFullPath(Path.Combine(path, "..")), "gradle.properties");
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new System.Collections.Generic.List<string>();
            lines.RemoveAll(l => l.TrimStart().StartsWith(AdMobIds.GradleProperty + "=", StringComparison.Ordinal));
            lines.Add(AdMobIds.GradleProperty + "=" + id);
            File.WriteAllLines(file, lines);
            _appId = null;
        }
    }
}
