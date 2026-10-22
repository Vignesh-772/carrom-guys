// The app's own settings, from Firebase Remote Config (the carrom-guys
// project's client template, remoteconfig/remoteconfig.template.json). Only
// what the app alone decides lives here: links, words, the computer's ladder,
// lobby tips, frame rate and quality cut-offs, launch sign-in, whether the
// iOS build offers room voice, the AdMob unit the app loads its rewarded ads
// from, the App Store page the update screen opens, telemetry's switches.
// Anything the server enforces (room cards, prices, payouts, timers, feature
// flags) is AppConfig, served by the server from its own database; never copy
// one here, or the app could promise a rule the server does not play.
//
// Remote Config hands every value over as a string. Each one is parsed and
// checked on its own: a typo in the console costs that one setting, which falls
// back to the compiled default below, and never the rest. The defaults equal
// the template's, so a phone that has never fetched plays exactly as one that
// has. A test reads the template to keep the two the same.
//
// Pure managed code with no Unity API, so it is easy to test.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Services
{
    /// <summary>One step of the computer's ladder in the setup sheet.</summary>
    public readonly struct ComputerLevel : IEquatable<ComputerLevel>
    {
        /// <summary>The planner's strength, 1–10.</summary>
        public readonly int Strength;
        public readonly string Name;

        public ComputerLevel(int strength, string name)
        {
            Strength = strength;
            Name = name;
        }

        public bool Equals(ComputerLevel other) => Strength == other.Strength && Name == other.Name;
        public override bool Equals(object obj) => obj is ComputerLevel other && Equals(other);
        public override int GetHashCode() => Strength * 397 ^ (Name?.GetHashCode() ?? 0);
        public override string ToString() => $"{Strength} {Name}";
    }

    public sealed class ClientConfig
    {
        /// <summary>The setup sheet lays its cards out in one row; more than this do not fit.</summary>
        public const int MaxComputerLevels = 5;

        public string PrivacyUrl = "https://carrom-guys.web.app/privacy";
        public string TermsUrl = "https://carrom-guys.web.app/terms";
        /// <summary>
        /// The App Store page the iPhone app's update screen opens (Android opens its Play
        /// listing). Empty until the app is listed: the screen then says where to update
        /// and shows no button.
        /// </summary>
        public string AppStoreUrl = "";
        /// <summary>The room invite; <c>{code}</c> is the room code, and must be there.</summary>
        public string InviteMessage = "Join my Carrom Guys room! Open the game, tap Online, then Join room, and enter {code}.";

        public IReadOnlyList<ComputerLevel> ComputerLevels = new[]
        {
            new ComputerLevel(1, "Easy"),
            new ComputerLevel(3, "Medium"),
            new ComputerLevel(5, "Hard"),
            new ComputerLevel(7, "Expert"),
            new ComputerLevel(10, "Master"),
        };
        /// <summary>The computer opponents' names, given out in seat order.</summary>
        public IReadOnlyList<string> ComputerNames = new[] { "Chotu", "Munna", "Guddu" };

        public IReadOnlyList<string> MatchmakingTips = new[]
        {
            "Pocket the queen, then cover her with one of your own coins on the very next strike.",
            "A thin cut sends a coin along the cushion and into the corner pocket.",
            "Pocketing the striker is a foul. A little less power often wins the board.",
            "Slide the striker along your baseline to find the cleanest angle before you aim.",
            "Coins resting on a cushion are easy pots for whoever strikes next. Clear them early.",
            "In Classic you play your own colour: sinking your opponent's coin helps them.",
        };
        public int MatchmakingTipSeconds = 5;

        /// <summary>Whether a launch asks Play Games, silently, who is signed in.</summary>
        public bool PlayGamesAutoSignIn = true;

        /// <summary>
        /// Whether the iOS build offers room voice (PlatformRules.Voice). Room voice on iOS
        /// leans on LiveKit's platform audio, which LiveKit itself lists known iOS problems
        /// for; this withdraws it there alone. The server's <c>voice</c> flag still decides for all.
        /// </summary>
        public bool VoiceOnIos = true;

        public int TargetFrameRate = 60;
        /// <summary>Auto quality picks High from this much memory, else Medium.</summary>
        public int HighQualityMinRamMb = 4000;
        /// <summary>The board is painted at 4096 from this much memory, else 2048.</summary>
        public int Board4kMinRamMb = 3000;

        /// <summary>
        /// The AdMob rewarded unit a release loads on Android ("ca-app-pub-…/…"); empty for none,
        /// which hides the ad offers. Development builds load Google's test unit whatever this
        /// says, and a release refuses Google's sample ids or another account's unit
        /// (AdMobIds.RewardedUnit). The server pays by its own ticket, not by the unit.
        /// </summary>
        public string AdMobRewardedUnitAndroid = "";

        /// <summary>Firebase Analytics for everyone, or for no one (crash reports are not affected).</summary>
        public bool AnalyticsEnabled = true;
        /// <summary>The share of installs, 0–100, that send the perf_* events (match_end always has its frame rate).</summary>
        public int PerfSamplePercent = 100;
        /// <summary>Different non-fatals one launch sends at most, 0–32.</summary>
        public int NonfatalSessionCap = 8;

        /// <summary>Every Remote Config parameter the app reads; the template has exactly these.</summary>
        public static readonly IReadOnlyList<string> Keys = new[]
        {
            "privacy_url", "terms_url", "app_store_url", "invite_message",
            "computer_levels", "computer_names",
            "matchmaking_tips", "matchmaking_tip_seconds",
            "play_games_auto_sign_in",
            "voice_ios",
            "target_frame_rate", "high_quality_min_ram_mb", "board_4k_min_ram_mb",
            "admob_rewarded_unit_android",
            "analytics_enabled", "perf_sample_percent", "nonfatal_session_cap",
        };

        public static ClientConfig Defaults => new ClientConfig();

        /// <summary>The newest settings known (fetched, cached, or the defaults). Never null.</summary>
        public static ClientConfig Current { get; private set; } = Defaults;

        /// <summary>Raised whenever <see cref="Current"/> changes.</summary>
        public static event Action<ClientConfig> Changed;

        public static void Adopt(ClientConfig config)
        {
            config ??= Defaults;
            if (config.SameAs(Current)) return;
            Current = config;
            Changed?.Invoke(Current);
        }

        /// <summary>The invite with the room code in it.</summary>
        public string Invite(string code) => InviteMessage.Replace("{code}", code);

        /// <summary>
        /// Remote Config's values by parameter name, as the strings it stores. A parameter
        /// that is missing, or does not parse, or is out of range, keeps its default; the
        /// names of those that were there but refused go in <paramref name="refused"/>, for
        /// the log. Never throws.
        /// </summary>
        public static ClientConfig From(IReadOnlyDictionary<string, string> values, ICollection<string> refused = null)
        {
            var c = new ClientConfig();
            if (values == null) return c;
            T Read<T>(string key, Func<string, T> parse, T fallback) where T : class
            {
                if (!values.TryGetValue(key, out var raw) || raw == null) return fallback;
                var v = parse(raw);
                if (v == null) refused?.Add(key);
                return v ?? fallback;
            }
            T? ReadValue<T>(string key, Func<string, T?> parse) where T : struct
            {
                if (!values.TryGetValue(key, out var raw) || raw == null) return null;
                var v = parse(raw);
                if (v == null) refused?.Add(key);
                return v;
            }

            c.PrivacyUrl = Read("privacy_url", Https, c.PrivacyUrl);
            c.TermsUrl = Read("terms_url", Https, c.TermsUrl);
            c.AppStoreUrl = Read("app_store_url", AppStore, c.AppStoreUrl);
            c.InviteMessage = Read("invite_message", Invitation, c.InviteMessage);

            c.ComputerLevels = Read("computer_levels", Levels, c.ComputerLevels);
            c.ComputerNames = Read("computer_names", s => Strings(s, 8, 14), c.ComputerNames);
            c.MatchmakingTips = Read("matchmaking_tips", s => Strings(s, 20, 200), c.MatchmakingTips);
            c.MatchmakingTipSeconds = ReadValue("matchmaking_tip_seconds", s => Int(s, 2, 60)) ?? c.MatchmakingTipSeconds;

            c.PlayGamesAutoSignIn = ReadValue("play_games_auto_sign_in", Bool) ?? c.PlayGamesAutoSignIn;
            c.VoiceOnIos = ReadValue("voice_ios", Bool) ?? c.VoiceOnIos;

            c.TargetFrameRate = ReadValue("target_frame_rate", s => Int(s, 30, 120)) ?? c.TargetFrameRate;
            c.HighQualityMinRamMb = ReadValue("high_quality_min_ram_mb", s => Int(s, 0, 65536)) ?? c.HighQualityMinRamMb;
            c.Board4kMinRamMb = ReadValue("board_4k_min_ram_mb", s => Int(s, 0, 65536)) ?? c.Board4kMinRamMb;

            c.AdMobRewardedUnitAndroid = Read("admob_rewarded_unit_android", AdUnit, c.AdMobRewardedUnitAndroid);
            c.AnalyticsEnabled = ReadValue("analytics_enabled", Bool) ?? c.AnalyticsEnabled;
            c.PerfSamplePercent = ReadValue("perf_sample_percent", s => Int(s, 0, 100)) ?? c.PerfSamplePercent;
            c.NonfatalSessionCap = ReadValue("nonfatal_session_cap", s => Int(s, 0, 32)) ?? c.NonfatalSessionCap;
            return c;
        }

        /// <summary>The same as <see cref="From(IReadOnlyDictionary{string,string})"/>, from the JSON object the Android bridge and the cache hold.</summary>
        public static ClientConfig FromJson(string json, ICollection<string> refused = null)
        {
            if (string.IsNullOrEmpty(json)) return new ClientConfig();
            try
            {
                if (!(JToken.Parse(json) is JObject o)) return new ClientConfig();
                var values = new Dictionary<string, string>();
                foreach (var p in o.Properties())
                    if (p.Value.Type == JTokenType.String) values[p.Name] = (string)p.Value;
                return From(values, refused);
            }
            catch (JsonException)
            {
                return new ClientConfig();
            }
        }

        /// <summary>Every setting equal.</summary>
        public bool SameAs(ClientConfig o) =>
            PrivacyUrl == o.PrivacyUrl && TermsUrl == o.TermsUrl && AppStoreUrl == o.AppStoreUrl && InviteMessage == o.InviteMessage
            && ComputerLevels.SequenceEqual(o.ComputerLevels) && ComputerNames.SequenceEqual(o.ComputerNames)
            && MatchmakingTips.SequenceEqual(o.MatchmakingTips) && MatchmakingTipSeconds == o.MatchmakingTipSeconds
            && PlayGamesAutoSignIn == o.PlayGamesAutoSignIn && VoiceOnIos == o.VoiceOnIos && TargetFrameRate == o.TargetFrameRate
            && HighQualityMinRamMb == o.HighQualityMinRamMb && Board4kMinRamMb == o.Board4kMinRamMb
            && AdMobRewardedUnitAndroid == o.AdMobRewardedUnitAndroid
            && AnalyticsEnabled == o.AnalyticsEnabled && PerfSamplePercent == o.PerfSamplePercent && NonfatalSessionCap == o.NonfatalSessionCap;

        // Only https: the app hands this to the system to open, and any other scheme
        // (intent:, file:, a store deep link) would let one console edit send every
        // player somewhere a web page should never take them.
        static string Https(string s)
        {
            s = s?.Trim();
            return !string.IsNullOrEmpty(s) && Uri.TryCreate(s, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? s : null;
        }

        /// <summary>Empty (no unit: no ads) or the shape of an AdMob ad unit id.</summary>
        static string AdUnit(string s)
        {
            s = s.Trim();
            return s.Length == 0 || Online.AdMobIds.IsUnitId(s) ? s : null;
        }

        /// <summary>
        /// Empty (not listed yet), or an https App Store page: a forced update sends every
        /// player there, so one console typo must not send them to some other site.
        /// </summary>
        static string AppStore(string s)
        {
            s = s?.Trim();
            if (s == "") return "";
            return Https(s) != null && Uri.TryCreate(s, UriKind.Absolute, out var uri)
                   && (uri.Host == "apps.apple.com" || uri.Host == "itunes.apple.com") ? s : null;
        }

        static string Invitation(string s)
        {
            s = s.Trim();
            return s.Length > 0 && s.Length <= 500 && s.Contains("{code}") ? s : null;
        }

        static int? Int(string s, int min, int max) =>
            int.TryParse(s?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ? n : (int?)null;

        static bool? Bool(string s)
        {
            switch (s?.Trim().ToLowerInvariant())
            {
                case "true": case "1": return true;
                case "false": case "0": return false;
                default: return null;
            }
        }

        static JArray JsonArray(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            try { return JToken.Parse(s) as JArray; }
            catch (JsonException) { return null; }
        }

        /// <summary>A JSON array of 1 to <paramref name="most"/> non-blank strings of at most <paramref name="longest"/> characters; anything else is null.</summary>
        static IReadOnlyList<string> Strings(string s, int most, int longest)
        {
            var a = JsonArray(s);
            if (a == null || a.Count == 0 || a.Count > most) return null;
            var list = new List<string>();
            foreach (var t in a)
            {
                string v = t.Type == JTokenType.String ? ((string)t).Trim() : null;
                if (string.IsNullOrEmpty(v) || v.Length > longest) return null;
                list.Add(v);
            }
            return list;
        }

        /// <summary><c>[{"strength":1,"name":"Easy"}, …]</c>: 1 to MaxComputerLevels steps, strengths 1–10 rising, short names.</summary>
        static IReadOnlyList<ComputerLevel> Levels(string s)
        {
            var a = JsonArray(s);
            if (a == null || a.Count == 0 || a.Count > MaxComputerLevels) return null;
            var list = new List<ComputerLevel>();
            foreach (var t in a)
            {
                if (!(t is JObject o) || o["strength"]?.Type != JTokenType.Integer || o["name"]?.Type != JTokenType.String) return null;
                long strength = (long)o["strength"];
                string name = ((string)o["name"]).Trim();
                if (strength < 1 || strength > 10 || name.Length == 0 || name.Length > 12) return null;
                // Rising, so "nearest step" means what it says and the cards read left to right.
                if (list.Count > 0 && strength <= list[list.Count - 1].Strength) return null;
                list.Add(new ComputerLevel((int)strength, name));
            }
            return list;
        }
    }
}
