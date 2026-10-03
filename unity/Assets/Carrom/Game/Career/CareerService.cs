// ICareer for the real game: "From the Harbour" as career.json, characters.json
// and story.json describe it, unlocked by CareerTable from the events won.
// Those are the server snapshot's career.won plus wins this phone has queued
// and not yet had confirmed, which the progression service projects with the
// same table, so an event shown open here is one the server will accept.
//
// The career adds what only the phone knows: each event's run (round reached,
// boards), and which story beats have been shown. Wins are queued as
// career/result through the progression service, in order with everything
// else it reports; the server grants the title once.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Career
{
    public sealed class CareerService : ICareer, IDisposable
    {
        readonly ProgressionService _progress;
        readonly CareerTable _table;
        readonly ProgressionTable _rules;
        readonly CareerStore _store;

        readonly List<CareerTier> _tiers = new List<CareerTier>();
        readonly Dictionary<string, CareerEvent> _events = new Dictionary<string, CareerEvent>(StringComparer.Ordinal);
        readonly Dictionary<string, Progression.Character> _cast = new Dictionary<string, Progression.Character>(StringComparer.Ordinal);
        readonly Dictionary<string, IReadOnlyList<StoryCard>> _story = new Dictionary<string, IReadOnlyList<StoryCard>>(StringComparer.Ordinal);
        readonly List<Trophy> _trophies = new List<Trophy>();
        readonly List<Badge> _badges = new List<Badge>();
        RankedInfo _ranked = new RankedInfo();
        bool _disposed;

        /// <summary>Builds the board a round is played on. Tests hand in a stand-in; the game plays a LocalSession.</summary>
        public Func<GameConfig, SeatInfo[], IMatchSession> BoardFactory = (config, seats) => new LocalSession(config, seats);

        /// <summary>
        /// When set (by the interface), the result screen's main button goes through it
        /// for a new round or event, so the round's story beat and the opponent's card
        /// show first; it should end by calling Play(eventId). Unset, the next match
        /// starts at once. The next board of the same match always starts at once.
        /// </summary>
        public static Action<App, string> ContinueVia;

        public event Action Changed;

        public CareerService(ProgressionService progress, string dataDirectory)
        {
            _progress = progress ?? throw new ArgumentNullException(nameof(progress));
            _table = progress.CareerTable;
            _rules = progress.Table;
            _store = new CareerStore(dataDirectory);
            Build();
            Recompute();
            _progress.Changed += OnProgressChanged;
        }

        // ---- what screens read -------------------------------------------------------------------

        public IReadOnlyList<CareerTier> Tiers => _tiers;

        public CareerTier Current
        {
            get
            {
                string id = _table.CurrentTier(Won()).Id;
                return _tiers.First(t => t.Id == id);
            }
        }

        public IReadOnlyList<Trophy> Trophies => _trophies;
        public IReadOnlyList<Badge> Badges => _badges;
        public RankedInfo Ranked => _ranked;

        public Progression.Character Character(string id) => id != null && _cast.TryGetValue(id, out var c) ? c : null;

        public IReadOnlyList<StoryCard> Story(string beatId) =>
            beatId != null && _story.TryGetValue(beatId, out var cards) ? cards : Array.Empty<StoryCard>();

        public CareerTable Table => _table;

        /// <summary>The events won: the server's, then this phone's unconfirmed ones, as the server will take them.</summary>
        public CareerProgress Won() => new CareerProgress(_progress.View.CareerWon);

        public void Refresh() => _progress.Refresh();

        // ---- story beats -------------------------------------------------------------------------

        /// <summary>
        /// Beats the career's position has earned, in the order they happen: the
        /// intro; then for each open tier its start, the "after" beat of each won
        /// match (the Street boss), its qualification, and its championship's win;
        /// and the epilogue once the last tier is complete.
        /// </summary>
        public IEnumerable<string> EarnedBeats(CareerProgress p)
        {
            yield return "intro";
            for (int i = 0; i < _table.Tiers.Count; i++)
            {
                var t = _table.Tiers[i];
                if (!_table.IsTierUnlocked(t.Id, p)) continue;
                if (t.BeatStart != null) yield return t.BeatStart;
                foreach (var e in t.Events)
                {
                    if (!p.Won.Contains(e.Id)) continue;
                    var last = e.Rounds[e.Rounds.Count - 1];
                    if (last.BeatAfter != null) yield return last.BeatAfter;
                    if (last.BeatWin != null) yield return last.BeatWin;
                }
                if (t.TitlesNeeded > 0 && t.QualifyBeat != null && _table.Titles(t.Id, p) >= t.TitlesNeeded) yield return t.QualifyBeat;
                if (t.Championship != null && p.Won.Contains(t.Championship.Id))
                {
                    var final = t.Championship.Rounds[t.Championship.Rounds.Count - 1];
                    if (final.BeatAfter != null) yield return final.BeatAfter;
                    if (final.BeatWin != null) yield return final.BeatWin;
                }
            }
            var top = _table.Tiers[_table.Tiers.Count - 1];
            if (_table.IsTierCompleted(top.Id, p)) yield return "epilogue";
        }

        public string TakePendingBeat()
        {
            foreach (var beat in EarnedBeats(Won()))
            {
                if (_store.Seen.Add(beat))
                {
                    _store.Save();
                    return beat;
                }
            }
            if (_store.Pending.Count > 0)
            {
                string beat = _store.Pending[0];
                _store.Pending.RemoveAt(0);
                _store.Save();
                return beat;
            }
            return null;
        }

        // ---- playing -----------------------------------------------------------------------------

        public void Play(string eventId)
        {
            var session = BuildSession(eventId);
            if (session == null) return;
            var app = App.Instance;
            if (app == null)
            {
                session.Dispose();
                return;
            }
            app.StartSession(session, () => Continue(app, session));
        }

        /// <summary>The result screen's main button: the next board, the next round, the next Street match, or another go.</summary>
        void Continue(App app, CareerSession finished)
        {
            string next = finished.ContinueEventId;
            bool sameMatch = finished.Result != null && finished.Result.Step == RunStep.NextBoard;
            if (!sameMatch && ContinueVia != null) ContinueVia(app, next);
            else Play(next);
        }

        /// <summary>The next board of an event's run against its round's opponent; null if the event is unknown or locked.</summary>
        public CareerSession BuildSession(string eventId)
        {
            var e = eventId == null ? null : _table.FindEvent(eventId);
            if (e == null)
            {
                Debug.LogWarning($"[career] no event {eventId}");
                return null;
            }
            if (!_table.IsUnlocked(e.Id, Won()))
            {
                Debug.LogWarning($"[career] {e.Id} is locked");
                return null;
            }
            var run = RunOf(e);
            var round = run.CurrentRound;
            var opponent = _table.FindCharacter(round.Opponent);
            var seats = new[]
            {
                new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local },
                new SeatInfo
                {
                    Name = opponent?.Name ?? round.Opponent,
                    Kind = SeatKind.Computer,
                    Level = round.Strength,
                    Style = StyleName(opponent?.Style),
                    CharacterId = round.Opponent,
                },
            };
            var board = BoardFactory(new GameConfig(e.Mode, 2), seats);
            return new CareerSession(board, run, seats[1].Name, NextMatchAfter(e), OnBoardRecorded);
        }

        CareerRun RunOf(CareerTable.Event e) =>
            _store.Runs.TryGetValue(e.Id, out var r) ? new CareerRun(e, r.Round, r.BoardsWon, r.BoardsLost) : new CareerRun(e);

        /// <summary>The Street match after this one, which a win opens; null for the last and for tournaments.</summary>
        string NextMatchAfter(CareerTable.Event e)
        {
            if (e.Kind != CareerTable.EventKind.Match) return null;
            var tier = _table.FindTier(e.Tier);
            int k = tier.Events.FindIndex(x => x.Id == e.Id);
            return k >= 0 && k + 1 < tier.Events.Count ? tier.Events[k + 1].Id : null;
        }

        void OnBoardRecorded(CareerSession session, BoardResult result)
        {
            var e = session.Event;
            // Where the run now stands: mid-match, at the next round, or (won or lost) back at the start.
            switch (result.Step)
            {
                case RunStep.NextBoard:
                    _store.Runs[e.Id] = new CareerStore.RunState { Round = result.RoundIndex, BoardsWon = result.BoardsWon, BoardsLost = result.BoardsLost };
                    break;
                case RunStep.NextRound:
                    _store.Runs[e.Id] = new CareerStore.RunState { Round = result.RoundIndex + 1 };
                    break;
                default:
                    _store.Runs.Remove(e.Id);
                    break;
            }
            // A title already held is being played again: its story has moved on, so no loss beat.
            if (result.Step == RunStep.Lost && !Won().Won.Contains(e.Id))
            {
                string beat = e.Rounds[result.RoundIndex].BeatLoss;
                if (beat != null && !_store.Pending.Contains(beat)) _store.Pending.Add(beat);
            }
            if (result.Step == RunStep.EventWon)
            {
                // A loss beat still waiting would now show after the win's own beat.
                foreach (var r in e.Rounds)
                    if (r.BeatLoss != null) _store.Pending.Remove(r.BeatLoss);
            }
            _store.Save();
            if (result.Step == RunStep.EventWon && !Won().Won.Contains(e.Id))
                _progress.ReportCareerWin(e.Id);
            Recompute();
            Changed?.Invoke();
        }

        static string StyleName(CareerTable.Style? s) => s switch
        {
            CareerTable.Style.Aggressive => "aggressive",
            CareerTable.Style.Defensive => "defensive",
            CareerTable.Style.Trickster => "trickster",
            CareerTable.Style.Steady => "steady",
            _ => null,
        };

        // ---- the view ----------------------------------------------------------------------------

        void Build()
        {
            foreach (var t in _table.Tiers)
            {
                var tier = new CareerTier { Id = t.Id, Name = t.Name, Place = t.Place, TitlesNeeded = t.TitlesNeeded };
                foreach (var e in t.Events) tier.Events.Add(EventOf(t, e));
                if (t.Championship != null) tier.Championship = EventOf(t, t.Championship);
                _tiers.Add(tier);
            }
            foreach (var c in _table.Characters)
            {
                _cast[c.Id] = new Progression.Character
                {
                    Id = c.Id,
                    Name = c.Name,
                    Title = c.Title,
                    Home = c.Home,
                    Style = StyleName(c.Style) ?? "",
                    Strength = c.Strength,
                    PortraitSeed = c.PortraitSeed,
                    Bio = c.Bio,
                };
            }
            foreach (var kv in _table.Beats)
                _story[kv.Key] = kv.Value.Select(card => new StoryCard { Speaker = card.Speaker, Text = card.Text }).ToList();
            foreach (var b in _rules.Badges)
                _badges.Add(new Badge { Id = b.Id, Name = b.Name, Group = b.Group, Text = b.Text, Target = b.TargetDivision != null ? 1 : Math.Max(1, b.TargetCount) });
            PlaceRivalBeats();
        }

        CareerEvent EventOf(CareerTable.Tier t, CareerTable.Event e)
        {
            var kind = e.Kind switch
            {
                CareerTable.EventKind.Match => CareerEventKind.Match,
                CareerTable.EventKind.Tournament => CareerEventKind.Tournament,
                _ => CareerEventKind.Championship,
            };
            var reward = e.Kind switch
            {
                CareerTable.EventKind.Match => t.WinReward,
                CareerTable.EventKind.Tournament => t.TitleReward,
                _ => t.ChampionReward,
            };
            var ev = new CareerEvent
            {
                Id = e.Id,
                Name = e.Name,
                Venue = e.Venue,
                Kind = kind,
                Mode = CoreJson.ModeName(e.Mode),
                Boss = e.Boss,
                Reward = ProgressionService.ToReward(reward),
            };
            foreach (var r in e.Rounds)
                ev.Rounds.Add(new CareerRound { Name = r.Name, OpponentId = r.Opponent, Strength = r.Strength, Boards = Math.Max(1, r.Boards), BeatBefore = r.BeatBefore });
            _events[e.Id] = ev;
            return ev;
        }

        /// <summary>
        /// story.json has a "rival.{tier}" beat for meeting the rival in each tier
        /// (docs/design/career.md), but career.json names only the Street's, as that
        /// match's beat_before. The others go before the tier's first round against
        /// the rival, the same way, so the screen that shows a round's beat_before
        /// shows them too.
        /// </summary>
        void PlaceRivalBeats()
        {
            var named = new HashSet<string>(_table.Tiers
                .SelectMany(t => t.Events.Concat(t.Championship == null ? Enumerable.Empty<CareerTable.Event>() : new[] { t.Championship }))
                .SelectMany(e => e.Rounds)
                .Select(r => r.BeatBefore)
                .Where(b => b != null), StringComparer.Ordinal);
            foreach (var tier in _tiers)
            {
                string beat = RivalBeatPrefix + tier.Id;
                if (named.Contains(beat) || !_story.ContainsKey(beat)) continue;
                var round = tier.Events.Concat(tier.Championship == null ? Enumerable.Empty<CareerEvent>() : new[] { tier.Championship })
                    .SelectMany(e => e.Rounds)
                    .FirstOrDefault(r => r.OpponentId == RivalId && r.BeatBefore == null);
                if (round != null) round.BeatBefore = beat;
            }
        }

        const string RivalId = "rival";
        const string RivalBeatPrefix = "rival.";

        void OnProgressChanged()
        {
            if (_disposed) return;
            Recompute();
            Changed?.Invoke();
        }

        void Recompute()
        {
            var p = Won();
            foreach (var tier in _tiers)
            {
                tier.Unlocked = _table.IsTierUnlocked(tier.Id, p);
                tier.Completed = _table.IsTierCompleted(tier.Id, p);
                tier.TitlesWon = _table.Titles(tier.Id, p);
                foreach (var e in tier.Events.Concat(tier.Championship == null ? Enumerable.Empty<CareerEvent>() : new[] { tier.Championship }))
                {
                    e.Unlocked = _table.IsUnlocked(e.Id, p);
                    e.Won = p.Won.Contains(e.Id);
                    e.NextRound = _store.Runs.TryGetValue(e.Id, out var run) && run.Round > 0 && run.Round < e.Rounds.Count ? run.Round : 0;
                }
            }

            var view = _progress.View;
            _trophies.Clear();
            foreach (var t in view.Trophies)
            {
                var e = _table.FindEvent(t.EventId);
                _trophies.Add(new Trophy
                {
                    EventId = t.EventId,
                    Name = e?.Name ?? t.EventId,
                    TierId = e?.Tier,
                    Championship = e != null && e.Kind == CareerTable.EventKind.Championship,
                    WonAtUtc = t.WonAtUtc,
                });
            }

            int rating = view.Rating;
            var division = (view.Division != null ? _rules.DivisionById(view.Division) : null) ?? _rules.DivisionFor(rating);
            int index = _rules.Divisions.ToList().FindIndex(d => d.Id == division.Id);
            _ranked = new RankedInfo
            {
                Rating = rating,
                Division = division.Id,
                DivisionName = division.Name,
                NextDivisionAt = index >= 0 && index + 1 < _rules.Divisions.Count ? (int)_rules.Divisions[index + 1].From : 0,
                Provisional = view.Provisional,
            };

            foreach (var badge in _badges)
            {
                var def = _rules.BadgeById(badge.Id);
                long progress = BadgeProgress(def, p, view, division);
                badge.Progress = (int)Math.Max(0, Math.Min(badge.Target, progress));
                badge.Earned = view.Badges.ContainsKey(badge.Id) || badge.Progress >= badge.Target;
                if (view.Badges.ContainsKey(badge.Id)) badge.Progress = badge.Target;
            }
        }

        /// <summary>How far a badge is along, from the counters and the career, on the badge's own scale.</summary>
        long BadgeProgress(ProgressionTable.Badge b, CareerProgress p, ProgressSnapshot view, ProgressionTable.Division division)
        {
            if (b.TargetDivision != null)
            {
                var target = _rules.DivisionById(b.TargetDivision);
                // A division badge waits for that division; placement games do not count yet.
                return target != null && !view.Provisional && division.From >= target.From ? 1 : 0;
            }
            const string champion = "career.champion.";
            if (b.Event.StartsWith(champion, StringComparison.Ordinal))
            {
                var tier = _table.FindTier(b.Event.Substring(champion.Length));
                return tier?.Championship != null && p.Won.Contains(tier.Championship.Id) ? 1 : 0;
            }
            switch (b.Event)
            {
                case "career.street":
                    return _table.Tiers.Any(t => t.PromoteOn != null && p.Won.Contains(t.PromoteOn)) ? 1 : 0;
                case "career.titles":
                    return _table.TotalTitles(p);
                case "online.games":
                    return view.Counter("online_games");
                case "online.wins":
                    return view.Counter("online_wins");
                case "online.streak":
                    return view.Counter("online_streak");
                case "queens":
                    return view.Counter("queens");
                case "multi_pot":
                    // A strike that pots two counts as the whole target.
                    return view.Counter("multi_pots") > 0 ? b.TargetCount : 0;
                case "cushion_pots":
                    return view.Counter("cushion_pots");
                case "clean_sweep":
                    return view.Counter("clean_sweeps");
                case "journey.perfect_chapter":
                    return _progress.Chapters.Any(c => c.Stages.Count > 0 && c.Stages.All(s => s.Stars >= 3)) ? 1 : 0;
                case "level":
                    return _progress.Level?.Level ?? 1;
                default:
                    return 0;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _progress.Changed -= OnProgressChanged;
        }
    }
}
