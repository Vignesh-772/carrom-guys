// The ads setup a release depends on. What they protect: a release never
// carries Google's sample ids, and never gets the editor's fake ads; the
// offers hide when there is no unit, no SDK, the server's flag is off, or the
// unit is not one whose rewards the server credits (an iPhone shows them on
// the same terms since build 10; IosAdsTests has the iPhone's own rules); the
// manifest carries the AdMob app id (the SDK crashes the app at launch
// without one) and a build without an id leaves the SDK out; R8 keeps the
// bridge that only JNI reaches; and the C# side calls the bridge by names
// and status words the Java file really has.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using Carrom.Game.UI;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class AdsSetupTests
    {
        const string RealApp = "ca-app-pub-1234567890123456~1234567890";
        const string RealUnit = "ca-app-pub-1234567890123456/9876543210";
        const string OtherAccountsUnit = "ca-app-pub-6543210987654321/9876543210";
        const string AdsLib = "unity/Assets/Plugins/Android/Ads.androidlib/";

        static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relative));

        static string Read(string relative) => File.ReadAllText(RepoPath(relative));

        [Test]
        public void AReleaseNeverCarriesGooglesSampleAppId()
        {
            Assert.That(AdMobIds.ForBuild(false, AdMobIds.SampleAppIdAndroid, out var error), Is.Null,
                "a release with the sample id would show players test ads and earn nothing");
            Assert.That(error, Does.Contain("sample"));
            Assert.That(AdMobIds.ForBuild(false, "ca-app-pub-123~456", out error), Is.Null, "a mistyped id fails the build, not the app at launch");
            Assert.That(error, Is.Not.Null);
            Assert.That(AdMobIds.ForBuild(false, null, out error), Is.EqualTo(""),
                "a release given no id builds, without the ads SDK: no offers rather than a crash at launch");
            Assert.That(error, Is.Null);
            Assert.That(AdMobIds.ForBuild(false, " " + RealApp + " ", out _), Is.EqualTo(RealApp));
            Assert.That(AdMobIds.ForBuild(true, null, out _), Is.EqualTo(AdMobIds.SampleAppIdAndroid), "a development build gets test ads by default");
        }

        static AdRules ServerUnits(string json) => AppConfig.From(JToken.Parse("{\"ads\":{\"rewarded_ad_units\":" + json + "}}")).Ads;

        [Test]
        public void AReleaseLoadsOnlyARealUnitOfItsOwnAccount()
        {
            var any = new AdRules();
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, any), Is.EqualTo(RealUnit));
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, AdMobIds.SampleRewardedUnitAndroid, any), Is.Null,
                "Google's sample unit in Remote Config must not reach players");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, OtherAccountsUnit, any), Is.Null, "AdMob serves nothing to another account's unit");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, "", any), Is.Null, "no unit configured: no offers");
            Assert.That(AdMobIds.RewardedUnit(false, null, RealUnit, any), Is.Null, "a build without an AdMob app id has no SDK to load it with");
            Assert.That(AdMobIds.RewardedUnit(false, AdMobIds.SampleAppIdAndroid, RealUnit, any), Is.Null);
            Assert.That(AdMobIds.RewardedUnit(true, RealApp, RealUnit, any), Is.EqualTo(AdMobIds.SampleRewardedUnitAndroid),
                "development builds load Google's test unit: clicking a real ad on a test phone gets the AdMob account flagged");
            Assert.That(AdMobIds.IsSample(AdMobIds.SampleRewardedUnitAndroid) && AdMobIds.IsUnitId(AdMobIds.SampleRewardedUnitAndroid), Is.True);
            Assert.That(AdMobIds.IsAppId(AdMobIds.SampleAppIdAndroid), Is.True);
        }

        [Test]
        public void AReleaseOffersOnlyAUnitWhoseRewardsTheServerCredits()
        {
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, ServerUnits("[\"ca-app-pub-1234567890123456/1111111111\"]")), Is.Null,
                "the server answers unknown_ad_unit to any other unit's callback: an offer from it would never pay");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, ServerUnits("[\"" + RealUnit + "\"]")), Is.EqualTo(RealUnit));
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, ServerUnits("[\" 9876543210 \"]")), Is.EqualTo(RealUnit),
                "the dashboard may list the number after the slash alone, as the callback's ad_unit carries it");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, ServerUnits("[]")), Is.EqualTo(RealUnit),
                "an empty list credits any unit on the server, so it holds back nothing here");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, ServerUnits("[\" \"]")), Is.EqualTo(RealUnit), "a blank entry lists nothing");
            Assert.That(AdMobIds.RewardedUnit(false, RealApp, RealUnit, null), Is.EqualTo(RealUnit), "no config served yet: the server's compiled default, an empty list");
            Assert.That(AppConfig.Defaults.Ads.RewardedAdUnits, Is.Empty, "the server ships the list empty");
            Assert.That(AppConfig.From(JToken.Parse("{\"ads\":\"oops\"}")).Ads.RewardedAdUnits, Is.Empty, "an ads section of the wrong shape reads as the default");
            Assert.That(AdMobIds.RewardedUnit(true, RealApp, RealUnit, ServerUnits("[\"1111111111\"]")), Is.EqualTo(AdMobIds.SampleRewardedUnitAndroid),
                "development builds still show Google's test ads, which no live server pays for anyway");
        }

        [Test]
        public void OnlyADevelopmentEditorGetsTheFakeAds()
        {
            foreach (RuntimePlatform platform in Enum.GetValues(typeof(RuntimePlatform)))
            {
                Assert.That(RewardedAds.NetworkFor(platform, development: false), Is.Not.InstanceOf<FakeAdNetwork>(),
                    $"a release on {platform} must never show the fake ad, whose reward a production server refuses");
                bool editor = platform == RuntimePlatform.OSXEditor || platform == RuntimePlatform.WindowsEditor || platform == RuntimePlatform.LinuxEditor;
                if (!editor)
                    Assert.That(RewardedAds.NetworkFor(platform, development: true), Is.Not.InstanceOf<FakeAdNetwork>(),
                        $"a development build on a {platform} phone shows Google's real test ads, not the editor's stand-in");
            }
            Assert.That(RewardedAds.NetworkFor(RuntimePlatform.Android, false), Is.InstanceOf<AndroidAdNetwork>());
            Assert.That(RewardedAds.NetworkFor(RuntimePlatform.IPhonePlayer, false), Is.InstanceOf<IosAdNetwork>(), "an iPhone player gets AdMob through CarromAds.mm");
            Assert.That(RewardedAds.NetworkFor(RuntimePlatform.IPhonePlayer, false).Available, Is.False, "in the editor there is no plugin to reach, and asking says so");
            Assert.That(RewardedAds.PlatformFor(RuntimePlatform.IPhonePlayer), Is.EqualTo(AdPlatform.Ios), "an iPhone loads the iOS app's unit");
            Assert.That(RewardedAds.PlatformFor(RuntimePlatform.Android), Is.EqualTo(AdPlatform.Android));
            Assert.That(new AndroidAdNetwork().Available, Is.False, "off an Android player there is no AdMob to reach, and asking says so");
        }

        sealed class Network : IAdNetwork
        {
            public bool Present;
            public bool Available => Present;
            public string AppId => RealApp;
            public bool PrivacyOptionsRequired => false;
            public bool IsLoaded(string unitId, AdAudience audience) => false;
            public Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm) => throw new NotSupportedException();
            public Awaitable<AdNetworkResult> ShowPrivacyOptions() => throw new NotSupportedException();
            public Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience) => throw new NotSupportedException();
            public Awaitable<AdNetworkResult> Show(string userId, string customData) => throw new NotSupportedException();
        }

        static IRewardedAds Ads(bool sdk, string unit) => new RewardedAds(new RewardedAds.Wiring { Network = new Network { Present = sdk }, Unit = () => unit });

        [Test]
        public void TheOffersHideWithoutAUnitWithoutTheSdkOrWithTheFlagOff()
        {
            var on = AppConfig.From(JToken.Parse("{\"flags\":{\"rewarded_ads\":true}}"));
            var off = AppConfig.From(JToken.Parse("{\"flags\":{\"rewarded_ads\":false}}"));
            Assert.That(AdOffer.ShouldShow(Ads(true, RealUnit), on), Is.True);
            Assert.That(AdOffer.ShouldShow(Ads(true, null), on), Is.False, "no rewarded unit for this build: nothing to load");
            Assert.That(AdOffer.ShouldShow(Ads(false, RealUnit), on), Is.False, "a build without the ads SDK (no AdMob app id)");
            Assert.That(AdOffer.ShouldShow(Ads(true, RealUnit), off), Is.False, "the server's rewarded_ads flag closes the offers without a build");
            Assert.That(AdOffer.ShouldShow(null, on), Is.False);
        }

        [Test]
        public void AnIphoneShowsTheAdOffersWhereAnAdCanPlayAsAndroidDoes()
        {
            var savedAds = RewardedAds.Shared;
            var savedConfig = AppConfig.Current;
            bool savedIos = PlatformRules.Ios;
            try
            {
                RewardedAds.Shared = Ads(true, RealUnit);
                AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"flags\":{\"rewarded_ads\":true}}")));
                PlatformRules.Ios = false;
                Assert.That(AdOffer.Shown, Is.True, "on Android, ads that can play and the server's flag show the offers");
                PlatformRules.Ios = true;
                Assert.That(AdOffer.Shown, Is.True,
                    "from iPhone build 10 the shop and the rooms lobby offer ads on the same terms (owner, 30 October 2026)");
                AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"flags\":{\"rewarded_ads\":false}}")));
                Assert.That(AdOffer.Shown, Is.False, "and the server's rewarded_ads flag closes them there too");
            }
            finally
            {
                PlatformRules.Ios = savedIos;
                AppConfig.Adopt(savedConfig);
                RewardedAds.Shared = savedAds;
            }
        }

        [Test]
        public void TheCreditLineIsTheServersAmount()
        {
            var economy = EconomyNumbers.From(JToken.Parse("{\"ad_coins\":75,\"ad_room_cards\":2}"));
            Assert.That(AdOffer.CreditLine(AdRewards.Coins, economy), Is.EqualTo("+75 coins"), "the served payout, never a copy of it");
            Assert.That(AdOffer.CreditLine(AdRewards.RoomCard, economy), Is.EqualTo("+2 room cards"));
            Assert.That(AdOffer.CreditLine(AdRewards.RoomCard, new EconomyNumbers()), Is.EqualTo("+1 room card"));
        }

        [Test]
        public void TheAdMobAppIdIsInTheManifestOrTheAppCrashesAtLaunch()
        {
            XNamespace android = "http://schemas.android.com/apk/res/android";
            var manifest = XDocument.Load(RepoPath(AdsLib + "AndroidManifest.xml"));
            var meta = manifest.Descendants("meta-data").ToDictionary(e => (string)e.Attribute(android + "name"), e => (string)e.Attribute(android + "value"));
            Assert.That(meta.TryGetValue("com.google.android.gms.ads.APPLICATION_ID", out var id), Is.True,
                "the Google Mobile Ads SDK reads APPLICATION_ID at process start and crashes the app without it");
            Assert.That(id, Is.EqualTo("${admobAppId}"), "filled in by Gradle from the build's id, never typed into the manifest");
            Assert.That(meta.TryGetValue("com.google.android.gms.ads.DELAY_APP_MEASUREMENT_INIT", out var delay) && delay == "true", Is.True,
                "nothing measured before the consent the first ad request waits for");

            var bare = XDocument.Load(RepoPath(AdsLib + "manifest-without-ads.xml"));
            Assert.That(bare.Descendants("meta-data"), Is.Empty, "a build without an id carries no APPLICATION_ID for nothing to read");

            string gradle = Read(AdsLib + "build.gradle");
            Assert.That(gradle, Does.Contain("findProperty('" + AdMobIds.GradleProperty + "')"), "the module reads the property AdMobBuild writes");
            Assert.That(gradle, Does.Contain("manifestPlaceholders['admobAppId']"));
            Assert.That(Regex.IsMatch(gradle, @"if \(withAds\) \{\s*implementation 'com\.google\.android\.gms:play-services-ads:[\d.]+'"), Is.True,
                "with no id the SDK is not a dependency at all: its init provider is what crashes on a missing id");
            Assert.That(gradle, Does.Contain("withAds ? 'AndroidManifest.xml' : 'manifest-without-ads.xml'"));
            Assert.That(gradle, Does.Contain("java.srcDirs = withAds ? ['src'] : []"), "and no bridge that would reach for the missing SDK");
        }

        [Test]
        public void TheAdsBridgeIsKeptFromR8()
        {
            var rules = Read(AdsLib + "proguard-rules.pro").Split('\n').Select(l => l.Trim()).ToList();
            Assert.That(rules, Does.Contain("-keep class in.vickyapp.carromguys.ads.** { *; }"),
                "only JNI reaches AdsBridge: without this R8 strips it, and ads fail in release builds only");
            Assert.That(rules, Does.Contain("-keep interface in.vickyapp.carromguys.ads.** { *; }"), "the Callback the AndroidJavaProxy implements, too");
            Assert.That(Read(AdsLib + "build.gradle"), Does.Contain("consumerProguardFiles 'proguard-rules.pro'"));
        }

        [Test]
        public void TheBridgeHasEveryMethodAndStatusTheGameUses()
        {
            string java = Read(AdsLib + "src/in/vickyapp/carromguys/ads/AdsBridge.java");
            var methods = new HashSet<string>(Regex.Matches(java, @"public static \w+ (\w+)\(").Cast<Match>().Select(m => m.Groups[1].Value));
            foreach (var name in AndroidAdNetwork.BridgeMethods)
                Assert.That(methods, Does.Contain(name), $"AndroidAdNetwork calls AdsBridge.{name} by name; JNI fails on the phone if it is not there");
            var words = Regex.Matches(java, @"public static final String \w+ = ""(\w+)"";").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.That(words, Is.Not.Empty);
            foreach (var word in words.Where(w => w != "failed"))
                Assert.That(AndroidAdNetwork.ParseStatus(word), Is.Not.EqualTo(AdNetworkStatus.Failed), $"the bridge's '{word}' must mean something to the game");
            Assert.That(java, Does.Contain("setCustomData(customData)"), "the server's ticket rides to AdMob as SSV custom data");
            Assert.That(java, Does.Contain("setTagForUnderAgeOfConsent(underAgeOfConsent)"), "Google's consent request hears the player's age");
        }

        [Test]
        public void NoPlayerUnderEighteenIsShownPersonalisedAds()
        {
            string java = Read(AdsLib + "src/in/vickyapp/carromguys/ads/AdsBridge.java");
            string Branch(string start, string end)
            {
                int i = java.IndexOf(start, StringComparison.Ordinal);
                Assert.That(i, Is.GreaterThan(0), $"AdsBridge.configuration has the branch {start}");
                int j = java.IndexOf(end, i + start.Length, StringComparison.Ordinal);
                Assert.That(j, Is.GreaterThan(i), $"the branch {start} ends at {end}");
                return java.Substring(i, j - i);
            }
            string child = Branch("if (\"child\".equals(audience))", "} else if (\"teen\"");
            string teen = Branch("else if (\"teen\".equals(audience))", "} else {");
            foreach (var (who, branch) in new[] { ("under 13", child), ("13 to 17", teen) })
            {
                Assert.That(branch, Does.Contain("PublisherPrivacyPersonalizationState.DISABLED"),
                    $"{who}: India's DPDP Act bars targeted ads at under-18s, and the privacy policy promises under-13s non-personalised ads");
                Assert.That(branch, Does.Contain("TAG_FOR_UNDER_AGE_OF_CONSENT_TRUE"), $"{who}: under the age of consent");
            }
            Assert.That(child, Does.Contain("AgeRestrictedTreatment.CHILD").And.Contain("TAG_FOR_CHILD_DIRECTED_TREATMENT_TRUE").And.Contain("MAX_AD_CONTENT_RATING_G"),
                "under 13 is child-directed (COPPA) and rated G");
            Assert.That(teen, Does.Contain("AgeRestrictedTreatment.TEEN").And.Contain("MAX_AD_CONTENT_RATING_T"), "13 to 17 gets Google's teen treatment, rated T");
        }

        [Test]
        public void AChildsAgeSettingsAreInPlaceBeforeTheAdsSdkStarts()
        {
            string java = Read(AdsLib + "src/in/vickyapp/carromguys/ads/AdsBridge.java");
            int load = java.IndexOf("public static void load(", StringComparison.Ordinal);
            Assert.That(load, Is.GreaterThan(0), "AdsBridge.load is where the SDK is started");
            int configured = java.IndexOf("MobileAds.setRequestConfiguration(configuration(audience))", load, StringComparison.Ordinal);
            int started = java.IndexOf("initialise(activity", load, StringComparison.Ordinal);
            Assert.That(configured, Is.GreaterThan(load).And.LessThan(started),
                "MobileAds.initialize reads the child-directed and under-age tags: a child's first ad must not start the SDK without them");
            int init = java.IndexOf("MobileAds.initialize(", StringComparison.Ordinal);
            Assert.That(init, Is.GreaterThan(0));
            Assert.That(java.IndexOf("MAIN.post(", init, StringComparison.Ordinal), Is.GreaterThan(init),
                "the SDK may answer its start on a thread of its own; the ad is requested on the main thread");
        }

        [Test]
        public void TheRewardedUnitFromRemoteConfigIsEmptyOrAnAdMobUnit()
        {
            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string> { ["admob_rewarded_unit_android"] = " " + RealUnit + " " }, refused);
            Assert.That(c.AdMobRewardedUnitAndroid, Is.EqualTo(RealUnit));
            Assert.That(refused, Is.Empty);
            c = ClientConfig.From(new Dictionary<string, string> { ["admob_rewarded_unit_android"] = RealApp }, refused);
            Assert.That(c.AdMobRewardedUnitAndroid, Is.EqualTo(AdMobIds.OwnerRewardedUnitAndroid), "an app id pasted where the unit goes is refused, and the compiled unit stays");
            Assert.That(refused, Is.EqualTo(new[] { "admob_rewarded_unit_android" }));
            Assert.That(ClientConfig.Defaults.AdMobRewardedUnitAndroid, Is.EqualTo(AdMobIds.OwnerRewardedUnitAndroid),
                "the owner's unit is compiled in, so a launch before Remote Config answers still offers ads");
        }

        [Test]
        public void TheOwnersIdsAreARealAppAndUnitOfOneAccount()
        {
            Assert.That(AdMobIds.ForBuild(false, AdMobIds.OwnerAppIdAndroid, out var error), Is.EqualTo(AdMobIds.OwnerAppIdAndroid),
                "a release falls back to the owner's app id; one the build refuses would fail every release");
            Assert.That(error, Is.Null);
            Assert.That(AdMobIds.IsUnitId(AdMobIds.OwnerRewardedUnitAndroid) && !AdMobIds.IsSample(AdMobIds.OwnerRewardedUnitAndroid), Is.True);
            Assert.That(AdMobIds.RewardedUnit(false, AdMobIds.OwnerAppIdAndroid, ClientConfig.Defaults.AdMobRewardedUnitAndroid, new AdRules()),
                Is.EqualTo(AdMobIds.OwnerRewardedUnitAndroid), "AdMob serves a unit only to its own account's app id");
        }
    }
}
