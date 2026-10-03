// The server's Progress (docs/api.md), read leniently: a field an older
// server leaves out reads as its default. The progression service parses the
// last snapshot it adopted into one of these and then projects the reports it
// has not yet had confirmed on top, so the same type holds "what the server
// said" and "what the phone shows".
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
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

        /// <summary>Never throws: a field of the wrong shape reads as missing, so an odd snapshot cannot stop the service starting.</summary>
        public static ProgressSnapshot From(JToken t, ProgressionTable table)
        {
            var s = Empty(table);
            if (!(t is JObject o)) return s;
            s.FromServer = true;

            if (o["level"] is JObject level)
            {
                s.XpTotal = Math.Max(0, Lenient.Long(level["xp_total"]) ?? 0);
                int? lv = Lenient.Int(level["level"]);
                long? forNext = Lenient.Long(level["xp_for_next"]);
                s.LevelFromServer = lv != null && forNext != null;
                s.Level = lv ?? 1;
                s.XpIntoLevel = Lenient.Long(level["xp_into_level"]) ?? 0;
                s.XpForNext = forNext ?? 0;
                s.Rank = Lenient.Str(level["rank"]);
            }

            if (o["daily"] is JObject daily)
            {
                s.DailyClaims = Lenient.Long(daily["claims"]) ?? 0;
                s.DailyClaimable = Lenient.Bool(daily["claimable"]) ?? false;
                s.DailyNextAt = Time(daily["next_at"]);
            }

            if (o["free_chest"] is JObject chest)
            {
                s.ChestBanked = Lenient.Int(chest["banked"]) ?? 0;
                s.ChestMax = Lenient.Int(chest["max_banked"]) ?? s.ChestMax;
                s.ChestNextAt = Time(chest["next_at"]);
            }

            if (o["missions"] is JObject missions)
            {
                s.MissionDay = Lenient.Long(missions["day"]) ?? -1;
                foreach (var m in missions["list"] as JArray ?? new JArray())
                {
                    string id = m is JObject mo ? Lenient.Str(mo["id"]) : null;
                    if (id == null) continue;
                    s.Missions.Add(new MissionState
                    {
                        Id = id,
                        Progress = Lenient.Int(m["progress"]) ?? 0,
                        Target = Lenient.Int(m["target"]) ?? table.Mission(id)?.Target ?? 1,
                        Claimed = Lenient.Bool(m["claimed"]) ?? false,
                    });
                }
            }

            if (o["journey"] is JObject journey)
            {
                if (journey["stars"] is JObject stars)
                    foreach (var p in stars.Properties())
                        if (Lenient.Int(p.Value) is int n) s.Stars[p.Name] = n;
                foreach (var c in Lenient.Strings(journey["checkpoints"])) s.Checkpoints.Add(c);
            }

            if (o["career"] is JObject career)
            {
                foreach (var w in Lenient.Strings(career["won"]))
                    if (!s.CareerWon.Contains(w)) s.CareerWon.Add(w);
                foreach (var tr in career["trophies"] as JArray ?? new JArray())
                {
                    string id = tr is JObject to ? Lenient.Str(to["event_id"]) : null;
                    if (id == null) continue;
                    s.Trophies.Add(new TrophyRecord { EventId = id, WonAtUtc = Time(tr["won_at"]) });
                }
            }

            if (o["ranked"] is JObject ranked)
            {
                s.HasRanked = true;
                s.Rating = Lenient.Int(ranked["rating"]) ?? s.Rating;
                s.RatingDeviation = Lenient.Int(ranked["rd"]) ?? 0;
                s.RankedGames = Lenient.Int(ranked["games"]) ?? 0;
                s.Division = Lenient.Str(ranked["division"]);
                s.Provisional = Lenient.Bool(ranked["provisional"]) ?? s.RankedGames < table.PlacementGames;
            }

            foreach (var b in o["badges"] as JArray ?? new JArray())
            {
                string id = b is JObject bo ? Lenient.Str(bo["id"]) : Lenient.Str(b);
                if (id != null) s.Badges[id] = b is JObject ? Time(b["earned_at"]) : default;
            }

            if (o["counters"] is JObject counters)
                foreach (var p in counters.Properties())
                    if (Lenient.Long(p.Value) is long v) s.Counters[p.Name] = v;

            return s;
        }

        /// <summary>RFC 3339 → UTC; Newtonsoft may already have parsed it as a date. Anything else is no time.</summary>
        public static DateTime Time(JToken t)
        {
            if (t == null) return default;
            if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            if (t.Type != JTokenType.String) return default;
            return DateTimeOffset.TryParse((string)t, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : default;
        }
    }
}
