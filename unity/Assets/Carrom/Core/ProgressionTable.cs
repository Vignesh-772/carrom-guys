// The progression tables (XP curve, ranks, level-ups, the daily loop,
// missions, Journey checkpoints, ranked divisions, badges): the C# twin of
// core-rs/src/progression.rs, read from the same progression.json.
//
// The server grants from the Rust functions; the phone uses these to show the
// same numbers offline, so every function here must agree with Rust exactly.
// conformance/progression_corpus.json (cargo run --example
// gen_progression_corpus) is the check. Everything is integer arithmetic.
//
// The JSON mapping is hand-written, like CoreJson, so it is visible in one
// place and fails on a wrong type as serde does rather than converting it.
// Types are nested to keep clear of the game's own Reward, Badge and Mission.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    public sealed class ProgressionTable
    {
        /// <summary>Levels saturate here (an int), as in Rust. Reaching it takes about 4.5e13 XP.</summary>
        public const int MaxLevel = int.MaxValue;

        /// <summary>Every amount stays within this, so per-level and per-piece products fit a long.</summary>
        public const long MaxAmount = 1_000_000_000;

        /// <summary>The badge event whose target is a division id rather than a count.</summary>
        public const string DivisionEvent = "ranked.division";

        /// <summary>What a grant contains. Empty fields mean "none of this".</summary>
        public sealed class Reward
        {
            public long Coins;
            public long RoomCards;
            public long Xp;
            /// <summary>Cosmetic item ids, keys of progression.json items.</summary>
            public List<string> Items = new List<string>();
            /// <summary>Badge ids from progression.json badges.</summary>
            public List<string> Badges = new List<string>();
            /// <summary>A player title shown on the profile, e.g. "National Champion"; null for none.</summary>
            public string Title;

            public bool IsEmpty => Coins == 0 && RoomCards == 0 && Xp == 0 && Items.Count == 0 && Badges.Count == 0 && Title == null;

            public Reward Clone() => new Reward
            {
                Coins = Coins,
                RoomCards = RoomCards,
                Xp = Xp,
                Items = new List<string>(Items),
                Badges = new List<string>(Badges),
                Title = Title,
            };
        }

        public sealed class XpTable
        {
            /// <summary>From this level on, every level costs CapXp.</summary>
            public int CapLevel;
            public long CapXp;
            public long OnlineWin;
            public long OnlineLoss;
            /// <summary>An online loss with fewer strikes than this (a quit) earns nothing.</summary>
            public int OnlineMinShots;
            public long OwnPiece;
            public long QueenCover;
            public long MatchBonusCap;
            public long FirstWinOfDay;
            public long ComputerWin;
            public long ComputerLoss;
            public long ComputerDailyCap;
            public long StageFirstClear;
            public long StageStar;
            public long Mission;
        }

        public sealed class Rank
        {
            /// <summary>The first level of this band.</summary>
            public int From;
            public string Name;
        }

        public sealed class LevelRewardsDef
        {
            public long CoinsBase;
            public long CoinsPerLevel;
            public long CoinsCap;
            public int RoomCardEvery;
            /// <summary>Level → the cosmetic earned on reaching it.</summary>
            public SortedDictionary<int, string> Items = new SortedDictionary<int, string>();
        }

        public sealed class FreeChestDef
        {
            public int CooldownHours;
            public int MaxBanked;
            Reward _contents;
            /// <summary>What a chest holds, as a copy: changing it cannot change the table.</summary>
            public Reward Contents { get => _contents.Clone(); internal set => _contents = value; }
        }

        public sealed class MissionDef
        {
            public string Id;
            public string Text;
            /// <summary>The counter that advances it: "games", "wins", "pieces", …</summary>
            public string Metric;
            public int Target;
            public long Coins;
        }

        public sealed class Checkpoint
        {
            Reward _reward;
            /// <summary>What reaching the stage pays, as a copy: changing it cannot change the table.</summary>
            public Reward Reward { get => _reward.Clone(); internal set => _reward = value; }
            /// <summary>Finishing this stage also unlocks the chapter's board (journey.json names it).</summary>
            public bool ChapterBoard { get; internal set; }
        }

        public sealed class StarRoadDef
        {
            /// <summary>One road reward per this many Journey stars in total.</summary>
            public int Every;
            public long Coins;
        }

        public sealed class Item
        {
            public string Id;
            public string Name;
            /// <summary>"striker", "coin_set" or "board".</summary>
            public string Kind;
            /// <summary>Where it is earned when not by level ("career", "ranked"), or null.</summary>
            public string Source;
        }

        public sealed class Division
        {
            public string Id;
            public string Name;
            /// <summary>The lowest rating in this division.</summary>
            public long From;
        }

        public sealed class Badge
        {
            public string Id;
            public string Name;
            /// <summary>"career", "online", "skill", "training", "level".</summary>
            public string Group;
            public string Text;
            /// <summary>The counter or milestone that earns it, e.g. "online.wins".</summary>
            public string Event;
            /// <summary>The count it waits for (1 when the file gives none); 0 for a division badge.</summary>
            public int TargetCount;
            /// <summary>The division it waits for (ranked.division badges), else null.</summary>
            public string TargetDivision;
        }

        public enum GameKind
        {
            Online,
            Computer,
            /// <summary>Two people on one phone: nothing to verify, so it earns nothing.</summary>
            PassAndPlay,
        }

        /// <summary>The facts of a finished game that its XP depends on.</summary>
        public sealed class GameXpInput
        {
            public GameKind Kind;
            public bool Won;
            /// <summary>Pieces the player pocketed for themselves.</summary>
            public int OwnPieces;
            public int Queens;
            /// <summary>Strikes the player took.</summary>
            public int Shots;
            /// <summary>No online win has been credited yet today (UTC).</summary>
            public bool FirstWinToday;
            /// <summary>XP already earned from computer games today (UTC), for the daily cap.</summary>
            public long ComputerXpToday;
        }

        /// <summary>XP for one game by source. Total is what is credited (the computer's daily cap can clip it).</summary>
        public struct GameXp
        {
            public long Base;
            public long Bonus;
            public long FirstWin;
            public long Total;
        }

        public struct LevelProgress
        {
            public int Level;
            public long XpIntoLevel;
            public long XpForNext;
        }

        public XpTable Xp { get; private set; }
        public IReadOnlyList<Rank> Ranks { get; private set; }
        public LevelRewardsDef LevelRewards { get; private set; }
        IReadOnlyList<Reward> _daily;
        /// <summary>The calendar, as copies: changing one cannot change the table.</summary>
        public IReadOnlyList<Reward> Daily => _daily.Select(r => r.Clone()).ToList();
        public FreeChestDef FreeChest { get; private set; }
        public int MissionsPerDay { get; private set; }
        public IReadOnlyList<MissionDef> MissionPool { get; private set; }
        public long FirstClearCoins { get; private set; }
        /// <summary>Stage number within a chapter → its checkpoint.</summary>
        public IReadOnlyDictionary<int, Checkpoint> Checkpoints { get; private set; }
        public StarRoadDef StarRoad { get; private set; }
        public IReadOnlyDictionary<string, Item> Items { get; private set; }
        public long StartRating { get; private set; }
        public int PlacementGames { get; private set; }
        public IReadOnlyList<Division> Divisions { get; private set; }
        IReadOnlyDictionary<string, Reward> _divisionRewards;
        /// <summary>Division id → its reward, as copies: changing one cannot change the table.</summary>
        public IReadOnlyDictionary<string, Reward> DivisionRewards
        {
            get
            {
                var copy = new SortedDictionary<string, Reward>(StringComparer.Ordinal);
                foreach (var kv in _divisionRewards) copy[kv.Key] = kv.Value.Clone();
                return copy;
            }
        }
        public IReadOnlyList<Badge> Badges { get; private set; }

        ProgressionTable() { }

        /// <summary>Parses progression.json text. Throws FormatException naming the first broken rule.</summary>
        public static ProgressionTable Parse(string json) =>
            TableJson.Guard("progression.json", () => ParseChecked(TableJson.Root(json, "progression.json")));

        static ProgressionTable ParseChecked(JObject root)
        {
            var t = new ProgressionTable();

            var x = TableJson.Obj(root, "xp");
            t.Xp = new XpTable
            {
                CapLevel = TableJson.UInt(x, "cap_level"),
                CapXp = TableJson.Long(x, "cap_xp"),
                OnlineWin = TableJson.Long(x, "online_win"),
                OnlineLoss = TableJson.Long(x, "online_loss"),
                OnlineMinShots = TableJson.UInt(x, "online_min_shots"),
                OwnPiece = TableJson.Long(x, "own_piece"),
                QueenCover = TableJson.Long(x, "queen_cover"),
                MatchBonusCap = TableJson.Long(x, "match_bonus_cap"),
                FirstWinOfDay = TableJson.Long(x, "first_win_of_day"),
                ComputerWin = TableJson.Long(x, "computer_win"),
                ComputerLoss = TableJson.Long(x, "computer_loss"),
                ComputerDailyCap = TableJson.Long(x, "computer_daily_cap"),
                StageFirstClear = TableJson.Long(x, "stage_first_clear"),
                StageStar = TableJson.Long(x, "stage_star"),
                Mission = TableJson.Long(x, "mission"),
            };
            var xp = t.Xp;
            TableJson.Ensure(xp.CapLevel >= 1 && xp.CapLevel <= 10_000, $"xp.cap_level is {xp.CapLevel}; it must be within 1..=10000");
            TableJson.Ensure(xp.CapXp > 0, "xp.cap_xp must be positive");
            foreach (var (name, v) in new[]
            {
                ("cap_xp", xp.CapXp), ("online_win", xp.OnlineWin), ("online_loss", xp.OnlineLoss),
                ("own_piece", xp.OwnPiece), ("queen_cover", xp.QueenCover), ("match_bonus_cap", xp.MatchBonusCap),
                ("first_win_of_day", xp.FirstWinOfDay), ("computer_win", xp.ComputerWin), ("computer_loss", xp.ComputerLoss),
                ("computer_daily_cap", xp.ComputerDailyCap), ("stage_first_clear", xp.StageFirstClear),
                ("stage_star", xp.StageStar), ("mission", xp.Mission),
            })
                TableJson.Amount(v, "xp." + name);

            var ranks = TableJson.Arr(root, "ranks")
                .Select(r => new Rank { From = TableJson.UInt(r, "from"), Name = TableJson.Str(r, "name") })
                .ToList();
            TableJson.Ensure(ranks.Count > 0, "ranks is empty");
            TableJson.Ensure(ranks[0].From == 1, "the first rank must start at level 1");
            for (int i = 1; i < ranks.Count; i++)
                TableJson.Ensure(ranks[i - 1].From < ranks[i].From, $"rank '{ranks[i].Name}' must start after '{ranks[i - 1].Name}'");
            t.Ranks = ranks;

            var items = new SortedDictionary<string, Item>(StringComparer.Ordinal);
            foreach (var p in TableJson.Obj(root, "items").Properties())
            {
                var it = TableJson.AsObj(p.Value, "items." + p.Name);
                items[p.Name] = new Item
                {
                    Id = p.Name,
                    Name = TableJson.Str(it, "name"),
                    Kind = TableJson.Str(it, "kind"),
                    Source = TableJson.OptStr(it, "source"),
                };
            }
            t.Items = items;

            var rankedJson = TableJson.Obj(root, "ranked");
            var divisions = TableJson.Arr(rankedJson, "divisions")
                .Select(d => new Division { Id = TableJson.Str(d, "id"), Name = TableJson.Str(d, "name"), From = TableJson.Long(d, "from") })
                .ToList();

            var badges = new List<Badge>();
            foreach (var b in TableJson.Arr(root, "badges"))
            {
                var badge = new Badge
                {
                    Id = TableJson.Str(b, "id"),
                    Name = TableJson.Str(b, "name"),
                    Group = TableJson.Str(b, "group"),
                    Text = TableJson.Str(b, "text"),
                    Event = TableJson.Str(b, "event"),
                    TargetCount = 1,
                };
                var target = b["target"];
                if (target != null && target.Type == JTokenType.String)
                {
                    badge.TargetCount = 0;
                    badge.TargetDivision = (string)target;
                }
                else if (target != null)
                    badge.TargetCount = TableJson.UInt(b, "target");
                badges.Add(badge);
            }
            var badgeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in badges)
            {
                TableJson.Ensure(badgeIds.Add(b.Id), $"badge '{b.Id}' is listed twice");
                if (b.TargetDivision != null)
                {
                    TableJson.Ensure(b.Event == DivisionEvent, $"badge '{b.Id}' has a text target, which only {DivisionEvent} badges may have");
                    TableJson.Ensure(divisions.Any(d => d.Id == b.TargetDivision), $"badge '{b.Id}' targets division '{b.TargetDivision}', which does not exist");
                }
                else
                {
                    TableJson.Ensure(b.Event != DivisionEvent, $"badge '{b.Id}' must target a division id");
                    TableJson.Ensure(b.TargetCount >= 1, $"badge '{b.Id}' has a target of 0");
                }
            }
            t.Badges = badges;

            var lr = TableJson.Obj(root, "level_rewards");
            var levelRewards = new LevelRewardsDef { RoomCardEvery = TableJson.UInt(lr, "room_card_every") };
            TableJson.Ensure(levelRewards.RoomCardEvery >= 1, "level_rewards.room_card_every must be at least 1");
            foreach (var p in TableJson.OptObj(lr, "items").Properties())
            {
                int level = TableJson.Key(p.Name, "level_rewards.items");
                var id = TableJson.AsStr(p.Value, $"level_rewards.items.{p.Name}");
                TableJson.Ensure(level >= 2, $"level_rewards.items: level {level} is never reached by levelling up");
                TableJson.Ensure(items.ContainsKey(id), $"level_rewards.items: level {level} grants item '{id}', which is not in items");
                levelRewards.Items[level] = id;
            }
            levelRewards.CoinsBase = TableJson.Amount(TableJson.Long(lr, "coins_base"), "level_rewards.coins_base");
            levelRewards.CoinsPerLevel = TableJson.Amount(TableJson.Long(lr, "coins_per_level"), "level_rewards.coins_per_level");
            levelRewards.CoinsCap = TableJson.Amount(TableJson.Long(lr, "coins_cap"), "level_rewards.coins_cap");
            t.LevelRewards = levelRewards;

            var days = TableJson.Arr(TableJson.Obj(root, "daily"), "days");
            TableJson.Ensure(days.Count > 0, "daily.days is empty");
            t._daily = days.Select((d, i) => TableJson.RewardOf(d, $"daily day {i + 1}", items, badges)).ToList();

            var chest = TableJson.Obj(root, "free_chest");
            t.FreeChest = new FreeChestDef
            {
                CooldownHours = TableJson.UInt(chest, "cooldown_hours"),
                MaxBanked = TableJson.UInt(chest, "max_banked"),
                Contents = TableJson.RewardOf(TableJson.Obj(chest, "contents"), "free_chest", items, badges),
            };

            var missions = TableJson.Obj(root, "missions");
            int perDay = TableJson.UInt(missions, "per_day");
            var pool = TableJson.Arr(missions, "pool").Select(m => new MissionDef
            {
                Id = TableJson.Str(m, "id"),
                Text = TableJson.Str(m, "text"),
                Metric = TableJson.Str(m, "metric"),
                Target = TableJson.UInt(m, "target"),
                Coins = TableJson.Long(m, "coins"),
            }).ToList();
            TableJson.Ensure(perDay >= 1 && perDay <= pool.Count,
                $"missions.per_day is {perDay} with a pool of {pool.Count}; a day cannot repeat a mission");
            for (int i = 0; i < pool.Count; i++)
            {
                var m = pool[i];
                TableJson.Ensure(!pool.Take(i).Any(o => o.Id == m.Id), $"mission '{m.Id}' is listed twice");
                TableJson.Ensure(m.Target >= 1, $"mission '{m.Id}' has a target of 0");
                TableJson.Amount(m.Coins, $"mission '{m.Id}' coins");
            }
            t.MissionsPerDay = perDay;
            t.MissionPool = pool;

            var journey = TableJson.Obj(root, "journey");
            var checkpoints = new SortedDictionary<int, Checkpoint>();
            foreach (var p in TableJson.OptObj(journey, "checkpoints").Properties())
            {
                int stage = TableJson.Key(p.Name, "journey.checkpoints");
                var c = TableJson.AsObj(p.Value, $"journey.checkpoints.{p.Name}");
                checkpoints[stage] = new Checkpoint
                {
                    ChapterBoard = TableJson.OptBool(c, "chapter_board"),
                    Reward = TableJson.RewardOf(c, $"checkpoint {stage}", items, badges),
                };
            }
            t.Checkpoints = checkpoints;
            var road = TableJson.Obj(journey, "star_road");
            t.StarRoad = new StarRoadDef { Every = TableJson.UInt(road, "every"), Coins = TableJson.Long(road, "coins") };
            TableJson.Ensure(t.StarRoad.Every >= 1, "journey.star_road.every must be at least 1");
            TableJson.Amount(t.StarRoad.Coins, "journey.star_road.coins");

            TableJson.Ensure(divisions.Count > 0, "ranked.divisions is empty");
            for (int i = 1; i < divisions.Count; i++)
                TableJson.Ensure(divisions[i - 1].From < divisions[i].From, $"division '{divisions[i].Id}' must start above '{divisions[i - 1].Id}'");
            var divisionRewards = new SortedDictionary<string, Reward>(StringComparer.Ordinal);
            foreach (var p in TableJson.OptObj(rankedJson, "division_reward").Properties())
            {
                TableJson.Ensure(divisions.Any(d => d.Id == p.Name), $"ranked.division_reward names division '{p.Name}', which does not exist");
                divisionRewards[p.Name] = TableJson.RewardOf(TableJson.AsObj(p.Value, "ranked.division_reward." + p.Name), $"division {p.Name}", items, badges);
            }
            t.StartRating = TableJson.Long(rankedJson, "start_rating");
            t.PlacementGames = TableJson.UInt(rankedJson, "placement_games");
            t.Divisions = divisions;
            t._divisionRewards = divisionRewards;
            t.FirstClearCoins = TableJson.Amount(TableJson.Long(journey, "first_clear_coins"), "journey.first_clear_coins");
            return t;
        }

        /// <summary>XP to go from a level to the next: 3·L·(L+40)/2, then CapXp from CapLevel on. Level 0 reads as 1.</summary>
        public long XpToNext(int level)
        {
            level = Math.Max(level, 1);
            if (level >= Xp.CapLevel) return Xp.CapXp;
            long l = level;
            return 3 * l * (l + 40) / 2;
        }

        /// <summary>Total XP a new player needs to reach a level (0 for level 1).</summary>
        public long TotalXpToReach(int level)
        {
            level = Math.Max(level, 1);
            int curved = Math.Min(level, Xp.CapLevel);
            long below = 0;
            for (int l = 1; l < curved; l++) below += XpToNext(l);
            return below + (long)(level - curved) * Xp.CapXp;
        }

        /// <summary>The level a total of XP reaches, and how far into it. Negative totals read as 0; the level saturates at MaxLevel.</summary>
        public LevelProgress LevelForTotalXp(long total)
        {
            long rest = Math.Max(total, 0);
            int level = 1;
            while (level < Xp.CapLevel)
            {
                long need = XpToNext(level);
                if (rest < need) return new LevelProgress { Level = level, XpIntoLevel = rest, XpForNext = need };
                rest -= need;
                level++;
            }
            long extra = Math.Min(rest / Xp.CapXp, (long)MaxLevel - level);
            rest -= extra * Xp.CapXp;
            return new LevelProgress { Level = level + (int)extra, XpIntoLevel = rest, XpForNext = Xp.CapXp };
        }

        /// <summary>The rank band holding a level: the last whose From is at most it.</summary>
        public Rank RankFor(int level)
        {
            for (int i = Ranks.Count - 1; i >= 0; i--)
                if (Ranks[i].From <= level) return Ranks[i];
            return Ranks[0];
        }

        /// <summary>What reaching a level pays: min(base + per_level·L, cap) coins, a room card every RoomCardEvery levels, and its item. Levels below 2 pay nothing.</summary>
        public Reward LevelReward(int level)
        {
            if (level < 2) return new Reward();
            var lr = LevelRewards;
            var r = new Reward
            {
                Coins = Math.Min(lr.CoinsBase + lr.CoinsPerLevel * level, lr.CoinsCap),
                RoomCards = level % lr.RoomCardEvery == 0 ? 1 : 0,
            };
            if (lr.Items.TryGetValue(level, out var item)) r.Items.Add(item);
            return r;
        }

        /// <summary>The calendar reward for the index-th claim (0-based), as a copy the caller may change. The loop never resets, so the index wraps (Euclidean).</summary>
        public Reward DailyReward(long index) => _daily[(int)Wrap(index, _daily.Count)].Clone();

        /// <summary>UTC day d's missions: mission k is pool[(d·7 + k·3) mod len], stepping +1 past any already picked that day.</summary>
        public IReadOnlyList<MissionDef> MissionsForDay(long day)
        {
            int len = MissionPool.Count;
            int start = (int)Wrap(day, len) * 7;
            var picked = new List<int>(MissionsPerDay);
            for (int k = 0; k < MissionsPerDay; k++)
            {
                int i = (start + k * 3) % len;
                while (picked.Contains(i)) i = (i + 1) % len;
                picked.Add(i);
            }
            return picked.Select(i => MissionPool[i]).ToList();
        }

        public MissionDef Mission(string id) => MissionPool.FirstOrDefault(m => m.Id == id);

        /// <summary>A finished mission pays its coins plus the mission XP; null for an unknown id.</summary>
        public Reward MissionReward(string id)
        {
            var m = Mission(id);
            return m == null ? null : new Reward { Coins = m.Coins, Xp = Xp.Mission };
        }

        /// <summary>The checkpoint at a stage number (1-based, within a chapter), or null. Its Reward is a copy the caller may change.</summary>
        public Checkpoint CheckpointReward(int stage) => Checkpoints.TryGetValue(stage, out var c) ? c : null;

        /// <summary>What a stage's star-th star pays (once per star). The first star is the first clear.</summary>
        public Reward StageStarReward(int star)
        {
            if (star == 1) return new Reward { Coins = FirstClearCoins, Xp = Xp.StageFirstClear + Xp.StageStar };
            if (star == 2 || star == 3) return new Reward { Xp = Xp.StageStar };
            return new Reward();
        }

        /// <summary>How many Star Road rewards a total of Journey stars has earned.</summary>
        public int StarRoadSteps(int stars) => Math.Max(stars, 0) / StarRoad.Every;

        /// <summary>The step-th Star Road reward (1-based); nothing for step 0.</summary>
        public Reward StarRoadReward(int step) => step <= 0 ? new Reward() : new Reward { Coins = StarRoad.Coins };

        /// <summary>
        /// XP for one game. Online pays a win or a loss (a loss with fewer than
        /// OnlineMinShots strikes pays nothing) plus FirstWinOfDay on the first
        /// online win of the day. Computer pays a win or a loss, clipped at the
        /// daily cap. Both add the capped match bonus. Pass and play pays nothing.
        /// </summary>
        public GameXp GameXpFor(GameXpInput g)
        {
            var x = Xp;
            long pieces = Math.Max(g.OwnPieces, 0), queens = Math.Max(g.Queens, 0), shots = Math.Max(g.Shots, 0);
            long bonus = Math.Min(x.OwnPiece * pieces + x.QueenCover * queens, x.MatchBonusCap);
            switch (g.Kind)
            {
                case GameKind.Online:
                {
                    if (!g.Won && shots < x.OnlineMinShots) return new GameXp();
                    long b = g.Won ? x.OnlineWin : x.OnlineLoss;
                    long first = g.Won && g.FirstWinToday ? x.FirstWinOfDay : 0;
                    return new GameXp { Base = b, Bonus = bonus, FirstWin = first, Total = b + bonus + first };
                }
                case GameKind.Computer:
                {
                    long b = g.Won ? x.ComputerWin : x.ComputerLoss;
                    long room = Math.Max(x.ComputerDailyCap - Math.Max(g.ComputerXpToday, 0), 0);
                    return new GameXp { Base = b, Bonus = bonus, FirstWin = 0, Total = Math.Min(b + bonus, room) };
                }
                default:
                    return new GameXp();
            }
        }

        int DivisionIndex(long rating)
        {
            for (int i = Divisions.Count - 1; i >= 0; i--)
                if (Divisions[i].From <= rating) return i;
            return 0;
        }

        /// <summary>The division a rating sits in: the last whose From is at most it (the first for anything lower).</summary>
        public Division DivisionFor(long rating) => Divisions[DivisionIndex(rating)];

        /// <summary>Where the division above the rating's own starts; null at the top.</summary>
        public long? NextDivisionFrom(long rating)
        {
            int next = DivisionIndex(rating) + 1;
            return next < Divisions.Count ? Divisions[next].From : (long?)null;
        }

        public Division DivisionById(string id) => Divisions.FirstOrDefault(d => d.Id == id);

        /// <summary>The reward for reaching a division as a copy the caller may change, or null.</summary>
        public Reward DivisionReward(string id) => id != null && _divisionRewards.TryGetValue(id, out var r) ? r.Clone() : null;

        public Item ItemById(string id) => id != null && Items.TryGetValue(id, out var it) ? it : null;

        public Badge BadgeById(string id) => Badges.FirstOrDefault(b => b.Id == id);

        /// <summary>Every badge earned through an event, in table order.</summary>
        public IReadOnlyList<Badge> BadgesForEvent(string ev) => Badges.Where(b => b.Event == ev).ToList();

        /// <summary>The counted badges of an event that a count has reached.</summary>
        public IReadOnlyList<Badge> BadgesReached(string ev, long count) =>
            Badges.Where(b => b.Event == ev && b.TargetDivision == null && b.TargetCount <= count).ToList();

        /// <summary>The division badges a rating has reached: its own division's and every one below.</summary>
        public IReadOnlyList<Badge> DivisionBadgesReached(long rating)
        {
            long current = DivisionFor(rating).From;
            return Badges.Where(b =>
            {
                if (b.TargetDivision == null) return false;
                var d = DivisionById(b.TargetDivision);
                return d != null && d.From <= current;
            }).ToList();
        }

        static long Wrap(long i, int n) => ((i % n) + n) % n;
    }

    /// <summary>Strict JSON reading for the shared tables: a wrong type is an error, as with serde.</summary>
    internal static class TableJson
    {
        public static void Ensure(bool ok, string message)
        {
            if (!ok) throw new FormatException(message);
        }

        /// <summary>Runs a parse, turning a stray Newtonsoft error (a list where an object belongs…) into a FormatException.</summary>
        public static T Guard<T>(string file, Func<T> parse)
        {
            try
            {
                return parse();
            }
            catch (Exception e) when (!(e is FormatException))
            {
                throw new FormatException($"{file}: {e.Message}", e);
            }
        }

        /// <summary>
        /// Any object that repeats a key is an error, as core-rs checks before
        /// it parses: Newtonsoft would otherwise keep the last value, so a repeat
        /// could load one way here and fail or load another way on the server.
        /// </summary>
        static readonly JsonLoadSettings Strict = new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
        };

        public static JObject Root(string json, string file)
        {
            try
            {
                return JObject.Parse(json, Strict);
            }
            catch (JsonException e)
            {
                throw new FormatException($"{file}: {e.Message}", e);
            }
        }

        static string Where(JToken parent, string key) => string.IsNullOrEmpty(parent.Path) ? key : parent.Path + "." + key;

        static JToken Required(JToken parent, string key)
        {
            var v = parent[key];
            if (v == null) throw new FormatException($"missing field '{Where(parent, key)}'");
            return v;
        }

        public static JObject AsObj(JToken t, string where)
        {
            if (t is JObject o) return o;
            throw new FormatException($"'{where}' must be an object");
        }

        public static string AsStr(JToken t, string where)
        {
            if (t.Type == JTokenType.String) return (string)t;
            throw new FormatException($"'{where}' must be text");
        }

        public static JObject Obj(JToken parent, string key) => AsObj(Required(parent, key), Where(parent, key));

        /// <summary>An optional object: absent reads as empty.</summary>
        public static JObject OptObj(JToken parent, string key)
        {
            var v = parent[key];
            return v == null ? new JObject() : AsObj(v, Where(parent, key));
        }

        public static JArray Arr(JToken parent, string key)
        {
            if (Required(parent, key) is JArray a) return a;
            throw new FormatException($"'{Where(parent, key)}' must be a list");
        }

        /// <summary>An optional list: absent reads as empty.</summary>
        public static JArray OptArr(JToken parent, string key)
        {
            var v = parent[key];
            if (v == null) return new JArray();
            if (v is JArray a) return a;
            throw new FormatException($"'{Where(parent, key)}' must be a list");
        }

        public static string Str(JToken parent, string key) => AsStr(Required(parent, key), Where(parent, key));

        /// <summary>Optional text: absent or null reads as null.</summary>
        public static string OptStr(JToken parent, string key)
        {
            var v = parent[key];
            if (v == null || v.Type == JTokenType.Null) return null;
            return AsStr(v, Where(parent, key));
        }

        /// <summary>Optional text with a default when absent.</summary>
        public static string StrOr(JToken parent, string key, string fallback) => parent[key] == null ? fallback : Str(parent, key);

        public static bool OptBool(JToken parent, string key)
        {
            var v = parent[key];
            if (v == null) return false;
            if (v.Type == JTokenType.Boolean) return (bool)v;
            throw new FormatException($"'{Where(parent, key)}' must be true or false");
        }

        public static long Long(JToken parent, string key) => AsLong(Required(parent, key), Where(parent, key));

        static long AsLong(JToken v, string where)
        {
            if (v.Type != JTokenType.Integer) throw new FormatException($"'{where}' must be a whole number");
            try
            {
                return (long)v;
            }
            catch (OverflowException)
            {
                throw new FormatException($"'{where}' is too large");
            }
        }

        /// <summary>A whole number of 0 or more that fits an int (Rust reads these as unsigned).</summary>
        public static int UInt(JToken parent, string key)
        {
            long v = Long(parent, key);
            if (v < 0 || v > int.MaxValue) throw new FormatException($"'{Where(parent, key)}' must be a whole number from 0 to {int.MaxValue}");
            return (int)v;
        }

        /// <summary>Like UInt, with a default when absent.</summary>
        public static int UIntOr(JToken parent, string key, int fallback) => parent[key] == null ? fallback : UInt(parent, key);

        /// <summary>An optional amount: absent reads as 0.</summary>
        public static long LongOr0(JToken parent, string key) => parent[key] == null ? 0 : Long(parent, key);

        /// <summary>
        /// A map key that must be a level or stage number: plain digits with no
        /// leading zero, so "4" and "04" cannot both name level 4 and leave the
        /// choice to map order, which differs between the twins.
        /// </summary>
        public static int Key(string key, string what)
        {
            bool digits = key.Length > 0 && key.All(c => c >= '0' && c <= '9');
            if (!digits || !int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                || n.ToString(CultureInfo.InvariantCulture) != key)
                throw new FormatException($"{what} key '{key}' is not a whole number up to {int.MaxValue} written in plain digits with no leading zero");
            return n;
        }

        public static long Amount(long value, string what)
        {
            Ensure(value >= 0 && value <= ProgressionTable.MaxAmount,
                $"{what} is {value}; amounts must be within 0..={ProgressionTable.MaxAmount}");
            return value;
        }

        /// <summary>A reward as the JSON files write it (every field optional), checked against the table's items and badges.</summary>
        public static ProgressionTable.Reward RewardOf(JToken r, string what,
            IReadOnlyDictionary<string, ProgressionTable.Item> items, IReadOnlyList<ProgressionTable.Badge> badges)
        {
            var o = AsObj(r, what);
            var reward = new ProgressionTable.Reward
            {
                Items = OptArr(o, "items").Select((t, i) => AsStr(t, $"{what} items[{i}]")).ToList(),
                Title = OptStr(o, "title"),
            };
            foreach (var id in reward.Items)
                Ensure(items.ContainsKey(id), $"{what} grants item '{id}', which is not in progression.json items");
            var badge = OptStr(o, "badge");
            if (badge != null)
            {
                Ensure(badges.Any(b => b.Id == badge), $"{what} grants badge '{badge}', which is not in progression.json badges");
                reward.Badges.Add(badge);
            }
            OptBool(o, "chapter_board");
            reward.Coins = Amount(LongOr0(o, "coins"), what + " coins");
            reward.RoomCards = Amount(LongOr0(o, "room_cards"), what + " room_cards");
            reward.Xp = Amount(LongOr0(o, "xp"), what + " xp");
            return reward;
        }
    }
}
