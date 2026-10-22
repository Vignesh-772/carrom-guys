// A stand-in for AdMob in the editor: an "ad" that plays for two seconds and
// is always watched to the end. Like Google's test ads it earns nothing by
// itself; RewardedAds then plays AdMob's callback against the developer's
// server (DevSsv), which only a server running ADS_SSV_MODE=insecure-dev
// accepts. RewardedAds.NetworkFor gives it to a development editor only, never
// to a player build.
using System;
using System.Text;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed class FakeAdNetwork : IAdNetwork
    {
        public float WatchSeconds = 2f;
        bool _loaded;

        public bool Available => true;
        public string AppId => AdMobIds.SampleAppIdAndroid;
        public bool PrivacyOptionsRequired => false;
        public bool IsLoaded(string unitId, AdAudience audience) => _loaded;

#pragma warning disable CS1998 // Answers at once.
        public async Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm) =>
            new AdNetworkResult(AdNetworkStatus.Ok, "true");

        public async Awaitable<AdNetworkResult> ShowPrivacyOptions() => new AdNetworkResult(AdNetworkStatus.Ok);

        public async Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience)
        {
            _loaded = true;
            return new AdNetworkResult(AdNetworkStatus.Ok);
        }
#pragma warning restore CS1998

        public async Awaitable<AdNetworkResult> Show(string userId, string customData)
        {
            if (!_loaded) return new AdNetworkResult(AdNetworkStatus.NotReady);
            _loaded = false;
            await Awaitable.WaitForSecondsAsync(WatchSeconds);
            return new AdNetworkResult(AdNetworkStatus.Earned);
        }
    }

    /// <summary>
    /// AdMob's server-side-verification callback, played by the app after a test ad, against a
    /// developer's server. The server reads custom_data (the ticket), transaction_id (credited
    /// once) and ad_unit, and answers 200 {credited, reason?} to anything that verified; only a
    /// server running ADS_SSV_MODE=insecure-dev lets the fake signature through.
    /// </summary>
    public static class DevSsv
    {
        public static async Awaitable<bool> Play(string ticket, string reward, string userId)
        {
            try
            {
                var answer = await Api.Get("/ads/ssv?" + Query(ticket, reward, userId));
                bool credited = (bool?)answer?["credited"] == true;
                if (!credited) Debug.LogWarning("[ads] dev callback not credited: " + (string)answer?["reason"]);
                return credited;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ads] dev callback failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// The query AdMob sends to a server-side-verification callback URL: the reward's
        /// details, then signature and key_id last (the signed message is everything before
        /// "&amp;signature=").
        /// </summary>
        public static string Query(string ticket, string reward, string userId)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var q = new StringBuilder();
            q.Append("ad_network=").Append(Api.Q("5450213213286189855")); // AdMob's own network id
            q.Append("&ad_unit=").Append(Api.Q("fake-rewarded"));
            q.Append("&custom_data=").Append(Api.Q(ticket));
            q.Append("&reward_amount=1");
            q.Append("&reward_item=").Append(Api.Q(reward));
            q.Append("&timestamp=").Append(now);
            q.Append("&transaction_id=").Append(Guid.NewGuid().ToString("N"));
            if (!string.IsNullOrEmpty(userId)) q.Append("&user_id=").Append(Api.Q(userId));
            q.Append("&signature=fake");
            q.Append("&key_id=0");
            return q.ToString();
        }
    }
}
