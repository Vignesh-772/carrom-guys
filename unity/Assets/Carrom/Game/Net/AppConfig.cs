// The numbers the server serves at GET /app-config (docs/api.md, Config). The
// server keeps them in its own database, edited on the admin dashboard; the app
// only ever reads them from the server (Remote Config is for ClientConfig, the
// settings only the app decides). Parsing is lenient on purpose, as the other models are: a
// section or field the server has not sent (an older server, offline, the first
// launch) reads as the compiled default below, and those defaults are the
// server's own. So the app always has a full set of numbers to show, and never
// waits for the network to say how room cards work. Only tool/netcheck.sh's
// strict walk notices a field the server renamed.
//
// Pure managed code with no Unity API: Carrom.NetCheck compiles this file.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Net
{
    /// <summary>How room cards refill and sell: app-config <c>room_cards</c>.</summary>
    public sealed class RoomCardRules
    {
        /// <summary>The refill clock runs only while a player holds fewer than this (1 = only when they have none).</summary>
        public long RefillWhenBelow = 1;
        /// <summary>The free refill never lifts a wallet above this.</summary>
        public long RefillTo = 10;
        /// <summary>Cards credited per tick, never past RefillTo.</summary>
        public long RefillStep = 10;
        /// <summary>From the clock starting to each tick; 0 means at once.</summary>
        public long RefillMinutes = 30;
        public long PriceCoins = 100;
        public long MaxPerPurchase = 50;
        /// <summary>Cards a brand-new account starts with.</summary>
        public long Welcome = 10;

        public static RoomCardRules From(JToken t)
        {
            var d = new RoomCardRules();
            if (!(t is JObject o)) return d;
            d.RefillWhenBelow = Num(o["refill_when_below"]) ?? d.RefillWhenBelow;
            d.RefillTo = Num(o["refill_to"]) ?? d.RefillTo;
            d.RefillStep = Num(o["refill_step"]) ?? d.RefillStep;
            d.RefillMinutes = Num(o["refill_minutes"]) ?? d.RefillMinutes;
            d.PriceCoins = Num(o["price_coins"]) ?? d.PriceCoins;
            d.MaxPerPurchase = Num(o["max_per_purchase"]) ?? d.MaxPerPurchase;
            d.Welcome = Num(o["welcome"]) ?? d.Welcome;
            return d;
        }

        /// <summary>False when the config switches the free refill off (any of its numbers at zero).</summary>
        public bool Refills => RefillWhenBelow >= 1 && RefillTo >= 1 && RefillStep >= 1;

        /// <summary>
        /// Where the refill leaves a player who has run out: ticks of RefillStep until they
        /// hold RefillWhenBelow, never past RefillTo. 10 with the defaults; 4 with the old
        /// rule (below 4, to 4, step 1). Worked out, not simulated: a typo of a billion
        /// must not loop a billion times.
        /// </summary>
        public long TopUpTo
        {
            get
            {
                if (!Refills) return 0;
                long goal = Math.Min(RefillWhenBelow, RefillTo);
                long ticks = goal / RefillStep + (goal % RefillStep == 0 ? 0 : 1);
                return Math.Min(RefillTo, ticks > long.MaxValue / RefillStep ? RefillTo : ticks * RefillStep);
            }
        }

        /// <summary>True when one tick reaches TopUpTo: the whole top-up arrives together.</summary>
        public bool OneTick => !Refills || RefillMinutes <= 0 || RefillStep >= TopUpTo;

        /// <summary>
        /// The refill rule in a sentence, for Help and the store: "When you run out, you're
        /// topped up to 10 free cards after 30 minutes." Built from the served numbers, so
        /// it can never describe a rule the server no longer plays.
        /// </summary>
        public string RefillSentence()
        {
            if (!Refills) return "Room cards don't refill on their own at the moment.";
            long n = TopUpTo;
            string when = RefillMinutes <= 0 ? "straight away" : "after " + Duration(RefillMinutes);
            string trigger = RefillWhenBelow <= 1 ? "When you run out" : $"When you hold fewer than {RefillWhenBelow}";
            if (OneTick)
                return n == 1
                    ? $"{trigger}, you get a free card {when}."
                    : $"{trigger}, you're topped up to {n} free cards {when}.";
            string each = RefillStep == 1 ? "a free card comes back" : $"{RefillStep} free cards come back";
            string upTo = n < RefillWhenBelow ? $", up to {n}" : "";
            return $"While you hold fewer than {RefillWhenBelow}, {each} every {Duration(RefillMinutes)}{upTo}.";
        }

        /// <summary>"Every new player gets 10 room cards." Empty when new players get none.</summary>
        public string WelcomeSentence() => Welcome <= 0 ? "" : Welcome == 1 ? "Every new player gets a room card." : $"Every new player gets {Welcome} room cards.";

        /// <summary>"30 minutes", "1 hour", "90 minutes", "2 hours".</summary>
        public static string Duration(long minutes)
        {
            if (minutes >= 60 && minutes % 60 == 0)
            {
                long h = minutes / 60;
                return h == 1 ? "1 hour" : $"{h} hours";
            }
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        internal static long? Num(JToken t)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.Integer) return (long)t;
            if (t.Type == JTokenType.Float)
            {
                double v = (double)t;
                return double.IsNaN(v) || v < long.MinValue || v > long.MaxValue ? (long?)null : (long)Math.Round(v);
            }
            return null;
        }
    }

    /// <summary>What the economy pays: app-config <c>economy</c>. The server pays from these; the app only shows them.</summary>
    public sealed class EconomyNumbers
    {
        public long DailyCoins = 100;
        public long DailyRoomCards = 1;
        public long WinCoins = 50;
        public long WinCoinsDailyCap = 500;
        public long AdCoins = 50;
        public long AdRoomCards = 1;
        public long AdDailyCap = 10;

        public static EconomyNumbers From(JToken t)
        {
            var d = new EconomyNumbers();
            if (!(t is JObject o)) return d;
            d.DailyCoins = RoomCardRules.Num(o["daily_coins"]) ?? d.DailyCoins;
            d.DailyRoomCards = RoomCardRules.Num(o["daily_room_cards"]) ?? d.DailyRoomCards;
            d.WinCoins = RoomCardRules.Num(o["win_coins"]) ?? d.WinCoins;
            d.WinCoinsDailyCap = RoomCardRules.Num(o["win_coins_daily_cap"]) ?? d.WinCoinsDailyCap;
            d.AdCoins = RoomCardRules.Num(o["ad_coins"]) ?? d.AdCoins;
            d.AdRoomCards = RoomCardRules.Num(o["ad_room_cards"]) ?? d.AdRoomCards;
            d.AdDailyCap = RoomCardRules.Num(o["ad_daily_cap"]) ?? d.AdDailyCap;
            return d;
        }
    }

    /// <summary>Which rewarded ads the server pays for: app-config <c>ads</c>.</summary>
    public sealed class AdRules
    {
        /// <summary>
        /// The rewarded ad units whose AdMob callbacks the server credits, as the dashboard lists
        /// them ("ca-app-pub-…/N" or just N). Empty: the server credits any unit.
        /// </summary>
        public List<string> RewardedAdUnits = new List<string>();

        public static AdRules From(JToken t)
        {
            var d = new AdRules();
            if (!(t is JObject o) || !(o["rewarded_ad_units"] is JArray units)) return d;
            foreach (var u in units)
                if (u.Type == JTokenType.String) d.RewardedAdUnits.Add((string)u);
            return d;
        }

        /// <summary>
        /// Whether the server credits an ad from this unit: the number after its last '/' is
        /// listed, or nothing is (a blank entry lists nothing). The server's own rule
        /// (carrom/config.rs, Ads::check), so the app never offers an ad whose reward the server
        /// would turn away as unknown_ad_unit.
        /// </summary>
        public bool Credits(string unitId)
        {
            var ours = new List<string>();
            foreach (var u in RewardedAdUnits)
            {
                string n = Number(u);
                if (n.Length > 0) ours.Add(n);
            }
            if (ours.Count == 0) return true;
            return unitId != null && ours.Contains(Number(unitId));
        }

        static string Number(string unit)
        {
            unit = (unit ?? "").Trim();
            return unit.Substring(unit.LastIndexOf('/') + 1).Trim();
        }
    }

    /// <summary>GET /app-config, every section this build reads, each falling back to its default.</summary>
    public sealed class AppConfig
    {
        public long ConfigVersion;
        public int TurnSeconds = 20;
        /// <summary>"none", "short" or "full".</summary>
        public string OnlineAimGuide = "short";
        public EconomyNumbers Economy = new EconomyNumbers();
        public RoomCardRules RoomCards = new RoomCardRules();
        public AdRules Ads = new AdRules();
        /// <summary>The flags as served; read them through <see cref="Flag"/>.</summary>
        public Dictionary<string, bool> Flags = new Dictionary<string, bool>();
        /// <summary>
        /// The rules versions the server plays, ascending (docs/api.md, Rules versions). A server
        /// from before versions sends none and plays only 1. Null until a server's document (or
        /// the one cached from it) is known: then nothing is known to be unplayable.
        /// </summary>
        public IReadOnlyList<int> Rules;

        /// <summary>
        /// Whether the server replays a claim played on <paramref name="rules"/> on that version's
        /// own core. True while no server has said: a claim queued before the first answer is
        /// sent once the app knows, and with no answer at all nothing is sent anyway.
        /// </summary>
        public bool PlaysRules(int rules)
        {
            if (Rules == null) return true;
            foreach (int r in Rules)
                if (r == rules) return true;
            return false;
        }

        /// <summary>
        /// The sign-ins this server's /auth/exchange takes now ("apple", "device", "google",
        /// "play_games"). Null when the document has none: a server older than Sign in with Apple
        /// and link codes, which offers neither. Served, never stored; not a flag.
        /// </summary>
        public List<string> AuthProviders;

        /// <summary>The compiled-in document: what the app plays by until a server has answered.</summary>
        public static AppConfig Defaults => new AppConfig();

        /// <summary>The newest config known (served, cached, or the defaults). Never null.</summary>
        public static AppConfig Current { get; private set; } = Defaults;

        /// <summary>Raised whenever <see cref="Current"/> is replaced.</summary>
        public static event Action<AppConfig> Changed;

        public static void Adopt(AppConfig config)
        {
            Current = config ?? Defaults;
            Changed?.Invoke(Current);
        }

        /// <summary>Whether this server's /auth/exchange takes the provider now.</summary>
        public bool TakesProvider(string provider) => AuthProviders != null && AuthProviders.Contains(provider);

        /// <summary>
        /// Link codes may be offered: the server has them (it lists auth_providers, which only
        /// servers with link codes do) and has not switched them off (flags.link_codes).
        /// </summary>
        public bool LinkCodes => AuthProviders != null && Flag("link_codes");

        /// <summary>The server's flag for tournament rooms (docs/api.md, Tournament rooms).</summary>
        public const string TournamentsFlag = "tournaments";

        /// <summary>
        /// Unknown flags count as on, the shared server's rule, except those whose compiled
        /// default is off: real-money purchases, stake tables, and tournament rooms. A server
        /// that does not serve `tournaments` is older than them, so its absence must hide the
        /// entry: the server reads it the other way round, which is why the owner writes it
        /// false in the live config before the server that knows it deploys.
        /// </summary>
        public bool Flag(string name)
        {
            if (Flags.TryGetValue(name, out bool on)) return on;
            return name != "iap" && name != "stake_tables" && name != TournamentsFlag;
        }

        /// <summary>Tournament rooms are open: the flag is served and on.</summary>
        public bool Tournaments => Flag(TournamentsFlag);

        /// <summary>Never throws; anything of the wrong shape reads as its default.</summary>
        public static AppConfig From(JToken t)
        {
            var c = new AppConfig();
            if (!(t is JObject o)) return c;
            c.ConfigVersion = RoomCardRules.Num(o["config_version"]) ?? 0;
            long turn = RoomCardRules.Num(o["turn_seconds"]) ?? c.TurnSeconds;
            c.TurnSeconds = (int)Math.Max(1, Math.Min(int.MaxValue, turn));
            if (o["online_aim_guide"]?.Type == JTokenType.String) c.OnlineAimGuide = (string)o["online_aim_guide"];
            c.Economy = EconomyNumbers.From(o["economy"]);
            c.RoomCards = RoomCardRules.From(o["room_cards"]);
            c.Ads = AdRules.From(o["ads"]);
            if (o["flags"] is JObject flags)
                foreach (var p in flags.Properties())
                    if (p.Value.Type == JTokenType.Boolean) c.Flags[p.Name] = (bool)p.Value;
            c.Rules = RulesFrom(o["rules"]) ?? new[] { 1 };
            if (o["auth_providers"] is JArray providers)
            {
                c.AuthProviders = new List<string>();
                foreach (var p in providers)
                    if (p.Type == JTokenType.String) c.AuthProviders.Add((string)p);
            }
            return c;
        }

        /// <summary>A list of positive whole versions, ascending; anything else (or an empty list) is null.</summary>
        static IReadOnlyList<int> RulesFrom(JToken t)
        {
            if (!(t is JArray a)) return null;
            var list = new List<int>();
            foreach (var v in a)
            {
                long? n = v.Type == JTokenType.Integer ? (long)v : (long?)null;
                if (n == null || n < 1 || n > int.MaxValue) return null;
                if (!list.Contains((int)n)) list.Add((int)n);
            }
            if (list.Count == 0) return null;
            list.Sort();
            return list;
        }
    }
}
