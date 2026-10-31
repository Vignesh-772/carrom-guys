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
//    1000) on every phone;
//  - rewarded ads (docs/ads-setup.md), in an export that carries an AdMob app
//    id (AdMobBuild): GADApplicationIdentifier, Google's SKAdNetwork ids
//    (SKAdNetworkItems.txt), the tracking purpose string, the ads data in the
//    privacy manifest, and the Google Mobile Ads and UMP SDKs as Swift
//    packages of UnityFramework, where Plugins/iOS/CarromAds.mm compiles
//    (IosAdsProject). An export with no id gets none of it.
// The data is plain C# so EditMode tests check it. The Xcode part needs the
// iOS module's API and compiles only for the iOS target (UNITY_IOS), which is
// why iOS builds start the editor with -buildTarget iOS (tool/unity.sh ios).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
#if UNITY_IOS
using System.Globalization;
using Carrom.Game.Services.Online;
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

        /// <summary>The Info.plist entries the post-process writes into every export: strings, booleans and string lists.</summary>
        public static IReadOnlyDictionary<string, object> InfoPlist => new Dictionary<string, object>
        {
            ["NSMicrophoneUsageDescription"] = MicrophoneUsage,
            ["NSCameraUsageDescription"] = CameraUsage,
            ["ITSAppUsesNonExemptEncryption"] = UsesNonExemptEncryption,
            ["UIRequiresFullScreen"] = true,
            ["UISupportedInterfaceOrientations"] = new[] { "UIInterfaceOrientationPortrait" },
        };

        /// <summary>
        /// The text of Apple's tracking prompt, which only an adult sees, once, on a tap of WATCH
        /// (AdTracking). Plain and true: saying no changes the ads, never the reward (App Review
        /// refuses a prompt that pays for a yes, guideline 5.1.2(i)).
        /// </summary>
        public const string TrackingUsage =
            "Carrom Guys shows ads only when you choose to watch one for a reward. If you allow it, those ads can be based on your activity in other companies' apps and websites. If not, you get the same reward with ads that are not personalised.";

        /// <summary>Google's SKAdNetwork ids, one per line with their source and date: the ads SDK's attribution needs them.</summary>
        public const string SkAdNetworkFile = "Assets/Carrom/Editor/SKAdNetworkItems.txt";

        static readonly Regex SkAdNetworkShape = new Regex(@"^[a-z0-9]+\.skadnetwork$");

        /// <summary>The ids in <paramref name="text"/> (SKAdNetworkItems.txt): every line but blanks and # comments; a line of any other shape throws.</summary>
        public static IReadOnlyList<string> SkAdNetworkIds(string text)
        {
            var ids = new List<string>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                if (!SkAdNetworkShape.IsMatch(line)) throw new FormatException($"{SkAdNetworkFile}: '{line}' is not an SKAdNetwork id (xxxxxxxxxx.skadnetwork)");
                if (!ids.Contains(line)) ids.Add(line);
            }
            return ids;
        }

        /// <summary>The ids in SKAdNetworkItems.txt, read from the Unity project the editor has open.</summary>
        public static IReadOnlyList<string> SkAdNetworkIds() => SkAdNetworkIds(File.ReadAllText(SkAdNetworkFile));

        /// <summary>
        /// The Info.plist entries of an export whose AdMob app id is <paramref name="adMobAppId"/>
        /// ("" or null: no ads SDK, so none of the ads entries). Values are strings, booleans,
        /// string lists, and lists of string dictionaries (SKAdNetworkItems).
        /// </summary>
        public static IReadOnlyDictionary<string, object> InfoPlistFor(string adMobAppId, IReadOnlyList<string> skAdNetworkIds)
        {
            var entries = new Dictionary<string, object>(InfoPlist.ToDictionary(e => e.Key, e => e.Value));
            if (string.IsNullOrEmpty(adMobAppId)) return entries;
            // The ads SDK reads its app id here at launch.
            entries["GADApplicationIdentifier"] = adMobAppId;
            // Nothing measured before the consent the first ad request waits for, as on Android.
            entries["GADDelayAppMeasurementInit"] = true;
            entries["NSUserTrackingUsageDescription"] = TrackingUsage;
            entries["SKAdNetworkItems"] = skAdNetworkIds
                .Select(id => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["SKAdNetworkIdentifier"] = id })
                .ToArray();
            return entries;
        }

        /// <summary>A Swift package of UnityFramework: its repository, the exact version, and the product linked.</summary>
        public readonly struct SwiftPackage
        {
            public readonly string Url;
            public readonly string Version;
            public readonly string Product;

            public SwiftPackage(string url, string version, string product)
            {
                Url = url;
                Version = version;
                Product = product;
            }
        }

        /// <summary>
        /// The ads SDKs, pinned to exact versions (Google's release notes, 31 October 2026: Google
        /// Mobile Ads 13.11.0 of 29 September 2026, the newest; UMP 3.1.0, the newest, which 13.11.0
        /// accepts, 1.1.0 up to 4.0.0). Both are static frameworks, linked into UnityFramework.
        /// tool/check.sh compiles CarromAds.mm against these same versions' headers.
        /// </summary>
        public static readonly SwiftPackage[] AdsPackages =
        {
            new SwiftPackage("https://github.com/googleads/swift-package-manager-google-mobile-ads.git", "13.11.0", "GoogleMobileAds"),
            new SwiftPackage("https://github.com/googleads/swift-package-manager-google-user-messaging-platform.git", "3.1.0", "GoogleUserMessagingPlatform"),
        };

        /// <summary>
        /// Linked into UnityFramework with the ads SDKs. CarromAds.mm is Objective-C++, whose
        /// imports link nothing by themselves: AppTrackingTransparency is its own, and JavaScriptCore
        /// is the one framework Google's module map names that its archive does not autolink (a
        /// link without it fails on JSContext).
        /// </summary>
        public static readonly string[] AdsFrameworks = { "AppTrackingTransparency", "JavaScriptCore" };

        /// <summary>
        /// UnityFramework has no Swift of its own, but the ads SDK's archive does and autolinks
        /// Swift's back-deployment libraries (swiftCompatibility56 and others): the linker finds
        /// them only on these paths. /usr/lib/swift goes on the runpath, as Google's install steps say.
        /// </summary>
        public static readonly string[] SwiftLibrarySearchPaths = { "$(TOOLCHAIN_DIR)/usr/lib/swift/$(PLATFORM_NAME)", "$(SDKROOT)/usr/lib/swift" };

        public const string SwiftRunPath = "/usr/lib/swift";

        /// <summary>
        /// Defined for UnityFramework with the packages: CarromAds.mm then imports the SDK's headers
        /// for certain, and compiles to stubs without it.
        /// </summary>
        public const string AdsDefine = "CARROM_ADS_SDK=1";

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
        /// is not "collected"; there are no analytics on iOS. Ads add <see cref="AdsCollectedData"/>.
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

        public const string AppFunctionality = "NSPrivacyCollectedDataTypePurposeAppFunctionality";
        public const string ThirdPartyAdvertising = "NSPrivacyCollectedDataTypePurposeThirdPartyAdvertising";
        public const string DeveloperAdvertising = "NSPrivacyCollectedDataTypePurposeDeveloperAdvertising";
        public const string Analytics = "NSPrivacyCollectedDataTypePurposeAnalytics";

        /// <summary>One collected data type as the privacy manifest and the App Privacy label state it.</summary>
        public readonly struct Collected
        {
            public readonly string Type;
            public readonly bool Linked;
            /// <summary>Used to track the player (Apple's sense): only the device ID, and only once the player allowed it.</summary>
            public readonly bool Tracking;
            public readonly string[] Purposes;

            public Collected(string type, bool linked, bool tracking, params string[] purposes)
            {
                Type = type;
                Linked = linked;
                Tracking = tracking;
                Purposes = purposes;
            }
        }

        /// <summary>
        /// What a build with ads adds: the Google Mobile Ads SDK's own declaration (its
        /// PrivacyInfo.xcprivacy in 13.11.0, read 31 October 2026, and Google's App Store data
        /// disclosure page), so the app's manifest and its label say everything in one place.
        /// The device ID is the advertising identifier, which iOS hands over only to an app the
        /// player allowed to track (AdTracking: adults who said yes); it is used for tracking then.
        /// Advertising data also serves the game: the server credits a watched ad from AdMob's
        /// callback. Check again against the SDK's manifest whenever its version changes.
        /// </summary>
        public static readonly Collected[] AdsCollectedData =
        {
            new Collected("NSPrivacyCollectedDataTypeDeviceID", true, true, ThirdPartyAdvertising, DeveloperAdvertising, Analytics),
            new Collected("NSPrivacyCollectedDataTypeAdvertisingData", true, false, ThirdPartyAdvertising, DeveloperAdvertising, Analytics, AppFunctionality),
            new Collected("NSPrivacyCollectedDataTypeProductInteraction", true, false, ThirdPartyAdvertising, DeveloperAdvertising, Analytics),
            new Collected("NSPrivacyCollectedDataTypeCoarseLocation", true, false, ThirdPartyAdvertising, DeveloperAdvertising, Analytics),
            new Collected("NSPrivacyCollectedDataTypePerformanceData", false, false, ThirdPartyAdvertising, DeveloperAdvertising, Analytics),
            new Collected("NSPrivacyCollectedDataTypeCrashData", false, false, Analytics),
            new Collected("NSPrivacyCollectedDataTypeOtherDiagnosticData", false, false, ThirdPartyAdvertising, DeveloperAdvertising, Analytics),
        };

        /// <summary>
        /// Every data type a build declares, one entry per type: the app's own (<see cref="CollectedData"/>,
        /// linked, for App Functionality) and, with ads, the ads SDK's, merged (linked or tracking if
        /// either says so, the purposes of both).
        /// </summary>
        public static IReadOnlyList<Collected> CollectedFor(bool ads)
        {
            var all = CollectedData.Select(t => new Collected(t, true, false, AppFunctionality)).ToList();
            if (!ads) return all;
            foreach (var add in AdsCollectedData)
            {
                int i = all.FindIndex(c => c.Type == add.Type);
                if (i < 0)
                {
                    all.Add(add);
                    continue;
                }
                var had = all[i];
                all[i] = new Collected(had.Type, had.Linked || add.Linked, had.Tracking || add.Tracking, had.Purposes.Concat(add.Purposes).Distinct().ToArray());
            }
            return all;
        }

        public const string ManifestName = "PrivacyInfo.xcprivacy";

        /// <summary>
        /// The app's privacy manifest, a property list, for a build with or without the ads SDK.
        /// NSPrivacyTracking stays false and no tracking domain is named even with ads: iOS blocks
        /// every domain named there for a player who has not allowed tracking, which would stop
        /// the ads of everyone who said no, and the app's own code tracks no one. Google's SDK
        /// manifest names none either; the device ID's own entry says it is used for tracking.
        /// </summary>
        public static string PrivacyManifest(bool ads)
        {
            XElement Key(string k) => new XElement("key", k);
            XElement Str(string s) => new XElement("string", s);
            XElement Bool(bool b) => new XElement(b ? "true" : "false");
            var apis = new XElement("array", AccessedApis.Select(a => new XElement("dict",
                Key("NSPrivacyAccessedAPIType"), Str(a.Category),
                Key("NSPrivacyAccessedAPITypeReasons"), new XElement("array", Str(a.Reason)))));
            var data = new XElement("array", CollectedFor(ads).Select(c => new XElement("dict",
                Key("NSPrivacyCollectedDataType"), Str(c.Type),
                Key("NSPrivacyCollectedDataTypeLinked"), Bool(c.Linked),
                Key("NSPrivacyCollectedDataTypeTracking"), Bool(c.Tracking),
                Key("NSPrivacyCollectedDataTypePurposes"), new XElement("array", c.Purposes.Select(Str)))));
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
            string adMobAppId = AdMobBuild.TakeIosAppId();
            bool ads = adMobAppId.Length > 0;
            EditInfoPlist(Path.Combine(path, "Info.plist"), InfoPlistFor(adMobAppId, ads ? SkAdNetworkIds() : Array.Empty<string>()));

            string projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            project.AddBuildProperty(framework, "OTHER_LDFLAGS", LinkerFlag);
            foreach (var name in Frameworks) project.AddFrameworkToProject(framework, name + ".framework", false);
            foreach (var name in PluginFrameworks) project.AddFrameworkToProject(framework, name + ".framework", false);
            if (ads) IosAdsProject.AddAdsSdks(project, framework);
            AddPrivacyManifest(path, project, ads);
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
            Debug.Log($"[carrom-build] Xcode project ready for {(simulator ? "the Simulator" : "the App Store")}: {path}"
                      + (ads ? $" (AdMob {adMobAppId}{(AdMobIds.IsSample(adMobAppId) ? ", Google's sample: test ads only" : "")})" : " (no ads SDK)"));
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

        static void EditInfoPlist(string file, IReadOnlyDictionary<string, object> entries)
        {
            var plist = new PlistDocument();
            plist.ReadFromFile(file);
            var root = plist.root;
            IosAdsProject.SetEntries(root, entries);
            // The server's version gate reads CFBundleVersion as a whole number (ServerConfig.Build).
            string version = root["CFBundleVersion"]?.AsString();
            if (!int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out int build) || build < 1)
                throw new BuildFailedException($"CFBundleVersion must be a positive whole number for the server's version gate, not '{version}'");
            plist.WriteToFile(file);
        }

        /// <summary>Writes the app's manifest into the main target, or merges it into one already there.</summary>
        static void AddPrivacyManifest(string path, PBXProject project, bool ads)
        {
            string file = Path.Combine(path, ManifestName);
            var ours = new PlistDocument();
            ours.ReadFromString(PrivacyManifest(ads));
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
