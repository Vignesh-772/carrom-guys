// Apple's App Tracking Transparency, as the owner decided it (31 October 2026:
// "try prompt; if they decline then go to non-personalised ads"). An adult is
// asked once, on a tap of WATCH, after Google's consent and before the first ad
// request; only an adult who allowed tracking gets personalised ads (and in the
// EEA and UK only as far as Google's consent allows). Everyone else gets
// non-personalised ads: an adult who said no, was never asked, or whose phone
// does not allow asking; and every child and teen, who is never asked at all.
// The app asks once per install, whatever the answer, as iOS shows the prompt
// only once anyway.
//
// Pure managed code: IosAdNetwork applies it, and the tests read it as a table.
namespace Carrom.Game.Services.Online
{
    /// <summary>ATTrackingManagerAuthorizationStatus, as CarromAds.mm reports it.</summary>
    public enum TrackingStatus
    {
        /// <summary>No App Tracking Transparency here (not an iPhone).</summary>
        Unavailable = -1,
        NotDetermined = 0,
        /// <summary>The phone does not let apps ask (a child's Screen Time, a managed device).</summary>
        Restricted = 1,
        Denied = 2,
        Authorized = 3,
    }

    public static class AdTracking
    {
        /// <summary>The CarromAds.mm number as a status; anything else is <see cref="TrackingStatus.Unavailable"/>.</summary>
        public static TrackingStatus FromNative(int status) =>
            status >= (int)TrackingStatus.NotDetermined && status <= (int)TrackingStatus.Authorized ? (TrackingStatus)status : TrackingStatus.Unavailable;

        /// <summary>
        /// Whether Apple's prompt is shown now: to an adult only, while iOS has no answer yet, and
        /// never a second time from this app. The caller asks only on a tap, after Google's consent
        /// says ads may be requested.
        /// </summary>
        public static bool ShouldAsk(AdAudience audience, TrackingStatus status, bool askedBefore) =>
            audience == AdAudience.Adult && status == TrackingStatus.NotDetermined && !askedBefore;

        /// <summary>
        /// Whether an ad request may be personalised: an adult who allowed tracking. A child or teen
        /// never, whatever the phone says (an adult on the same iPhone may have allowed it).
        /// </summary>
        public static bool Personalised(AdAudience audience, TrackingStatus status) =>
            audience == AdAudience.Adult && status == TrackingStatus.Authorized;
    }
}
