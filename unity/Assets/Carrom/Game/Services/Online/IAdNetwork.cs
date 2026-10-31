// The ad SDK's own side of a rewarded ad: the consent Google's UMP gathers,
// and loading and showing one ad. AndroidAdNetwork is AdMob through
// Ads.androidlib, IosAdNetwork AdMob through Plugins/iOS/CarromAds.mm (with
// Apple's tracking prompt); FakeAdNetwork stands in for them in the editor;
// anywhere else (a build with no AdMob app id) there is none, and no offer is
// shown. RewardedAds is the rest: the ticket, the order, and the wait.
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public enum AdNetworkStatus
    {
        Ok,
        /// <summary>Show: the player watched to the reward and closed the ad.</summary>
        Earned,
        /// <summary>Show: closed before the reward.</summary>
        Dismissed,
        /// <summary>Load: the network had no ad for us.</summary>
        NoFill,
        /// <summary>Show: no fresh ad was loaded.</summary>
        NotReady,
        /// <summary>No ad SDK here.</summary>
        Unavailable,
        Failed,
    }

    public readonly struct AdNetworkResult
    {
        public readonly AdNetworkStatus Status;
        /// <summary>GatherConsent: "true" when ads may be requested. Load or Show failures: the SDK's error code.</summary>
        public readonly string Value;
        /// <summary>The SDK's own words, for the log.</summary>
        public readonly string Message;

        public AdNetworkResult(AdNetworkStatus status, string value = null, string message = null)
        {
            Status = status;
            Value = value;
            Message = message;
        }

        public bool Ok => Status == AdNetworkStatus.Ok;

        /// <summary>A native bridge's status word (AdsBridge.java, CarromAds.mm) as a status; a word this side does not know is a failure.</summary>
        public static AdNetworkStatus StatusOf(string word) => word switch
        {
            "ok" => AdNetworkStatus.Ok,
            "earned" => AdNetworkStatus.Earned,
            "dismissed" => AdNetworkStatus.Dismissed,
            "no_fill" => AdNetworkStatus.NoFill,
            "not_ready" => AdNetworkStatus.NotReady,
            "unavailable" => AdNetworkStatus.Unavailable,
            _ => AdNetworkStatus.Failed,
        };

        /// <summary>GatherConsent's answer: Google may be asked for an ad.</summary>
        public bool MayRequestAds => Status == AdNetworkStatus.Ok && Value == "true";

        public override string ToString() => Status + (Value == null ? "" : " " + Value) + (Message == null ? "" : $" ({Message})");
    }

    /// <summary>Who an ad is for, from the account's age bracket.</summary>
    public enum AdAudience
    {
        /// <summary>Under 13: child-directed (COPPA), never personalised, rated G.</summary>
        Child,
        /// <summary>13 to 17: under the age of consent, never personalised (India's DPDP Act bars targeting under-18s), rated T.</summary>
        Teen,
        Adult,
    }

    public static class AdAudiences
    {
        /// <summary>
        /// under_13 is Child, under_18 Teen, adult Adult. No bracket, or one this build does not
        /// know, is treated as the youngest: a child must never get an adult's ads by a typo.
        /// </summary>
        public static AdAudience For(string ageBracket) => ageBracket switch
        {
            "adult" => AdAudience.Adult,
            "under_18" => AdAudience.Teen,
            _ => AdAudience.Child,
        };

        /// <summary>What Google's consent request is told: everyone under 18 is under the age of consent.</summary>
        public static bool UnderAgeOfConsent(AdAudience audience) => audience != AdAudience.Adult;

        /// <summary>The bridge's word for it (AdsBridge.configuration).</summary>
        public static string Wire(AdAudience audience) => audience switch
        {
            AdAudience.Child => "child",
            AdAudience.Teen => "teen",
            _ => "adult",
        };
    }

    public interface IAdNetwork
    {
        /// <summary>An ad SDK is in this build and can be reached.</summary>
        bool Available { get; }

        /// <summary>The AdMob app id the build carries, or null.</summary>
        string AppId { get; }

        /// <summary>
        /// Brings Google's view of the player's consent up to date; with <paramref name="mayShowForm"/>
        /// it shows Google's consent form when this player must answer one. Ok with Value "true"
        /// when ads may be requested.
        /// </summary>
        Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm);

        bool PrivacyOptionsRequired { get; }

        Awaitable<AdNetworkResult> ShowPrivacyOptions();

        /// <summary>A fresh ad for this unit and audience is loaded.</summary>
        bool IsLoaded(string unitId, AdAudience audience);

        /// <summary>Loads one ad, configured for the audience. Ok, NoFill or Failed, within its own time limit.</summary>
        Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience);

        /// <summary>
        /// Shows the loaded ad with AdMob's server-side verification set: <paramref name="userId"/> and
        /// <paramref name="customData"/> (the server's ticket) come back to the server in AdMob's
        /// callback. Earned, Dismissed, NotReady or Failed.
        /// </summary>
        Awaitable<AdNetworkResult> Show(string userId, string customData);
    }

    /// <summary>No ad SDK: a platform with no AdMob bridge, and the editor outside development.</summary>
    public sealed class UnavailableAdNetwork : IAdNetwork
    {
        public bool Available => false;
        public string AppId => null;
        public bool PrivacyOptionsRequired => false;
        public bool IsLoaded(string unitId, AdAudience audience) => false;
        public Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm) => None();
        public Awaitable<AdNetworkResult> ShowPrivacyOptions() => None();
        public Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience) => None();
        public Awaitable<AdNetworkResult> Show(string userId, string customData) => None();

#pragma warning disable CS1998 // Answers at once.
        static async Awaitable<AdNetworkResult> None() => new AdNetworkResult(AdNetworkStatus.Unavailable, null, "no ad SDK in this build");
#pragma warning restore CS1998
    }
}
