// The Xcode edits that bring Firebase into every iPhone export (IosBuild's
// post-process calls them): the Firebase SDKs as Swift packages linked into
// UnityFramework, where Plugins/iOS/CarromFirebase.mm compiles, with what that
// link needs, and GoogleService-Info.plist in the app target's resources, where
// FirebaseApp looks for it (the main bundle, which is the app's, not
// UnityFramework's).
//
// As with the ads (IosAdsProject): no Unity plugin and no CocoaPods; Xcode
// fetches the packages when it first opens or builds the project. It uses
// nothing of the editor but the iOS module's Xcode API, so
// dotnet/Carrom.IosAds.Tests (CARROM_XCODE) runs it on Unity's own trampoline
// project without Unity.
#if UNITY_IOS || CARROM_XCODE
using UnityEditor.iOS.Xcode;

namespace Carrom.Editor
{
    public static class IosFirebaseProject
    {
        /// <summary>
        /// Adds Firebase's products (IosBuild.FirebasePackages, one repository at one exact version)
        /// to <paramref name="frameworkTarget"/> (UnityFramework). Crashlytics and Remote Config
        /// contain Swift, which needs the same Swift library paths as the ads SDK; Unity's
        /// AddBuildProperty ignores a value already there, so an export with both states them once.
        /// A project that already references the repository (an export appended to an earlier one)
        /// keeps what it has, since Unity's API adds a second reference when asked twice.
        /// </summary>
        public static void AddFirebaseSdks(PBXProject project, string frameworkTarget)
        {
            if (!project.WriteToString().Contains("repositoryURL = \"" + IosBuild.FirebaseRepository + "\""))
            {
                string package = project.AddRemotePackageReferenceAtVersion(IosBuild.FirebaseRepository, IosBuild.FirebaseVersion);
                foreach (var sdk in IosBuild.FirebasePackages) project.AddRemotePackageFrameworkToProject(frameworkTarget, sdk.Product, package, false);
            }
            foreach (var path in IosBuild.SwiftLibrarySearchPaths) project.AddBuildProperty(frameworkTarget, IosAdsProject.LibrarySearchPaths, path);
            project.AddBuildProperty(frameworkTarget, IosAdsProject.RunpathSearchPaths, IosBuild.SwiftRunPath);
            // UnityFramework states no definitions of its own: a target-level one without
            // $(inherited) would hide any the project level states.
            project.AddBuildProperty(frameworkTarget, IosAdsProject.PreprocessorDefinitions, "$(inherited)");
            project.AddBuildProperty(frameworkTarget, IosAdsProject.PreprocessorDefinitions, IosBuild.FirebaseDefine);
        }

        /// <summary>
        /// Puts GoogleService-Info.plist (copied beside the project) into <paramref name="appTarget"/>'s
        /// resources, once.
        /// </summary>
        public static void AddGoogleServices(PBXProject project, string appTarget)
        {
            if (project.FindFileGuidByProjectPath(IosBuild.GoogleServicesName) != null) return;
            project.AddFileToBuild(appTarget, project.AddFile(IosBuild.GoogleServicesName, IosBuild.GoogleServicesName, PBXSourceTree.Source));
        }

        /// <summary>A project file's text with Firebase added, as the post-process adds it.</summary>
        public static string WithFirebase(string pbxproj)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            AddFirebaseSdks(project, project.GetUnityFrameworkTargetGuid());
            AddGoogleServices(project, project.GetUnityMainTargetGuid());
            return project.WriteToString();
        }

        /// <summary>
        /// Whether a target copies <paramref name="name"/> into a bundle: Xcode names the build file
        /// "… in Resources" only in a Copy Bundle Resources phase, and UnityFramework has no
        /// resources of its own in Unity's project.
        /// </summary>
        public static bool BundleResource(string pbxproj, string name)
        {
            var project = new PBXProject();
            project.ReadFromString(pbxproj);
            return project.FindFileGuidByProjectPath(name) != null && pbxproj.Contains("/* " + name + " in Resources */");
        }
    }
}
#endif
