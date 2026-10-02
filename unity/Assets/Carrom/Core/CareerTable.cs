// The career ("From the Harbour"): the ladder, the cast and the story beats
// from career.json, characters.json and story.json, and the unlock and grant
// rules. The C# twin of core-rs/src/career.rs: the server decides career
// grants with the Rust one, the phone's career service unlocks offline with
// this one, and conformance/progression_corpus.json holds them together.
//
// The owner rewrites names, opponents and dialogue freely, so Parse checks
// every reference (opponents and speakers are characters, beats exist,
// rewards name real items and badges) and throws a FormatException naming it.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    /// <summary>What a player has won (Street matches, titles, championships) by id. Unlocks follow from it.</summary>
    public sealed class CareerProgress
    {
        public HashSet<string> Won = new HashSet<string>(StringComparer.Ordinal);

        public CareerProgress() { }

        public CareerProgress(IEnumerable<string> won)
        {
            foreach (var id in won) Won.Add(id);
        }
    }

    public sealed class CareerTable
    {
        /// <summary>The speaker id of the player's own cards.</summary>
        public const string PlayerSpeaker = "you";
        /// <summary>The speaker id of captions.</summary>
        public const string NarratorSpeaker = "narrator";
        /// <summary>Beats shown by id rather than from an event: the career's first launch and its end.</summary>
        public static readonly IReadOnlyList<string> FixedBeats = new[] { "intro", "epilogue" };

        public enum EventKind
        {
            /// <summary>A single Street match.</summary>
            Match,
            /// <summary>A knockout tournament; winning its last round is a title.</summary>
            Tournament,
            /// <summary>A tier's championship, opened by enough titles.</summary>
            Championship,
        }

        public enum Style
        {
            Aggressive,
            Defensive,
            Trickster,
            Steady,
        }

        public sealed class Round
        {
            /// <summary>"Quarter-final", "Semi-final", "Final", or the match name on the Street.</summary>
            public string Name;
            public string Opponent;
            /// <summary>The computer's strength, 1–10.</summary>
            public int Strength;
            /// <summary>Boards in the match: 1, or 3 for a best of 3.</summary>
            public int Boards = 1;
            public string BeatBefore;
            public string BeatAfter;
            public string BeatWin;
            public string BeatLoss;
        }

        public sealed class Event
        {
            public string Id;
            /// <summary>The id of the tier it belongs to.</summary>
            public string Tier;
            public EventKind Kind;
            public string Name;
            public string Venue;
            public Mode Mode;
            public bool Boss;
            public List<Round> Rounds = new List<Round>();
        }

        public sealed class Tier
        {
            public string Id;
            public string Name;
            public string Place;
            public string BeatStart;
            /// <summary>Street matches (opened one after another) or the tier's tournaments.</summary>
            public List<Event> Events = new List<Event>();
            /// <summary>Null for a tier of matches.</summary>
            public Event Championship;
            /// <summary>For a tier of matches: the match whose win promotes to the next tier.</summary>
            public string PromoteOn;
            /// <summary>Titles that open the championship; 0 for a tier without one.</summary>
            public int TitlesNeeded;
            public string QualifyBeat;
            ProgressionTable.Reward _win, _title, _champion;
            /// <summary>What each Street match pays, as a copy; null for a tier of tournaments.</summary>
            public ProgressionTable.Reward WinReward { get => _win?.Clone(); internal set => _win = value; }
            /// <summary>What each tournament title pays, as a copy; null for a tier of matches.</summary>
            public ProgressionTable.Reward TitleReward { get => _title?.Clone(); internal set => _title = value; }
            /// <summary>What the championship pays, as a copy; null for a tier of matches.</summary>
            public ProgressionTable.Reward ChampionReward { get => _champion?.Clone(); internal set => _champion = value; }
        }

        public sealed class Character
        {
            public string Id;
            public string Name;
            public string Title;
            public string Home;
            /// <summary>Null for someone who never plays.</summary>
            public Style? Style;
            public int Strength;
            public string PortraitSeed;
            public string Bio;
        }

        /// <summary>One dialogue card of a story beat.</summary>
        public sealed class Card
        {
            /// <summary>A character id, PlayerSpeaker or NarratorSpeaker.</summary>
            public string Speaker;
            public string Text;
        }

        static readonly IReadOnlyList<Card> NoCards = Array.Empty<Card>();

        public IReadOnlyList<Tier> Tiers { get; private set; }
        public IReadOnlyList<Character> Characters { get; private set; }
        public IReadOnlyDictionary<string, IReadOnlyList<Card>> Beats { get; private set; }

        CareerTable() { }

        /// <summary>Parses the three career files and checks every reference, including reward items and badges against the progression table.</summary>
        public static CareerTable Parse(string career, string characters, string story, ProgressionTable progression) =>
            TableJson.Guard("career", () => ParseChecked(
                TableJson.Root(career, "career.json"),
                TableJson.Root(characters, "characters.json"),
                TableJson.Root(story, "story.json"),
                progression));

        static CareerTable ParseChecked(JObject career, JObject cast, JObject story, ProgressionTable progression)
        {
            var people = new List<Character>();
            foreach (var c in TableJson.Arr(cast, "characters"))
            {
                var ch = new Character
                {
                    Id = TableJson.Str(c, "id"),
                    Name = TableJson.Str(c, "name"),
                    Title = TableJson.StrOr(c, "title", ""),
                    Home = TableJson.StrOr(c, "home", ""),
                    Strength = TableJson.UInt(c, "strength"),
                    PortraitSeed = TableJson.StrOr(c, "portrait_seed", ""),
                    Bio = TableJson.StrOr(c, "bio", ""),
                };
                string at = $"character '{ch.Id}'";
                TableJson.Ensure(ch.Id != PlayerSpeaker && ch.Id != NarratorSpeaker, $"{at}: that id is reserved for story cards");
                TableJson.Ensure(!people.Any(o => o.Id == ch.Id), $"{at} is listed twice");
                TableJson.Ensure(ch.Strength >= 1 && ch.Strength <= 10, $"{at} has strength {ch.Strength}; the scale is 1 to 10");
                var style = TableJson.OptStr(c, "style");
                if (!string.IsNullOrEmpty(style))
                {
                    ch.Style = ParseStyle(style);
                    TableJson.Ensure(ch.Style != null, $"{at} has style '{style}'; use aggressive, defensive, trickster or steady");
                }
                people.Add(ch);
            }

            var beats = new SortedDictionary<string, IReadOnlyList<Card>>(StringComparer.Ordinal);
            foreach (var p in TableJson.Obj(story, "beats").Properties())
            {
                if (!(p.Value is JArray list)) throw new FormatException($"story beat '{p.Name}' must be a list of cards");
                beats[p.Name] = list.Select(card => new Card { Speaker = TableJson.Str(card, "speaker"), Text = TableJson.Str(card, "text") }).ToList();
            }
            foreach (var kv in beats)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    string s = kv.Value[i].Speaker;
                    TableJson.Ensure(s == PlayerSpeaker || s == NarratorSpeaker || people.Any(c => c.Id == s),
                        $"story beat '{kv.Key}' card {i + 1}: speaker '{s}' is not in characters.json (nor 'you' or 'narrator')");
                }
            }
            foreach (var b in FixedBeats)
                TableJson.Ensure(beats.ContainsKey(b), $"story.json has no '{b}' beat, which the career shows by id");

            var tiersJson = TableJson.Arr(career, "tiers");
            TableJson.Ensure(tiersJson.Count > 0, "career.json has no tiers");
            var refs = new Refs { People = people, Beats = beats, Progression = progression };
            var tiers = new List<Tier>();
            var eventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tj in tiersJson)
            {
                string id = TableJson.Str(tj, "id");
                TableJson.Ensure(!tiers.Any(t => t.Id == id), $"tier '{id}' is listed twice");
                var tier = refs.TierOf(TableJson.AsObj(tj, "tiers"));
                foreach (var e in tier.Events.Concat(tier.Championship == null ? Enumerable.Empty<Event>() : new[] { tier.Championship }))
                    TableJson.Ensure(eventIds.Add(e.Id), $"event id '{e.Id}' is used twice; ids are progress keys");
                tiers.Add(tier);
            }

            return new CareerTable { Tiers = tiers, Characters = people, Beats = beats };
        }

        static Style? ParseStyle(string s) => s switch
        {
            "aggressive" => Style.Aggressive,
            "defensive" => Style.Defensive,
            "trickster" => Style.Trickster,
            "steady" => Style.Steady,
            _ => (Style?)null,
        };

        /// <summary>Checks references while the ladder is built.</summary>
        sealed class Refs
        {
            public List<Character> People;
            public SortedDictionary<string, IReadOnlyList<Card>> Beats;
            public ProgressionTable Progression;

            void Beat(string at, string beat)
            {
                if (beat != null)
                    TableJson.Ensure(Beats.ContainsKey(beat), $"{at} uses story beat '{beat}', which is not in story.json");
            }

            void Opponent(string at, string id, int strength)
            {
                TableJson.Ensure(People.Any(c => c.Id == id), $"{at} is against '{id}', who is not in characters.json");
                TableJson.Ensure(strength >= 1 && strength <= 10, $"{at} has strength {strength}; the scale is 1 to 10");
            }

            ProgressionTable.Reward Reward(string at, JToken r)
            {
                TableJson.Ensure(r != null && r.Type != JTokenType.Null, $"{at} is missing");
                return TableJson.RewardOf(r, at, Progression.Items, Progression.Badges);
            }

            static bool Present(JObject o, string key) => o[key] != null && o[key].Type != JTokenType.Null;

            Round RoundOf(string at, JToken r)
            {
                var round = new Round
                {
                    Name = TableJson.Str(r, "round"),
                    Opponent = TableJson.Str(r, "opponent"),
                    Strength = TableJson.UInt(r, "strength"),
                    Boards = TableJson.UIntOr(r, "boards", 1),
                    BeatBefore = TableJson.OptStr(r, "beat_before"),
                    BeatAfter = TableJson.OptStr(r, "beat_after"),
                    BeatWin = TableJson.OptStr(r, "beat_win"),
                    BeatLoss = TableJson.OptStr(r, "beat_loss"),
                };
                Opponent(at, round.Opponent, round.Strength);
                TableJson.Ensure(round.Boards >= 1 && round.Boards <= 255, $"{at} has {round.Boards} boards");
                foreach (var b in new[] { round.BeatBefore, round.BeatAfter, round.BeatWin, round.BeatLoss })
                    Beat(at, b);
                return round;
            }

            Event TournamentOf(string tier, EventKind kind, JToken t)
            {
                var e = new Event
                {
                    Id = TableJson.Str(t, "id"),
                    Tier = tier,
                    Kind = kind,
                    Name = TableJson.Str(t, "name"),
                    Venue = TableJson.Str(t, "venue"),
                    Mode = CoreJson.ParseMode(TableJson.Str(t, "mode")),
                    Boss = TableJson.OptBool(t, "boss"),
                };
                string at = $"event '{e.Id}'";
                var rounds = TableJson.Arr(t, "rounds");
                TableJson.Ensure(rounds.Count > 0, $"{at} has no rounds");
                for (int i = 0; i < rounds.Count; i++)
                    e.Rounds.Add(RoundOf($"{at} round {i + 1}", rounds[i]));
                return e;
            }

            Event MatchOf(string tier, JToken m)
            {
                var e = new Event
                {
                    Id = TableJson.Str(m, "id"),
                    Tier = tier,
                    Kind = EventKind.Match,
                    Name = TableJson.Str(m, "name"),
                    Venue = TableJson.Str(m, "venue"),
                    Mode = CoreJson.ParseMode(TableJson.Str(m, "mode")),
                    Boss = TableJson.OptBool(m, "boss"),
                };
                var round = new Round
                {
                    Name = e.Name,
                    Opponent = TableJson.Str(m, "opponent"),
                    Strength = TableJson.UInt(m, "strength"),
                    Boards = 1,
                    BeatBefore = TableJson.OptStr(m, "beat_before"),
                    BeatAfter = TableJson.OptStr(m, "beat_after"),
                };
                string at = $"match '{e.Id}'";
                Opponent(at, round.Opponent, round.Strength);
                Beat(at, round.BeatBefore);
                Beat(at, round.BeatAfter);
                e.Rounds.Add(round);
                return e;
            }

            public Tier TierOf(JObject t)
            {
                var tier = new Tier
                {
                    Id = TableJson.Str(t, "id"),
                    Name = TableJson.Str(t, "name"),
                    Place = TableJson.Str(t, "place"),
                    BeatStart = TableJson.Str(t, "beat_start"),
                };
                string at = $"tier '{tier.Id}'";
                Beat(at, tier.BeatStart);
                var matches = TableJson.OptArr(t, "matches");
                var tournaments = TableJson.OptArr(t, "tournaments");
                if (matches.Count > 0)
                {
                    TableJson.Ensure(tournaments.Count == 0 && !Present(t, "qualify") && !Present(t, "championship")
                        && !Present(t, "title_reward") && !Present(t, "champion_reward"),
                        $"{at} has Street matches and tournament fields; a tier is one or the other");
                    TableJson.Ensure(Present(t, "promote"), $"{at} has matches but no promote");
                    tier.PromoteOn = TableJson.Str(TableJson.Obj(t, "promote"), "beat");
                    TableJson.Ensure(matches.Any(m => (string)m["id"] == tier.PromoteOn),
                        $"{at} promotes on '{tier.PromoteOn}', which is not one of its matches");
                    tier.WinReward = Reward($"{at} win_reward", t["win_reward"]);
                    foreach (var m in matches) tier.Events.Add(MatchOf(tier.Id, m));
                    return tier;
                }

                TableJson.Ensure(tournaments.Count > 0, $"{at} has neither matches nor tournaments");
                TableJson.Ensure(!Present(t, "promote") && !Present(t, "win_reward"),
                    $"{at} has tournaments, so it promotes by its championship: drop promote and win_reward");
                TableJson.Ensure(Present(t, "qualify"), $"{at} has tournaments but no qualify");
                var qualify = TableJson.Obj(t, "qualify");
                tier.TitlesNeeded = TableJson.UInt(qualify, "titles");
                TableJson.Ensure(tier.TitlesNeeded >= 1 && tier.TitlesNeeded <= tournaments.Count,
                    $"{at} needs {tier.TitlesNeeded} titles for its championship but has {tournaments.Count} tournaments");
                tier.QualifyBeat = TableJson.OptStr(qualify, "beat");
                Beat($"{at} qualify", tier.QualifyBeat);
                TableJson.Ensure(Present(t, "championship"), $"{at} has tournaments but no championship");
                tier.TitleReward = Reward($"{at} title_reward", t["title_reward"]);
                tier.ChampionReward = Reward($"{at} champion_reward", t["champion_reward"]);
                foreach (var e in tournaments) tier.Events.Add(TournamentOf(tier.Id, EventKind.Tournament, e));
                tier.Championship = TournamentOf(tier.Id, EventKind.Championship, t["championship"]);
                return tier;
            }
        }

        public Tier FindTier(string id) => Tiers.FirstOrDefault(t => t.Id == id);

        /// <summary>Every event, tier by tier: its matches or tournaments, then its championship.</summary>
        public IEnumerable<Event> AllEvents()
        {
            foreach (var t in Tiers)
            {
                foreach (var e in t.Events) yield return e;
                if (t.Championship != null) yield return t.Championship;
            }
        }

        public Event FindEvent(string id) => AllEvents().FirstOrDefault(e => e.Id == id);

        public Character FindCharacter(string id) => Characters.FirstOrDefault(c => c.Id == id);

        /// <summary>The cards of a story beat; empty when the beat has none.</summary>
        public IReadOnlyList<Card> Story(string beat) => beat != null && Beats.TryGetValue(beat, out var cards) ? cards : NoCards;

        bool CompletedAt(int i, CareerProgress p)
        {
            var t = Tiers[i];
            if (t.PromoteOn != null) return p.Won.Contains(t.PromoteOn);
            return t.Championship != null && p.Won.Contains(t.Championship.Id);
        }

        bool UnlockedAt(int i, CareerProgress p) => i == 0 || CompletedAt(i - 1, p);

        int TitlesAt(int i, CareerProgress p) => Tiers[i].Events.Count(e => e.Kind == EventKind.Tournament && p.Won.Contains(e.Id));

        int TierIndex(string id)
        {
            for (int i = 0; i < Tiers.Count; i++)
                if (Tiers[i].Id == id) return i;
            return -1;
        }

        /// <summary>The first tier is always open; each later one opens when the one before is completed.</summary>
        public bool IsTierUnlocked(string tierId, CareerProgress p)
        {
            int i = TierIndex(tierId);
            return i >= 0 && UnlockedAt(i, p);
        }

        /// <summary>Its promoting match or its championship is won.</summary>
        public bool IsTierCompleted(string tierId, CareerProgress p)
        {
            int i = TierIndex(tierId);
            return i >= 0 && CompletedAt(i, p);
        }

        /// <summary>Tournament titles held in a tier. Championships are not titles.</summary>
        public int Titles(string tierId, CareerProgress p)
        {
            int i = TierIndex(tierId);
            return i < 0 ? 0 : TitlesAt(i, p);
        }

        public int TotalTitles(CareerProgress p)
        {
            int n = 0;
            for (int i = 0; i < Tiers.Count; i++) n += TitlesAt(i, p);
            return n;
        }

        /// <summary>The highest unlocked tier: where the career map opens.</summary>
        public Tier CurrentTier(CareerProgress p)
        {
            for (int i = Tiers.Count - 1; i > 0; i--)
                if (UnlockedAt(i, p)) return Tiers[i];
            return Tiers[0];
        }

        /// <summary>
        /// Whether an event can be played (won events stay playable). A match opens
        /// when its tier is open and the match before it is won; every tournament
        /// of an open tier is open; a championship opens when its tier is open and
        /// holds enough titles.
        /// </summary>
        public bool IsUnlocked(string eventId, CareerProgress p)
        {
            for (int i = 0; i < Tiers.Count; i++)
            {
                var t = Tiers[i];
                int k = t.Events.FindIndex(e => e.Id == eventId);
                if (k >= 0)
                {
                    if (!UnlockedAt(i, p)) return false;
                    return t.Events[k].Kind != EventKind.Match || k == 0 || p.Won.Contains(t.Events[k - 1].Id);
                }
                if (t.Championship != null && t.Championship.Id == eventId)
                    return UnlockedAt(i, p) && TitlesAt(i, p) >= t.TitlesNeeded;
            }
            return false;
        }

        /// <summary>
        /// What winning an event pays now: the tier's WinReward for a match,
        /// TitleReward for a tournament, ChampionReward for its championship.
        /// Null when the event is unknown, locked or already won: each is granted once.
        /// </summary>
        public ProgressionTable.Reward GrantFor(string eventId, CareerProgress p)
        {
            if (eventId == null || p.Won.Contains(eventId) || !IsUnlocked(eventId, p)) return null;
            var e = FindEvent(eventId);
            var t = e == null ? null : FindTier(e.Tier);
            if (t == null) return null;
            // Each of these is already a copy.
            return e.Kind switch
            {
                EventKind.Match => t.WinReward,
                EventKind.Tournament => t.TitleReward,
                _ => t.ChampionReward,
            };
        }

        /// <summary>GrantFor, and on a grant the event is recorded as won.</summary>
        public ProgressionTable.Reward RecordWin(string eventId, CareerProgress p)
        {
            var reward = GrantFor(eventId, p);
            if (reward != null) p.Won.Add(eventId);
            return reward;
        }
    }
}
