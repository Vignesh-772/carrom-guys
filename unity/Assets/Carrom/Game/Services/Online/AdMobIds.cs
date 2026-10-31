// AdMob's identifiers, and which of them a build may use. Android and iOS are
// separate apps in AdMob, each with its own app id and rewarded unit. The app
// id is the build's: Editor/AdMobBuild.cs writes Android's into the manifest
// and Editor/IosBuild.cs the iPhone's into Info.plist, where the SDK reads it
// at launch (Android's crashes the app without one, so a build given an empty
// id leaves the SDK out; a release given none carries the owner's). The
// rewarded unit is ClientConfig's, from Remote Config: which unit this platform
// loads is the app's own choice. Which units pay is the server's (app-config
// ads.rewarded_ad_units, AppConfig), so a release offers only a unit that list
// lets through. Development builds use Google's sample ids, which serve test
// ads and earn nothing; a release that carried one would show test ads to
// players and never pay, so a release refuses them.
//
// Pure managed code: the build script, the game and the tests share it.
using System;
using System.Text.RegularExpressions;
using Carrom.Game.Net;

namespace Carrom.Game.Services.Online
{
    /// <summary>Which of AdMob's apps: the ids of one never serve the other.</summary>
    public enum AdPlatform
    {
        Android,
        Ios,
    }

    public static class AdMobIds
    {
        /// <summary>Google's sample AdMob app id for Android: test ads only.</summary>
        public const string SampleAppIdAndroid = "ca-app-pub-3940256099942544~3347511713";

        /// <summary>Google's sample rewarded unit for Android: test ads only, and AdMob never calls our SSV for it.</summary>
        public const string SampleRewardedUnitAndroid = "ca-app-pub-3940256099942544/5224354917";

        const string SamplePublisher = "ca-app-pub-3940256099942544";

        /// <summary>The owner's AdMob app id for Android: what a release carries when the build names none.</summary>
        public const string OwnerAppIdAndroid = "ca-app-pub-9895139429144805~3704187033";

        /// <summary>The owner's rewarded unit for Android: ClientConfig's default, so a launch before Remote Config answers still offers ads.</summary>
        public const string OwnerRewardedUnitAndroid = "ca-app-pub-9895139429144805/4634125324";

        /// <summary>Google's sample AdMob app id for iOS: test ads only.</summary>
        public const string SampleAppIdIos = "ca-app-pub-3940256099942544~1458002511";

        /// <summary>Google's sample rewarded unit for iOS: test ads only, and AdMob never calls our SSV for it.</summary>
        public const string SampleRewardedUnitIos = "ca-app-pub-3940256099942544/1712485313";

        /// <summary>The owner's AdMob app id for iOS (created 31 October 2026): what an iPhone release carries when the build names none.</summary>
        public const string OwnerAppIdIos = "ca-app-pub-9895139429144805~1222711540";

        /// <summary>
        /// The owner's rewarded unit for iOS, with server-side verification set to the server's
        /// /ads/ssv: ClientConfig's default, and what every iPhone loads while the iOS app has no
        /// Remote Config.
        /// </summary>
        public const string OwnerRewardedUnitIos = "ca-app-pub-9895139429144805/3657303192";

        /// <summary>The Gradle property the build writes the app id into; Ads.androidlib/build.gradle reads it.</summary>
        public const string GradleProperty = "carromAdmobAppId";

        /// <summary>The build script's argument for the app id.</summary>
        public const string BuildArgument = "-admobAppId";

        /// <summary>The environment variable an Android build takes the app id from.</summary>
        public const string BuildEnvironment = "CARROM_ADMOB_APP_ID";

        /// <summary>
        /// The environment variable an iOS build takes the app id from: its own, so a build Mac set
        /// up for Android releases never hands the iPhone app the Android app's id.
        /// </summary>
        public const string BuildEnvironmentIos = "CARROM_ADMOB_APP_ID_IOS";

        public static string SampleAppId(AdPlatform platform) => platform == AdPlatform.Ios ? SampleAppIdIos : SampleAppIdAndroid;
        public static string SampleRewardedUnit(AdPlatform platform) => platform == AdPlatform.Ios ? SampleRewardedUnitIos : SampleRewardedUnitAndroid;
        public static string OwnerAppId(AdPlatform platform) => platform == AdPlatform.Ios ? OwnerAppIdIos : OwnerAppIdAndroid;
        public static string OwnerRewardedUnit(AdPlatform platform) => platform == AdPlatform.Ios ? OwnerRewardedUnitIos : OwnerRewardedUnitAndroid;

        static AdPlatform Other(AdPlatform platform) => platform == AdPlatform.Ios ? AdPlatform.Android : AdPlatform.Ios;

        /// <summary>One of the other platform's ids this file knows (the owner's or Google's sample): AdMob serves nothing to it here.</summary>
        static bool IsOtherPlatforms(AdPlatform platform, string id)
        {
            var other = Other(platform);
            return id == OwnerAppId(other) || id == OwnerRewardedUnit(other) || id == SampleAppId(other) || id == SampleRewardedUnit(other);
        }

        static readonly Regex AppIdShape = new Regex(@"^ca-app-pub-\d{16}~\d{10}$");
        static readonly Regex UnitIdShape = new Regex(@"^ca-app-pub-\d{16}/\d{10}$");

        /// <summary>ca-app-pub-(16 digits)~(10 digits), as the AdMob console shows an app id.</summary>
        public static bool IsAppId(string id) => id != null && AppIdShape.IsMatch(id);

        /// <summary>ca-app-pub-(16 digits)/(10 digits), as the AdMob console shows an ad unit id.</summary>
        public static bool IsUnitId(string id) => id != null && UnitIdShape.IsMatch(id);

        /// <summary>One of Google's sample ids, of any kind.</summary>
        public static bool IsSample(string id) => id != null && id.StartsWith(SamplePublisher, StringComparison.Ordinal);

        /// <summary>The account part of an app or unit id ("ca-app-pub-1234567890123456"), or null.</summary>
        public static string Publisher(string id)
        {
            int i = id?.IndexOfAny(new[] { '~', '/' }) ?? -1;
            return i > 0 ? id.Substring(0, i) : null;
        }

        /// <summary>
        /// The app id a build carries: in a development build the one given, else Google's sample;
        /// in a release only a real one, and with none given, none ("": the build leaves the SDK
        /// out and offers no ads). Null, with <paramref name="error"/> saying why, when the id given
        /// must not be built at all.
        /// </summary>
        public static string ForBuild(bool development, string given, out string error) => ForBuild(AdPlatform.Android, development, given, out error);

        /// <summary>
        /// <see cref="ForBuild(bool, string, out string)"/> for a platform: its sample in a development
        /// build given none, and never the other platform's app id (AdMob serves an app id's own
        /// platform only, so the build would show no ads at all).
        /// </summary>
        public static string ForBuild(AdPlatform platform, bool development, string given, out string error)
        {
            error = null;
            given = given?.Trim();
            if (string.IsNullOrEmpty(given)) return development ? SampleAppId(platform) : "";
            if (!IsAppId(given))
            {
                error = $"'{given}' is not an AdMob app id (ca-app-pub-<16 digits>~<10 digits>)";
                return null;
            }
            if (IsOtherPlatforms(platform, given))
            {
                error = $"'{given}' is the {Other(platform)} app's AdMob id; the {platform} build needs its own app's";
                return null;
            }
            if (!development && IsSample(given))
            {
                error = "a release must not carry Google's sample AdMob app id: it serves test ads that pay nothing";
                return null;
            }
            return given;
        }

        /// <summary>
        /// The rewarded unit to load, or null when this build must offer no ads. A development
        /// build loads Google's sample unit. A release loads the configured unit only when the
        /// build carries a real app id, the unit is a real one, both belong to the same AdMob
        /// account (AdMob serves nothing to another account's unit), and the server credits that
        /// unit's callbacks (<paramref name="server"/>; null is the compiled defaults').
        /// </summary>
        public static string RewardedUnit(bool development, string appId, string configured, AdRules server) =>
            RewardedUnit(AdPlatform.Android, development, appId, configured, server);

        /// <summary>
        /// <see cref="RewardedUnit(bool, string, string, AdRules)"/> for a platform: a development
        /// build loads that platform's sample unit, and a release never loads a unit this file
        /// knows to be the other platform's.
        /// </summary>
        public static string RewardedUnit(AdPlatform platform, bool development, string appId, string configured, AdRules server)
        {
            if (development) return SampleRewardedUnit(platform);
            configured = configured?.Trim();
            if (!IsAppId(appId) || IsSample(appId) || !IsUnitId(configured) || IsSample(configured)) return null;
            if (IsOtherPlatforms(platform, appId) || IsOtherPlatforms(platform, configured)) return null;
            if (Publisher(configured) != Publisher(appId)) return null;
            return (server ?? new AdRules()).Credits(configured) ? configured : null;
        }
    }
}
