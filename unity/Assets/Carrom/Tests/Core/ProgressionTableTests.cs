// ProgressionTable (C#) against the Rust authority. Every entry of
// conformance/progression_corpus.json is recomputed here and must match
// exactly: the server grants with core-rs, the phone shows these numbers.
//
// If this fails after a Rust change, port it to ProgressionTable.cs. If it
// fails after a C# change, the C# is wrong: players would see one reward and
// be granted another. If progression.json changed, regenerate the corpus
// (cd core-rs && cargo run --example gen_progression_corpus).
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    /// <summary>The shared data files and the progression corpus, read from the repo.</summary>
    public static class TableData
    {
        static ProgressionTable _progression;
        static CareerTable _career;
        static JObject _corpus;

        public static string Read(string file) =>
            File.ReadAllText(Path.Combine(Repo.Root(), "unity", "Assets", "Carrom", "Resources", "Carrom", "Data", file));

        public static ProgressionTable Progression => _progression ??= ProgressionTable.Parse(Read("progression.json"));

        public static CareerTable Career => _career ??=
            CareerTable.Parse(Read("career.json"), Read("characters.json"), Read("story.json"), Progression);

        public static JObject Corpus => _corpus ??=
            JObject.Parse(File.ReadAllText(Path.Combine(Repo.Root(), "conformance", "progression_corpus.json")));

        /// <summary>A reward shaped like serde's output of core-rs Reward (null for none).</summary>
        public static JToken Json(ProgressionTable.Reward r) => r == null ? JValue.CreateNull() : new JObject
        {
            ["coins"] = r.Coins,
            ["room_cards"] = r.RoomCards,
            ["xp"] = r.Xp,
            ["items"] = new JArray(r.Items),
            ["badges"] = new JArray(r.Badges),
            ["title"] = r.Title == null ? JValue.CreateNull() : new JValue(r.Title),
        };

        public static JToken OrNull(long? v) => v.HasValue ? new JValue(v.Value) : JValue.CreateNull();

        public static void Same(JToken rust, JToken csharp, string what) =>
            Assert.That(JToken.DeepEquals(rust, csharp), Is.True, $"{what} differs from Rust.\nRust: {rust}\nC#:   {csharp}");

        /// <summary>A data file with one edit applied, as text.</summary>
        public static string Edited(string file, Action<JObject> edit)
        {
            var o = JObject.Parse(Read(file));
            edit(o);
            return o.ToString();
        }
    }

    public class ProgressionTableTests
    {
        static ProgressionTable T => TableData.Progression;
        static JObject C => TableData.Corpus;

        static FormatException Rejects(Action<JObject> edit) =>
            Assert.Throws<FormatException>(() => ProgressionTable.Parse(TableData.Edited("progression.json", edit)));

        [Test]
        public void TheShippedTableParsesAndPassesItsOwnRules()
        {
            Assert.DoesNotThrow(() => ProgressionTable.Parse(TableData.Read("progression.json")),
                "progression.json breaks a rule; core-rs rejects it too");
        }

        [Test]
        public void XpTableMatchesRust()
        {
            var x = T.Xp;
            TableData.Same(C["xp_table"], new JObject
            {
                ["cap_level"] = x.CapLevel,
                ["cap_xp"] = x.CapXp,
                ["online_win"] = x.OnlineWin,
                ["online_loss"] = x.OnlineLoss,
                ["online_min_shots"] = x.OnlineMinShots,
                ["own_piece"] = x.OwnPiece,
                ["queen_cover"] = x.QueenCover,
                ["match_bonus_cap"] = x.MatchBonusCap,
                ["first_win_of_day"] = x.FirstWinOfDay,
                ["computer_win"] = x.ComputerWin,
                ["computer_loss"] = x.ComputerLoss,
                ["computer_daily_cap"] = x.ComputerDailyCap,
                ["stage_first_clear"] = x.StageFirstClear,
                ["stage_star"] = x.StageStar,
                ["mission"] = x.Mission,
            }, "the xp table");
        }

        [Test]
        public void XpToNextMatchesRustAtEveryLevel()
        {
            foreach (var e in C["xp_to_next"])
                Assert.That(T.XpToNext((int)e["level"]), Is.EqualTo((long)e["xp"]), $"xp_to_next(L{e["level"]})");
        }

        [Test]
        public void TotalXpToReachMatchesRust()
        {
            foreach (var e in C["total_xp_to_reach"])
                Assert.That(T.TotalXpToReach((int)e["level"]), Is.EqualTo((long)e["total"]), $"total_xp_to_reach(L{e["level"]})");
        }

        [Test]
        public void LevelForTotalXpMatchesRustOnEveryBoundary()
        {
            var entries = C["level_for_total_xp"].ToList();
            Assert.That(entries.Count, Is.GreaterThan(300), "the corpus should hold a few hundred totals");
            foreach (var e in entries)
            {
                var p = T.LevelForTotalXp((long)e["total"]);
                TableData.Same(e, new JObject
                {
                    ["total"] = e["total"],
                    ["level"] = p.Level,
                    ["xp_into_level"] = p.XpIntoLevel,
                    ["xp_for_next"] = p.XpForNext,
                }, $"level_for_total_xp({e["total"]})");
            }
        }

        [Test]
        public void RanksMatchRustAtEveryLevel()
        {
            foreach (var e in C["ranks"])
                Assert.That(T.RankFor((int)e["level"]).Name, Is.EqualTo((string)e["rank"]), $"rank_for(L{e["level"]})");
        }

        [Test]
        public void LevelUpRewardsMatchRust()
        {
            foreach (var e in C["level_rewards"])
                TableData.Same(e["reward"], TableData.Json(T.LevelReward((int)e["level"])), $"level_reward(L{e["level"]})");
        }

        [Test]
        public void DailyRewardsMatchRustAndWrapEverySeven()
        {
            foreach (var e in C["daily"])
                TableData.Same(e["reward"], TableData.Json(T.DailyReward((long)e["index"])), $"daily_reward({e["index"]})");
        }

        [Test]
        public void MissionsForEachDayMatchRust()
        {
            var days = C["missions"].ToList();
            Assert.That(days.Count, Is.GreaterThan(400), "missions for days 0..400 and beyond");
            foreach (var e in days)
            {
                var ids = new JArray(T.MissionsForDay((long)e["day"]).Select(m => m.Id));
                TableData.Same(e["ids"], ids, $"missions_for_day({e["day"]})");
            }
        }

        [Test]
        public void MissionRewardsMatchRust()
        {
            foreach (var e in C["mission_rewards"])
                TableData.Same(e["reward"], TableData.Json(T.MissionReward((string)e["id"])), $"mission_reward({e["id"]})");
        }

        [Test]
        public void FreeChestMatchesRust()
        {
            TableData.Same(C["free_chest"], new JObject
            {
                ["cooldown_hours"] = T.FreeChest.CooldownHours,
                ["max_banked"] = T.FreeChest.MaxBanked,
                ["contents"] = TableData.Json(T.FreeChest.Contents),
            }, "the free chest");
        }

        [Test]
        public void CheckpointsMatchRust()
        {
            foreach (var e in C["checkpoints"])
            {
                var c = T.CheckpointReward((int)e["stage"]);
                TableData.Same(e, new JObject
                {
                    ["stage"] = e["stage"],
                    ["reward"] = TableData.Json(c?.Reward),
                    ["chapter_board"] = c != null && c.ChapterBoard,
                }, $"checkpoint_reward({e["stage"]})");
            }
        }

        [Test]
        public void StageStarRewardsMatchRust()
        {
            foreach (var e in C["stage_stars"])
                TableData.Same(e["reward"], TableData.Json(T.StageStarReward((int)e["star"])), $"stage_star_reward({e["star"]})");
        }

        [Test]
        public void StarRoadMatchesRust()
        {
            foreach (var e in C["star_road_steps"])
                Assert.That(T.StarRoadSteps((int)e["stars"]), Is.EqualTo((int)e["steps"]), $"star_road_steps({e["stars"]})");
            foreach (var e in C["star_road_rewards"])
                TableData.Same(e["reward"], TableData.Json(T.StarRoadReward((int)e["step"])), $"star_road_reward({e["step"]})");
        }

        static ProgressionTable.GameKind Kind(string s) => s switch
        {
            "online" => ProgressionTable.GameKind.Online,
            "computer" => ProgressionTable.GameKind.Computer,
            "pass_and_play" => ProgressionTable.GameKind.PassAndPlay,
            _ => throw new FormatException($"unknown game kind '{s}'"),
        };

        [Test]
        public void GameXpMatchesRustForEveryReport()
        {
            var games = C["game_xp"].ToList();
            Assert.That(games.Count, Is.GreaterThan(300), "the corpus should cover online, computer and pass-and-play games");
            foreach (var e in games)
            {
                var i = e["input"];
                var xp = T.GameXpFor(new ProgressionTable.GameXpInput
                {
                    Kind = Kind((string)i["kind"]),
                    Won = (bool)i["won"],
                    OwnPieces = (int)i["own_pieces"],
                    Queens = (int)i["queens"],
                    Shots = (int)i["shots"],
                    FirstWinToday = (bool)i["first_win_today"],
                    ComputerXpToday = (long)i["computer_xp_today"],
                });
                TableData.Same(e["xp"], new JObject
                {
                    ["base"] = xp.Base,
                    ["bonus"] = xp.Bonus,
                    ["first_win"] = xp.FirstWin,
                    ["total"] = xp.Total,
                }, $"game_xp({i.ToString(Newtonsoft.Json.Formatting.None)})");
            }
        }

        [Test]
        public void DivisionsAndDivisionBadgesMatchRust()
        {
            foreach (var e in C["divisions"])
            {
                long rating = (long)e["rating"];
                TableData.Same(e, new JObject
                {
                    ["rating"] = rating,
                    ["division"] = T.DivisionFor(rating).Id,
                    ["next_from"] = TableData.OrNull(T.NextDivisionFrom(rating)),
                    ["badges"] = new JArray(T.DivisionBadgesReached(rating).Select(b => b.Id)),
                }, $"division_for({rating})");
            }
        }

        [Test]
        public void DivisionRewardsMatchRust()
        {
            foreach (var e in C["division_rewards"])
                TableData.Same(e["reward"], TableData.Json(T.DivisionReward((string)e["id"])), $"division_reward({e["id"]})");
        }

        [Test]
        public void BadgesParseLikeRust()
        {
            var badges = new JArray(T.Badges.Select(b => new JObject
            {
                ["id"] = b.Id,
                ["name"] = b.Name,
                ["group"] = b.Group,
                ["text"] = b.Text,
                ["event"] = b.Event,
                ["target"] = b.TargetDivision != null ? new JValue(b.TargetDivision) : new JValue(b.TargetCount),
            }));
            TableData.Same(C["badges"], badges, "the badge list");
        }

        [Test]
        public void BadgesReachedMatchRust()
        {
            foreach (var e in C["badges_reached"])
            {
                var ids = new JArray(T.BadgesReached((string)e["event"], (long)e["count"]).Select(b => b.Id));
                TableData.Same(e["ids"], ids, $"badges_reached({e["event"]}, {e["count"]})");
            }
        }

        [Test]
        public void TheFirstOnlineWinOfTheDayAddsItsBonusOnlineOnly()
        {
            var online = new ProgressionTable.GameXpInput { Kind = ProgressionTable.GameKind.Online, Won = true, Shots = 10, FirstWinToday = true };
            Assert.That(T.GameXpFor(online).Total, Is.EqualTo(200), "100 for the win, 100 for the first win today");
            online.Kind = ProgressionTable.GameKind.Computer;
            Assert.That(T.GameXpFor(online).FirstWin, Is.EqualTo(0), "the first-win bonus is for online wins");
        }

        [Test]
        public void AnUnknownRewardItemIsRejected()
        {
            var e = Rejects(o => o["ranked"]["division_reward"]["gold"]["items"] = new JArray("striker.nope"));
            StringAssert.Contains("striker.nope", e.Message);
        }

        [Test]
        public void MoreMissionsADayThanThePoolHoldsIsRejected()
        {
            var e = Rejects(o => o["missions"]["per_day"] = 9);
            StringAssert.Contains("per_day", e.Message);
        }

        [Test]
        public void AWrongJsonTypeIsRejectedAsSerdeWould()
        {
            var e = Rejects(o => o["daily"]["days"][0]["coins"] = "100");
            StringAssert.Contains("whole number", e.Message);
            Rejects(o => o["xp"]["cap_level"] = -1);
            Rejects(o => o["items"] = new JArray());
        }

        [Test]
        public void MapKeysMustBePlainLevelNumbers()
        {
            foreach (var key in new[] { "+4", "4.0", "", "2147483648" })
            {
                var e = Rejects(o => o["level_rewards"]["items"][key] = "board.teak");
                StringAssert.Contains("not a whole number", e.Message, $"key '{key}'");
            }
        }

        [Test]
        public void ADivisionBadgeNamingAnUnknownDivisionIsRejected()
        {
            var e = Rejects(o => o["badges"][10]["target"] = "wood");
            StringAssert.Contains("wood", e.Message);
        }
    }
}
