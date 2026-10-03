// CareerTable (C#) against the Rust authority: the scripted wins and the
// out-of-order won sets in conformance/progression_corpus.json must unlock
// and grant exactly as core-rs career.rs does. The phone unlocks offline with
// this table and the server grants with Rust, so a difference here is a
// player shown an open event the server then refuses, or the reverse.
//
// The data tests guard the owner's edits: a story beat, speaker or opponent
// that does not resolve fails here with its name.
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Core.Tests
{
    public class CareerTableTests
    {
        static CareerTable C => TableData.Career;
        static JObject Corpus => (JObject)TableData.Corpus["career"];

        static string KindName(CareerTable.EventKind k) => k switch
        {
            CareerTable.EventKind.Match => "match",
            CareerTable.EventKind.Tournament => "tournament",
            _ => "championship",
        };

        /// <summary>Shaped like the Rust corpus snapshot: everything that follows from a won set.</summary>
        static JObject Snapshot(CareerTable c, CareerProgress p) => new JObject
        {
            ["won"] = new JArray(c.AllEvents().Where(e => p.Won.Contains(e.Id)).Select(e => e.Id)),
            ["unlocked"] = new JArray(c.AllEvents().Where(e => c.IsUnlocked(e.Id, p)).Select(e => e.Id)),
            ["tiers"] = new JArray(c.Tiers.Select(t => new JObject
            {
                ["id"] = t.Id,
                ["unlocked"] = c.IsTierUnlocked(t.Id, p),
                ["completed"] = c.IsTierCompleted(t.Id, p),
                ["titles"] = c.Titles(t.Id, p),
            })),
            ["total_titles"] = c.TotalTitles(p),
            ["current_tier"] = c.CurrentTier(p).Id,
        };

        static CareerTable Parse(Action<JObject> career = null, Action<JObject> cast = null, Action<JObject> story = null) =>
            CareerTable.Parse(
                TableData.Edited("career.json", career ?? (_ => { })),
                TableData.Edited("characters.json", cast ?? (_ => { })),
                TableData.Edited("story.json", story ?? (_ => { })),
                TableData.Progression);

        static FormatException Rejects(Action<JObject> career = null, Action<JObject> cast = null, Action<JObject> story = null) =>
            Assert.Throws<FormatException>(() => Parse(career, cast, story));

        [Test]
        public void TheShippedCareerDataIsValid()
        {
            Assert.DoesNotThrow(() => Parse(),
                "career.json, characters.json or story.json has a reference that does not resolve");
        }

        [Test]
        public void EventsAreListedInTheSameOrderAsRust()
        {
            var events = new JArray(C.AllEvents().Select(e => new JObject
            {
                ["id"] = e.Id,
                ["tier"] = e.Tier,
                ["kind"] = KindName(e.Kind),
            }));
            TableData.Same(Corpus["events"], events, "the event list");
        }

        [Test]
        public void ScriptedWinsGrantAndUnlockExactlyAsRust()
        {
            var p = new CareerProgress();
            int step = 0;
            foreach (var s in Corpus["script"])
            {
                string id = (string)s["event"];
                Assert.That(C.IsUnlocked(id, p), Is.EqualTo((bool)s["unlocked_before"]), $"step {step} ({id}): is_unlocked before the win");
                var grant = C.RecordWin(id, p);
                TableData.Same(s["grant"], TableData.Json(grant), $"step {step} ({id}): the grant");
                TableData.Same(s["after"], Snapshot(C, p), $"step {step} ({id}): the career after the win");
                step++;
            }
            Assert.That(step, Is.GreaterThan(40), "the script should walk the whole ladder");
        }

        [Test]
        public void OutOfOrderWonSetsUnlockExactlyAsRust()
        {
            foreach (var s in Corpus["states"])
            {
                var p = new CareerProgress(s["won"].Select(t => (string)t));
                TableData.Same(s["after"], Snapshot(C, p), $"won {s["won"].ToString(Newtonsoft.Json.Formatting.None)}");
            }
        }

        [Test]
        public void EachEventIsGrantedOnlyOnce()
        {
            var p = new CareerProgress();
            Assert.That(C.RecordWin("street-1", p), Is.Not.Null, "the first Street match is open from the start");
            Assert.That(C.RecordWin("street-1", p), Is.Null, "a won match never pays twice");
            Assert.That(C.RecordWin("street-3", p), Is.Null, "Street matches open one after another");
            Assert.That(p.Won.Count, Is.EqualTo(1), "a refused win is not recorded");
        }

        [Test]
        public void AGrantIsACopyTheCallerCannotUseToChangeTheTable()
        {
            var p = new CareerProgress();
            var grant = C.GrantFor("street-1", p);
            grant.Coins = 999_999;
            Assert.That(C.GrantFor("street-1", p).Coins, Is.EqualTo(60), "the table's reward must not change");
        }

        [Test]
        public void TierRewardsAreCopiesTheCallerCannotUseToChangeTheTable()
        {
            C.FindTier("street").WinReward.Coins = 999_999;
            C.FindTier("district").TitleReward.Coins = 999_999;
            C.FindTier("national").ChampionReward.Items.Clear();
            Assert.That(C.FindTier("street").WinReward.Coins, Is.EqualTo(60), "the match reward must not change");
            Assert.That(C.FindTier("district").TitleReward.Coins, Is.EqualTo(200), "the title reward must not change");
            Assert.That(C.FindTier("national").ChampionReward.Items, Has.Count.EqualTo(2), "the champion reward must not change");
        }

        [Test]
        public void ARepeatedKeyInACareerFileIsRejected()
        {
            // Newtonsoft alone keeps the last copy of a repeated beat; core-rs rejects it.
            string career = TableData.Read("career.json"), cast = TableData.Read("characters.json"), story = TableData.Read("story.json");
            const string version = "\"version\": 1,", twice = "\"version\": 1, \"version\": 2,";
            foreach (var (file, a, b, s) in new[]
            {
                ("story.json", career, cast, story.Replace("\"beats\": {", "\"beats\": { \"intro\": [],")),
                ("characters.json", career, cast.Replace(version, twice), story),
                ("career.json", career.Replace(version, twice), cast, story),
            })
            {
                var e = Assert.Throws<FormatException>(() => CareerTable.Parse(a, b, s, TableData.Progression),
                    $"a repeated key in {file} must not load: core-rs rejects it");
                StringAssert.Contains(file, e.Message);
            }
        }

        [Test]
        public void LookupsFindCharactersEventsAndBeats()
        {
            Assert.That(C.FindCharacter("harbour_raja").Style, Is.EqualTo(CareerTable.Style.Trickster));
            Assert.That(C.FindCharacter("nobody"), Is.Null);
            var boss = C.FindEvent("street-6");
            Assert.That(boss.Boss, Is.True, "street-6 is the Street boss");
            Assert.That(boss.Rounds[0].BeatAfter, Is.EqualTo("street.boss.after"));
            Assert.That(C.FindEvent("district-champ").Rounds.Last().Boards, Is.EqualTo(3), "championship finals are best of 3");
            Assert.That(C.Story("intro"), Is.Not.Empty);
            Assert.That(C.Story("no.such.beat"), Is.Empty);
        }

        [Test]
        public void AnOpponentWhoIsNotACharacterIsRejected()
        {
            var e = Rejects(career: o => o["tiers"][1]["tournaments"][0]["rounds"][2]["opponent"] = "nobody");
            StringAssert.Contains("nobody", e.Message);
            StringAssert.Contains("'d1' round 3", e.Message);
        }

        [Test]
        public void AStorySpeakerWhoIsNotACharacterIsRejected()
        {
            var e = Rejects(story: o => o["beats"]["intro"][1]["speaker"] = "ghost");
            StringAssert.Contains("ghost", e.Message);
        }

        [Test]
        public void ABeatMissingFromTheStoryIsRejected()
        {
            foreach (var beat in new[] { "district.final.win", "street.boss.before", "rival.street", "state.qualified", "national.start", "intro" })
            {
                var e = Rejects(story: o => ((JObject)o["beats"]).Remove(beat));
                StringAssert.Contains(beat, e.Message, $"removing '{beat}'");
            }
        }

        [Test]
        public void ARewardNamingAnUnknownItemOrBadgeIsRejected()
        {
            StringAssert.Contains("board.nowhere", Rejects(career: o => o["tiers"][2]["champion_reward"]["items"][0] = "board.nowhere").Message);
            StringAssert.Contains("no_badge", Rejects(career: o => o["tiers"][3]["champion_reward"]["badge"] = "no_badge").Message);
        }

        [Test]
        public void ADuplicateEventIdIsRejected()
        {
            StringAssert.Contains("'d1' is used twice", Rejects(career: o => o["tiers"][2]["tournaments"][0]["id"] = "d1").Message);
        }

        [Test]
        public void StoryTextAndNamesCanBeRewrittenFreely()
        {
            var edited = Parse(
                cast: o => o["characters"][0]["name"] = "Velu Thatha",
                story: o => o["beats"]["intro"][0]["text"] = "A new first line.");
            Assert.That(edited.Story("intro")[0].Text, Is.EqualTo("A new first line."));
            Assert.That(edited.FindCharacter("mentor").Name, Is.EqualTo("Velu Thatha"));
        }

        [Test]
        public void AMissingOrEmptyStyleMeansTheCharacterHasNone()
        {
            var edited = Parse(cast: o =>
            {
                o["characters"][0]["style"] = "";
                ((JObject)o["characters"][1]).Remove("style");
            });
            Assert.That(edited.FindCharacter("mentor").Style, Is.Null);
            Assert.That(edited.FindCharacter("rival").Style, Is.Null);
            StringAssert.Contains("sneaky", Rejects(cast: o => o["characters"][0]["style"] = "sneaky").Message);
        }
    }
}
