// Rewarded ads (RewardedAds), with AdMob and the server faked. What they
// protect: Google's consent comes before the first ad request; a no-fill
// spends no ticket against the daily cap; the reward counts only when the
// wallet shows it, whether a read or the socket brings it; an ad closed early
// keeps its ticket for the next try, and a watched one is never used again; a
// second tap while an ad is under way does nothing; the daily cap is said in
// words; Google's test ads against the live server ask for no ticket; children
// and teens get the treatment their age calls for; and the funnel reports each
// step for telemetry.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services.Online;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class RewardedAdsTests
    {
        /// <summary>AdMob on a phone: consent, one ad at a time, and whether the player watched it.</summary>
        sealed class FakeNetwork : IAdNetwork
        {
            public bool Present = true;
            public bool ConsentGiven = true;
            public AdNetworkStatus LoadAnswer = AdNetworkStatus.Ok;
            public AdNetworkStatus ShowAnswer = AdNetworkStatus.Earned;
            /// <summary>When set, Show waits on it instead of answering at once.</summary>
            public AwaitableCompletionSource<AdNetworkResult> Holding;
            /// <summary>Runs as an ad is watched to the end: the server's side of it.</summary>
            public Action<string> Watched;
            public readonly List<string> Calls = new List<string>();
            public readonly List<(AdAudience Audience, bool Form)> Consents = new List<(AdAudience, bool)>();
            public readonly List<(string Unit, AdAudience Audience)> Loads = new List<(string, AdAudience)>();
            public readonly List<(string User, string Data)> Shown = new List<(string, string)>();
            bool _loaded;

            public bool Available => Present;
            public string AppId => "ca-app-pub-1234567890123456~1234567890";
            public bool PrivacyOptionsRequired => false;
            public bool IsLoaded(string unitId, AdAudience audience) => _loaded;

#pragma warning disable CS1998 // Answers are immediate on purpose.
            public async Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm)
            {
                Calls.Add("consent");
                Consents.Add((audience, mayShowForm));
                return new AdNetworkResult(AdNetworkStatus.Ok, ConsentGiven ? "true" : "false");
            }

            public async Awaitable<AdNetworkResult> ShowPrivacyOptions() => new AdNetworkResult(AdNetworkStatus.Ok);

            public async Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience)
            {
                Calls.Add("load");
                Loads.Add((unitId, audience));
                _loaded = LoadAnswer == AdNetworkStatus.Ok;
                return new AdNetworkResult(LoadAnswer);
            }
#pragma warning restore CS1998

            public async Awaitable<AdNetworkResult> Show(string userId, string customData)
            {
                Calls.Add("show");
                Shown.Add((userId, customData));
                if (!_loaded) return new AdNetworkResult(AdNetworkStatus.NotReady);
                _loaded = false;
                var answer = Holding != null ? await Holding.Awaitable : new AdNetworkResult(ShowAnswer);
                if (answer.Status == AdNetworkStatus.Earned) Watched?.Invoke(customData);
                return answer;
            }
        }

        /// <summary>The server's side: tickets, the wallet, and AdMob's callback that lands some reads later.</summary>
        sealed class FakeEconomy
        {
            public long Coins = 120, RoomCards;
            public readonly List<string> Issued = new List<string>();
            public readonly Dictionary<string, string> RewardOf = new Dictionary<string, string>();
            public Exception Refuse;
            public int Reads;
            /// <summary>The read after a watched ad that first shows the reward; 0 for never (AdMob's callback is late).</summary>
            public int CreditedOnRead = 1;
            public DateTime Now = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
            /// <summary>What the socket last pushed, if anything.</summary>
            public Wallet Pushed;
            string _owed;
            int _readsSinceWatched;

            public void Watched(string ticket)
            {
                if (!RewardOf.TryGetValue(ticket ?? "", out _owed)) return;
                _readsSinceWatched = 0;
            }

            public void Credit()
            {
                if (_owed == AdRewards.RoomCard) RoomCards += 1;
                else Coins += 50;
                _owed = null;
            }

#pragma warning disable CS1998
            public async Awaitable<AdTicket> Ticket(string reward)
            {
                if (Refuse != null) throw Refuse;
                string ticket = "ticket-" + (Issued.Count + 1);
                Issued.Add(reward);
                RewardOf[ticket] = reward;
                return new AdTicket { Ticket = ticket, ExpiresAt = Now.AddHours(1) };
            }

            public async Awaitable<Wallet> Wallet()
            {
                Reads++;
                if (_owed != null && CreditedOnRead > 0 && ++_readsSinceWatched >= CreditedOnRead) Credit();
                return new Wallet { Coins = Coins, RoomCards = RoomCards };
            }
#pragma warning restore CS1998
        }

        FakeNetwork _network;
        FakeEconomy _economy;
        UserInfo _user;
        float _slept;
        bool _testAds, _devServer;
        readonly List<(string Ticket, string Reward, string User)> _playedSsv = new List<(string, string, string)>();
        readonly List<AdFunnelStep> _funnel = new List<AdFunnelStep>();
        readonly List<string> _progress = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _network = new FakeNetwork();
            _economy = new FakeEconomy();
            _network.Watched = _economy.Watched;
            _user = new UserInfo { Id = "u1", PublicId = "K7Q2MX", AgeBracket = "adult" };
            _slept = 0;
            _testAds = _devServer = false;
            _playedSsv.Clear();
            _funnel.Clear();
            _progress.Clear();
            AdFunnel.Step += _funnel.Add;
        }

        [TearDown]
        public void TearDown() => AdFunnel.Step -= _funnel.Add;

#pragma warning disable CS1998
        async Awaitable Sleep(float seconds) => _slept += seconds;

        async Awaitable<bool> PlaySsv(string ticket, string reward, string user)
        {
            _playedSsv.Add((ticket, reward, user));
            _economy.Watched(ticket);
            _economy.Credit();
            return true;
        }
#pragma warning restore CS1998

        RewardedAds Ads(string unit = "ca-app-pub-1234567890123456/1234567890") => new RewardedAds(new RewardedAds.Wiring
        {
            Network = _network,
            Unit = () => unit,
            User = () => _user,
            Ticket = _economy.Ticket,
            Wallet = _economy.Wallet,
            Latest = () => _economy.Pushed,
            Sleep = Sleep,
            Now = () => _economy.Now,
            TestAds = () => _testAds,
            ServerTakesTestAds = () => _devServer,
            PlaySsv = PlaySsv,
        });

        /// <summary>Every answer here is immediate, so whatever was started has finished.</summary>
        static T Done<T>(Awaitable<T> work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            return awaiter.GetResult();
        }

        AdOutcome Watch(RewardedAds ads, string reward = AdRewards.Coins) => Done(ads.Show(reward, AdPlacements.Shop, _progress.Add));

        [Test]
        public void GooglesConsentIsGatheredBeforeTheFirstAdIsRequested()
        {
            Assert.That(Watch(Ads()), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_network.Calls.Take(2), Is.EqualTo(new[] { "consent", "load" }),
                "UMP's rule: the player's consent is settled before any ad is asked for");
            Assert.That(_network.Consents[0].Form, Is.True, "a tap on WATCH may show Google's consent form where the law asks for one");
        }

        [Test]
        public void WithoutConsentNoAdIsRequestedAndNoTicketTaken()
        {
            _network.ConsentGiven = false;
            Assert.That(Watch(Ads()), Is.EqualTo(AdOutcome.Unavailable));
            Assert.That(_network.Loads, Is.Empty, "Google says ads may not be requested: none is");
            Assert.That(_economy.Issued, Is.Empty, "and nothing counts against the daily cap");
        }

        [Test]
        public void NoTicketIsSpentWhenThereIsNoAdToShow()
        {
            _network.LoadAnswer = AdNetworkStatus.NoFill;
            var ads = Ads();
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.NoFill));
            Assert.That(_economy.Issued, Is.Empty, "a ticket is taken only for an ad that is there to show; an unused one blocks the cap for an hour");
            Assert.That(_network.Shown, Is.Empty);
            Assert.That(ads.LastError, Does.Contain("No ad right now"));
            Assert.That(_progress, Is.EqualTo(new[] { "Finding an ad…" }), "the player sees why they are waiting");
        }

        [Test]
        public void ARewardCountsOnlyWhenTheWalletSaysSo()
        {
            _economy.CreditedOnRead = 3;
            var ads = Ads();
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Credited), "the third read after the ad shows the coins");
            Assert.That(_economy.Reads, Is.EqualTo(1 + 3), "one read before the ad to know where the wallet stood, then until the coins showed");
            Assert.That(_slept, Is.EqualTo(RewardArrival.ReadAt[2]), "reads back off: 1, 2, 3 seconds apart");
            Assert.That(_network.Shown[0], Is.EqualTo(("K7Q2MX", "ticket-1")), "AdMob carries the server's ticket and the player's public id");
            Assert.That(_progress.Last(), Is.EqualTo("Adding your reward…"));

            _economy.CreditedOnRead = 0;
            _slept = 0;
            int before = _economy.Reads;
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Pending),
                "the SDK's 'earned' is the player's word, not the server's: no coins in the wallet, no credit claimed");
            Assert.That(_economy.Reads - before, Is.EqualTo(1 + RewardArrival.ReadAt.Length), "it keeps reading for a while, then stops");
            Assert.That(_slept, Is.EqualTo(RewardArrival.ReadAt.Last()), "about twenty seconds, not for ever");
            Assert.That(ads.LastError, Does.Contain("on its way"), "and says the reward is coming, which it is");
        }

        [Test]
        public void AWalletPushedByTheSocketEndsTheWaitAtOnce()
        {
            _economy.CreditedOnRead = 0;
            _network.Watched = ticket => _economy.Pushed = new Wallet { Coins = _economy.Coins + 50 };
            Assert.That(Watch(Ads()), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_economy.Reads, Is.EqualTo(1), "in a room the socket's wallet_update says it before any read");
            Assert.That(_slept, Is.LessThan(RewardArrival.ReadAt[0]));
        }

        [Test]
        public void AFailedWalletReadCostsOneLookNotTheWait()
        {
            int reads = 0;
            var before = new Wallet { Coins = 100 };
            async Awaitable<Wallet> Read()
            {
                await Sleep(0);
                if (++reads == 1) throw new ApiException(0, ErrorCodes.Network, "offline");
                return new Wallet { Coins = 150 };
            }
            Assert.That(Done(RewardArrival.Wait(before, AdRewards.Coins, Read, Sleep)), Is.True, "a dropped request is one look missed");
            Assert.That(reads, Is.EqualTo(2));
            Assert.That(RewardArrival.Arrived(before, new Wallet { Coins = 100, RoomCards = 3 }, AdRewards.Coins), Is.False,
                "only the currency the ad pays counts");
        }

        [Test]
        public void AnAdClosedEarlyKeepsItsTicketForTheNextTryAtThatReward()
        {
            var ads = Ads();
            _network.ShowAnswer = AdNetworkStatus.Dismissed;
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.NotEarned));
            Assert.That(ads.LastError, Does.Contain("to the end"));

            _network.ShowAnswer = AdNetworkStatus.Earned;
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_economy.Issued.Count, Is.EqualTo(1), "AdMob calls back only for a watched ad, so the first ticket was still good");
            Assert.That(_network.Shown.Select(s => s.Data), Is.EqualTo(new[] { "ticket-1", "ticket-1" }));

            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_network.Shown.Last().Data, Is.EqualTo("ticket-2"), "a watched ad's ticket is spent: AdMob hands it to the server");

            _network.ShowAnswer = AdNetworkStatus.Dismissed;
            Watch(ads, AdRewards.Coins);
            _network.ShowAnswer = AdNetworkStatus.Earned;
            Assert.That(Watch(ads, AdRewards.RoomCard), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_economy.Issued.Last(), Is.EqualTo(AdRewards.RoomCard), "a coins ticket never pays out a room card");
            Assert.That(_economy.RoomCards, Is.EqualTo(1));
        }

        [Test]
        public void AKeptTicketCloseToItsExpiryIsNotUsedAgain()
        {
            var ads = Ads();
            _network.ShowAnswer = AdNetworkStatus.Dismissed;
            Watch(ads);
            _economy.Now = _economy.Now.AddMinutes(56);
            _network.ShowAnswer = AdNetworkStatus.Earned;
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_economy.Issued.Count, Is.EqualTo(2), "a ticket four minutes from expiry could lapse before AdMob's callback lands");
        }

        [Test]
        public void ASecondTapWhileAnAdIsUnderWayDoesNothing()
        {
            var ads = Ads();
            _network.Holding = new AwaitableCompletionSource<AdNetworkResult>();
            var first = ads.Show(AdRewards.Coins, AdPlacements.Shop);
            Assert.That(ads.Busy, Is.True, "the ad is on screen");
            Assert.That(Done(ads.Show(AdRewards.Coins, AdPlacements.Shop)), Is.EqualTo(AdOutcome.Busy), "a double tap is one tap");
            Assert.That(_economy.Issued.Count, Is.EqualTo(1), "one ticket");
            Assert.That(_network.Shown.Count, Is.EqualTo(1), "one ad");

            _network.Holding.SetResult(new AdNetworkResult(AdNetworkStatus.Earned));
            Assert.That(Done(first), Is.EqualTo(AdOutcome.Credited));
            Assert.That(ads.Busy, Is.False, "and the next tap is a new ad");
        }

        [Test]
        public void TheDailyCapIsSaidInWordsAndShowsNoAd()
        {
            _economy.Refuse = new ApiException(429, ErrorCodes.AdCapReached, "cap");
            var ads = Ads();
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.CapReached));
            Assert.That(ads.LastError, Is.EqualTo(Friendly.Error(ErrorCodes.AdCapReached)));
            Assert.That(_network.Shown, Is.Empty, "an ad that cannot pay is not shown");

            _economy.Refuse = new ApiException(403, ErrorCodes.FeatureDisabled, "off");
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Unavailable), "the server's rewarded_ads flag turned off since the shop opened");
        }

        [Test]
        public void TestAdsAgainstTheLiveServerAskForNoTicket()
        {
            _testAds = true;
            _devServer = false;
            var ads = Ads(AdMobIds.SampleRewardedUnitAndroid);
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.TestOnly));
            Assert.That(_economy.Issued, Is.Empty, "Google's test units never call the server back: a live ticket would only eat the player's cap");
            Assert.That(_playedSsv, Is.Empty, "and the live server refuses a callback the app plays itself");
            Assert.That(ads.LastError, Does.Contain("Test ad"));
        }

        [Test]
        public void TestAdsAgainstADevServerPlayAdMobsCallbackThenWaitLikeRealOnes()
        {
            _testAds = true;
            _devServer = true;
            _economy.CreditedOnRead = 0;
            Assert.That(Watch(Ads(AdMobIds.SampleRewardedUnitAndroid)), Is.EqualTo(AdOutcome.Credited));
            Assert.That(_playedSsv, Is.EqualTo(new[] { ("ticket-1", AdRewards.Coins, "K7Q2MX") }),
                "the app stands in for AdMob, with the ticket the ad carried");
            Assert.That(_economy.Reads, Is.EqualTo(2), "then the wallet is read as for a real ad");
        }

        [Test]
        public void UnderThirteenIsChildDirectedAndUnderEighteenIsUnderTheAgeOfConsent()
        {
            Assert.That(AdAudiences.For("under_13"), Is.EqualTo(AdAudience.Child));
            Assert.That(AdAudiences.For("under_18"), Is.EqualTo(AdAudience.Teen));
            Assert.That(AdAudiences.For("adult"), Is.EqualTo(AdAudience.Adult));
            Assert.That(AdAudiences.For(null), Is.EqualTo(AdAudience.Child), "no age known: treated as the youngest, never as an adult");
            Assert.That(AdAudiences.For("under_21"), Is.EqualTo(AdAudience.Child), "a bracket this build does not know is not an adult's");
            Assert.That(AdAudiences.UnderAgeOfConsent(AdAudience.Child) && AdAudiences.UnderAgeOfConsent(AdAudience.Teen), Is.True,
                "Google's consent request is told every under-18 is under the age of consent");
            Assert.That(AdAudiences.UnderAgeOfConsent(AdAudience.Adult), Is.False);
            Assert.That(new[] { AdAudience.Child, AdAudience.Teen, AdAudience.Adult }.Select(AdAudiences.Wire), Is.EqualTo(new[] { "child", "teen", "adult" }),
                "the words AdsBridge.configuration switches on");

            _user.AgeBracket = "under_13";
            Watch(Ads());
            Assert.That(_network.Consents[0].Audience, Is.EqualTo(AdAudience.Child));
            Assert.That(_network.Loads[0].Audience, Is.EqualTo(AdAudience.Child), "the ad itself is requested child-directed");
        }

        [Test]
        public void PreloadAsksNothingOfThePlayer()
        {
            var ads = Ads();
            _network.ConsentGiven = false;
            ads.Preload();
            Assert.That(_network.Consents.Single().Form, Is.False, "opening the shop never puts Google's form in front of the player");
            Assert.That(_network.Loads, Is.Empty, "with no consent known, it waits for the tap");

            _network.ConsentGiven = true;
            ads.Preload();
            Assert.That(_network.Loads.Count, Is.EqualTo(1), "consent from before: the ad loads ahead of the tap");
            Assert.That(_economy.Issued, Is.Empty, "a preload takes no ticket");
            ads.Preload();
            Assert.That(_network.Loads.Count, Is.EqualTo(1), "an ad already loaded is not loaded again");
        }

        [Test]
        public void TheFunnelReportsEachStep()
        {
            var ads = Ads();
            Watch(ads);
            _network.LoadAnswer = AdNetworkStatus.NoFill;
            Watch(ads, AdRewards.RoomCard);
            Assert.That(_funnel.Select(f => f.ToString()), Is.EqualTo(new[]
            {
                "started coins at shop",
                "rewarded coins at shop (credited)",
                "started room_card at shop",
                "failed room_card at shop (no_fill)",
            }), "telemetry hears every ad that started and how it ended");
        }

        [Test]
        public void WithNoUnitOrNoSdkThereAreNoAds()
        {
            Assert.That(Ads(unit: null).Available, Is.False, "no rewarded unit configured: nothing to load");
            _network.Present = false;
            var ads = Ads();
            Assert.That(ads.Available, Is.False, "no ad SDK in this build");
            Assert.That(Watch(ads), Is.EqualTo(AdOutcome.Unavailable));
            Assert.That(_network.Calls, Is.Empty, "nothing is asked of a network that is not there");
        }
    }
}
