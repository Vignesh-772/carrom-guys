// Firebase on the iPhone (from build 11). What they protect: every export
// links Firebase's pinned packages into UnityFramework (Analytics without the
// advertising identifier) and puts the iOS app's GoogleService-Info.plist in
// the app bundle; Info.plist keeps Analytics off until the player's consent and
// never personalises ads; the privacy manifest declares the usage and crash data
// Firebase receives, linked and never for tracking, and everything Firebase's own
// manifests declare; the plugin defines every function the game imports, reads
// every operation TelemetryBatch writes, and needs no Objective-C exceptions;
// and an iPhone offers the switch that turns it all off.
//
// dotnet/Carrom.IosAds.Tests runs these without Unity (tool/check.sh), the
// Xcode ones on the iOS module's own trampoline project; Unity runs them all
// with the editor on the iOS target, and the rest on any target.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Carrom.Editor;
using Carrom.Game;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class IosFirebaseTests
    {
        const string PluginPath = "unity/Assets/Plugins/iOS/CarromFirebase.mm";
        static readonly string[] Importers =
        {
            "unity/Assets/Carrom/Game/Telemetry/IosTelemetrySink.cs",
            "unity/Assets/Carrom/Game/Services/ClientConfigLoader.cs",
        };

        static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relative));

        static string Read(string relative) => File.ReadAllText(RepoPath(relative));

        static XElement ValueOf(XElement dict, string key) => (XElement)dict.Elements("key").First(k => k.Value == key).NextNode;

        static Dictionary<string, XElement> DataTypes(string manifest)
        {
            var dict = XDocument.Parse(manifest).Root.Element("dict");
            return ValueOf(dict, "NSPrivacyCollectedDataTypes").Elements("dict")
                .ToDictionary(d => ValueOf(d, "NSPrivacyCollectedDataType").Value, d => d);
        }

        static string Flag(XElement type, string key) => ValueOf(type, key).Name.LocalName;

        static string Purposes(XElement type) => ValueOf(type, "NSPrivacyCollectedDataTypePurposes").ToString();

        // ---- The SDKs and the app's Firebase settings ----

        [Test]
        public void AnalyticsIsThePinnedProductWithoutTheAdvertisingIdentifier()
        {
            var products = IosBuild.FirebasePackages.Select(p => p.Product).ToList();
            Assert.That(products, Is.EquivalentTo(new[] { "FirebaseCore", "FirebaseAnalyticsCore", "FirebaseCrashlytics", "FirebaseRemoteConfig" }));
            Assert.That(products, Has.None.EqualTo("FirebaseAnalytics").And.None.EqualTo("FirebaseAnalyticsIdentitySupport"),
                "the plain Analytics product brings the advertising identifier and Google Ads' on-device conversion; the label says Analytics tracks no one");
            Assert.That(IosBuild.FirebasePackages.Select(p => p.Url), Has.All.EqualTo(IosBuild.FirebaseRepository), "one repository, so one version for every product");
            Assert.That(IosBuild.FirebasePackages.Select(p => p.Version), Has.All.EqualTo(IosBuild.FirebaseVersion));
            Assert.That(IosBuild.FirebaseVersion, Does.Match(@"^\d+\.\d+\.\d+$"), "an exact version: an SDK that changes under a rebuild changes what is sent");
        }

        [Test]
        public void TheGoogleServicesFileIsThisProjectsIphoneApp()
        {
            var plist = XDocument.Parse(Read("unity/" + IosBuild.GoogleServicesFile)).Root.Element("dict");
            var android = JObject.Parse(Read("unity/Assets/google-services.json"));
            Assert.That(ValueOf(plist, "BUNDLE_ID").Value, Is.EqualTo((string)android.SelectToken("client[0].client_info.android_client_info.package_name")),
                "the iPhone app's bundle id is the Android app's package name; Firebase refuses a plist made for another app");
            Assert.That(ValueOf(plist, "PROJECT_ID").Value, Is.EqualTo((string)android.SelectToken("project_info.project_id")), "both apps report to one Firebase project");
            Assert.That(ValueOf(plist, "GCM_SENDER_ID").Value, Is.EqualTo((string)android.SelectToken("project_info.project_number")));
            Assert.That(ValueOf(plist, "GOOGLE_APP_ID").Value, Does.Match(@"^1:\d+:ios:[0-9a-f]+$"), "the iOS app's id, not the Android one");
            Assert.That(IosBuild.GoogleServicesName, Is.EqualTo(Path.GetFileName(IosBuild.GoogleServicesFile)).And.EqualTo("GoogleService-Info.plist"),
                "FirebaseApp looks for exactly this name in the main bundle");
        }

        [Test]
        public void TheInfoPlistKeepsAnalyticsOffUntilConsentAndNeverPersonalisesAds()
        {
            foreach (var adMob in new[] { "", AdMobIds.OwnerAppIdIos })
            {
                var entries = IosBuild.InfoPlistFor(adMob, new[] { "cstr6suwn9.skadnetwork" });
                Assert.That(entries["FIREBASE_ANALYTICS_COLLECTION_ENABLED"], Is.EqualTo(false),
                    "Analytics waits for the player's consent (Settings, age, build), which the game sends at its first drain");
                Assert.That(entries["GOOGLE_ANALYTICS_DEFAULT_ALLOW_AD_PERSONALIZATION_SIGNALS"], Is.EqualTo(false));
                Assert.That(entries["FirebaseAutomaticScreenReportingEnabled"], Is.EqualTo(false),
                    "the game is one view controller; UiRoot logs screen_view itself");
                Assert.That(entries.ContainsKey("FirebaseCrashlyticsCollectionEnabled"), Is.False,
                    "Crashlytics is on from the first instant: a crash before Unity draws is the one most worth seeing");
            }
        }

        // ---- The privacy manifest ----

        [Test]
        public void EveryExportDeclaresTheUsageAndCrashDataFirebaseReceivesLinkedAndNeverForTracking()
        {
            foreach (bool ads in new[] { false, true })
            {
                var types = DataTypes(IosBuild.PrivacyManifest(ads));
                foreach (var type in new[]
                         {
                             "NSPrivacyCollectedDataTypeProductInteraction", "NSPrivacyCollectedDataTypePerformanceData",
                             "NSPrivacyCollectedDataTypeCrashData", "NSPrivacyCollectedDataTypeOtherDiagnosticData",
                             "NSPrivacyCollectedDataTypeDeviceID", "NSPrivacyCollectedDataTypeUserID", "NSPrivacyCollectedDataTypeCoarseLocation",
                         })
                {
                    Assert.That(types.ContainsKey(type), Is.True, $"{type}: Firebase receives it from every iPhone that shares usage and crash data (ads {ads})");
                    Assert.That(Flag(types[type], "NSPrivacyCollectedDataTypeLinked"), Is.EqualTo("true"),
                        $"{type} is linked: Analytics and Crashlytics are given the account's id");
                }
                foreach (var type in new[] { "NSPrivacyCollectedDataTypeProductInteraction", "NSPrivacyCollectedDataTypeUserID" })
                    Assert.That(Purposes(types[type]), Does.Contain(IosBuild.Analytics), $"{type} goes to Analytics");
                foreach (var type in new[] { "NSPrivacyCollectedDataTypeCrashData", "NSPrivacyCollectedDataTypePerformanceData" })
                    Assert.That(Purposes(types[type]), Does.Contain(IosBuild.AppFunctionality), $"{type} is for fixing crashes and slowness");
                var tracking = types.Where(t => Flag(t.Value, "NSPrivacyCollectedDataTypeTracking") == "true").Select(t => t.Key).ToList();
                Assert.That(tracking, Is.EqualTo(ads ? new[] { "NSPrivacyCollectedDataTypeDeviceID" } : Array.Empty<string>()),
                    "Firebase tracks no one (no advertising identifier); only the ads' identifier does, and only with ads");
                Assert.That(types.ContainsKey("NSPrivacyCollectedDataTypeAdvertisingData"), Is.EqualTo(ads), "advertising data only with the ads SDK");
                Assert.That(IosBuild.CollectedFor(ads).Select(c => c.Type), Is.Unique, "one entry per data type");
            }
        }

        /// <summary>
        /// The privacy manifests of the pinned Firebase SDKs, where tool/check.sh has fetched them
        /// (CARROM_FIREBASE_MANIFESTS, a folder of .xcprivacy files); elsewhere none.
        /// </summary>
        static IReadOnlyList<(string Name, string Text)> SdkManifests()
        {
            string folder = Environment.GetEnvironmentVariable("CARROM_FIREBASE_MANIFESTS");
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Array.Empty<(string, string)>();
            return Directory.GetFiles(folder, "*.xcprivacy").OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => (Path.GetFileName(f), File.ReadAllText(f))).ToList();
        }

        [Test]
        public void TheManifestDeclaresEverythingThePinnedFirebaseSdksDeclare()
        {
            var sdks = SdkManifests();
            if (sdks.Count == 0) Assert.Ignore("Firebase's manifests are fetched by tool/check.sh only (CARROM_FIREBASE_MANIFESTS)");
            Assert.That(sdks.Select(s => s.Name), Has.Some.StartsWith("Crashlytics"), "Crashlytics' own manifest is among them");
            foreach (bool ads in new[] { false, true })
            {
                var ours = DataTypes(IosBuild.PrivacyManifest(ads));
                foreach (var (name, text) in sdks)
                {
                    var dict = XDocument.Parse(text).Root.Element("dict");
                    if (dict.Elements("key").All(k => k.Value != "NSPrivacyCollectedDataTypes")) continue;
                    foreach (var (type, theirs) in DataTypes(text))
                    {
                        Assert.That(ours.ContainsKey(type), Is.True, $"{name} declares {type}; the app's manifest and its label must too");
                        foreach (var purpose in ValueOf(theirs, "NSPrivacyCollectedDataTypePurposes").Elements("string").Select(e => e.Value))
                            Assert.That(Purposes(ours[type]), Does.Contain(purpose), $"{type} is used for {purpose} by {name}");
                        foreach (var flag in new[] { "NSPrivacyCollectedDataTypeTracking", "NSPrivacyCollectedDataTypeLinked" })
                            if (Flag(theirs, flag) == "true")
                                Assert.That(Flag(ours[type], flag), Is.EqualTo("true"), $"{type}: {name} says {flag}");
                    }
                }
            }
        }

        // ---- The plugin ----

        [Test]
        public void ThePluginHasEveryFunctionTheGameCalls()
        {
            string mm = Read(PluginPath);
            int externC = mm.IndexOf("extern \"C\" {", StringComparison.Ordinal);
            Assert.That(externC, Is.GreaterThan(0));
            var defined = new HashSet<string>(Regex.Matches(mm.Substring(externC), @"^(?:int|void|long long|const char\*) (Carrom\w+)\(", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value));
            var imported = Importers.SelectMany(f => Regex.Matches(Read(f), @"static extern \w+ (Carrom\w+)\(").Cast<Match>().Select(m => m.Groups[1].Value)).ToList();
            Assert.That(imported, Has.Count.GreaterThanOrEqualTo(6));
            foreach (var name in imported)
                Assert.That(defined, Does.Contain(name),
                    $"the game imports {name}; the iPhone build fails to link unless CarromFirebase.mm defines it inside extern \"C\" (C++ mangling hides it from [DllImport])");
            Assert.That(Read(Importers[0]), Does.Contain("static extern long CarromTelemetryProcessUptimeMs"), "C#'s long is the plugin's long long");
        }

        [Test]
        public void ThePluginReadsEveryOperationAndFieldTheBatchWrites()
        {
            var batch = new TelemetryBatch();
            batch.Configure(true, true, "u1");
            batch.Event("game_end", new[] { new KeyValuePair<string, object>("shots", 5L) });
            batch.UserProperty("device_tier", "high");
            batch.Key("screen", "home");
            batch.Log("a step");
            batch.NonFatal(new NonFatalReport
            {
                Type = "System.Exception", Message = "boom", Signature = "s",
                Frames = new[] { new ManagedFrame("Carrom.Game.App", "Start", "App.cs", 12) },
                Keys = new Dictionary<string, string> { ["where"] = "test" },
            });
            string mm = Read(PluginPath);
            foreach (JObject op in JArray.Parse(batch.Take()))
            {
                Assert.That(mm, Does.Contain($"isEqualToString:@\"{(string)op["op"]}\""), $"TelemetryBatch writes \"{op["op"]}\"; the plugin must act on it");
                foreach (var field in op.Properties().Select(p => p.Name).Where(n => n != "op"))
                    Assert.That(mm, Does.Contain($"@\"{field}\""), $"the plugin reads \"{field}\" of \"{op["op"]}\"");
            }
        }

        [Test]
        public void ThePluginNeedsNoObjectiveCExceptionsAndStartsFirebaseOnlyOnce()
        {
            string code = Regex.Replace(Read(PluginPath), @"//[^\n]*", "");
            Assert.That(code, Does.Not.Contain("@try").And.Not.Contain("@synchronized"),
                "Unity's Xcode project compiles without Objective-C exceptions: @try and @synchronized do not build there");
            Assert.That(code, Does.Contain("[FIRApp defaultApp] != nil) return YES"), "configuring FIRApp twice raises, which nothing could catch");
            Assert.That(code, Does.Contain("[FIROptions defaultOptions]"), "and configuring it without its plist raises too");
            Assert.That(code, Does.Contain("UIApplicationDidFinishLaunchingNotification"),
                "Firebase starts before Unity runs any C#, so Crashlytics sees the engine's own start-up");
        }

        [Test]
        public void ThePluginIsBuiltIntoTheIphonePlayerOnly()
        {
            string meta = Read(PluginPath + ".meta");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+iPhone: iOS\s+second:\s+enabled: 1"), Is.True, "CarromFirebase.mm compiles into UnityFramework, where the packages are linked");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+Editor: Editor\s+second:\s+enabled: 0"), Is.True, "and never into the editor");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+Any:\s+second:\s+enabled: 0"), Is.True);
        }

        [Test]
        public void AnIphoneOffersTheSwitchThatStopsUsageAndCrashData()
        {
            bool was = PlatformRules.Ios;
            try
            {
                PlatformRules.Ios = true;
                Assert.That(PlatformRules.UsageSharing, Is.True,
                    "an iPhone sends Firebase Analytics and Crashlytics, and its players must be able to turn them off as the policy says");
                PlatformRules.Ios = false;
                Assert.That(PlatformRules.UsageSharing, Is.True);
            }
            finally
            {
                PlatformRules.Ios = was;
            }
        }

#if UNITY_IOS || CARROM_XCODE
        // ---- The Xcode project (Unity's own trampoline, as an export starts from it) ----

        static string Trampoline(string file)
        {
#if UNITY_EDITOR
            string engine = UnityEditor.BuildPipeline.GetPlaybackEngineDirectory(UnityEditor.BuildTarget.iOS, UnityEditor.BuildOptions.None);
#else
            string engine = Environment.GetEnvironmentVariable("UNITY_IOS_MODULE") ?? "/Applications/Unity/Hub/Editor/6000.3.25f1/PlaybackEngines/iOSSupport";
#endif
            return Path.Combine(engine, "Trampoline", file);
        }

        static string Project() => File.ReadAllText(Trampoline("Unity-iPhone.xcodeproj/project.pbxproj"));

        /// <summary>
        /// The text of one object of a project file: its definition (the id at the start of a line
        /// two tabs in, then " = {"), not a list that names it, to the closing brace at its depth.
        /// </summary>
        static string Section(string pbxproj, string id)
        {
            var definition = Regex.Match(pbxproj, @"\n\t\t" + id + @"(?: /\*[^*]*\*/)? = \{");
            Assert.That(definition.Success, Is.True, $"the project defines the object {id}");
            int end = pbxproj.IndexOf("\n\t\t};", definition.Index, StringComparison.Ordinal);
            return pbxproj.Substring(definition.Index, end - definition.Index);
        }

        [Test]
        public void EveryExportLinksFirebasesPinnedPackagesIntoUnityFramework()
        {
            string text = IosFirebaseProject.WithFirebase(Project());
            var (framework, main) = IosAdsProject.Targets(text);
            var reference = Regex.Match(text, @"repositoryURL = """ + Regex.Escape(IosBuild.FirebaseRepository) + @""";\s*requirement = \{\s*kind = (\w+);\s*version = ([\d.]+);");
            Assert.That(reference.Success, Is.True, "firebase-ios-sdk is a remote Swift package of the project");
            Assert.That((reference.Groups[1].Value, reference.Groups[2].Value), Is.EqualTo(("exactVersion", IosBuild.FirebaseVersion)));
            foreach (var sdk in IosBuild.FirebasePackages)
            {
                Assert.That(Regex.IsMatch(Section(text, framework), @"packageProductDependencies = \([^)]*/\* " + sdk.Product + @" \*/"), Is.True,
                    $"{sdk.Product} is linked into UnityFramework, where CarromFirebase.mm compiles");
                Assert.That(Section(text, main), Does.Not.Contain("/* " + sdk.Product + " */"),
                    "and not into the app as well: a static library linked twice duplicates its classes");
            }
            string definitions = IosAdsProject.FrameworkSetting(text, IosAdsProject.PreprocessorDefinitions);
            Assert.That(definitions, Does.Contain(IosBuild.FirebaseDefine), "CarromFirebase.mm compiles the real Firebase code only with this");
            Assert.That(definitions, Does.Contain("$(inherited)"));
            string searchPaths = IosAdsProject.FrameworkSetting(text, IosAdsProject.LibrarySearchPaths);
            foreach (var path in IosBuild.SwiftLibrarySearchPaths)
                Assert.That(searchPaths, Does.Contain(path), "Crashlytics and Remote Config contain Swift, whose back-deployment libraries are found only there");
            Assert.That(IosAdsProject.FrameworkSetting(text, IosAdsProject.RunpathSearchPaths), Does.Contain(IosBuild.SwiftRunPath));
        }

        [Test]
        public void GoogleServiceInfoGoesIntoTheAppBundleWhereFirebaseLooks()
        {
            string text = IosFirebaseProject.WithFirebase(Project());
            var (framework, main) = IosAdsProject.Targets(text);
            Assert.That(IosFirebaseProject.BundleResource(text, IosBuild.GoogleServicesName), Is.True, "copied into a bundle");
            string phase = Regex.Match(Section(text, main), @"(\w{24}) /\* Resources \*/").Groups[1].Value;
            Assert.That(phase, Is.Not.Empty, "the app target has a Copy Bundle Resources phase");
            Assert.That(Section(text, phase), Does.Contain(IosBuild.GoogleServicesName + " in Resources"),
                "FirebaseApp reads it from the main bundle, which is the app's, not UnityFramework's");
            Assert.That(Section(text, framework), Does.Not.Contain(IosBuild.GoogleServicesName));
        }

        [Test]
        public void AnExportWithAdsAndFirebaseStatesEachPackageAndPathOnce()
        {
            string once = IosFirebaseProject.WithFirebase(IosAdsProject.WithAdsSdks(Project()));
            string twice = IosFirebaseProject.WithFirebase(once);
            foreach (var url in IosBuild.AdsPackages.Select(p => p.Url).Append(IosBuild.FirebaseRepository))
                Assert.That(Regex.Matches(twice, @"repositoryURL = """ + Regex.Escape(url) + @"""").Count, Is.EqualTo(1),
                    $"{url} once: Unity's API adds a second reference when asked twice, and Xcode refuses the duplicate");
            Assert.That(Regex.Matches(twice, @"/\* " + Regex.Escape(IosBuild.GoogleServicesName) + @" in Resources \*/ = \{").Count, Is.EqualTo(1),
                "the plist is copied once");
            string paths = IosAdsProject.FrameworkSetting(twice, IosAdsProject.LibrarySearchPaths);
            Assert.That(Regex.Matches(paths, Regex.Escape(IosBuild.SwiftLibrarySearchPaths[0])).Count, Is.EqualTo(1), "each Swift path once, for both SDKs");
            string definitions = IosAdsProject.FrameworkSetting(twice, IosAdsProject.PreprocessorDefinitions);
            Assert.That(definitions, Does.Contain(IosBuild.AdsDefine).And.Contain(IosBuild.FirebaseDefine), "both plugins compile their real code");
        }
#endif
    }
}
