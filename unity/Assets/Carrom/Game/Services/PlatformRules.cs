// What this phone's store lets the game show, in one place. Google Play and
// the App Store differ, and every screen that cares asks here rather than
// testing the platform itself, so an iOS decision is made once:
//  - no "Coming soon" entry points: App Review reads a placeholder as an
//    unfinished app (guideline 2.1), so iOS shows only what works;
//  - coin packs only where a real store takes the money. The server verifies
//    Google Play purchases only, and selling coins on iOS outside Apple's
//    in-app purchase breaks guideline 3.1.1;
//  - watch-an-ad offers on both, from iOS build 10 (owner, 30 October 2026):
//    AdMob with Apple's tracking prompt on the iPhone (IosAdNetwork), each
//    still behind its SDK, a unit to load and the server's rewarded_ads flag;
//  - room voice on iOS follows ClientConfig's voice_ios, so it can be turned
//    off without a build (the server's `voice` flag still decides for all);
//  - no hidden developer settings in an App Store build: App Review refuses
//    hidden features (guideline 2.3.1), so the server field that seven taps
//    on the version reveal exists on iOS only in development builds;
//  - the "Share usage and crash data" switch on both: since iOS build 11 the
//    iPhone sends Firebase Analytics and Crashlytics too (IosTelemetrySink), so
//    its players get the same off switch the privacy label and policy promise;
//  - tournament rooms on both stores alike, and only while they work: the
//    entry shows when the server's `tournaments` flag is on and is hidden,
//    never "Coming soon", when it is off (owner's item 14, 22 October 2026).
// Owner's calls of October 2026, for the first App Store builds.
namespace Carrom.Game.Services
{
    public static class PlatformRules
    {
        /// <summary>An iPhone build. Tests set it to check the iOS rules in the editor; put it back after.</summary>
        public static bool Ios { get; set; } = RunningOnIos;

        /// <summary>What the build itself is, whatever a test set <see cref="Ios"/> to.</summary>
        public static bool RunningOnIos
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>Whether entry points to features that are not open yet may show ("Coming soon").</summary>
        public static bool Teasers => !Ios;

        /// <summary>Whether coin packs for money may show (the server's <c>iap</c> flag decides too).</summary>
        public static bool CoinPacks => !Ios;

        /// <summary>
        /// Whether watch-an-ad offers may show (the ads SDK, a unit to load and the server's
        /// <c>rewarded_ads</c> flag decide too): on both stores, the iPhone since build 10.
        /// </summary>
        public static bool RewardedAds => true;

        /// <summary>Whether this build offers room voice at all (the server still decides who may talk).</summary>
        public static bool Voice => !Ios || ClientConfig.Current.VoiceOnIos;

        /// <summary>
        /// Whether the online lobby shows the Tournament room entry. The flag alone decides, on
        /// Android and iOS: no teaser either way, since the entry exists only while it works.
        /// </summary>
        public static bool TournamentEntry(bool tournamentsFlag) => tournamentsFlag;

        /// <summary>
        /// Whether Settings offers the usage and crash data switches: wherever telemetry sends
        /// anything, which since iOS build 11 is both stores.
        /// </summary>
        public static bool UsageSharing => true;

        /// <summary>Whether Settings may reveal the developers' server field, in a build of that kind.</summary>
        public static bool DeveloperServer(bool developmentBuild) => developmentBuild || !Ios;
    }
}
