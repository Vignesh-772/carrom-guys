// A stand-in for AdMob in development. It does what the real flow does, minus
// the ad: gets a ticket, "watches" for two seconds, then plays AdMob's part by
// calling the server's SSV callback itself. That only works against a server
// running ADS_SSV_MODE=insecure-dev, which skips the signature check (any
// other server answers 403 bad_signature, and Show returns false).
//
// The server reads custom_data (the ticket), transaction_id (credited once)
// and ad_unit, and answers 200 {credited, reason?} to anything that verified.
//
// TODO(ads): the real implementation uses the Google Mobile Ads Unity plugin
// (GoogleMobileAds, AdMob): RewardedAd.Load with ServerSideVerificationOptions
// { CustomData = ticket, UserId = user's public id }, then RewardedAd.Show;
// the reward arrives through the server's /ads/ssv, as here, and the client
// hears of it from the socket's wallet_update or by reading the wallet.
using System;
using System.Text;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed class FakeRewardedAds : IRewardedAds
    {
        public float WatchSeconds = 2f;
        readonly Economy _economy;
        readonly Session _session;

        public FakeRewardedAds() : this(Economy.Shared, Session.Shared)
        {
        }

        public FakeRewardedAds(Economy economy, Session session)
        {
            _economy = economy;
            _session = session;
        }

        public bool IsReady => true;
        public string LastError { get; private set; }

        public async Awaitable<bool> Show(string reward)
        {
            LastError = null;
            try
            {
                var ticket = await _economy.AdTicket(reward);
                await Awaitable.WaitForSecondsAsync(WatchSeconds);

                // AdMob's callback: GET /ads/ssv with the reward's details, then
                // signature and key_id last (the signed message is everything
                // before "&signature="). The dev server ignores the signature.
                string query = SsvQuery(ticket.Ticket, reward, _session.User?.PublicId);
                var answer = await Api.Get("/ads/ssv?" + query);
                if ((bool?)answer?["credited"] != true)
                {
                    LastError = "The reward didn't arrive. Try again later.";
                    UnityEngine.Debug.LogWarning("[ads] fake callback not credited: " + (string)answer?["reason"]);
                    return false;
                }
                // Real AdMob gives no answer to the client; the wallet is read as
                // the real flow would, and published for any listening screen.
                await _economy.Wallet();
                return true;
            }
            catch (Exception e)
            {
                LastError = Friendly.Error(e);
                UnityEngine.Debug.LogWarning("[ads] fake rewarded ad failed: " + e.Message);
                return false;
            }
        }

        /// <summary>The query AdMob sends to a server-side-verification callback URL.</summary>
        public static string SsvQuery(string ticket, string reward, string userId)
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
