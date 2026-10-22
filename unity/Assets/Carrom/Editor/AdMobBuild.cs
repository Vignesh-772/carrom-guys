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

        /// <summary>The app id this build was given, or null.</summary>
        public static string Given() =>
            BuildScript.Arg(AdMobIds.BuildArgument) ?? Environment.GetEnvironmentVariable(AdMobIds.BuildEnvironment);

        /// <summary>The id an Android build carries; throws when the one given must not be built.</summary>
        public static string Resolve(bool development)
        {
            string id = AdMobIds.ForBuild(development, Given() ?? (development ? null : AdMobIds.OwnerAppIdAndroid), out string error);
            if (error != null) throw new BuildFailedException("AdMob: " + error);
            return id;
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android) return;
            bool development = (report.summary.options & BuildOptions.Development) != 0;
            _appId = Resolve(development);
            if (_appId.Length == 0)
                Debug.LogWarning($"[carrom-build] no AdMob app id ({AdMobIds.BuildEnvironment}): this build has no ads SDK and offers no ads");
            else
                Debug.Log($"[carrom-build] AdMob app id {_appId}" + (AdMobIds.IsSample(_appId) ? " (Google's sample: test ads only)" : ""));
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
