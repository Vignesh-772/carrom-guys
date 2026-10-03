// The career as data says it is (career.json, characters.json, story.json),
// with a made-up position: Street beaten, District under way with three titles
// (Royapuram Open, Perambur Cup, Washermanpet Classic) and the Tondiarpet
// Trophy run at its semi-final, plus a Gold 1350 ranked standing and a few
// badges. Play() really starts the round against the computer, so the career
// HUD and result screens can be exercised end to end in the editor.
using System;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.UI.Dev
{
    public sealed class FakeCareer : ICareer
    {
        readonly List<CareerTier> _tiers = new List<CareerTier>();
        readonly List<Trophy> _trophies = new List<Trophy>();
        readonly List<Badge> _badges = new List<Badge>();
        readonly Dictionary<string, Character> _cast = new Dictionary<string, Character>();
        readonly Dictionary<string, List<StoryCard>> _story = new Dictionary<string, List<StoryCard>>();
        readonly RankedInfo _ranked = new RankedInfo { Rating = 1350, Division = "gold", DivisionName = "Gold", NextDivisionAt = 1600 };

        public IReadOnlyList<CareerTier> Tiers => _tiers;
        public CareerTier Current
        {
            get
            {
                CareerTier current = _tiers.Count > 0 ? _tiers[0] : null;
                foreach (var t in _tiers) if (t.Unlocked) current = t;
                return current;
            }
        }
        public IReadOnlyList<Trophy> Trophies => _trophies;
        public IReadOnlyList<Badge> Badges => _badges;
        public RankedInfo Ranked => _ranked;

        /// <summary>Every beat story.json holds (tests walk them all).</summary>
        public IEnumerable<string> BeatIds => _story.Keys;

        public event Action Changed;

        static readonly HashSet<string> WonTitles = new HashSet<string> { "d1", "d2", "d4" };
        const string RunInProgress = "d3";

        public FakeCareer()
        {
            var characters = Load("characters");
            foreach (var c in (JArray)characters?["characters"] ?? new JArray())
            {
                var ch = new Character
                {
                    Id = (string)c["id"],
                    Name = (string)c["name"],
                    Title = (string)c["title"],
                    Home = (string)c["home"],
                    Style = (string)c["style"],
                    Strength = (int?)c["strength"] ?? 1,
                    PortraitSeed = (string)c["portrait_seed"],
                    Bio = (string)c["bio"],
                };
                _cast[ch.Id] = ch;
            }

            var story = Load("story");
            if (story?["beats"] is JObject beats)
            {
                foreach (var b in beats.Properties())
                {
                    var cards = new List<StoryCard>();
                    foreach (var card in (JArray)b.Value) cards.Add(new StoryCard { Speaker = (string)card["speaker"], Text = (string)card["text"] });
                    _story[b.Name] = cards;
                }
            }

            var career = Load("career");
            foreach (var t in (JArray)career?["tiers"] ?? new JArray()) _tiers.Add(Tier((JObject)t));
            if (_tiers.Count > 0)
            {
                var street = _tiers[0];
                street.Unlocked = street.Completed = true;
                foreach (var e in street.Events) e.Unlocked = e.Won = true;
                street.TitlesWon = street.Events.Count;
            }
            if (_tiers.Count > 1)
            {
                var district = _tiers[1];
                district.Unlocked = true;
                var date = new DateTime(2026, 9, 12, 18, 0, 0, DateTimeKind.Utc);
                foreach (var e in district.Events)
                {
                    e.Unlocked = true;
                    e.Won = WonTitles.Contains(e.Id);
                    if (e.Id == RunInProgress) e.NextRound = 1;
                    if (e.Won)
                    {
                        _trophies.Add(new Trophy { EventId = e.Id, Name = e.Name, TierId = district.Id, WonAtUtc = date });
                        date = date.AddDays(4);
                    }
                }
                district.TitlesWon = WonTitles.Count;
            }

            var table = Load("progression");
            var earned = new HashSet<string> { "street_king", "first_title", "online_debut", "division_silver", "division_gold", "level_10", "queen_hunter" };
            foreach (var b in (JArray)table?["badges"] ?? new JArray())
            {
                string id = (string)b["id"];
                // A target is a count ("win 10") or a division id ("reach gold"), which counts as one step.
                int target = b["target"]?.Type == JTokenType.Integer ? (int)b["target"] : 1;
                _badges.Add(new Badge
                {
                    Id = id,
                    Name = (string)b["name"],
                    Group = (string)b["group"],
                    Text = (string)b["text"],
                    Earned = earned.Contains(id),
                    Target = target,
                    Progress = earned.Contains(id) ? target : id == "collector" ? 3 : 0,
                });
            }
        }

        static JObject Load(string name)
        {
            var asset = Resources.Load<TextAsset>("Carrom/Data/" + name);
            return asset == null ? null : JObject.Parse(asset.text);
        }

        CareerTier Tier(JObject t)
        {
            var tier = new CareerTier
            {
                Id = (string)t["id"],
                Name = (string)t["name"],
                Place = (string)t["place"],
                TitlesNeeded = (int?)t["qualify"]?["titles"] ?? 0,
            };
            var reward = RewardOf(t["title_reward"] ?? t["win_reward"]);
            if (t["matches"] is JArray matches)
            {
                foreach (JObject m in matches)
                {
                    var e = new CareerEvent
                    {
                        Id = (string)m["id"],
                        Name = (string)m["name"],
                        Venue = (string)m["venue"],
                        Kind = CareerEventKind.Match,
                        Mode = (string)m["mode"] ?? "classic",
                        Boss = (bool?)m["boss"] ?? false,
                        Reward = reward,
                    };
                    e.Rounds.Add(new CareerRound
                    {
                        Name = (string)m["name"],
                        OpponentId = (string)m["opponent"],
                        Strength = (int?)m["strength"] ?? 1,
                        BeatBefore = (string)m["beat_before"],
                    });
                    tier.Events.Add(e);
                }
            }
            if (t["tournaments"] is JArray tournaments)
                foreach (JObject x in tournaments) tier.Events.Add(Event(x, CareerEventKind.Tournament, reward));
            if (t["championship"] is JObject champ)
                tier.Championship = Event(champ, CareerEventKind.Championship, RewardOf(t["champion_reward"]));
            return tier;
        }

        static CareerEvent Event(JObject x, CareerEventKind kind, Reward reward)
        {
            var e = new CareerEvent
            {
                Id = (string)x["id"],
                Name = (string)x["name"],
                Venue = (string)x["venue"],
                Kind = kind,
                Mode = (string)x["mode"] ?? "classic",
                Reward = reward,
            };
            foreach (JObject r in (JArray)x["rounds"] ?? new JArray())
            {
                e.Rounds.Add(new CareerRound
                {
                    Name = (string)r["round"],
                    OpponentId = (string)r["opponent"],
                    Strength = (int?)r["strength"] ?? 1,
                    Boards = (int?)r["boards"] ?? 1,
                    BeatBefore = (string)r["beat_before"],
                });
            }
            return e;
        }

        static Reward RewardOf(JToken t)
        {
            var r = new Reward();
            if (t == null) return r;
            r.Coins = (long?)t["coins"] ?? 0;
            r.Xp = (long?)t["xp"] ?? 0;
            if (t["items"] is JArray items) foreach (var i in items) r.Items.Add((string)i);
            return r;
        }

        public Character Character(string id) => id != null && _cast.TryGetValue(id, out var c) ? c : null;

        public IReadOnlyList<StoryCard> Story(string beatId) =>
            beatId != null && _story.TryGetValue(beatId, out var cards) ? cards : (IReadOnlyList<StoryCard>)Array.Empty<StoryCard>();

        public string TakePendingBeat() => null;

        public void Refresh() => Changed?.Invoke();

        CareerEvent Find(string eventId, out CareerTier tier)
        {
            foreach (var t in _tiers)
            {
                tier = t;
                foreach (var e in t.Events) if (e.Id == eventId) return e;
                if (t.Championship?.Id == eventId) return t.Championship;
            }
            tier = null;
            return null;
        }

        public void Play(string eventId)
        {
            var e = Find(eventId, out var tier);
            var app = App.Instance;
            if (e == null || app == null || e.Rounds.Count == 0) return;
            int index = Mathf.Clamp(e.NextRound, 0, e.Rounds.Count - 1);
            // "Next round" goes through the round's beat and the opponent's card, as the map does.
            app.StartSession(BuildSession(e, index), () => CareerMap.PlayNext(app, e, null));
        }

        /// <summary>A round as a session (public so captures can stage one).</summary>
        public ICareerSession BuildSession(CareerEvent e, int roundIndex)
        {
            var round = e.Rounds[roundIndex];
            var opponent = Character(round.OpponentId);
            var seats = new[]
            {
                new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local },
                new SeatInfo
                {
                    Name = opponent?.Name ?? round.OpponentId,
                    Kind = SeatKind.Computer,
                    Level = round.Strength,
                    Style = opponent?.Style,
                    CharacterId = round.OpponentId,
                },
            };
            var mode = e.Mode == "freestyle" ? Mode.Freestyle : Mode.Classic;
            var inner = new LocalSession(new GameConfig(mode, 2), seats);
            string detail = round.Boards > 1 ? $"Board 1 of {round.Boards}" : "";
            var session = new DevCareerSession(inner, e.Id, $"{e.Name} · {round.Name}", detail);
            session.Finishing += info =>
            {
                bool won = info.Winners != null && Array.IndexOf(info.Winners, 0) >= 0;
                bool final = roundIndex == e.Rounds.Count - 1;
                if (won && final)
                {
                    info.Headline = $"{e.Name} won!";
                    info.ContinueLabel = "Play again";
                    if (!e.Won)
                    {
                        e.Won = true;
                        Find(e.Id, out var t);
                        if (t != null) t.TitlesWon++;
                        _trophies.Add(new Trophy { EventId = e.Id, Name = e.Name, TierId = t?.Id, WonAtUtc = DateTime.UtcNow });
                    }
                    e.NextRound = 0;
                }
                else if (won)
                {
                    info.Headline = $"Through to the {e.Rounds[roundIndex + 1].Name.ToLowerInvariant()}";
                    info.ContinueLabel = "Next round";
                    e.NextRound = roundIndex + 1;
                }
                else
                {
                    info.Headline = $"Knocked out of the {e.Name}";
                    info.ContinueLabel = "Try again";
                    e.NextRound = 0;
                }
                Changed?.Invoke();
            };
            return session;
        }
    }

    /// <summary>A LocalSession wearing the career contract: a headline, a detail line and result labels.</summary>
    public sealed class DevCareerSession : ICareerSession
    {
        readonly LocalSession _inner;
        public string EventId { get; }
        public string Headline { get; }
        public string Detail { get; }

        /// <summary>Raised just before Ended, so the career can fill Headline and ContinueLabel.</summary>
        public event Action<GameOverInfo> Finishing;

        public DevCareerSession(LocalSession inner, string eventId, string headline, string detail)
        {
            _inner = inner;
            EventId = eventId;
            Headline = headline;
            Detail = detail;
            _inner.Ended += info =>
            {
                Finishing?.Invoke(info);
                Ended?.Invoke(info);
            };
        }

        public GameState State => _inner.State;
        public SeatInfo[] Seats => _inner.Seats;
        public int Viewer => _inner.Viewer;
        public void SubmitShot(ShotInput shot) => _inner.SubmitShot(shot);
        public void ReportAim(ShotInput aim) => _inner.ReportAim(aim);
        public void Resign() => _inner.Resign();
        public void Tick(float deltaSeconds) => _inner.Tick(deltaSeconds);
        public void Dispose() => _inner.Dispose();

        public event Action<ResolvedShot> ShotResolved { add => _inner.ShotResolved += value; remove => _inner.ShotResolved -= value; }
        public event Action<int, long> TurnStarted { add => _inner.TurnStarted += value; remove => _inner.TurnStarted -= value; }
        public event Action<int, ShotInput> AimChanged { add => _inner.AimChanged += value; remove => _inner.AimChanged -= value; }
        public event Action<int, GameState> TurnSkipped { add => _inner.TurnSkipped += value; remove => _inner.TurnSkipped -= value; }
        public event Action<GameState> StateReplaced { add => _inner.StateReplaced += value; remove => _inner.StateReplaced -= value; }
        public event Action<string> Notice { add => _inner.Notice += value; remove => _inner.Notice -= value; }
        public event Action<GameOverInfo> Ended;
    }
}
