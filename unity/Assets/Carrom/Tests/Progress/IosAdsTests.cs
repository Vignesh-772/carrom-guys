// Rewarded ads on the iPhone (from build 10). What they protect: an iPhone
// release carries the owner's iOS AdMob ids and never Google's samples or the
// Android app's; Apple's tracking prompt is shown to adults only, once, on a
// tap, after Google's consent and before the first ad request, and only an
// adult who allowed tracking gets personalised ads; the plugin has every
// function the game calls; an export with ads carries the app id, Google's
// SKAdNetwork ids, an honest tracking purpose string and the ads data in its
// privacy manifest, and gets the ads SDKs as pinned Swift packages of
// UnityFramework (once, however often the post-process runs), while an export
// without an id gets none of it.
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
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class IosAdsTests
    {
        const string PluginPath = "unity/Assets/Plugins/iOS/CarromAds.mm";
        const string NetworkPath = "unity/Assets/Carrom/Game/Services/Online/IosAdNetwork.cs";

        static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relative));

        static string Read(string relative) => File.ReadAllText(RepoPath(relative));

        static IReadOnlyList<string> SkAdNetworks() => IosBuild.SkAdNetworkIds(Read("unity/" + IosBuild.SkAdNetworkFile));

        // ---- AdMob's ids ----

        [Test]
        public void AnIphoneReleaseCarriesTheOwnersIosAppIdAndNeverASampleOrTheAndroidAppsId()
        {
            Assert.That(AdMobIds.ForBuild(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, out var error), Is.EqualTo(AdMobIds.OwnerAppIdIos),
                "the owner's iOS app id is what a release falls back to; one the build refused would fail every release");
            Assert.That(error, Is.Null);
            Assert.That(AdMobIds.ForBuild(AdPlatform.Ios, false, AdMobIds.SampleAppIdIos, out error), Is.Null,
                "a release with Google's sample id would show players test ads and earn nothing");
            Assert.That(error, Does.Contain("sample"));
            Assert.That(AdMobIds.ForBuild(AdPlatform.Ios, false, AdMobIds.OwnerAppIdAndroid, out error), Is.Null,
                "AdMob serves an app id's own platform only: the Android id in an iPhone build would show no ads at all");
            Assert.That(error, Does.Contain("Android"));
            Assert.That(AdMobIds.ForBuild(AdPlatform.Android, false, AdMobIds.OwnerAppIdIos, out _), Is.Null, "and the other way round");
            Assert.That(AdMobIds.ForBuild(AdPlatform.Ios, true, null, out _), Is.EqualTo(AdMobIds.SampleAppIdIos),
                "a development iPhone build gets Google's iOS sample, as Android's gets Android's");
            Assert.That(AdMobIds.ForBuild(AdPlatform.Ios, false, "", out error), Is.EqualTo(""),
                "an empty id builds an iPhone release without the ads SDK: no offers");
            Assert.That(error, Is.Null);
        }

        [Test]
        public void TheOwnersIosIdsAreARealAppAndUnitOfOneAccountAndGooglesSamplesAreSamples()
        {
            foreach (var id in new[] { AdMobIds.OwnerAppIdIos, AdMobIds.SampleAppIdIos })
                Assert.That(AdMobIds.IsAppId(id), Is.True, $"{id} has an AdMob app id's shape");
            foreach (var id in new[] { AdMobIds.OwnerRewardedUnitIos, AdMobIds.SampleRewardedUnitIos })
                Assert.That(AdMobIds.IsUnitId(id), Is.True, $"{id} has an AdMob unit id's shape");
            Assert.That(AdMobIds.IsSample(AdMobIds.OwnerAppIdIos) || AdMobIds.IsSample(AdMobIds.OwnerRewardedUnitIos), Is.False);
            Assert.That(AdMobIds.IsSample(AdMobIds.SampleAppIdIos) && AdMobIds.IsSample(AdMobIds.SampleRewardedUnitIos), Is.True,
                "Google's iOS samples are recognised as samples, so a release refuses them");
            Assert.That(AdMobIds.Publisher(AdMobIds.OwnerRewardedUnitIos), Is.EqualTo(AdMobIds.Publisher(AdMobIds.OwnerAppIdIos)),
                "AdMob serves a unit only to an app of its own account");
            Assert.That(AdMobIds.OwnerAppIdIos, Is.Not.EqualTo(AdMobIds.OwnerAppIdAndroid), "the iPhone app is its own app in AdMob");
            Assert.That(AdMobIds.Publisher(AdMobIds.OwnerAppIdIos), Is.EqualTo(AdMobIds.Publisher(AdMobIds.OwnerAppIdAndroid)),
                "both apps are the owner's one account, whose app-ads.txt line covers both");
        }

        [Test]
        public void AnIphoneReleaseLoadsOnlyTheIosUnitOfItsOwnAccountThatTheServerCredits()
        {
            var any = new AdRules();
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, ClientConfig.Defaults.AdMobRewardedUnitIos, any),
                Is.EqualTo(AdMobIds.OwnerRewardedUnitIos), "a release loads the owner's iOS unit by default");
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, AdMobIds.OwnerRewardedUnitAndroid, any), Is.Null,
                "the Android unit belongs to the Android app: AdMob would serve it nothing on an iPhone");
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, AdMobIds.SampleRewardedUnitIos, any), Is.Null,
                "Google's sample unit must not reach players");
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.SampleAppIdIos, AdMobIds.OwnerRewardedUnitIos, any), Is.Null);
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, null, AdMobIds.OwnerRewardedUnitIos, any), Is.Null,
                "a build without the ads SDK has nothing to load it with");
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, true, AdMobIds.SampleAppIdIos, AdMobIds.OwnerRewardedUnitIos, any),
                Is.EqualTo(AdMobIds.SampleRewardedUnitIos), "development iPhone builds load Google's iOS test unit");

            AdRules Server(string units) => AppConfig.From(JToken.Parse("{\"ads\":{\"rewarded_ad_units\":" + units + "}}")).Ads;
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, AdMobIds.OwnerRewardedUnitIos, Server("[\"4634125324\"]")), Is.Null,
                "until the owner adds 3657303192 to ads.rewarded_ad_units, the server refuses its callbacks, so no iPhone offers an ad");
            Assert.That(AdMobIds.RewardedUnit(AdPlatform.Ios, false, AdMobIds.OwnerAppIdIos, AdMobIds.OwnerRewardedUnitIos, Server("[\"4634125324\",\"3657303192\"]")),
                Is.EqualTo(AdMobIds.OwnerRewardedUnitIos), "with both units listed, both platforms offer ads");
        }

        // ---- Remote Config and the store's rules ----

        [Test]
        public void TheIosRewardedUnitIsItsOwnRemoteConfigKeyDefaultingToTheOwnersIosUnit()
        {
            Assert.That(ClientConfig.Keys, Does.Contain("admob_rewarded_unit_ios"));
            Assert.That(ClientConfig.Defaults.AdMobRewardedUnitIos, Is.EqualTo(AdMobIds.OwnerRewardedUnitIos),
                "the iPhone app has no Remote Config yet, so the compiled default is what every iPhone loads");
            Assert.That(ClientConfig.Defaults.AdMobRewardedUnit(AdPlatform.Ios), Is.EqualTo(AdMobIds.OwnerRewardedUnitIos));
            Assert.That(ClientConfig.Defaults.AdMobRewardedUnit(AdPlatform.Android), Is.EqualTo(AdMobIds.OwnerRewardedUnitAndroid));

            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string> { ["admob_rewarded_unit_ios"] = " " + AdMobIds.OwnerRewardedUnitIos + " " }, refused);
            Assert.That(c.AdMobRewardedUnitIos, Is.EqualTo(AdMobIds.OwnerRewardedUnitIos));
            Assert.That(ClientConfig.From(new Dictionary<string, string> { ["admob_rewarded_unit_ios"] = "" }).AdMobRewardedUnitIos, Is.Empty,
                "empty is how the console hides the iPhone's offers");
            c = ClientConfig.From(new Dictionary<string, string> { ["admob_rewarded_unit_ios"] = AdMobIds.OwnerAppIdIos }, refused);
            Assert.That(c.AdMobRewardedUnitIos, Is.EqualTo(AdMobIds.OwnerRewardedUnitIos), "an app id pasted where the unit goes is refused; the compiled unit stays");
            Assert.That(refused, Is.EqualTo(new[] { "admob_rewarded_unit_ios" }));
            Assert.That(c.AdMobRewardedUnitAndroid, Is.EqualTo(AdMobIds.OwnerRewardedUnitAndroid), "the two platforms' units are separate settings");

            var template = JObject.Parse(Read("remoteconfig/remoteconfig.template.json"));
            string templated = (string)template.SelectToken("parameterGroups.Ads.parameters.admob_rewarded_unit_ios.defaultValue.value");
            Assert.That(templated, Is.EqualTo(ClientConfig.Defaults.AdMobRewardedUnitIos),
                "the template's default is the compiled one, so publishing it changes nothing on any phone");
        }

        [Test]
        public void AnIphoneOffersRewardedAdsButStillNoCoinPacks()
        {
            bool saved = PlatformRules.Ios;
            try
            {
                PlatformRules.Ios = true;
                Assert.That(PlatformRules.RewardedAds, Is.True, "iPhone build 10 offers ads (owner, 30 October 2026), behind the SDK, a unit and the server's flag");
                Assert.That(PlatformRules.CoinPacks, Is.False, "coin packs still need Apple's in-app purchase, which the server cannot verify yet");
            }
            finally
            {
                PlatformRules.Ios = saved;
            }
        }

        // ---- Apple's tracking prompt ----

        [TestCase(AdAudience.Adult, TrackingStatus.NotDetermined, false, true, false, TestName = "AnAdultIOSHasNoAnswerForIsAskedOnce")]
        [TestCase(AdAudience.Adult, TrackingStatus.NotDetermined, true, false, false, TestName = "AnAdultAlreadyAskedIsNeverAskedAgainAndGetsNonPersonalisedAds")]
        [TestCase(AdAudience.Adult, TrackingStatus.Authorized, false, false, true, TestName = "AnAdultWhoAllowedTrackingGetsPersonalisedAds")]
        [TestCase(AdAudience.Adult, TrackingStatus.Authorized, true, false, true, TestName = "AnAdultWhoAllowedTrackingKeepsPersonalisedAdsAfterTheOneAsk")]
        [TestCase(AdAudience.Adult, TrackingStatus.Denied, false, false, false, TestName = "AnAdultWhoSaidNoGetsNonPersonalisedAds")]
        [TestCase(AdAudience.Adult, TrackingStatus.Restricted, false, false, false, TestName = "AnAdultWhosePhoneForbidsAskingGetsNonPersonalisedAds")]
        [TestCase(AdAudience.Adult, TrackingStatus.Unavailable, false, false, false, TestName = "WithoutTrackingTransparencyAdsAreNonPersonalised")]
        [TestCase(AdAudience.Teen, TrackingStatus.NotDetermined, false, false, false, TestName = "ATeenIsNeverAsked")]
        [TestCase(AdAudience.Teen, TrackingStatus.Authorized, false, false, false, TestName = "ATeenGetsNonPersonalisedAdsEvenWhereAnAdultAllowedTracking")]
        [TestCase(AdAudience.Child, TrackingStatus.NotDetermined, false, false, false, TestName = "AChildIsNeverAsked")]
        [TestCase(AdAudience.Child, TrackingStatus.Authorized, false, false, false, TestName = "AChildGetsNonPersonalisedAdsEvenWhereAnAdultAllowedTracking")]
        public void TheTrackingDecision(AdAudience audience, TrackingStatus status, bool askedBefore, bool ask, bool personalised)
        {
            Assert.That(AdTracking.ShouldAsk(audience, status, askedBefore), Is.EqualTo(ask),
                $"{audience}, {status}, asked before {askedBefore}: Apple's prompt is for adults iOS has no answer for, once per install");
            Assert.That(AdTracking.Personalised(audience, status), Is.EqualTo(personalised),
                $"{audience}, {status}: only an adult who allowed tracking gets personalised ads (owner, 31 October 2026)");
        }

        [Test]
        public void AnAccountWithNoKnownAgeIsTreatedAsAChildAndNeverAsked()
        {
            foreach (var bracket in new[] { null, "", "unknown", "under_13", "under_18" })
            {
                var audience = AdAudiences.For(bracket);
                Assert.That(audience, Is.Not.EqualTo(AdAudience.Adult), $"bracket '{bracket}' is a minor's");
                Assert.That(AdTracking.ShouldAsk(audience, TrackingStatus.NotDetermined, false), Is.False, $"bracket '{bracket}': never prompted");
                Assert.That(AdTracking.Personalised(audience, TrackingStatus.Authorized), Is.False, $"bracket '{bracket}': never personalised");
            }
            Assert.That(AdTracking.FromNative(3), Is.EqualTo(TrackingStatus.Authorized));
            Assert.That(AdTracking.FromNative(7), Is.EqualTo(TrackingStatus.Unavailable), "a status this build does not know is not a yes");
        }

        /// <summary>CarromAds.mm as the game sees it: calls answered at once, Apple's prompt answered as the player would.</summary>
        sealed class FakePlugin : IIosAdsPlugin
        {
            public string Id = AdMobIds.OwnerAppIdIos;
            public bool MayRequestAds = true;
            public TrackingStatus Status = TrackingStatus.NotDetermined;
            /// <summary>What the player taps on Apple's prompt.</summary>
            public TrackingStatus PlayerSays = TrackingStatus.Authorized;
            public readonly List<string> Calls = new List<string>();
            public readonly List<(bool UnderAgeOfConsent, bool Form)> Consents = new List<(bool, bool)>();
            public readonly List<(string Unit, string Audience, bool Personalised)> Loads = new List<(string, string, bool)>();
            public readonly List<(string User, string Data)> Shown = new List<(string, string)>();
            readonly Dictionary<int, string> _answers = new Dictionary<int, string>();
            int _next;
            bool _loaded;

            int Answer(string answer)
            {
                _answers[++_next] = answer;
                return _next;
            }

            public string AppId => Id;

            public int GatherConsent(bool underAgeOfConsent, bool mayShowForm)
            {
                Calls.Add("consent");
                Consents.Add((underAgeOfConsent, mayShowForm));
                return Answer("ok\t" + (MayRequestAds ? "true" : "false") + "\t");
            }

            public bool PrivacyOptionsRequired => true;

            public int ShowPrivacyOptions()
            {
                Calls.Add("privacy");
                return Answer("ok\t\t");
            }

            public TrackingStatus Tracking => Status;

            public int RequestTracking()
            {
                Calls.Add("tracking");
                if (Status == TrackingStatus.NotDetermined) Status = PlayerSays;
                return Answer("ok\t" + (int)Status + "\t");
            }

            public bool IsLoaded(string unitId, string audience, bool personalised) => _loaded;

            public int Load(string unitId, string audience, bool personalised)
            {
                Calls.Add("load");
                Loads.Add((unitId, audience, personalised));
                _loaded = true;
                return Answer("ok\t\t");
            }

            public int Show(string userId, string customData)
            {
                Calls.Add("show");
                Shown.Add((userId, customData));
                if (!_loaded) return Answer("not_ready\t\tno ad loaded");
                _loaded = false;
                return Answer("earned\t\t");
            }

            public string Take(int call)
            {
                if (!_answers.TryGetValue(call, out var answer)) return null;
                _answers.Remove(call);
                return answer;
            }

            public void Forget(int call) => _answers.Remove(call);
        }

        FakePlugin _plugin;
        bool _asked;

        IosAdNetwork Network() => new IosAdNetwork(_plugin, () => _asked, () => _asked = true);

        [SetUp]
        public void SetUp()
        {
            _plugin = new FakePlugin();
            _asked = false;
        }

        static T Done<T>(Awaitable<T> work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fake plugin answers at once, so the flow has run to its end");
            return awaiter.GetResult();
        }

#pragma warning disable CS1998 // The fake server answers at once.
        sealed class Server
        {
            public long Coins = 100;
            public readonly List<string> Tickets = new List<string>();
            public async Awaitable<AdTicket> Ticket(string reward)
            {
                Tickets.Add(reward);
                return new AdTicket { Ticket = "ticket-" + Tickets.Count, ExpiresAt = DateTime.UtcNow.AddHours(1) };
            }

            public async Awaitable<Wallet> Wallet() => new Wallet { Coins = Coins };
        }

        static async Awaitable Sleep(float seconds) { }
#pragma warning restore CS1998

        RewardedAds Ads(Server server, string bracket) => new RewardedAds(new RewardedAds.Wiring
        {
            Network = Network(),
            Unit = () => AdMobIds.OwnerRewardedUnitIos,
            User = () => new UserInfo { Id = "u1", PublicId = "K7Q2MX", AgeBracket = bracket },
            Ticket = server.Ticket,
            Wallet = server.Wallet,
            Sleep = Sleep,
        });

        [TestCase(TrackingStatus.Authorized, true, TestName = "AnAdultsFirstTapAsksGoogleThenAppleThenLoadsAPersonalisedAdWhenAllowed")]
        [TestCase(TrackingStatus.Denied, false, TestName = "AnAdultsFirstTapAsksGoogleThenAppleThenLoadsANonPersonalisedAdWhenRefused")]
        public void AnAdultsFirstTap(TrackingStatus answer, bool personalised)
        {
            _plugin.PlayerSays = answer;
            var server = new Server();
            Done(Ads(server, "adult").Show(AdRewards.Coins, AdPlacements.Shop));
            Assert.That(_plugin.Calls.Take(3), Is.EqualTo(new[] { "consent", "tracking", "load" }),
                "Google's consent first, then Apple's prompt, and only then the first ad request (owner's order)");
            Assert.That(_plugin.Consents[0], Is.EqualTo((false, true)), "an adult is not under the age of consent, and a tap may show Google's form");
            Assert.That(_plugin.Loads.Single(), Is.EqualTo((AdMobIds.OwnerRewardedUnitIos, "adult", personalised)),
                $"the player said {answer}: personalised only on a yes");
            Assert.That(_plugin.Shown.Single(), Is.EqualTo(("K7Q2MX", "ticket-1")),
                "AdMob's server-side verification carries the public id and the server's ticket, as on Android");
            Assert.That(_asked, Is.True, "the install remembers it asked");
        }

        [Test]
        public void ThePromptIsShownOncePerInstallWhateverIOSSaysAfter()
        {
            _plugin.Status = TrackingStatus.NotDetermined;
            _plugin.PlayerSays = TrackingStatus.NotDetermined; // the prompt came and went without an answer
            var network = Network();
            Assert.That(Done(network.GatherConsent(AdAudience.Adult, mayShowForm: true)).MayRequestAds, Is.True);
            Assert.That(Done(network.GatherConsent(AdAudience.Adult, mayShowForm: true)).MayRequestAds, Is.True);
            Assert.That(_plugin.Calls.Count(c => c == "tracking"), Is.EqualTo(1), "asked once, never again (owner)");
            Done(network.Load(AdMobIds.OwnerRewardedUnitIos, AdAudience.Adult));
            Assert.That(_plugin.Loads.Single().Personalised, Is.False, "an adult with no answer gets non-personalised ads");
        }

        [Test]
        public void APreloadNeverShowsApplesPromptAndWaitsForTheTap()
        {
            var network = Network();
            var consent = Done(network.GatherConsent(AdAudience.Adult, mayShowForm: false));
            Assert.That(consent.MayRequestAds, Is.False, "no ad is requested for an adult before Apple's prompt, and a preload must not show it");
            Assert.That(_plugin.Calls, Is.EqualTo(new[] { "consent" }), "Google's update only: no form, no prompt");
            Assert.That(_asked, Is.False, "the one ask is kept for the tap");

            _plugin.Status = TrackingStatus.Denied;
            Assert.That(Done(network.GatherConsent(AdAudience.Adult, mayShowForm: false)).MayRequestAds, Is.True,
                "once iOS has an answer, a preload may load (non-personalised here)");
        }

        [TestCase("under_13", "child")]
        [TestCase("under_18", "teen")]
        [TestCase(null, "child")]
        public void AMinorIsNeverPromptedAndGetsNonPersonalisedAdsEvenWhereAnAdultAllowedTracking(string bracket, string wire)
        {
            _plugin.Status = TrackingStatus.Authorized; // an adult on this iPhone said yes before
            var server = new Server();
            Done(Ads(server, bracket).Show(AdRewards.RoomCard, AdPlacements.Rooms));
            Assert.That(_plugin.Calls, Does.Not.Contain("tracking"), $"bracket '{bracket}': Apple's prompt is never shown to a minor");
            Assert.That(_plugin.Consents[0].UnderAgeOfConsent, Is.True, "Google's consent hears the player is under the age of consent, as on Android");
            Assert.That(_plugin.Loads.Single(), Is.EqualTo((AdMobIds.OwnerRewardedUnitIos, wire, false)),
                "the child or teen request settings, never personalised (DPDP s. 9(3), the privacy policy)");
        }

        [Test]
        public void NoPromptWhereGoogleSaysNoAdMayBeRequested()
        {
            _plugin.MayRequestAds = false;
            var consent = Done(Network().GatherConsent(AdAudience.Adult, mayShowForm: true));
            Assert.That(consent.MayRequestAds, Is.False);
            Assert.That(_plugin.Calls, Is.EqualTo(new[] { "consent" }), "the one prompt is not spent on a player who will see no ad");
        }

        [Test]
        public void WithoutTheAdsSdkTheIphoneOffersNoAdAndAsksNothing()
        {
            _plugin.Id = null;
            var network = Network();
            Assert.That(network.Available, Is.False, "an export with no AdMob app id has no ads SDK");
            Assert.That(Done(network.GatherConsent(AdAudience.Adult, true)).Status, Is.EqualTo(AdNetworkStatus.Unavailable));
            Assert.That(network.PrivacyOptionsRequired, Is.False);
            Assert.That(_plugin.Calls, Is.Empty);
            var real = new IosAdNetwork(new IosAdsPlugin(), () => false, () => { });
            Assert.That(real.Available, Is.False, "off an iPhone there is no plugin, and asking says so instead of failing");
            Assert.That(Done(real.Load(AdMobIds.OwnerRewardedUnitIos, AdAudience.Adult)).Status, Is.EqualTo(AdNetworkStatus.Unavailable));
        }

        [Test]
        public void SettingsOffersGooglesPrivacyChoicesWhereGoogleSaysSo()
        {
            var network = Network();
            Assert.That(network.PrivacyOptionsRequired, Is.True, "the plugin's answer reaches Settings' Privacy choices row");
            Assert.That(Done(network.ShowPrivacyOptions()).Ok, Is.True);
            Assert.That(_plugin.Calls, Is.EqualTo(new[] { "privacy" }));
        }

        // ---- The plugin ----

        [Test]
        public void ThePluginHasEveryFunctionTheGameCallsAndSaysOnlyWordsItKnows()
        {
            string mm = Read(PluginPath);
            var defined = new HashSet<string>(Regex.Matches(mm, @"^(?:int|void|const char\*) (CarromAds\w+)\(", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value));
            var imported = Regex.Matches(Read(NetworkPath), @"static extern \w+ (CarromAds\w+)\(").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.That(imported, Is.Not.Empty);
            foreach (var name in imported)
                Assert.That(defined, Does.Contain(name), $"IosAdNetwork imports {name}; the iPhone build fails to link if CarromAds.mm does not define it");
            int externC = mm.IndexOf("extern \"C\" {", StringComparison.Ordinal);
            foreach (var name in imported)
                Assert.That(mm.IndexOf(name + "(", externC, StringComparison.Ordinal), Is.GreaterThan(externC),
                    $"{name} is defined inside extern \"C\", or C++ name mangling hides it from [DllImport]");

            var words = Regex.Matches(mm, @"static NSString\* const CarromAds\w+ = @""(\w+)"";").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.That(words, Has.Count.GreaterThanOrEqualTo(6));
            foreach (var word in words.Where(w => w != "failed"))
                Assert.That(AdNetworkResult.StatusOf(word), Is.Not.EqualTo(AdNetworkStatus.Failed), $"the plugin's '{word}' must mean something to the game");
            var parsed = IosAdNetwork.Parse("no_fill\t1\tNo ad to show.");
            Assert.That((parsed.Status, parsed.Value, parsed.Message), Is.EqualTo((AdNetworkStatus.NoFill, "1", "No ad to show.")));
            Assert.That(IosAdNetwork.Parse("ok\t\t").Value, Is.Null, "an empty field is no value");
        }

        [Test]
        public void ThePluginSendsTheTicketAndTheAgeSettingsAndTurnsOffPersonalisationWhenTold()
        {
            string mm = Read(PluginPath);
            Assert.That(mm, Does.Contain("ssv.userIdentifier = ").And.Contain("ssv.customRewardString = "),
                "AdMob's server-side verification carries the player's public id and the server's ticket");
            Assert.That(mm, Does.Contain("parameters.tagForUnderAgeOfConsent = underAgeOfConsent"), "Google's consent request hears the player's age");
            Assert.That(mm, Does.Contain("@\"npa\" : @\"1\""), "a non-personalised request says so to AdMob");
            string define = IosBuild.AdsDefine.Split('=')[0];
            Assert.That(mm, Does.Contain("#if defined(" + define + ") && " + define),
                "the plugin's ads code hangs on the define the post-process sets with the packages, not on whether a header happens to be found");
            string Branch(string start, string end)
            {
                int i = mm.IndexOf(start, StringComparison.Ordinal);
                Assert.That(i, Is.GreaterThan(0), $"CarromAdsConfigure has the branch {start}");
                int j = mm.IndexOf(end, i + start.Length, StringComparison.Ordinal);
                Assert.That(j, Is.GreaterThan(i), $"the branch {start} ends at {end}");
                return mm.Substring(i, j - i);
            }
            string child = Branch("if ([audience isEqualToString:@\"child\"])", "else if ([audience isEqualToString:@\"teen\"])");
            string teen = Branch("else if ([audience isEqualToString:@\"teen\"])", "    else\n");
            string adult = Branch("    else\n", "#pragma clang diagnostic pop");
            foreach (var (who, branch) in new[] { ("under 13", child), ("13 to 17", teen) })
            {
                Assert.That(branch, Does.Contain("GADPublisherPrivacyPersonalizationStateDisabled"),
                    $"{who}: never personalised (DPDP s. 9(3), the privacy policy), as on Android");
                Assert.That(branch, Does.Contain("tagForUnderAgeOfConsent = @YES"), $"{who}: under the age of consent");
            }
            Assert.That(child, Does.Contain("GADAgeRestrictedTreatmentChild").And.Contain("tagForChildDirectedTreatment = @YES").And.Contain("GADMaxAdContentRatingGeneral"),
                "under 13 is child-directed (COPPA) and rated G");
            Assert.That(teen, Does.Contain("GADAgeRestrictedTreatmentTeen").And.Contain("GADMaxAdContentRatingTeen"), "13 to 17 gets Google's teen treatment, rated T");
            Assert.That(adult, Does.Contain("personalised ? GADPublisherPrivacyPersonalizationStateDefault : GADPublisherPrivacyPersonalizationStateDisabled"),
                "an adult who did not allow tracking gets non-personalised ads");
            int load = mm.IndexOf("int CarromAdsLoad(", StringComparison.Ordinal);
            int configured = mm.IndexOf("CarromAdsConfigure(who, personal);", load, StringComparison.Ordinal);
            int started = mm.IndexOf("CarromAdsStart(", load, StringComparison.Ordinal);
            Assert.That(configured, Is.GreaterThan(load).And.LessThan(started),
                "the SDK reads the child-directed and under-age tags as it starts: a child's first ad must not start it without them");
        }

        [Test]
        public void ThePluginNeedsNoObjectiveCExceptions()
        {
            string code = Regex.Replace(Read(PluginPath), @"//[^\n]*", "");
            Assert.That(code, Does.Not.Contain("@try").And.Not.Contain("@catch").And.Not.Contain("@synchronized"),
                "Unity's Xcode project compiles without Objective-C exceptions: the iPhone build fails on @try and @synchronized");
        }

        [Test]
        public void ThePluginIsBuiltIntoTheIphonePlayerOnly()
        {
            string meta = Read(PluginPath + ".meta");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+iPhone: iOS\s+second:\s+enabled: 1"), Is.True,
                "CarromAds.mm compiles into the iPhone build (UnityFramework), where the packages are linked");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+Editor: Editor\s+second:\s+enabled: 0"), Is.True, "and never into the editor");
            Assert.That(Regex.IsMatch(meta, @"- first:\s+Any:\s+second:\s+enabled: 0"), Is.True);
        }

        // ---- Info.plist and the privacy manifest ----

        [Test]
        public void AnExportWithAdsCarriesTheAppIdGooglesSkAdNetworksAndTheTrackingText()
        {
            var ids = SkAdNetworks();
            var plist = IosBuild.InfoPlistFor(AdMobIds.OwnerAppIdIos, ids);
            Assert.That(plist["GADApplicationIdentifier"], Is.EqualTo(AdMobIds.OwnerAppIdIos), "the ads SDK reads its app id from Info.plist");
            Assert.That(plist["GADDelayAppMeasurementInit"], Is.EqualTo(true), "nothing measured before the consent the first ad request waits for");
            Assert.That(plist["NSUserTrackingUsageDescription"], Is.EqualTo(IosBuild.TrackingUsage), "iOS kills an app that asks to track without a purpose string");
            var items = (IReadOnlyDictionary<string, string>[])plist["SKAdNetworkItems"];
            Assert.That(items.Select(d => d["SKAdNetworkIdentifier"]), Is.EqualTo(ids), "every id of Google's list, in its order");
            Assert.That(items[0]["SKAdNetworkIdentifier"], Is.EqualTo("cstr6suwn9.skadnetwork"), "Google's own id first");
            foreach (var key in IosBuild.InfoPlist.Keys) Assert.That(plist.ContainsKey(key), Is.True, $"{key} is still written with ads");

            var none = IosBuild.InfoPlistFor("", ids);
            foreach (var key in new[] { "GADApplicationIdentifier", "GADDelayAppMeasurementInit", "NSUserTrackingUsageDescription", "SKAdNetworkItems" })
                Assert.That(none.ContainsKey(key), Is.False, $"an export without the ads SDK has no {key}: no prompt and nothing to explain");
            Assert.That(IosBuild.InfoPlistFor(AdMobIds.SampleAppIdIos, ids)["GADApplicationIdentifier"], Is.EqualTo(AdMobIds.SampleAppIdIos),
                "a development export carries Google's sample id");
        }

        [Test]
        public void TheTrackingTextIsPlainAndHonestAndNamesNoOtherPlatform()
        {
            string text = IosBuild.TrackingUsage;
            Assert.That(text.Length, Is.InRange(40, 300), "a sentence or three, readable on Apple's prompt");
            Assert.That(text, Does.Contain("same reward"), "saying no costs nothing: App Review refuses a prompt that pays for a yes (5.1.2(i))");
            Assert.That(text, Does.Contain("not personalised"), "it says what a no means");
            foreach (var word in new[] { "Google", "Android", "Play Games", "AdMob" })
                Assert.That(text, Does.Not.Contain(word), $"iPhone text names no other platform's service ({word})");
        }

        [Test]
        public void GooglesSkAdNetworkListIsWellFormedWithItsSourceAndDate()
        {
            string text = Read("unity/" + IosBuild.SkAdNetworkFile);
            Assert.That(text, Does.Contain("https://developers.google.com/admob/ios/quick-start"), "the list says where it came from");
            Assert.That(Regex.IsMatch(text, @"# Copied: \d{1,2} \w+ 20\d\d"), Is.True, "and when, so the next person knows how stale it is");
            var ids = SkAdNetworks();
            Assert.That(ids.Count, Is.GreaterThanOrEqualTo(40), "Google lists about fifty buyers");
            Assert.That(ids, Is.Unique);
            Assert.Throws<FormatException>(() => IosBuild.SkAdNetworkIds("cstr6suwn9.skadnetwork\nnot an id\n"),
                "a mangled line fails the export instead of shipping a broken Info.plist");
        }

        static XElement ValueOf(XElement dict, string key) => (XElement)dict.Elements("key").First(k => k.Value == key).NextNode;

        static Dictionary<string, XElement> DataTypes(string manifest)
        {
            var dict = XDocument.Parse(manifest).Root.Element("dict");
            return ValueOf(dict, "NSPrivacyCollectedDataTypes").Elements("dict")
                .ToDictionary(d => ValueOf(d, "NSPrivacyCollectedDataType").Value, d => d);
        }

        [Test]
        public void AnExportWithAdsDeclaresTheAdsDataAndTrackingByTheDeviceIdAlone()
        {
            string manifest = IosBuild.PrivacyManifest(ads: true);
            var dict = XDocument.Parse(manifest).Root.Element("dict");
            Assert.That(ValueOf(dict, "NSPrivacyTracking").Name.LocalName, Is.EqualTo("false"),
                "true would need tracking domains, which iOS blocks for everyone who said no: their ads would stop");
            Assert.That(ValueOf(dict, "NSPrivacyTrackingDomains").Elements(), Is.Empty);
            var types = DataTypes(manifest);
            foreach (var type in new[] { "NSPrivacyCollectedDataTypeDeviceID", "NSPrivacyCollectedDataTypeAdvertisingData", "NSPrivacyCollectedDataTypeProductInteraction" })
                Assert.That(types.ContainsKey(type), Is.True, $"{type}: the ads SDK collects it, and the label must say so");
            var tracking = types.Where(t => ValueOf(t.Value, "NSPrivacyCollectedDataTypeTracking").Name.LocalName == "true").Select(t => t.Key).ToList();
            Assert.That(tracking, Is.EqualTo(new[] { "NSPrivacyCollectedDataTypeDeviceID" }),
                "only the advertising identifier tracks, and iOS hands it over only to an app the player allowed");
            string deviceId = ValueOf(types["NSPrivacyCollectedDataTypeDeviceID"], "NSPrivacyCollectedDataTypePurposes").ToString();
            Assert.That(deviceId, Does.Contain(IosBuild.AppFunctionality).And.Contain(IosBuild.ThirdPartyAdvertising),
                "the device ID is the welcome reward's vendor hash and the ads' identifier both");
            Assert.That(IosBuild.CollectedFor(true).Select(c => c.Type), Is.Unique, "one entry per data type");

            var plain = DataTypes(IosBuild.PrivacyManifest(ads: false));
            foreach (var type in new[] { "NSPrivacyCollectedDataTypeAdvertisingData", "NSPrivacyCollectedDataTypeProductInteraction", "NSPrivacyCollectedDataTypeCrashData" })
                Assert.That(plain.ContainsKey(type), Is.False, $"an export without ads collects no {type}: the label would claim what never happens");
            Assert.That(ValueOf(plain["NSPrivacyCollectedDataTypeDeviceID"], "NSPrivacyCollectedDataTypeTracking").Name.LocalName, Is.EqualTo("false"));
        }

        /// <summary>
        /// The ads SDK's own privacy manifest, where tool/check.sh has fetched the SDK
        /// (CARROM_GMA_FRAMEWORK, the ios-arm64 GoogleMobileAds.framework); elsewhere null.
        /// </summary>
        static string SdkManifest()
        {
            string framework = Environment.GetEnvironmentVariable("CARROM_GMA_FRAMEWORK");
            string file = string.IsNullOrEmpty(framework) ? null : Path.Combine(framework, "PrivacyInfo.xcprivacy");
            return file != null && File.Exists(file) ? File.ReadAllText(file) : null;
        }

        [Test]
        public void TheManifestDeclaresEverythingThePinnedAdsSdkDeclares()
        {
            string sdk = SdkManifest();
            if (sdk == null) Assert.Ignore("the ads SDK is fetched by tool/check.sh only (CARROM_GMA_FRAMEWORK)");
            var ours = DataTypes(IosBuild.PrivacyManifest(ads: true));
            foreach (var (type, theirs) in DataTypes(sdk))
            {
                Assert.That(ours.ContainsKey(type), Is.True, $"the SDK declares {type}; the app's manifest and its label must too");
                string Purposes(XElement d) => ValueOf(d, "NSPrivacyCollectedDataTypePurposes").ToString();
                foreach (var purpose in ValueOf(theirs, "NSPrivacyCollectedDataTypePurposes").Elements("string").Select(e => e.Value))
                    Assert.That(Purposes(ours[type]), Does.Contain(purpose), $"{type} is used for {purpose} by the SDK");
                foreach (var flag in new[] { "NSPrivacyCollectedDataTypeTracking", "NSPrivacyCollectedDataTypeLinked" })
                    if (ValueOf(theirs, flag).Name.LocalName == "true")
                        Assert.That(ValueOf(ours[type], flag).Name.LocalName, Is.EqualTo("true"), $"{type}: the SDK says {flag}");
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

        static string WithAds() => IosAdsProject.WithAdsSdks(File.ReadAllText(Trampoline("Unity-iPhone.xcodeproj/project.pbxproj")));

        /// <summary>The text of one object of a project file, from its id to the closing brace at its depth.</summary>
        static string Section(string pbxproj, string id)
        {
            int start = pbxproj.IndexOf("\t\t" + id + " ", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), $"the project has the object {id}");
            int end = pbxproj.IndexOf("\n\t\t};", start, StringComparison.Ordinal);
            return pbxproj.Substring(start, end - start);
        }

        [Test]
        public void TheAdsSdksArePinnedSwiftPackagesLinkedIntoUnityFramework()
        {
            string text = WithAds();
            var (framework, main) = IosAdsProject.Targets(text);
            foreach (var sdk in IosBuild.AdsPackages)
            {
                var reference = Regex.Match(text, @"repositoryURL = """ + Regex.Escape(sdk.Url) + @""";\s*requirement = \{\s*kind = (\w+);\s*version = ([\d.]+);");
                Assert.That(reference.Success, Is.True, $"{sdk.Url} is a remote Swift package of the project");
                Assert.That((reference.Groups[1].Value, reference.Groups[2].Value), Is.EqualTo(("exactVersion", sdk.Version)),
                    $"{sdk.Product} is pinned to exactly {sdk.Version}: an ad SDK that changes under a rebuild changes what players see");
                Assert.That(Regex.IsMatch(Section(text, framework), @"packageProductDependencies = \([^)]*/\* " + sdk.Product + @" \*/"), Is.True,
                    $"{sdk.Product} is linked into UnityFramework, where CarromAds.mm compiles");
                Assert.That(Section(text, main), Does.Not.Contain("/* " + sdk.Product + " */"),
                    "and not into the app as well: a static library linked twice duplicates its classes");
            }
            Assert.That(IosBuild.AdsPackages.Select(p => p.Version), Has.All.Match(@"^\d+\.\d+\.\d+$"), "exact versions only");
            foreach (var name in IosBuild.AdsFrameworks)
                Assert.That(IosAdsProject.FrameworkLinks(text, name + ".framework"), Is.True, $"{name} is linked: an Objective-C++ import links nothing by itself");
            string searchPaths = IosAdsProject.FrameworkSetting(text, IosAdsProject.LibrarySearchPaths);
            foreach (var path in IosBuild.SwiftLibrarySearchPaths)
                Assert.That(searchPaths, Does.Contain(path), "the SDK's Swift back-deployment libraries are found only there; the link fails without them");
            Assert.That(IosAdsProject.FrameworkSetting(text, IosAdsProject.RunpathSearchPaths), Does.Contain(IosBuild.SwiftRunPath));
            Assert.That(IosAdsProject.FrameworkSetting(text, IosAdsProject.PreprocessorDefinitions), Does.Contain(IosBuild.AdsDefine),
                "CarromAds.mm compiles the real ads code only with this; without it the export would link the SDK and offer nothing");
            Assert.That(IosAdsProject.FrameworkSetting(text, IosAdsProject.PreprocessorDefinitions), Does.Contain("$(inherited)"),
                "and any definitions the project level states still reach UnityFramework");
        }

        [Test]
        public void RunningThePostProcessTwiceAddsEachSdkOnce()
        {
            string twice = IosAdsProject.WithAdsSdks(WithAds());
            foreach (var sdk in IosBuild.AdsPackages)
                Assert.That(Regex.Matches(twice, @"repositoryURL = """ + Regex.Escape(sdk.Url) + @"""").Count, Is.EqualTo(1),
                    $"{sdk.Url} once: Unity's API adds a second reference when asked twice, and Xcode refuses the duplicate");
            string paths = IosAdsProject.FrameworkSetting(twice, IosAdsProject.LibrarySearchPaths);
            Assert.That(Regex.Matches(paths, Regex.Escape(IosBuild.SwiftLibrarySearchPaths[0])).Count, Is.EqualTo(1), "each search path once");
        }

        [Test]
        public void TheInfoPlistGetsSkAdNetworkItemsAsDictionaries()
        {
            string written = IosAdsProject.InfoPlistWith(File.ReadAllText(Trampoline("Info.plist")), IosBuild.InfoPlistFor(AdMobIds.OwnerAppIdIos, SkAdNetworks()));
            var root = XDocument.Parse(written).Root.Element("dict");
            Assert.That(ValueOf(root, "GADApplicationIdentifier").Value, Is.EqualTo(AdMobIds.OwnerAppIdIos));
            Assert.That(ValueOf(root, "GADDelayAppMeasurementInit").Name.LocalName, Is.EqualTo("true"));
            var items = ValueOf(root, "SKAdNetworkItems").Elements("dict").ToList();
            Assert.That(items.Select(d => ValueOf(d, "SKAdNetworkIdentifier").Value), Is.EqualTo(SkAdNetworks()),
                "an array of dictionaries, each with SKAdNetworkIdentifier, as Apple reads it");
            Assert.That(ValueOf(root, "NSMicrophoneUsageDescription").Value, Is.EqualTo(IosBuild.MicrophoneUsage), "the export's other entries are still there");
        }
#endif
    }
}
