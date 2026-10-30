// AdMob's identifiers, and which of them a build may use. The app id is the
// build's: Editor/AdMobBuild.cs writes it into the manifest, where the SDK reads
// it at launch (and crashes the app without one, so a build given an empty id
// leaves the SDK out; a release given none carries the owner's). The rewarded
// unit is ClientConfig's, from Remote Config: which unit this platform loads is
// the app's own choice. Which units pay is the
// server's (app-config ads.rewarded_ad_units, AppConfig), so a release offers
// only a unit that list lets through. Development builds use Google's sample
// ids, which serve test ads and earn nothing; a release that carried one would
// show test ads to players and never pay, so a release refuses them.
//
// Pure managed code: the build script, the game and the tests share it.
using System;
using System.Text.RegularExpressions;
using Carrom.Game.Net;

namespace Carrom.Game.Services.Online
{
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

        /// <summary>The Gradle property the build writes the app id into; Ads.androidlib/build.gradle reads it.</summary>
        public const string GradleProperty = "carromAdmobAppId";

        /// <summary>The build script's argument for the app id.</summary>
        public const string BuildArgument = "-admobAppId";

        /// <summary>The environment variable a release build takes the app id from.</summary>
        public const string BuildEnvironment = "CARROM_ADMOB_APP_ID";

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
        public static string ForBuild(bool development, string given, out string error)
        {
            error = null;
            given = given?.Trim();
            if (string.IsNullOrEmpty(given)) return development ? SampleAppIdAndroid : "";
            if (!IsAppId(given))
            {
                error = $"'{given}' is not an AdMob app id (ca-app-pub-<16 digits>~<10 digits>)";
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
        public static string RewardedUnit(bool development, string appId, string configured, AdRules server)
        {
            if (development) return SampleRewardedUnitAndroid;
            configured = configured?.Trim();
            if (!IsAppId(appId) || IsSample(appId) || !IsUnitId(configured) || IsSample(configured)) return null;
            if (Publisher(configured) != Publisher(appId)) return null;
            return (server ?? new AdRules()).Credits(configured) ? configured : null;
        }
    }
}
