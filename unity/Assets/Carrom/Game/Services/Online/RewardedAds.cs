// The rewarded-ad flow over an IAdNetwork, in the order that keeps it honest:
// Google's consent before the first ad request; an ad loaded before a ticket
// is asked for, so a no-fill spends nothing against the daily cap; the ticket
// handed to AdMob as custom data; and the reward counted only when the wallet
// says so. AdMob calls the server back only for an ad that was watched, so the
// ticket of an ad closed early is kept for the next try at that reward.
//
// Everything it touches comes in through Wiring, so the tests drive it with a
// fake network, a fake server and a clock that does not wait.
// RewardedAds.Shared.cs is the wiring the game uses.
using System;
using System.Collections.Generic;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed partial class RewardedAds : IRewardedAds
    {
        public sealed class Wiring
        {
            public IAdNetwork Network;
            /// <summary>The rewarded unit to load now, or null for none (AdMobIds.RewardedUnit).</summary>
            public Func<string> Unit;
            /// <summary>The signed-in account, or null.</summary>
            public Func<UserInfo> User;
            /// <summary>POST /ads/ticket.</summary>
            public Func<string, Awaitable<AdTicket>> Ticket;
            /// <summary>GET /wallet.</summary>
            public Func<Awaitable<Wallet>> Wallet;
            /// <summary>The newest wallet known without asking: a socket wallet_update lands here.</summary>
            public Func<Wallet> Latest = () => null;
            public Func<float, Awaitable> Sleep;
            public Func<DateTime> Now = () => DateTime.UtcNow;
            /// <summary>The unit serves Google's test ads (a development build). AdMob never calls the server back for those.</summary>
            public Func<bool> TestAds = () => false;
            /// <summary>A developer's server, which takes AdMob's callback from the app itself (ADS_SSV_MODE=insecure-dev).</summary>
            public Func<bool> ServerTakesTestAds = () => false;
            /// <summary>Plays AdMob's callback for a test ad: ticket, reward, the player's public id. True when the server credited it.</summary>
            public Func<string, string, string, Awaitable<bool>> PlaySsv;
        }

        /// <summary>A kept ticket is used again only while this much of its life is left.</summary>
        static readonly TimeSpan TicketMargin = TimeSpan.FromMinutes(5);

        readonly Wiring _w;
        /// <summary>Tickets whose ad was not watched, by player and reward.</summary>
        readonly Dictionary<string, AdTicket> _kept = new Dictionary<string, AdTicket>();
        bool _preloading;

        public RewardedAds(Wiring wiring) => _w = wiring;

        public bool Available => _w.Network.Available && _w.Unit() != null;
        public bool Busy { get; private set; }
        public string LastError { get; private set; }
        public bool PrivacyOptionsRequired => _w.Network.Available && _w.Network.PrivacyOptionsRequired;

        public async Awaitable ShowPrivacyOptions()
        {
            if (!_w.Network.Available) return;
            var result = await _w.Network.ShowPrivacyOptions();
            if (!result.Ok) Debug.Log("[ads] privacy options: " + result);
        }

        public async void Preload()
        {
            if (Busy || _preloading) return;
            try
            {
                string unit = _w.Unit();
                var user = _w.User();
                if (!_w.Network.Available || unit == null || user == null) return;
                var audience = AdAudiences.For(user.AgeBracket);
                if (_w.Network.IsLoaded(unit, audience)) return;
                _preloading = true;
                // No form here: a player Google has a question for is asked when they tap WATCH.
                var consent = await _w.Network.GatherConsent(audience, mayShowForm: false);
                if (!consent.MayRequestAds) return;
                var load = await _w.Network.Load(unit, audience);
                if (!load.Ok) Debug.Log("[ads] preload: " + load);
            }
            catch (Exception e)
            {
                Debug.Log("[ads] preload: " + e.Message);
            }
            finally
            {
                _preloading = false;
            }
        }

        public async Awaitable<AdOutcome> Show(string reward, string placement, Action<string> progress = null)
        {
            // Set before the first await, so a second tap in the same frame already finds it.
            if (Busy) return AdOutcome.Busy;
            Busy = true;
            AdOutcome outcome;
            try
            {
                outcome = await Run(reward, placement, progress ?? (_ => { }));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ads] rewarded ad failed: " + e.Message);
                outcome = Fail(AdOutcome.Failed, Friendly.Error(e));
            }
            finally
            {
                Busy = false;
            }
            bool rewarded = outcome == AdOutcome.Credited || outcome == AdOutcome.Pending;
            AdFunnel.Report(rewarded ? AdFunnel.Rewarded : AdFunnel.Failed, reward, placement, AdFunnel.Detail(outcome));
            return outcome;
        }

        async Awaitable<AdOutcome> Run(string reward, string placement, Action<string> progress)
        {
            LastError = null;
            AdFunnel.Report(AdFunnel.Started, reward, placement);
            string unit = _w.Unit();
            if (!_w.Network.Available || unit == null) return Fail(AdOutcome.Unavailable, "Ads aren't available on this phone.");
            var user = _w.User();
            if (string.IsNullOrEmpty(user?.PublicId)) return Fail(AdOutcome.Failed, "Sign in to watch ads for rewards.");
            var audience = AdAudiences.For(user.AgeBracket);

            // Google's consent first, every session, before any ad is asked for; the form shows
            // only where this player has a question to answer.
            var consent = await _w.Network.GatherConsent(audience, mayShowForm: true);
            if (!consent.MayRequestAds)
            {
                Debug.Log("[ads] consent: " + consent);
                return Fail(AdOutcome.Unavailable, "Ads can't be shown right now. Try again later.");
            }

            if (!_w.Network.IsLoaded(unit, audience))
            {
                progress("Finding an ad…");
                var load = await _w.Network.Load(unit, audience);
                if (load.Status == AdNetworkStatus.NoFill) return Fail(AdOutcome.NoFill, NoAdWords);
                if (!load.Ok)
                {
                    Debug.LogWarning("[ads] load: " + load);
                    return Fail(AdOutcome.Failed, "The ad didn't load. Try again later.");
                }
            }

            // Google's test ads never reach the live server, so a ticket for one would only
            // count against the player's cap there.
            bool pays = !_w.TestAds() || _w.ServerTakesTestAds();
            string key = user.PublicId + "|" + reward;
            AdTicket ticket = null;
            Wallet before = null;
            if (pays)
            {
                ticket = Kept(key);
                if (ticket == null)
                {
                    try
                    {
                        ticket = await _w.Ticket(reward);
                    }
                    catch (ApiException e) when (e.Code == ErrorCodes.AdCapReached)
                    {
                        return Fail(AdOutcome.CapReached, Friendly.Error(e));
                    }
                    catch (ApiException e) when (e.Code == ErrorCodes.FeatureDisabled)
                    {
                        return Fail(AdOutcome.Unavailable, "Ad rewards are switched off right now.");
                    }
                    _kept[key] = ticket;
                }
                // Where the wallet stood, to tell the reward from nothing.
                before = await _w.Wallet();
            }

            var shown = await _w.Network.Show(user.PublicId, ticket?.Ticket ?? "test");
            switch (shown.Status)
            {
                case AdNetworkStatus.Earned:
                    break;
                case AdNetworkStatus.Dismissed:
                    return Fail(AdOutcome.NotEarned, "Watch the ad to the end to earn the reward.");
                case AdNetworkStatus.NotReady:
                    return Fail(AdOutcome.NoFill, NoAdWords);
                default:
                    Debug.LogWarning("[ads] show: " + shown);
                    return Fail(AdOutcome.Failed, "The ad couldn't play. Try again later.");
            }
            // Watched: AdMob now tells the server with this ticket, so it is spent.
            _kept.Remove(key);
            if (!pays) return Fail(AdOutcome.TestOnly, "Test ad watched. The live server pays only for real ads.");

            progress("Adding your reward…");
            if (_w.TestAds() && _w.PlaySsv != null)
            {
                // Google's test units never call a server back: against a developer's server the
                // app plays AdMob's part, so everything after it is the real flow.
                if (!await _w.PlaySsv(ticket.Ticket, reward, user.PublicId)) Debug.LogWarning("[ads] the dev server did not credit the test ad");
            }
            if (await RewardArrival.Wait(before, reward, _w.Wallet, _w.Sleep, _w.Latest)) return AdOutcome.Credited;
            return Fail(AdOutcome.Pending, "Thanks for watching! Your reward is on its way.");
        }

        const string NoAdWords = "No ad right now. Try again in a minute.";

        AdOutcome Fail(AdOutcome outcome, string words)
        {
            LastError = words;
            return outcome;
        }

        AdTicket Kept(string key) =>
            _kept.TryGetValue(key, out var t) && t?.Ticket != null && t.ExpiresAt - _w.Now() > TicketMargin ? t : null;
    }

    /// <summary>
    /// The wait for a watched ad's reward. AdMob tells the server, not the app, seconds (now and
    /// then minutes) after the ad, and the shop has no socket to hear the server's wallet_update
    /// on. So the wallet is read again at growing intervals until the reward's currency stands
    /// above where it stood before the ad; a wallet the socket pushes meanwhile counts too.
    /// </summary>
    public static class RewardArrival
    {
        /// <summary>Seconds after the ad at which the wallet is read: 1, 2, 3, 5 and 8 apart, about 20 s in all.</summary>
        public static readonly float[] ReadAt = { 1, 3, 6, 11, 19 };

        /// <summary>How often a pushed wallet is looked at between reads.</summary>
        const float Slice = 0.5f;

        public static bool Arrived(Wallet before, Wallet now, string reward) =>
            before != null && now != null && (reward == AdRewards.RoomCard ? now.RoomCards > before.RoomCards : now.Coins > before.Coins);

        /// <summary>True once the reward shows in the wallet; false when it has not by the last read.</summary>
        public static async Awaitable<bool> Wait(Wallet before, string reward, Func<Awaitable<Wallet>> read, Func<float, Awaitable> sleep, Func<Wallet> latest = null)
        {
            float waited = 0;
            foreach (float at in ReadAt)
            {
                while (waited < at)
                {
                    float step = Math.Min(Slice, at - waited);
                    await sleep(step);
                    waited += step;
                    if (Arrived(before, latest?.Invoke(), reward)) return true;
                }
                try
                {
                    if (Arrived(before, await read(), reward)) return true;
                }
                catch (Exception e)
                {
                    // A dropped request costs one look, not the wait.
                    Debug.Log("[ads] wallet read while waiting for a reward: " + e.Message);
                }
            }
            return false;
        }
    }
}
