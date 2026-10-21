// A believable mid-game player for building screens without a server: level
// 12 "Striker", two Journey chapters under way, a claimable day-3 reward, a
// banked free chest and three missions. Reward amounts come from the real
// progression.json so screens show true numbers. Claims and reports work and
// raise Granted/Changed like the real service would; nothing is saved.
using System;
using System.Collections.Generic;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.UI.Dev
{
    public sealed class FakeProgression : IProgression
    {
        readonly LevelInfo _level = new LevelInfo();
        readonly List<ChapterInfo> _chapters = new List<ChapterInfo>();
        readonly DailyCalendar _daily = new DailyCalendar();
        readonly FreeChest _chest = new FreeChest();
        readonly List<Mission> _missions = new List<Mission>();
        readonly PlayerStats _stats = new PlayerStats();
        readonly List<(int from, string name)> _ranks = new List<(int, string)>();
        long _totalXp;

        public LevelInfo Level => _level;
        public IReadOnlyList<ChapterInfo> Chapters => _chapters;
        public DailyCalendar Daily => _daily;
        public FreeChest Chest => _chest;
        public IReadOnlyList<Mission> Missions => _missions;
        public PlayerStats Stats => _stats;

        public event Action Changed;
        public event Action<Grant> Granted;

        // The Journey's own chapters and stage names (journey.json on the Journey branch).
        static readonly string[][] StageNames =
        {
            new[] { "First Pot", "Blacks Only", "Cover the Queen", "Off the Cushion", "Kite Over the Wall", "Filter Coffee", "Jasmine String", "Kolam Line", "Tamarind Shade", "Water Tank", "Marina Breeze", "Terrace Champion" },
            new[] { "Chawl Corridor", "Cutting Chai", "Dabba Run", "Local Train", "Monsoon Drip", "Dhobi Lines", "Vada Pav Corner", "Ganpati Lane", "Balcony Gossip", "Gully Cricket", "Marine Drive", "Mill Siren" },
            new[] { "Para Adda", "Hooghly Bank", "Tram Lines", "Rosogolla Rebound", "College Street", "Rainy Afternoon", "Howrah Bridge", "Club Room", "Phuchka Stall", "Football Derby", "Durga Puja", "Victoria Memorial" },
        };

        static readonly string[] Goals =
        {
            "Pot the white coin", "Pot 2 whites in 3 strikes", "Cut the black into a corner", "Pot all 3 whites in 4 strikes",
            "Pot 2 coins in one strike", "Pot a coin off the cushion", "Pot the queen and cover it", "Score 60 points",
        };

        public FakeProgression()
        {
            var table = LoadTable();
            foreach (var r in (JArray)table?["ranks"] ?? new JArray()) _ranks.Add(((int)r["from"], (string)r["name"]));
            if (_ranks.Count == 0) _ranks.Add((1, "Rookie"));
            _totalXp = TotalFor(12) + 612;
            UpdateLevel();

            // Journey: chapter 1 done, chapter 2 under way, chapter 3 locked.
            string[] chapterNames = { "Chennai Terrace", "Mumbai Chawl", "Kolkata Para Club" };
            string[] boards = { "board.chennai", "board.mumbai", "board.kolkata" };
            int[][] stars = { new[] { 3, 3, 2, 3, 3, 2, 3, 1, 3, 2, 3, 3 }, new[] { 3, 2, 3, 3, 2, 3, 1 }, new int[0] };
            var checkpoints = (JObject)table?["journey"]?["checkpoints"];
            for (int c = 0; c < 3; c++)
            {
                var chapter = new ChapterInfo { Number = c + 1, Name = chapterNames[c], Board = boards[c], Unlocked = c < 2 };
                for (int s = 0; s < 12; s++)
                {
                    int earned = s < stars[c].Length ? stars[c][s] : 0;
                    var status = s < stars[c].Length ? StageStatus.Cleared : (c < 2 && s == stars[c].Length ? StageStatus.Open : StageStatus.Locked);
                    bool checkpoint = (s + 1) % 4 == 0;
                    // Star thresholds from journey.json when it ships; until then made-up ones,
                    // declared to StageStars so the stage intro and the HUD read the same numbers.
                    string id = $"{c + 1}-{s + 1}";
                    var tiers = StageStars.Thresholds(id);
                    if (tiers == null)
                    {
                        int shots = 3 + s / 3, par = 2 + s / 4;
                        tiers = new[] { par, Math.Min(shots, par + 1), shots };
                        StageStars.StandIn(id, tiers);
                    }
                    chapter.Stages.Add(new StageInfo
                    {
                        Id = id,
                        Chapter = c + 1,
                        Number = s + 1,
                        Name = StageNames[c][s],
                        Goal = Goals[(s + c * 3) % Goals.Length],
                        Shots = tiers[2],
                        Par = tiers[0],
                        Stars = earned,
                        Status = status,
                        IsCheckpoint = checkpoint,
                        CheckpointReward = checkpoint ? RewardFrom(checkpoints?[(s + 1).ToString()]) : null,
                        CheckpointClaimed = checkpoint && status == StageStatus.Cleared && !(c == 1 && s == 3),
                    });
                    chapter.StarsEarned += earned;
                }
                _chapters.Add(chapter);
            }

            foreach (var d in (JArray)table?["daily"]?["days"] ?? new JArray()) _daily.Days.Add(RewardFrom(d));
            while (_daily.Days.Count < 7) _daily.Days.Add(new Reward { Coins = 100, RoomCards = 1 });
            _daily.NextDay = 2;
            _daily.ClaimableNow = true;
            _daily.TotalClaimed = 9;
            _daily.NextAtUtc = DateTime.UtcNow.Date.AddDays(1);

            var chest = table?["free_chest"];
            _chest.Banked = 1;
            _chest.MaxBanked = (int?)chest?["max_banked"] ?? 2;
            _chest.NextAtUtc = DateTime.UtcNow.AddHours(3).AddMinutes(12);
            _chest.Contents = RewardFrom(chest?["contents"]);

            var pool = (JArray)table?["missions"]?["pool"] ?? new JArray();
            int[] progress = { 2, 1, 5 };
            for (int i = 0; i < Math.Min(3, pool.Count); i++)
            {
                var m = pool[i];
                _missions.Add(new Mission
                {
                    Id = (string)m["id"],
                    Text = (string)m["text"],
                    Target = (int?)m["target"] ?? 1,
                    Progress = Math.Min(progress[i], (int?)m["target"] ?? 1),
                    Reward = new Reward { Coins = (long?)m["coins"] ?? 0, Xp = 40 },
                });
            }

            _stats.Games = 86;
            _stats.Wins = 51;
            _stats.PiecesPocketed = 612;
            _stats.QueensCovered = 27; // past Queen Hunter's 25, which the dev career has earned
            _stats.BestStreak = 7;
            foreach (var ch in _chapters) _stats.JourneyStars += ch.StarsEarned;
        }

        static JObject LoadTable()
        {
            var asset = Resources.Load<TextAsset>("Carrom/Data/progression");
            return asset == null ? null : JObject.Parse(asset.text);
        }

        static Reward RewardFrom(JToken t)
        {
            var r = new Reward();
            if (t == null || t.Type != JTokenType.Object) return r;
            r.Coins = (long?)t["coins"] ?? 0;
            r.RoomCards = (long?)t["room_cards"] ?? 0;
            r.Xp = (long?)t["xp"] ?? 0;
            if (t["items"] is JArray items) foreach (var i in items) r.Items.Add((string)i);
            return r;
        }

        static long XpToNext(int level) => level >= 100 ? 21000 : 3L * level * (level + 40) / 2;

        static long TotalFor(int level)
        {
            long total = 0;
            for (int l = 1; l < level; l++) total += XpToNext(l);
            return total;
        }

        void UpdateLevel()
        {
            int level = 1;
            long left = _totalXp;
            while (left >= XpToNext(level))
            {
                left -= XpToNext(level);
                level++;
            }
            _level.Level = level;
            _level.XpIntoLevel = left;
            _level.XpForNext = XpToNext(level);
            string rank = _ranks[0].name;
            foreach (var (from, name) in _ranks) if (level >= from) rank = name;
            _level.Rank = rank;
        }

        void Give(Grant grant)
        {
            int before = _level.Level;
            _totalXp += grant.Reward.Xp;
            DevServices.Coins += grant.Reward.Coins;
            DevServices.RoomCards += grant.Reward.RoomCards;
            UpdateLevel();
            Granted?.Invoke(grant);
            for (int l = before + 1; l <= _level.Level; l++)
            {
                var up = new Grant { Source = "level_up", Title = $"Level {l}!", Reward = new Reward { Coins = Math.Min(50 + 10 * l, 300), RoomCards = l % 5 == 0 ? 1 : 0 } };
                DevServices.Coins += up.Reward.Coins;
                DevServices.RoomCards += up.Reward.RoomCards;
                Granted?.Invoke(up);
            }
            Changed?.Invoke();
        }

        public void Refresh() => Changed?.Invoke();

        public void ClaimDaily(Action<Grant> done, Action<string> failed)
        {
            if (!_daily.ClaimableNow)
            {
                failed?.Invoke("Come back tomorrow");
                return;
            }
            var grant = new Grant { Source = "daily", Title = $"Day {_daily.NextDay + 1} reward", Reward = _daily.Days[_daily.NextDay] };
            _daily.NextDay = (_daily.NextDay + 1) % 7;
            _daily.ClaimableNow = false;
            _daily.TotalClaimed++;
            Give(grant);
            done?.Invoke(grant);
        }

        public void OpenFreeChest(Action<Grant> done, Action<string> failed)
        {
            if (_chest.Banked <= 0)
            {
                failed?.Invoke("No chest ready yet");
                return;
            }
            _chest.Banked--;
            var grant = new Grant { Source = "free_chest", Title = "Free chest", Reward = _chest.Contents };
            Give(grant);
            done?.Invoke(grant);
        }

        public void ClaimMission(string missionId, Action<Grant> done, Action<string> failed)
        {
            var m = _missions.Find(x => x.Id == missionId);
            if (m == null || !m.Complete || m.Claimed)
            {
                failed?.Invoke("Not ready to claim");
                return;
            }
            m.Claimed = true;
            var grant = new Grant { Source = "mission", Title = m.Text, Reward = m.Reward };
            Give(grant);
            done?.Invoke(grant);
        }

        public void ClaimCheckpoint(string stageId, Action<Grant> done, Action<string> failed)
        {
            foreach (var c in _chapters)
            foreach (var s in c.Stages)
            {
                if (s.Id != stageId) continue;
                if (!s.IsCheckpoint || s.CheckpointClaimed || s.Status != StageStatus.Cleared)
                {
                    failed?.Invoke("Not ready to claim");
                    return;
                }
                s.CheckpointClaimed = true;
                var grant = new Grant { Source = "checkpoint", Title = $"Checkpoint {s.Id}", Reward = s.CheckpointReward ?? new Reward() };
                Give(grant);
                done?.Invoke(grant);
                return;
            }
            failed?.Invoke("Unknown stage");
        }

        public void ReportGame(GameReport report)
        {
            // As the real service: only a game against the computer is credited from the phone.
            // Pass and play counts nothing, and online games (a friendly room's least of all,
            // which earns nothing anywhere) are the server's to settle.
            if (report == null || report.Kind != "computer") return;
            _stats.Games++;
            if (report.Won) _stats.Wins++;
            _stats.PiecesPocketed += report.PiecesPocketed;
            _stats.QueensCovered += report.QueensCovered;
            long xp = report.Won ? 30 : 10;
            xp += Math.Min(60, report.PiecesPocketed * 5 + report.QueensCovered * 20);
            Give(new Grant { Source = "match", Title = report.Won ? "Victory" : "Good game", Reward = new Reward { Xp = xp } });
        }

        public void ReportStage(StageResult result)
        {
            foreach (var c in _chapters)
            foreach (var s in c.Stages)
            {
                if (s.Id != result.StageId) continue;
                int gained = Math.Max(0, result.Stars - s.Stars);
                bool first = s.Status != StageStatus.Cleared;
                s.Stars = Math.Max(s.Stars, result.Stars);
                s.Status = StageStatus.Cleared;
                c.StarsEarned += gained;
                _stats.JourneyStars += gained;
                Give(new Grant { Source = "stage", Title = $"Stage {s.Id} cleared", Reward = new Reward { Xp = (first ? 60 : 0) + 20 * gained, Coins = first ? 30 : 0 } });
                return;
            }
        }
    }
}
