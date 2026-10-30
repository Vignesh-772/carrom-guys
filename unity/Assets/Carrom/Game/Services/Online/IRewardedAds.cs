// Rewarded ads (ADR 0005). The server, not the client, grants the reward: the
// client asks for a ticket, passes it to AdMob as server-side-verification
// custom data, and AdMob calls the server back when the ad was watched. The
// client learns of the credit by reading the wallet again (or from a socket
// wallet_update), never from the ad SDK's own "rewarded" callback, which only
// says the player sat through it.
using System;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public static class AdRewards
    {
        public const string Coins = "coins";
        public const string RoomCard = "room_card";
    }

    /// <summary>Where an offer is, for the funnel.</summary>
    public static class AdPlacements
    {
        public const string Shop = "shop";
        /// <summary>The online lobby's out-of-cards line, under Play with friends.</summary>
        public const string Rooms = "rooms";
    }

    public enum AdOutcome
    {
        /// <summary>The server credited the reward, and the wallet shows it.</summary>
        Credited,
        /// <summary>Watched to the end, but the server has not said so yet: AdMob's callback is late. It still arrives.</summary>
        Pending,
        /// <summary>Closed before the reward: nothing earned. The ticket is kept for the next try.</summary>
        NotEarned,
        /// <summary>No ad to show right now. No ticket was spent.</summary>
        NoFill,
        /// <summary>The server's daily cap.</summary>
        CapReached,
        /// <summary>A development build's Google test ad against the live server, which pays only for real ads.</summary>
        TestOnly,
        /// <summary>Another ad is already under way; this tap did nothing.</summary>
        Busy,
        /// <summary>No ads here: no ad SDK in this build, no unit to load, or Google may not be asked for one.</summary>
        Unavailable,
        Failed,
    }

    public interface IRewardedAds
    {
        /// <summary>Ads can be offered on this phone: an ad SDK in this build and a unit to load. Offers stay hidden otherwise.</summary>
        bool Available { get; }

        /// <summary>An ad is under way (consent, loading, showing or waiting for the credit); a second tap must do nothing.</summary>
        bool Busy { get; }

        /// <summary>
        /// Loads an ad ahead of a tap, so WATCH shows one at once. It asks nothing of the player:
        /// with no consent known yet, it waits for the tap. Never at launch or during a match: an ad
        /// starts a WebView, and older phones are short of memory already. Main thread.
        /// </summary>
        void Preload();

        /// <summary>
        /// Gets a ticket for <paramref name="reward"/> (AdRewards.Coins or AdRewards.RoomCard),
        /// shows an ad, and waits for the server to credit it. <paramref name="progress"/> gets a
        /// short line to show while an ad loads and while the reward is on its way. Main thread.
        /// </summary>
        Awaitable<AdOutcome> Show(string reward, string placement, Action<string> progress = null);

        /// <summary>Friendly words for the last Show that did not end Credited, or null.</summary>
        string LastError { get; }

        /// <summary>Whether Settings must offer "Privacy choices": Google says so where the law asks for it.</summary>
        bool PrivacyOptionsRequired { get; }

        /// <summary>Google's form for changing the consent given for ads.</summary>
        Awaitable ShowPrivacyOptions();
    }

    /// <summary>One step of a rewarded ad, for telemetry.</summary>
    public readonly struct AdFunnelStep
    {
        /// <summary><see cref="AdFunnel.OfferShown"/>, Started, Rewarded or Failed.</summary>
        public readonly string Step;
        /// <summary>AdRewards.Coins or AdRewards.RoomCard.</summary>
        public readonly string Reward;
        /// <summary>AdPlacements.Shop or AdPlacements.Rooms.</summary>
        public readonly string Placement;
        /// <summary>Rewarded: "credited" or "pending". Failed: the outcome ("not_earned", "no_fill", "cap_reached", …). Else null.</summary>
        public readonly string Detail;

        public AdFunnelStep(string step, string reward, string placement, string detail)
        {
            Step = step;
            Reward = reward;
            Placement = placement;
            Detail = detail;
        }

        public override string ToString() => $"{Step} {Reward} at {Placement}" + (Detail == null ? "" : $" ({Detail})");
    }

    /// <summary>
    /// The rewarded-ad funnel as events, for a telemetry sink to listen to: an offer on screen,
    /// a tap that started an ad, a reward, or the way it fell through.
    /// </summary>
    public static class AdFunnel
    {
        public const string OfferShown = "offer_shown";
        public const string Started = "started";
        public const string Rewarded = "rewarded";
        public const string Failed = "failed";

        /// <summary>Raised on the main thread. A listener that throws is logged and does not stop the ad.</summary>
        public static event Action<AdFunnelStep> Step;

        public static void Report(string step, string reward, string placement, string detail = null)
        {
            var e = new AdFunnelStep(step, reward, placement, detail);
            try
            {
                Step?.Invoke(e);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ads] funnel listener failed: " + ex.Message);
            }
        }

        /// <summary>The detail a Rewarded or Failed step carries for an outcome.</summary>
        public static string Detail(AdOutcome outcome) => outcome switch
        {
            AdOutcome.Credited => "credited",
            AdOutcome.Pending => "pending",
            AdOutcome.NotEarned => "not_earned",
            AdOutcome.NoFill => "no_fill",
            AdOutcome.CapReached => "cap_reached",
            AdOutcome.TestOnly => "test_only",
            AdOutcome.Busy => "busy",
            AdOutcome.Unavailable => "unavailable",
            _ => "failed",
        };
    }
}
