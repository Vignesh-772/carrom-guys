// The app's own settings, from Firebase Remote Config (the carrom-guys
// project's client template, remoteconfig/remoteconfig.template.json). Only
// what the app alone decides lives here: links, words, the computer's ladder,
// lobby tips, frame rates and the device tiers' cut-offs, launch sign-in,
// whether the iOS build offers room voice, the AdMob units the app loads its
// rewarded ads from (one per platform), the App Store page the update screen
// opens, telemetry's switches.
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

        /// <summary>The most computer names the console may list (each game draws from them).</summary>
        public const int MaxComputerNames = 32;

        /// <summary>The longest computer name the console may set.</summary>
        public const int LongestComputerName = 14;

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
        /// <summary>The computer opponents' names (owner's list, 5 December 2026); each game draws its own (<see cref="DrawComputerNames"/>).</summary>
        public IReadOnlyList<string> ComputerNames = new[]
        {
            "Samyutha", "Siddhu", "Aadhi", "Senthu", "Diya", "Johan", "Kashvi", "Krishita",
            "Rufus", "Nithya Priya", "Srinath", "Deepak", "Ramya", "Yukesh", "Kamalesh", "Gokulnath",
        };

        /// <summary>
        /// Names for one game's <paramref name="count"/> computer seats, drawn at random from
        /// <see cref="ComputerNames"/>: none twice in a game and none the player's own, while the
        /// list has enough. With fewer names than seats the draw starts over, so a name repeats
        /// rather than a seat going unnamed. In seat order, the human's seat not counted.
        /// </summary>
        public IReadOnlyList<string> DrawComputerNames(int count, string playerName, Random random)
        {
            string player = playerName?.Trim() ?? "";
            var pool = ComputerNames.Where(n => !string.Equals(n, player, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Every name is the player's (a console list of one): better a namesake than nobody.
            if (pool.Count == 0) pool = ComputerNames.ToList();
            var drawn = new List<string>(Math.Max(0, count));
            var bag = new List<string>();
            for (int i = 0; i < count; i++)
            {
                if (bag.Count == 0) bag.AddRange(pool);
                int k = random.Next(bag.Count);
                drawn.Add(bag[k]);
                bag.RemoveAt(k);
            }
            return drawn;
        }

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
        /// <summary>Frames per second while nothing on the table moves and nobody touches the screen (FramePace).</summary>
        public int IdleFrameRate = 30;

        // Auto's tier cut-offs (DeviceTier.Detect). Read once per launch, so a new value
        // shows from the next one: a table that changed its look mid-game reads as a glitch.
        /// <summary>Auto picks Low below this much memory (MB). Android reports a 4 GB phone as about 3700.</summary>
        public int LowTierRamMb = 3500;
        /// <summary>Auto picks Low with this many CPU cores or fewer.</summary>
        public int LowTierCores = 4;
        /// <summary>Auto picks Low when the screen's short side is this many pixels or fewer (HD+ screens are budget phones).</summary>
        public int LowTierScreenPx = 720;
        /// <summary>Auto picks Low on a GPU whose name contains any of these (case ignored).</summary>
        public IReadOnlyList<string> LowTierGpus = new[]
        {
            "Mali-4", "Mali-T", "Mali-G31", "Mali-G51", "Mali-G52", "Mali-G57 MC1",
            "Adreno (TM) 3", "Adreno (TM) 4", "Adreno (TM) 50", "Adreno (TM) 51", "Adreno (TM) 610",
            "PowerVR Rogue GE8", "PowerVR Rogue GM9",
        };
        /// <summary>Auto picks High from this much memory (MB), if nothing above put the phone on Low; else Medium.</summary>
        public int HighTierRamMb = 6000;
        /// <summary>Low renders at most this many pixels across (the screen's short side); 0 is the screen's own.</summary>
        public int LowTierRenderWidth = 720;
        /// <summary>Medium renders at most this many pixels across; 0 is the screen's own. High always uses the screen's.</summary>
        public int MediumTierRenderWidth = 1080;
        /// <summary>During play, a frame of at least this many ms counts as slow for the step-down (never under 1.5 frames at the target: FramePace.SlowFrameMs).</summary>
        public int StepDownSlowFrameMs = 25;
        /// <summary>After this many seconds of play whose median frame is slow, Auto steps down a tier for good (0: never).</summary>
        public int StepDownAfterSeconds = 20;

        /// <summary>
        /// The AdMob rewarded unit a release loads on Android ("ca-app-pub-…/…"); empty for none,
        /// which hides the ad offers. Development builds load Google's test unit whatever this
        /// says, and a release refuses Google's sample ids or another account's unit
        /// (AdMobIds.RewardedUnit). The server pays by its own ticket, not by the unit.
        /// </summary>
        public string AdMobRewardedUnitAndroid = Online.AdMobIds.OwnerRewardedUnitAndroid;

        /// <summary>
        /// The AdMob rewarded unit a release loads on the iPhone, from the iOS app's own AdMob
        /// account entry; empty for none, which hides the ad offers there. The same rules as
        /// Android's. The iPhone fetches Remote Config from build 11 (CarromFirebase.mm); before
        /// that, and until a fetch lands, it plays by this default.
        /// </summary>
        public string AdMobRewardedUnitIos = Online.AdMobIds.OwnerRewardedUnitIos;

        /// <summary>The rewarded unit this platform's release loads.</summary>
        public string AdMobRewardedUnit(Online.AdPlatform platform) =>
            platform == Online.AdPlatform.Ios ? AdMobRewardedUnitIos : AdMobRewardedUnitAndroid;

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
            "target_frame_rate", "idle_frame_rate",
            "low_tier_ram_mb", "low_tier_cores", "low_tier_screen_px", "low_tier_gpus", "high_tier_ram_mb",
            "low_tier_render_width", "medium_tier_render_width",
            "step_down_slow_frame_ms", "step_down_after_seconds",
            "admob_rewarded_unit_android", "admob_rewarded_unit_ios",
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
            c.ComputerNames = Read("computer_names", s => Strings(s, MaxComputerNames, LongestComputerName), c.ComputerNames);
            c.MatchmakingTips = Read("matchmaking_tips", s => Strings(s, 20, 200), c.MatchmakingTips);
            c.MatchmakingTipSeconds = ReadValue("matchmaking_tip_seconds", s => Int(s, 2, 60)) ?? c.MatchmakingTipSeconds;

            c.PlayGamesAutoSignIn = ReadValue("play_games_auto_sign_in", Bool) ?? c.PlayGamesAutoSignIn;
            c.VoiceOnIos = ReadValue("voice_ios", Bool) ?? c.VoiceOnIos;

            c.TargetFrameRate = ReadValue("target_frame_rate", s => Int(s, 30, 120)) ?? c.TargetFrameRate;
            c.IdleFrameRate = ReadValue("idle_frame_rate", s => Int(s, 10, 120)) ?? c.IdleFrameRate;
            c.LowTierRamMb = ReadValue("low_tier_ram_mb", s => Int(s, 0, 65536)) ?? c.LowTierRamMb;
            c.LowTierCores = ReadValue("low_tier_cores", s => Int(s, 0, 64)) ?? c.LowTierCores;
            c.LowTierScreenPx = ReadValue("low_tier_screen_px", s => Int(s, 0, 8192)) ?? c.LowTierScreenPx;
            c.LowTierGpus = Read("low_tier_gpus", GpuNames, c.LowTierGpus);
            c.HighTierRamMb = ReadValue("high_tier_ram_mb", s => Int(s, 0, 65536)) ?? c.HighTierRamMb;
            c.LowTierRenderWidth = ReadValue("low_tier_render_width", RenderWidth) ?? c.LowTierRenderWidth;
            c.MediumTierRenderWidth = ReadValue("medium_tier_render_width", RenderWidth) ?? c.MediumTierRenderWidth;
            c.StepDownSlowFrameMs = ReadValue("step_down_slow_frame_ms", s => Int(s, 1, 1000)) ?? c.StepDownSlowFrameMs;
            c.StepDownAfterSeconds = ReadValue("step_down_after_seconds", s => Int(s, 0, 3600)) ?? c.StepDownAfterSeconds;

            c.AdMobRewardedUnitAndroid = Read("admob_rewarded_unit_android", AdUnit, c.AdMobRewardedUnitAndroid);
            c.AdMobRewardedUnitIos = Read("admob_rewarded_unit_ios", AdUnit, c.AdMobRewardedUnitIos);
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
            && IdleFrameRate == o.IdleFrameRate
            && LowTierRamMb == o.LowTierRamMb && LowTierCores == o.LowTierCores && LowTierScreenPx == o.LowTierScreenPx
            && LowTierGpus.SequenceEqual(o.LowTierGpus) && HighTierRamMb == o.HighTierRamMb
            && LowTierRenderWidth == o.LowTierRenderWidth && MediumTierRenderWidth == o.MediumTierRenderWidth
            && StepDownSlowFrameMs == o.StepDownSlowFrameMs && StepDownAfterSeconds == o.StepDownAfterSeconds
            && AdMobRewardedUnitAndroid == o.AdMobRewardedUnitAndroid && AdMobRewardedUnitIos == o.AdMobRewardedUnitIos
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

        // A cap below a phone's narrowest screens would blur everything; 0 means no cap.
        static int? RenderWidth(string s)
        {
            var n = Int(s, 0, 8192);
            return n == 0 || n >= 360 ? n : null;
        }

        /// <summary>A JSON array of up to 64 GPU name fragments (each 2–48 characters); an empty list is allowed: no GPU is singled out.</summary>
        static IReadOnlyList<string> GpuNames(string s)
        {
            var a = JsonArray(s);
            if (a == null || a.Count > 64) return null;
            var list = new List<string>();
            foreach (var t in a)
            {
                string v = t.Type == JTokenType.String ? ((string)t).Trim() : null;
                if (v == null || v.Length < 2 || v.Length > 48) return null;
                list.Add(v);
            }
            return list;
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
