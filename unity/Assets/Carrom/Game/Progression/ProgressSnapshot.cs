// The server's Progress (docs/api.md), read leniently: a field an older
// server leaves out reads as its default. The progression service parses the
// last snapshot it adopted into one of these and then projects the reports it
// has not yet had confirmed on top, so the same type holds "what the server
// said" and "what the phone shows".
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Progression
{
    public sealed class MissionState
    {
        public string Id;
        public int Progress;
        public int Target;
        public bool Claimed;
    }

    public sealed class TrophyRecord
    {
        public string EventId;
        public DateTime WonAtUtc;
    }

    public sealed class ProgressSnapshot
    {
        /// <summary>False for the empty start used before the server has ever answered.</summary>
        public bool FromServer;

        public long XpTotal;
        /// <summary>The server's level fields still describe XpTotal (nothing was projected on top).</summary>
        public bool LevelFromServer;
        public int Level = 1;
        public long XpIntoLevel;
        public long XpForNext;
        public string Rank;

        public long DailyClaims;
        public bool DailyClaimable;
        public DateTime DailyNextAt;

        public int ChestBanked;
        public int ChestMax;
        public DateTime ChestNextAt;

        /// <summary>The UTC day number the missions belong to; -1 when unknown.</summary>
        public long MissionDay = -1;
        public List<MissionState> Missions = new List<MissionState>();

        public Dictionary<string, int> Stars = new Dictionary<string, int>(StringComparer.Ordinal);
        public HashSet<string> Checkpoints = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Won career events in the order they were won.</summary>
        public List<string> CareerWon = new List<string>();
        public List<TrophyRecord> Trophies = new List<TrophyRecord>();

        public bool HasRanked;
        public int Rating;
        public int RatingDeviation;
        public int RankedGames;
        public string Division;
        public bool Provisional = true;

        public Dictionary<string, DateTime> Badges = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        public Dictionary<string, long> Counters = new Dictionary<string, long>(StringComparer.Ordinal);

        public long Counter(string name) => Counters.TryGetValue(name, out var v) ? v : 0;

        public void AddCounter(string name, long by)
        {
            if (by != 0) Counters[name] = Counter(name) + by;
        }

        public void AddXp(long xp)
        {
            if (xp <= 0) return;
            XpTotal += xp;
            LevelFromServer = false;
        }

        public int TotalStars => Stars.Values.Sum();

        /// <summary>A player the server has never answered for: level 1, nothing won, the table's defaults.</summary>
        public static ProgressSnapshot Empty(ProgressionTable table) => new ProgressSnapshot
        {
            ChestMax = table.FreeChest.MaxBanked,
            Rating = (int)table.StartRating,
        };

        public static ProgressSnapshot From(JToken t, ProgressionTable table)
        {
            var s = Empty(table);
            if (!(t is JObject o)) return s;
            s.FromServer = true;

            if (o["level"] is JObject level)
            {
                s.XpTotal = (long?)level["xp_total"] ?? 0;
                s.LevelFromServer = level["level"] != null && level["xp_for_next"] != null;
                s.Level = (int?)level["level"] ?? 1;
                s.XpIntoLevel = (long?)level["xp_into_level"] ?? 0;
                s.XpForNext = (long?)level["xp_for_next"] ?? 0;
                s.Rank = (string)level["rank"];
            }

            if (o["daily"] is JObject daily)
            {
                s.DailyClaims = (long?)daily["claims"] ?? 0;
                s.DailyClaimable = (bool?)daily["claimable"] ?? false;
                s.DailyNextAt = Time(daily["next_at"]);
            }

            if (o["free_chest"] is JObject chest)
            {
                s.ChestBanked = (int?)chest["banked"] ?? 0;
                s.ChestMax = (int?)chest["max_banked"] ?? s.ChestMax;
                s.ChestNextAt = Time(chest["next_at"]);
            }

            if (o["missions"] is JObject missions)
            {
                s.MissionDay = (long?)missions["day"] ?? -1;
                foreach (var m in missions["list"] as JArray ?? new JArray())
                {
                    if (!(m is JObject mo) || (string)mo["id"] == null) continue;
                    s.Missions.Add(new MissionState
                    {
                        Id = (string)mo["id"],
                        Progress = (int?)mo["progress"] ?? 0,
                        Target = (int?)mo["target"] ?? table.Mission((string)mo["id"])?.Target ?? 1,
                        Claimed = (bool?)mo["claimed"] ?? false,
                    });
                }
            }

            if (o["journey"] is JObject journey)
            {
                if (journey["stars"] is JObject stars)
                    foreach (var p in stars.Properties())
                        if (p.Value.Type == JTokenType.Integer) s.Stars[p.Name] = (int)p.Value;
                foreach (var c in journey["checkpoints"] as JArray ?? new JArray())
                    if (c.Type == JTokenType.String) s.Checkpoints.Add((string)c);
            }

            if (o["career"] is JObject career)
            {
                foreach (var w in career["won"] as JArray ?? new JArray())
                    if (w.Type == JTokenType.String && !s.CareerWon.Contains((string)w)) s.CareerWon.Add((string)w);
                foreach (var tr in career["trophies"] as JArray ?? new JArray())
                {
                    if (!(tr is JObject to) || (string)to["event_id"] == null) continue;
                    s.Trophies.Add(new TrophyRecord { EventId = (string)to["event_id"], WonAtUtc = Time(to["won_at"]) });
                }
            }

            if (o["ranked"] is JObject ranked)
            {
                s.HasRanked = true;
                s.Rating = (int?)ranked["rating"] ?? s.Rating;
                s.RatingDeviation = (int?)ranked["rd"] ?? 0;
                s.RankedGames = (int?)ranked["games"] ?? 0;
                s.Division = (string)ranked["division"];
                s.Provisional = (bool?)ranked["provisional"] ?? s.RankedGames < table.PlacementGames;
            }

            foreach (var b in o["badges"] as JArray ?? new JArray())
            {
                if (b is JObject bo && (string)bo["id"] != null) s.Badges[(string)bo["id"]] = Time(bo["earned_at"]);
                else if (b.Type == JTokenType.String) s.Badges[(string)b] = default;
            }

            if (o["counters"] is JObject counters)
                foreach (var p in counters.Properties())
                    if (p.Value.Type == JTokenType.Integer) s.Counters[p.Name] = (long)p.Value;

            return s;
        }

        /// <summary>RFC 3339 → UTC; Newtonsoft may already have parsed it as a date.</summary>
        public static DateTime Time(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return default;
            if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            return DateTimeOffset.TryParse((string)t, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : default;
        }
    }
}
