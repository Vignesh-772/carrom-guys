// What the first App Store build needs from the project, checked without a
// Mac build: the icon Apple accepts, the privacy manifest and Info.plist the
// Xcode post-process writes, a build number the server can gate, and the
// review rules the iPhone app keeps (no text about Play Games, no coin packs
// without a store behind them, no "Coming soon" entry points, a way to report
// and block other players). The iPhone's rewarded ads have IosAdsTests.
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Carrom.Editor;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class IosReadinessTests
    {
        bool _savedIos;

        [SetUp]
        public void SetUp() => _savedIos = PlatformRules.Ios;

        [TearDown]
        public void TearDown() => PlatformRules.Ios = _savedIos;

        /// <summary>A PNG's width, height and colour type, from its IHDR chunk.</summary>
        static (int width, int height, int colourType) Png(string assetPath)
        {
            var bytes = File.ReadAllBytes(Path.Combine(Application.dataPath, "..", assetPath));
            Assert.That(bytes.Take(8), Is.EqualTo(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), $"{assetPath} is a PNG");
            int Be(int at) => bytes[at] << 24 | bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3];
            return (Be(16), Be(20), bytes[25]);
        }

        [Test]
        public void TheAppStoreIconIsA1024SquareWithNoAlpha()
        {
            Assert.That(Png(BuildScript.IconPath), Is.EqualTo((1024, 1024, 2)),
                "App Store Connect refuses a marketing icon that is not 1024 px or carries an alpha channel (colour type 2 is RGB)");
            Assert.That(Png(BuildScript.IconBackgroundPath), Is.EqualTo((1024, 1024, 2)), "Android's adaptive background fills its square");
            Assert.That(Png(BuildScript.IconForegroundPath), Is.EqualTo((1024, 1024, 6)), "Android's adaptive foreground floats over it, so it has alpha");
        }

        [Test]
        public void ThePrivacyManifestDeclaresNoTrackingAndTheRequiredReasonApisTheGameUses()
        {
            foreach (bool ads in new[] { true, false })
            {
                var withOrWithout = XDocument.Parse(IosBuild.PrivacyManifest(ads)).Root.Element("dict");
                XElement Of(string key) => (XElement)withOrWithout.Elements("key").First(k => k.Value == key).NextNode;
                Assert.That(Of("NSPrivacyTracking").Name.LocalName, Is.EqualTo("false"),
                    $"ads {ads}: the app's own code tracks no one; a tracking domain named here would be blocked for every player who said no");
                Assert.That(Of("NSPrivacyTrackingDomains").Elements(), Is.Empty);
            }
            var dict = XDocument.Parse(IosBuild.PrivacyManifest(ads: false)).Root.Element("dict");
            XElement ValueOf(string key) => (XElement)dict.Elements("key").First(k => k.Value == key).NextNode;
            string text = ValueOf("NSPrivacyAccessedAPITypes").ToString();
            foreach (var (category, reason) in new[]
            {
                ("NSPrivacyAccessedAPICategoryUserDefaults", "CA92.1"),
                ("NSPrivacyAccessedAPICategoryFileTimestamp", "C617.1"),
                ("NSPrivacyAccessedAPICategorySystemBootTime", "35F9.1"),
            })
            {
                Assert.That(text, Does.Contain(category).And.Contain(reason),
                    $"{category} is reached by the game's own code (PlayerPrefs, SafeFile, Stopwatch); without it App Store Connect sends ITMS-91053");
            }
            Assert.That(ValueOf("NSPrivacyCollectedDataTypes").ToString(), Does.Contain("NSPrivacyCollectedDataTypeDeviceID"),
                "the device fingerprint (a hash of the vendor ID) is collected, and the label must say so");
        }

        [Test]
        public void ThePrivacyManifestDeclaresUsageAndCrashDataForFirebaseAndAdDataOnlyForTheAdsSdk()
        {
            // Since iOS build 11 every export carries Firebase (IosTelemetrySink): usage and crash
            // data go to Analytics and Crashlytics from every iPhone that shares them, so every
            // export declares them (IosBuild.TelemetryCollectedData, IosFirebaseTests). Advertising
            // data is the ads SDK's alone, in an export that carries it (IosAdsTests). The App
            // Privacy label says the same (docs/ios-release.md).
            foreach (var type in new[] { "NSPrivacyCollectedDataTypeProductInteraction", "NSPrivacyCollectedDataTypeCrashData", "NSPrivacyCollectedDataTypePerformanceData" })
            {
                Assert.That(IosBuild.CollectedData, Does.Not.Contain(type), $"{type}: the game's server does not collect it; Firebase does");
                foreach (bool ads in new[] { false, true })
                    Assert.That(IosBuild.CollectedFor(ads).Select(c => c.Type), Does.Contain(type), $"{type}: Firebase receives it, and the label must say so");
            }
            const string advertising = "NSPrivacyCollectedDataTypeAdvertisingData";
            Assert.That(IosBuild.CollectedFor(ads: false).Select(c => c.Type), Does.Not.Contain(advertising),
                "advertising data in an export without ads would claim collection that never happens");
            Assert.That(IosBuild.CollectedFor(ads: true).Select(c => c.Type), Does.Contain(advertising), "the ads SDK collects it, and the label must say so");
            Assert.That(Carrom.Game.Telemetry.Active, Is.False, "outside an Android or iPhone player no telemetry sink is installed, so nothing is sent");
        }

        [Test]
        public void RoomVoiceOnIosHasAMicrophonePurposeStringAndTheLinkerFlagLiveKitNeeds()
        {
            Assert.That(IosBuild.InfoPlist["NSMicrophoneUsageDescription"] as string, Is.Not.Empty,
                "iOS kills an app that opens the microphone without a purpose string, and room voice ships on iOS");
            Assert.That(IosBuild.InfoPlist["NSCameraUsageDescription"] as string, Is.Not.Empty,
                "LiveKit's library links camera code; App Store Connect asks for a camera string from any binary that does");
            Assert.That(IosBuild.LinkerFlag, Is.EqualTo("-ObjC"), "without -ObjC the linker drops WebRTC's Objective-C categories and voice crashes");
            Assert.That(IosBuild.Frameworks, Does.Contain("VideoToolbox").And.Contain("Network").And.Contain("MetalKit"),
                "the system frameworks LiveKit's static library calls into");
            Assert.That(IosBuild.InfoPlist["UISupportedInterfaceOrientations"], Is.EqualTo(new[] { "UIInterfaceOrientationPortrait" }), "the game is portrait only");
        }

        [Test]
        public void TheProjectIsSetUpForAnIphoneOnlyAppStoreBuild()
        {
            Assert.That(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS), Is.EqualTo(BuildScript.ApplicationId),
                "the bundle id registered with Apple is the Play package name");
            Assert.That(PlayerSettings.iOS.targetDevice, Is.EqualTo(iOSTargetDevice.iPhoneOnly),
                "iPhone only for v1 (owner): an iPad build needs iPad screenshots and a layout nobody has checked");
            Assert.That(PlayerSettings.iOS.targetOSVersionString, Is.EqualTo(IosBuild.MinimumIos), "the same floor the build script sets");
            Assert.That(new Version(IosBuild.MinimumIos), Is.GreaterThanOrEqualTo(new Version(16, 0)),
                "LiveKit 2.1.0's objc_video_frame_buffer.o imports objc_release_x21, which iOS 15's libobjc lacks: the app would not launch there");
            Assert.That(PlayerSettings.iOS.requiresFullScreen, Is.True, "the game is full screen, never split view");
            Assert.That(PlayerSettings.iOS.deferSystemGesturesMode,
                Is.EqualTo(UnityEngine.iOS.SystemGestureDeferMode.TopEdge | UnityEngine.iOS.SystemGestureDeferMode.BottomEdge),
                "an aim that starts at the top or bottom edge is the game's, not Notification Centre's or the home gesture's");
            Assert.That((PlayerSettings.iOS.microphoneUsageDescription, PlayerSettings.iOS.cameraUsageDescription),
                Is.EqualTo((IosBuild.MicrophoneUsage, IosBuild.CameraUsage)),
                "a build made from the editor's menu carries the same purpose strings as the build script's");
            var icons = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
            Assert.That(icons.Length > 0 && icons[0] != null ? AssetDatabase.GetAssetPath(icons[0]) : null, Is.EqualTo(BuildScript.IconPath),
                "the painted icon is the default icon, so no build ships Unity's placeholder");
        }

        [Test]
        public void AnAppStoreBuildHasNoHiddenDeveloperSettings()
        {
            PlatformRules.Ios = true;
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: false), Is.False,
                "App Review refuses hidden features (guideline 2.3.1): no seven-tap server field in an App Store build");
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: true), Is.True, "a development iPhone build still has it");
            PlatformRules.Ios = false;
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: false), Is.True, "Android keeps it as it was");
        }

        [TestCase("7", 7)]
        [TestCase(" 12 ", 12)]
        [TestCase("1.0.3", ServerConfig.BuildNumber)]
        [TestCase("", ServerConfig.BuildNumber)]
        [TestCase(null, ServerConfig.BuildNumber)]
        [TestCase("-4", ServerConfig.BuildNumber)]
        public void TheIosBuildNumberIsTheWholeNumberInCFBundleVersion(string bundleVersion, int build)
        {
            Assert.That(ServerConfig.BuildFromBundleVersion(bundleVersion), Is.EqualTo(build),
                "the server gates iOS by this number: the build script writes a whole number, anything else reads as build 1");
        }

        [Test]
        public void WithoutPlayGamesNoTextNamesIt()
        {
            foreach (var (q, a) in HelpScreen.Faq(AppConfig.Defaults, playGamesHere: false))
                Assert.That(a, Does.Not.Contain("Play Games").And.Not.Contain("Google").And.Not.Contain("Android"),
                    $"\"{q}\" on an iPhone: App Review refuses text about another platform's service (guideline 2.3.10)");
            foreach (var guest in new[] { true, false })
                Assert.That(OnlineScreens.AccountNote(playGamesHere: false, linked: false, guest: guest), Does.Not.Contain("Play Games"),
                    "the account popup promises only what this phone can do");
            Assert.That(HelpScreen.Faq(AppConfig.Defaults, playGamesHere: true).Any(f => f.a.Contains("Play Games")), Is.True,
                "on an Android phone with Play Games, Help still says how to keep progress");
        }

        [Test]
        public void TheIphoneAppShowsAdOffersButNoCoinPacksOrComingSoonEntryPoints()
        {
            PlatformRules.Ios = true;
            Assert.That((PlatformRules.CoinPacks, PlatformRules.RewardedAds, PlatformRules.Teasers), Is.EqualTo((false, true, false)),
                "no App Store purchase is behind coin packs (guideline 3.1.1), ads have AdMob since build 10, and placeholders read as an unfinished app (2.1)");
            PlatformRules.Ios = false;
            Assert.That((PlatformRules.CoinPacks, PlatformRules.RewardedAds, PlatformRules.Teasers), Is.EqualTo((true, true, true)),
                "Android keeps them (each still behind its server flag)");
        }

        [Test]
        public void APlayerReportGoesToTheRouteTheServerHasWithWhoAndWhere()
        {
            var body = PlayerReport.Body("K7Q2P9", "Raju", "voice", new string('x', 5000), "AB12", "ios", 7);
            Assert.That((string)body["category"], Is.EqualTo("player"), "POST /support/reports accepts bug, account, player or other");
            string message = (string)body["message"];
            Assert.That(message, Does.Contain("K7Q2P9").And.Contain("Raju").And.Contain("AB12").And.Contain("voice"),
                "the dashboard can tell who was reported, for what, and in which room");
            Assert.That(message.Length, Is.LessThanOrEqualTo(2000), "the server refuses a message over 2000 characters");
            Assert.That(PlayerReport.Reasons.Length, Is.EqualTo(PlayerReport.ReasonNames.Length));
        }

        [Test]
        public void ABlockIsRememberedAndHidesTheName()
        {
            string saved = "";
            var blocks = new Blocklist(() => saved, text => saved = text);
            blocks.Block("K7Q2P9");
            var later = new Blocklist(() => saved, text => saved = text);
            Assert.That(later.IsBlocked("K7Q2P9"), Is.True, "a block outlives the session");
            Assert.That((later.Shown("K7Q2P9", "Raju"), later.Shown("A1B2C3", "Divya")), Is.EqualTo((Blocklist.HiddenName, "Divya")),
                "only the blocked player's name is hidden");
            later.Unblock("K7Q2P9");
            Assert.That(new Blocklist(() => saved, text => saved = text).IsBlocked("K7Q2P9"), Is.False);
        }
    }
}
