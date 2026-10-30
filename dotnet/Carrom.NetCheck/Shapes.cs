using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;

/// <summary>
/// The shapes the client reads, checked strictly. The game's parsers are
/// lenient on purpose (a missing or misnamed field reads as its default), so
/// a name the server spells differently would never fail there: it would just
/// show zero. Each check lists every field the client reads, with its JSON
/// type, and returns what is missing or of another type.
/// </summary>
static class Shapes
{
    public const string Int = "integer", Bool = "boolean", Str = "string", Time = "time", Obj = "object", Arr = "array";

    /// <summary>api.md's Grant sources.</summary>
    public static readonly string[] Sources =
        { "level_up", "daily", "free_chest", "stage", "checkpoint", "star_road", "mission", "match", "career", "division", "badge" };

    /// <summary>Every counter the client reads (projection, stats, badge progress).</summary>
    public static readonly string[] Counters =
    {
        "games", "wins", "online_games", "online_wins", "online_streak", "best_streak", "pieces", "queens",
        "cushion_pots", "multi_pots", "clean_sweeps", "computer_xp_today",
    };

    static readonly string[] ProgressKeys = { "level", "daily", "free_chest", "missions", "journey", "career", "ranked", "badges", "counters" };

    static bool Is(JToken t, string type)
    {
        switch (type)
        {
            case Int: return t?.Type == JTokenType.Integer;
            case Bool: return t?.Type == JTokenType.Boolean;
            case Str: return t?.Type == JTokenType.String;
            case Obj: return t is JObject;
            case Arr: return t is JArray;
            case Time:
                return t?.Type == JTokenType.Date || (t?.Type == JTokenType.String && DateTimeOffset.TryParse((string)t,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _));
            default: return false;
        }
    }

    static string Describe(JToken t) => t == null ? "missing" : t.Type.ToString().ToLowerInvariant();

    static void Need(List<string> problems, JToken parent, string where, params (string Key, string Type)[] fields)
    {
        if (!(parent is JObject o))
        {
            problems.Add($"{where}: {Describe(parent)}, the client reads an object");
            return;
        }
        foreach (var (key, type) in fields)
            if (!Is(o[key], type)) problems.Add($"{where}.{key}: {Describe(o[key])}, the client reads {type}");
    }

    static void Each(List<string> problems, JToken parent, string key, string where, Action<JToken, string> item)
    {
        if (!(parent?[key] is JArray a)) return;
        for (int i = 0; i < a.Count; i++) item(a[i], $"{where}.{key}[{i}]");
    }

    public static List<string> Progress(JToken p, string where = "progress")
    {
        var problems = new List<string>();
        Need(problems, p, where, ("level", Obj), ("daily", Obj), ("free_chest", Obj), ("missions", Obj), ("journey", Obj),
            ("career", Obj), ("ranked", Obj), ("badges", Arr), ("counters", Obj));
        if (!(p is JObject o)) return problems;
        Need(problems, o["level"], where + ".level", ("level", Int), ("xp_total", Int), ("xp_into_level", Int), ("xp_for_next", Int), ("rank", Str));
        Need(problems, o["daily"], where + ".daily", ("claims", Int), ("claimable", Bool), ("next_at", Time));
        Need(problems, o["free_chest"], where + ".free_chest", ("banked", Int), ("max_banked", Int), ("next_at", Time));
        Need(problems, o["missions"], where + ".missions", ("day", Int), ("list", Arr));
        Each(problems, o["missions"], "list", where + ".missions", (m, w) => Need(problems, m, w, ("id", Str), ("progress", Int), ("target", Int), ("claimed", Bool)));
        Need(problems, o["journey"], where + ".journey", ("stars", Obj), ("checkpoints", Arr));
        if (o["journey"]?["stars"] is JObject stars)
            foreach (var s in stars.Properties())
                if (!Is(s.Value, Int)) problems.Add($"{where}.journey.stars.{s.Name}: {Describe(s.Value)}, the client reads integer");
        Strings(problems, o["journey"]?["checkpoints"], where + ".journey.checkpoints");
        Need(problems, o["career"], where + ".career", ("won", Arr), ("trophies", Arr));
        Strings(problems, o["career"]?["won"], where + ".career.won");
        Each(problems, o["career"], "trophies", where + ".career", (t, w) => Need(problems, t, w, ("event_id", Str), ("won_at", Time)));
        Need(problems, o["ranked"], where + ".ranked", ("rating", Int), ("rd", Int), ("games", Int), ("division", Str), ("provisional", Bool));
        Each(problems, o, "badges", where, (b, w) => Need(problems, b, w, ("id", Str), ("earned_at", Time)));
        Need(problems, o["counters"], where + ".counters", Counters.Select(c => (c, Int)).ToArray());
        if (o["counters"] is JObject counters)
            foreach (var c in counters.Properties())
                if (!Is(c.Value, Int)) problems.Add($"{where}.counters.{c.Name}: {Describe(c.Value)}, the client reads integer");
        return problems;
    }

    static void Strings(List<string> problems, JToken t, string where)
    {
        if (!(t is JArray a)) return;
        for (int i = 0; i < a.Count; i++)
            if (!Is(a[i], Str)) problems.Add($"{where}[{i}]: {Describe(a[i])}, the client reads string");
    }

    /// <summary>GET /app-config: every field AppConfig reads, with the type it reads it as.</summary>
    public static List<string> AppConfig(JToken c)
    {
        var problems = new List<string>();
        Need(problems, c, "app_config", ("config_version", Int), ("flags", Obj), ("turn_seconds", Int), ("online_aim_guide", Str),
            ("economy", Obj), ("room_cards", Obj), ("ads", Obj), ("rules", Arr));
        Need(problems, c?["ads"], "app_config.ads", ("rewarded_ad_units", Arr));
        Strings(problems, (c?["ads"] as JObject)?["rewarded_ad_units"], "app_config.ads.rewarded_ad_units");
        Need(problems, c?["economy"], "app_config.economy", ("daily_coins", Int), ("daily_room_cards", Int), ("win_coins", Int),
            ("win_coins_daily_cap", Int), ("ad_coins", Int), ("ad_room_cards", Int), ("ad_daily_cap", Int));
        Need(problems, c?["room_cards"], "app_config.room_cards", ("refill_when_below", Int), ("refill_to", Int), ("refill_step", Int),
            ("refill_minutes", Int), ("price_coins", Int), ("max_per_purchase", Int), ("welcome", Int));
        if (c?["flags"] is JObject flags)
            foreach (var f in flags.Properties())
                if (!Is(f.Value, Bool)) problems.Add($"app_config.flags.{f.Name}: {Describe(f.Value)}, the client reads boolean");
        // The rules versions the server plays: without this one listed, the app holds its Journey claims.
        RulesList(problems, c?["rules"], "app_config.rules");
        // Absent from servers older than link codes; when present, a list of strings.
        if (c?["auth_providers"] != null)
        {
            if (!Is(c["auth_providers"], Arr)) problems.Add($"app_config.auth_providers: {Describe(c["auth_providers"])}, the client reads array");
            else Strings(problems, c["auth_providers"], "app_config.auth_providers");
        }
        return problems;
    }

    /// <summary>GET /health: what production plays, for anyone to see (api.md, Rules versions).</summary>
    public static List<string> Health(JToken h)
    {
        var problems = new List<string>();
        Need(problems, h, "health", ("status", Str), ("rules", Arr));
        RulesList(problems, h?["rules"], "health.rules");
        return problems;
    }

    /// <summary>POST /journey/verify's extras: the stars, and the version whose core replayed the claim.</summary>
    public static readonly (string Key, string Type)[] Verified = { ("stars", Int), ("rules", Int) };

    /// <summary>A list of rules versions: whole numbers, this app's among them.</summary>
    static void RulesList(List<string> problems, JToken t, string where)
    {
        if (!(t is JArray rules)) return;
        for (int i = 0; i < rules.Count; i++)
            if (!Is(rules[i], Int)) problems.Add($"{where}[{i}]: {Describe(rules[i])}, the client reads integer");
        if (!rules.Any(r => r.Type == JTokenType.Integer && (long)r == Params.RulesVersion))
            problems.Add($"{where}: {rules.ToString(Newtonsoft.Json.Formatting.None)} does not list this app's version {Params.RulesVersion}");
    }

    /// <summary>Fields of a Progress the client does not read: worth knowing, not a failure.</summary>
    public static IEnumerable<string> Unread(JToken p) =>
        p is JObject o ? o.Properties().Select(x => x.Name).Where(n => !ProgressKeys.Contains(n)) : Enumerable.Empty<string>();

    public static List<string> Grant(JToken g, string where)
    {
        var problems = new List<string>();
        Need(problems, g, where, ("source", Str), ("title", Str), ("reward", Obj));
        if (g?["source"]?.Type == JTokenType.String && !Sources.Contains((string)g["source"]))
            problems.Add($"{where}.source: \"{g["source"]}\" is not one of api.md's sources");
        Need(problems, g?["reward"], where + ".reward", ("coins", Int), ("room_cards", Int), ("xp", Int), ("items", Arr));
        Strings(problems, g?["reward"]?["items"], where + ".reward.items");
        if (g is JObject o && o["badge"] != null && !Is(o["badge"], Str)) problems.Add($"{where}.badge: {Describe(o["badge"])}, the client reads string");
        return problems;
    }

    /// <summary>api.md's mutating answer, {grants, progress, wallet} plus the named extras.</summary>
    public static List<string> Answer(JToken a, params (string Key, string Type)[] extra)
    {
        var problems = new List<string>();
        Need(problems, a, "answer", new[] { ("grants", Arr), ("progress", Obj), ("wallet", Obj) }.Concat(extra).ToArray());
        Each(problems, a, "grants", "answer", (g, w) => problems.AddRange(Grant(g, w)));
        problems.AddRange(Progress(a?["progress"], "answer.progress"));
        Need(problems, a?["wallet"], "answer.wallet", ("coins", Int), ("room_cards", Int));
        return problems;
    }

    /// <summary>
    /// What ProgressSnapshot.From made of a Progress, against the Progress itself:
    /// every value the client keeps must be the one the server sent.
    /// </summary>
    public static List<string> Parsed(ProgressSnapshot s, JObject p)
    {
        var problems = new List<string>();
        void Same<T>(string what, T client, T server)
        {
            if (!EqualityComparer<T>.Default.Equals(client, server)) problems.Add($"{what}: client {client}, server {server}");
        }
        var level = p["level"];
        Same("level.xp_total", s.XpTotal, (long)level["xp_total"]);
        Same("level.level", s.Level, (int)level["level"]);
        Same("level.xp_into_level", s.XpIntoLevel, (long)level["xp_into_level"]);
        Same("level.xp_for_next", s.XpForNext, (long)level["xp_for_next"]);
        Same("level.rank", s.Rank, (string)level["rank"]);
        Same("level fields kept", s.LevelFromServer, true);
        var daily = p["daily"];
        Same("daily.claims", s.DailyClaims, (long)daily["claims"]);
        Same("daily.claimable", s.DailyClaimable, (bool)daily["claimable"]);
        Same("daily.next_at", s.DailyNextAt, ProgressSnapshot.Time(daily["next_at"]));
        var chest = p["free_chest"];
        Same("free_chest.banked", s.ChestBanked, (int)chest["banked"]);
        Same("free_chest.max_banked", s.ChestMax, (int)chest["max_banked"]);
        Same("free_chest.next_at", s.ChestNextAt, ProgressSnapshot.Time(chest["next_at"]));
        Same("missions.day", s.MissionDay, (long)p["missions"]["day"]);
        var list = (JArray)p["missions"]["list"];
        Same("missions.list count", s.Missions.Count, list.Count);
        for (int i = 0; i < Math.Min(list.Count, s.Missions.Count); i++)
        {
            var m = s.Missions[i];
            Same($"missions[{i}]", $"{m.Id} {m.Progress}/{m.Target} {m.Claimed}",
                $"{list[i]["id"]} {(int)list[i]["progress"]}/{(int)list[i]["target"]} {(bool)list[i]["claimed"]}");
        }
        var stars = (JObject)p["journey"]["stars"];
        Same("journey.stars", Join(s.Stars.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}")),
            Join(stars.Properties().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => $"{x.Name}={(int)x.Value}")));
        Same("journey.checkpoints", Join(s.Checkpoints.OrderBy(x => x, StringComparer.Ordinal)),
            Join(p["journey"]["checkpoints"].Select(x => (string)x).OrderBy(x => x, StringComparer.Ordinal)));
        Same("career.won", Join(s.CareerWon), Join(p["career"]["won"].Select(x => (string)x)));
        Same("career.trophies", Join(s.Trophies.Select(t => t.EventId + "@" + t.WonAtUtc.ToString("o"))),
            Join(p["career"]["trophies"].Select(t => (string)t["event_id"] + "@" + ProgressSnapshot.Time(t["won_at"]).ToString("o"))));
        var ranked = p["ranked"];
        Same("ranked seen", s.HasRanked, true);
        Same("ranked.rating", s.Rating, (int)ranked["rating"]);
        Same("ranked.rd", s.RatingDeviation, (int)ranked["rd"]);
        Same("ranked.games", s.RankedGames, (int)ranked["games"]);
        Same("ranked.division", s.Division, (string)ranked["division"]);
        Same("ranked.provisional", s.Provisional, (bool)ranked["provisional"]);
        Same("badges", Join(s.Badges.OrderBy(x => x.Key, StringComparer.Ordinal).Select(b => b.Key + "@" + b.Value.ToString("o"))),
            Join(p["badges"].OrderBy(b => (string)b["id"], StringComparer.Ordinal).Select(b => (string)b["id"] + "@" + ProgressSnapshot.Time(b["earned_at"]).ToString("o"))));
        foreach (var c in ((JObject)p["counters"]).Properties()) Same("counters." + c.Name, s.Counter(c.Name), (long)c.Value);
        return problems;
    }

    /// <summary>What ProgressAnswer.From made of an answer, against the answer.</summary>
    public static List<string> Parsed(ProgressAnswer a, JObject raw)
    {
        var problems = new List<string>();
        var grants = raw["grants"] as JArray ?? new JArray();
        if (a.Grants.Count != grants.Count) problems.Add($"grants: client read {a.Grants.Count}, server sent {grants.Count}");
        for (int i = 0; i < Math.Min(a.Grants.Count, grants.Count); i++)
        {
            var g = a.Grants[i];
            var r = grants[i];
            string client = $"{g.Source}|{g.Title}|{g.Coins}|{g.RoomCards}|{g.Xp}|{Join(g.Items)}|{g.Badge}";
            string server = $"{r["source"]}|{r["title"]}|{(long)r["reward"]["coins"]}|{(long)r["reward"]["room_cards"]}|{(long)r["reward"]["xp"]}|" +
                            $"{Join(r["reward"]["items"].Select(x => (string)x))}|{(string)r["badge"]}";
            if (client != server) problems.Add($"grants[{i}]: client {client}, server {server}");
        }
        if (!JToken.DeepEquals(a.Progress, raw["progress"])) problems.Add("progress: the client kept another object than the one sent");
        if (a.Wallet == null || a.Wallet.Coins != (long)raw["wallet"]["coins"] || a.Wallet.RoomCards != (long)raw["wallet"]["room_cards"])
            problems.Add($"wallet: client {a.Wallet?.Coins}/{a.Wallet?.RoomCards}, server {raw["wallet"]}");
        if (raw["stars"] != null && a.Stars != (int)raw["stars"]) problems.Add($"stars: client {a.Stars}, server {raw["stars"]}");
        return problems;
    }

    /// <summary>
    /// The server's derived fields against the client's own tables: the phone
    /// projects levels, missions and divisions with these, offline.
    /// </summary>
    public static List<string> Rules(JObject p, ProgressionTable table, long today)
    {
        var problems = new List<string>();
        long xp = (long)p["level"]["xp_total"];
        var at = table.LevelForTotalXp(xp);
        string client = $"level {at.Level} {at.XpIntoLevel}/{at.XpForNext} {table.RankFor(at.Level).Name}";
        string server = $"level {p["level"]["level"]} {p["level"]["xp_into_level"]}/{p["level"]["xp_for_next"]} {p["level"]["rank"]}";
        if (client != server) problems.Add($"{xp} XP: client table says {client}, server {server}");
        long day = (long)p["missions"]["day"];
        if (day != today) problems.Add($"missions.day: client's day {today}, server {day}");
        client = Join(table.MissionsForDay(day).Select(m => $"{m.Id}/{m.Target}"));
        server = Join(p["missions"]["list"].Select(m => $"{m["id"]}/{m["target"]}"));
        if (client != server) problems.Add($"day {day}'s missions: client table {client}, server {server}");
        int rating = (int)p["ranked"]["rating"];
        string division = table.DivisionFor(rating).Id;
        if (division != (string)p["ranked"]["division"]) problems.Add($"rating {rating}: client division {division}, server {p["ranked"]["division"]}");
        bool provisional = (int)p["ranked"]["games"] < table.PlacementGames;
        if (provisional != (bool)p["ranked"]["provisional"]) problems.Add($"provisional: client {provisional}, server {p["ranked"]["provisional"]}");
        if (table.FreeChest.MaxBanked != (int)p["free_chest"]["max_banked"])
            problems.Add($"free_chest.max_banked: client table {table.FreeChest.MaxBanked}, server {p["free_chest"]["max_banked"]}");
        return problems;
    }

    public static string Join(IEnumerable<string> xs) => string.Join(",", xs);

    /// <summary>A reward as one comparable line.</summary>
    public static string Line(long coins, long cards, long xp, IEnumerable<string> items) =>
        $"{coins}c {cards}rc {xp}xp [{Join(items.OrderBy(x => x, StringComparer.Ordinal))}]";

    public static string Line(ProgressionTable.Reward r) => r == null ? "nothing" : Line(r.Coins, r.RoomCards, r.Xp, r.Items);

    public static string Line(WireGrant g) => Line(g.Coins, g.RoomCards, g.Xp, g.Items);

    public static string Report(List<string> problems) => problems.Count == 0 ? "" : " -- " + string.Join("; ", problems);
}
