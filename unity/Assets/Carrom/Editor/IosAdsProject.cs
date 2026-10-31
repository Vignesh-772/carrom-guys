// The Xcode edits that bring rewarded ads into an iPhone export (IosBuild's
// post-process calls them when the export carries an AdMob app id): the Google
// Mobile Ads and UMP SDKs as Swift packages linked into UnityFramework, where
// Plugins/iOS/CarromAds.mm compiles, and what that link needs besides. Also the
// Info.plist writer, which the ads' SKAdNetworkItems (a list of dictionaries)
// needed.
//
// No Unity plugin and no CocoaPods: Unity 6000.3's PBXProject writes Swift
// package references itself (AddRemotePackageReferenceAtVersion), and Xcode
// fetches the packages when it first opens or builds the project. Nothing large
// enters the repository.
//
// It uses nothing of the editor but the iOS module's Xcode API, so
// dotnet/Carrom.IosAds.Tests (CARROM_XCODE) runs it on Unity's own trampoline
// project without Unity, as well as the editor on the iOS target (UNITY_IOS).
#if UNITY_IOS || CARROM_XCODE
using System.Collections.Generic;
using UnityEditor.iOS.Xcode;

namespace Carrom.Editor
{
    public static class IosAdsProject
    {
        public const string LibrarySearchPaths = "LIBRARY_SEARCH_PATHS";
        public const string RunpathSearchPaths = "LD_RUNPATH_SEARCH_PATHS";
        public const string PreprocessorDefinitions = "GCC_PREPROCESSOR_DEFINITIONS";

        /// <summary>
        /// Adds the ads SDKs (IosBuild.AdsPackages, exact versions) to <paramref name="frameworkTarget"/>
        /// (UnityFramework), with the frameworks and Swift library paths their static archives need.
        /// Unity's API adds a second package reference when asked twice, so a package already in the
        /// project (an export appended to an earlier one) is left as it is.
        /// </summary>
        public static void AddAdsSdks(PBXProject project, string frameworkTarget)
        {
            string before = project.WriteToString();
            foreach (var sdk in IosBuild.AdsPackages)
            {
                if (before.Contains("repositoryURL = \"" + sdk.Url + "\"")) continue;
                string package = project.AddRemotePackageReferenceAtVersion(sdk.Url, sdk.Version);
                project.AddRemotePackageFrameworkToProject(frameworkTarget, sdk.Product, package, false);
            }
            foreach (var name in IosBuild.AdsFrameworks) project.AddFrameworkToProject(frameworkTarget, name + ".framework", false);
            foreach (var path in IosBuild.SwiftLibrarySearchPaths) project.AddBuildProperty(frameworkTarget, LibrarySearchPaths, path);
            project.AddBuildProperty(frameworkTarget, RunpathSearchPaths, IosBuild.SwiftRunPath);
            // UnityFramework states no definitions of its own: a target-level one without
            // $(inherited) would hide any the project level states.
            project.AddBuildProperty(frameworkTarget, PreprocessorDefinitions, "$(inherited)");
            project.AddBuildProperty(frameworkTarget, PreprocessorDefinitions, IosBuild.AdsDefine);
        }

        /// <summary>A project file's text with the ads SDKs added to its UnityFramework target.</summary>
        public static string WithAdsSdks(string pbxproj)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            AddAdsSdks(project, project.GetUnityFrameworkTargetGuid());
            return project.WriteToString();
        }

        /// <summary>The ids of a project file's UnityFramework and app targets.</summary>
        public static (string Framework, string App) Targets(string pbxproj)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            return (project.GetUnityFrameworkTargetGuid(), project.GetUnityMainTargetGuid());
        }

        /// <summary>Whether UnityFramework links this system framework ("JavaScriptCore.framework").</summary>
        public static bool FrameworkLinks(string pbxproj, string framework)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            return project.ContainsFramework(project.GetUnityFrameworkTargetGuid(), framework);
        }

        /// <summary>A UnityFramework build setting as the project states it (any configuration).</summary>
        public static string FrameworkSetting(string pbxproj, string name)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            return project.GetBuildPropertyForAnyConfig(project.GetUnityFrameworkTargetGuid(), name);
        }

        /// <summary>
        /// Writes Info.plist entries (IosBuild.InfoPlistFor) into <paramref name="root"/>: strings,
        /// booleans, string lists, and lists of string dictionaries. A list replaces what was there.
        /// </summary>
        public static void SetEntries(PlistElementDict root, IReadOnlyDictionary<string, object> entries)
        {
            foreach (var entry in entries)
            {
                switch (entry.Value)
                {
                    case string s:
                        root.SetString(entry.Key, s);
                        break;
                    case bool b:
                        root.SetBoolean(entry.Key, b);
                        break;
                    case string[] list:
                        var strings = root.CreateArray(entry.Key);
                        foreach (var item in list) strings.AddString(item);
                        break;
                    case IReadOnlyDictionary<string, string>[] dicts:
                        var array = root.CreateArray(entry.Key);
                        foreach (var d in dicts)
                        {
                            var dict = array.AddDict();
                            foreach (var pair in d) dict.SetString(pair.Key, pair.Value);
                        }
                        break;
                    default:
                        throw new System.ArgumentException($"Info.plist entry {entry.Key}: no way to write a {entry.Value?.GetType().Name ?? "null"}");
                }
            }
        }

        /// <summary>An Info.plist's text with <paramref name="entries"/> written into it.</summary>
        public static string InfoPlistWith(string plist, IReadOnlyDictionary<string, object> entries)
        {
            var document = new PlistDocument();
            document.ReadFromString(plist);
            SetEntries(document.root, entries);
            return document.WriteToString();
        }
    }
}
#endif
