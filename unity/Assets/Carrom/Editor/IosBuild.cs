// The Xcode project an iOS build exports, made ready for the App Store in one
// place. BuildScript sets the player settings; this edits what Unity writes:
//  - Info.plist: the microphone purpose string (room voice ships on iOS: iOS
//    kills an app that opens the mic without one), a camera one (LiveKit's
//    library links camera code, and App Store Connect asks every binary that
//    does), the export-compliance answer, full screen and portrait only;
//  - UnityFramework: -ObjC and the system frameworks LiveKit's static library
//    needs (its README). Without -ObjC the linker drops the Objective-C
//    categories WebRTC relies on, and voice dies on "unrecognized selector";
//  - the app's PrivacyInfo.xcprivacy: no tracking, the data the game collects
//    (keep it equal to the App Privacy label, docs/ios-release.md), and the
//    required-reason APIs its own code reaches. Unity's UnityFramework carries
//    the engine's own manifest (and covers LiveKit's stat/mach_absolute_time,
//    which link into it);
//  - Sign in with Apple (docs/adr/0008-account-linking.md): the app's one
//    capability, an entitlement on the app target, and AuthenticationServices
//    linked into UnityFramework, where Plugins/iOS/CarromNative.mm compiles.
//    Without the entitlement Apple's sheet fails at once (ASAuthorizationError
//    1000) on every phone.
// The data is plain C# so EditMode tests check it. The Xcode part needs the
// iOS module's API and compiles only for the iOS target (UNITY_IOS), which is
// why iOS builds start the editor with -buildTarget iOS (tool/unity.sh ios).
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
#if UNITY_IOS
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;
#endif

namespace Carrom.Editor
{
    public static class IosBuild
    {
        /// <summary>
        /// The oldest iOS the app installs on: 16, set by LiveKit 2.1.0. Its WebRTC objects say
        /// minos 14.0 (`otool -l liblivekit_ffi.a`), but its own C++ bridge was built for 26.5,
        /// and one file of it, objc_video_frame_buffer.o, imports `objc_release_x21`: ARC's
        /// register-specific release, which libobjc has only from iOS 16 (clang emits it only
        /// for a 16+ target). On iOS 15 dyld would refuse to load UnityFramework at launch.
        /// Check `nm -u` of the 26.5 members again before lowering this or updating LiveKit.
        /// Unity 6 itself needs 13.
        /// </summary>
        public const string MinimumIos = "16.0";

        public const string MicrophoneUsage = "Carrom Guys uses the microphone for voice chat in friends' rooms. Your microphone stays off until you turn it on.";
        public const string CameraUsage = "Carrom Guys never uses the camera. Its voice chat library contains camera code, which iOS asks every app to explain.";

        /// <summary>
        /// The export-compliance answer written into Info.plist, so App Store Connect stops asking
        /// on every upload. HTTPS/WSS go through iOS's own TLS; room voice adds WebRTC's standard
        /// DTLS-SRTP. Owner's call (docs/ios-release.md, Export compliance) — change it here only.
        /// </summary>
        public const bool UsesNonExemptEncryption = false;

        /// <summary>Linked into UnityFramework for LiveKit's static library (it also needs <see cref="LinkerFlag"/>).</summary>
        public static readonly string[] Frameworks =
        {
            "AVFoundation", "AudioToolbox", "CoreMedia", "CoreVideo", "VideoToolbox", "Metal", "MetalKit", "Network", "Security", "QuartzCore",
        };

        public const string LinkerFlag = "-ObjC";

        /// <summary>Linked into UnityFramework for the game's own plugin (CarromNative.mm): Sign in with Apple.</summary>
        public static readonly string[] PluginFrameworks = { "AuthenticationServices" };

        /// <summary>The Sign in with Apple entitlement and its value, as Xcode's capability writes them.</summary>
        public const string SignInWithAppleEntitlement = "com.apple.developer.applesignin";
        public static readonly string[] SignInWithAppleValues = { "Default" };

        /// <summary>The app target's entitlements file (beside the project), when Unity's project names none of its own.</summary>
        public const string EntitlementsFile = "CarromGuys.entitlements";

        /// <summary>The Info.plist entries the post-process writes: strings, booleans and string lists.</summary>
        public static IReadOnlyDictionary<string, object> InfoPlist => new Dictionary<string, object>
        {
            ["NSMicrophoneUsageDescription"] = MicrophoneUsage,
            ["NSCameraUsageDescription"] = CameraUsage,
            ["ITSAppUsesNonExemptEncryption"] = UsesNonExemptEncryption,
            ["UIRequiresFullScreen"] = true,
            ["UISupportedInterfaceOrientations"] = new[] { "UIInterfaceOrientationPortrait" },
        };

        /// <summary>
        /// Required-reason APIs the game's own code reaches, with Apple's reason codes. Checked
        /// against the code: PlayerPrefs everywhere; SafeFile's File.Exists/Replace on progress
        /// files; Stopwatch and Time.realtimeSinceStartup. No disk-space query.
        /// </summary>
        public static readonly (string Category, string Reason)[] AccessedApis =
        {
            // PlayerPrefs are NSUserDefaults, read and written by this app only.
            ("NSPrivacyAccessedAPICategoryUserDefaults", "CA92.1"),
            // Timestamps of the app's own files, inside its container.
            ("NSPrivacyAccessedAPICategoryFileTimestamp", "C617.1"),
            // Time elapsed between events in the app.
            ("NSPrivacyAccessedAPICategorySystemBootTime", "35F9.1"),
        };

        /// <summary>
        /// What the app sends to the server and keeps, linked to the player and never for
        /// tracking, all for running the game. Room voice is relayed live and not kept, so it
        /// is not "collected"; there are no analytics or ads on iOS.
        /// </summary>
        public static readonly string[] CollectedData =
        {
            "NSPrivacyCollectedDataTypeUserID",            // the account
            "NSPrivacyCollectedDataTypeDeviceID",          // a hash of the vendor ID: the welcome reward is paid once per phone
            "NSPrivacyCollectedDataTypeGameplayContent",   // matches, progress, rooms, scores
            "NSPrivacyCollectedDataTypeOtherUserContent",  // the display name and avatar the player picks
            "NSPrivacyCollectedDataTypeCustomerSupport",   // Report a problem, Report player
            "NSPrivacyCollectedDataTypeOtherDiagnosticData", // the recent log a report may carry
            "NSPrivacyCollectedDataTypeOtherDataTypes",    // the age bracket the age gate asks (no voice under 13)
        };

        public const string ManifestName = "PrivacyInfo.xcprivacy";

        /// <summary>The app's privacy manifest, a property list.</summary>
        public static string PrivacyManifest()
        {
            XElement Key(string k) => new XElement("key", k);
            XElement Str(string s) => new XElement("string", s);
            var apis = new XElement("array", AccessedApis.Select(a => new XElement("dict",
                Key("NSPrivacyAccessedAPIType"), Str(a.Category),
                Key("NSPrivacyAccessedAPITypeReasons"), new XElement("array", Str(a.Reason)))));
            var data = new XElement("array", CollectedData.Select(type => new XElement("dict",
                Key("NSPrivacyCollectedDataType"), Str(type),
                Key("NSPrivacyCollectedDataTypeLinked"), new XElement("true"),
                Key("NSPrivacyCollectedDataTypeTracking"), new XElement("false"),
                Key("NSPrivacyCollectedDataTypePurposes"), new XElement("array", Str("NSPrivacyCollectedDataTypePurposeAppFunctionality")))));
            var plist = new XElement("plist", new XAttribute("version", "1.0"), new XElement("dict",
                Key("NSPrivacyTracking"), new XElement("false"),
                Key("NSPrivacyTrackingDomains"), new XElement("array"),
                Key("NSPrivacyCollectedDataTypes"), data,
                Key("NSPrivacyAccessedAPITypes"), apis));
            var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null),
                new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
                plist);
            return doc.Declaration + "\n" + doc.ToString();
        }

#if UNITY_IOS
        /// <summary>True in an editor started on the iOS target, where the post-process below exists.</summary>
        public static bool PostProcessCompiled => true;

        // After LiveKit's link-order fix (999), which rewrites the same project file as text.
        [PostProcessBuild(1000)]
        public static void OnPostProcessBuild(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            EditInfoPlist(Path.Combine(path, "Info.plist"));

            string projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            project.AddBuildProperty(framework, "OTHER_LDFLAGS", LinkerFlag);
            foreach (var name in Frameworks) project.AddFrameworkToProject(framework, name + ".framework", false);
            foreach (var name in PluginFrameworks) project.AddFrameworkToProject(framework, name + ".framework", false);
            AddPrivacyManifest(path, project);
            string main = project.GetUnityMainTargetGuid();
            string entitlements = project.GetEntitlementFilePathForTarget(main);
            project.WriteToFile(projectPath);
            // The capability manager reads the project as written above and writes it back with the
            // capability, the entitlements file and its build setting.
            if (string.IsNullOrEmpty(entitlements)) entitlements = EntitlementsFile;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(path, entitlements)));
            var capabilities = new ProjectCapabilityManager(projectPath, entitlements, null, main);
            capabilities.AddSignInWithApple();
            capabilities.WriteToFile();
            bool simulator = PlayerSettings.iOS.sdkVersion == iOSSdkVersion.SimulatorSDK;
            Debug.Log($"[carrom-build] Xcode project ready for {(simulator ? "the Simulator" : "the App Store")}: {path}");
        }

        /// <summary>
        /// LiveKit ships its iOS library twice, for phones and for the Simulator, but its package
        /// imports only the phone one, which the Simulator cannot link. A Simulator export gets
        /// the other copy in its place. Before LiveKit's link-order fix (999), so that puts this
        /// library ahead of the engine's, as it does the phone's.
        /// </summary>
        [PostProcessBuild(998)]
        public static void OnPostProcessSimulator(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS || PlayerSettings.iOS.sdkVersion != iOSSdkVersion.SimulatorSDK) return;
            UseSimulatorLiveKit(path);
        }

        const string LiveKitSimulatorLibrary = "Packages/io.livekit.livekit-sdk/Runtime/Plugins/ffi-ios-sim-arm64/liblivekit_ffi.a";

        /// <summary>Where a Simulator export keeps LiveKit's Simulator library, beside Unity's copies of the package's plugins.</summary>
        const string SimulatorLibraryFolder = "Libraries/io.livekit.livekit-sdk/Runtime/Plugins/ffi-ios-sim-arm64";

        static void UseSimulatorLiveKit(string path)
        {
            string simulator = Path.GetFullPath(LiveKitSimulatorLibrary);
            if (!File.Exists(simulator)) throw new BuildFailedException($"LiveKit's Simulator library is not at {simulator}");
            var exported = Directory.GetFiles(path, Path.GetFileName(simulator), SearchOption.AllDirectories);
            foreach (var library in exported) File.Copy(simulator, library, true);
            if (exported.Length > 0) return;
            // Unity 6000.3 leaves the phone's library out of a Simulator export altogether (the
            // package's importer gives it the phone's CPU, ARM64), so the Simulator's is added
            // to UnityFramework, which links the phone's in a phone export.
            string file = SimulatorLibraryFolder + "/" + Path.GetFileName(simulator);
            Directory.CreateDirectory(Path.Combine(path, SimulatorLibraryFolder));
            File.Copy(simulator, Path.Combine(path, file), true);
            string projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            project.AddFileToBuild(framework, project.AddFile(file, file, PBXSourceTree.Source));
            project.AddBuildProperty(framework, "LIBRARY_SEARCH_PATHS", "$(SRCROOT)/" + SimulatorLibraryFolder);
            project.WriteToFile(projectPath);
        }

        static void EditInfoPlist(string file)
        {
            var plist = new PlistDocument();
            plist.ReadFromFile(file);
            var root = plist.root;
            foreach (var entry in InfoPlist)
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
                        var array = root.CreateArray(entry.Key);
                        foreach (var item in list) array.AddString(item);
                        break;
                }
            }
            // The server's version gate reads CFBundleVersion as a whole number (ServerConfig.Build).
            string version = root["CFBundleVersion"]?.AsString();
            if (!int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out int build) || build < 1)
                throw new BuildFailedException($"CFBundleVersion must be a positive whole number for the server's version gate, not '{version}'");
            plist.WriteToFile(file);
        }

        /// <summary>Writes the app's manifest into the main target, or merges it into one already there.</summary>
        static void AddPrivacyManifest(string path, PBXProject project)
        {
            string file = Path.Combine(path, ManifestName);
            var ours = new PlistDocument();
            ours.ReadFromString(PrivacyManifest());
            if (File.Exists(file))
            {
                var theirs = new PlistDocument();
                theirs.ReadFromFile(file);
                Merge(theirs.root, ours.root);
                theirs.WriteToFile(file);
            }
            else
            {
                ours.WriteToFile(file);
            }
            if (project.FindFileGuidByProjectPath(ManifestName) == null)
                project.AddFileToBuild(project.GetUnityMainTargetGuid(), project.AddFile(ManifestName, ManifestName, PBXSourceTree.Source));
        }

        /// <summary>Adds our keys and list entries to an existing manifest, one entry per API category or data type.</summary>
        static void Merge(PlistElementDict into, PlistElementDict from)
        {
            foreach (var pair in from.values)
            {
                if (!into.values.TryGetValue(pair.Key, out var there))
                {
                    into.values[pair.Key] = pair.Value;
                    continue;
                }
                if (!(there is PlistElementArray list) || !(pair.Value is PlistElementArray add)) continue;
                foreach (var item in add.values)
                {
                    string id = Identity(item);
                    var same = id == null ? null : list.values.FirstOrDefault(e => Identity(e) == id) as PlistElementDict;
                    if (same == null)
                    {
                        list.values.Add(item);
                        continue;
                    }
                    // The category is declared already: add our reasons to its own.
                    if (same.values.TryGetValue("NSPrivacyAccessedAPITypeReasons", out var had) && had is PlistElementArray reasons
                        && ((PlistElementDict)item).values.TryGetValue("NSPrivacyAccessedAPITypeReasons", out var ourReasons))
                        foreach (var r in ((PlistElementArray)ourReasons).values)
                            if (!reasons.values.Any(x => x.AsString() == r.AsString())) reasons.values.Add(r);
                }
            }
        }

        static string Identity(PlistElement e)
        {
            if (!(e is PlistElementDict d)) return null;
            foreach (var key in new[] { "NSPrivacyAccessedAPIType", "NSPrivacyCollectedDataType" })
                if (d.values.TryGetValue(key, out var v)) return v.AsString();
            return null;
        }
#else
        /// <summary>False here: this editor was not started on the iOS target, so no Xcode post-process exists.</summary>
        public static bool PostProcessCompiled => false;
#endif
    }
}
