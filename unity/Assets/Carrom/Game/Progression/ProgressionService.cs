// IProgression for the real game: the server's Progress is the truth, and the
// phone shows it plus whatever it has played since and not yet had confirmed.
//
// Offline, a finished game, a won Journey stage or a career win is queued
// (with its local_id) and projected on top of the last snapshot with the same
// tables the server uses (ProgressionTable, CareerTable): XP and level,
// missions, stars. Online, the queue is sent in order, each answer's Progress
// replaces the snapshot, and the server's grants are what Granted raises. A
// projection never pays coins or raises a grant, so nothing shown offline can
// be taken back except provisional XP and stars the server then refuses.
//
// Claims (daily, chest, missions, checkpoints) need the server and fail with
// a friendly line offline. Everything runs on the main thread; server work is
// serialised through one job queue so answers are adopted in the order asked.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Progression
{
    public sealed class ProgressionService : IProgression, IDisposable
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public ProgressionTable Table { get; }
        public CareerTable CareerTable { get; }
        public JourneyData Journey { get; }

        readonly ProgressApi _api;
        readonly ProgressStore _store;
        readonly Func<DateTime> _now;

        ProgressSnapshot _view;
        LevelInfo _level;
        readonly List<ChapterInfo> _chapters = new List<ChapterInfo>();
        readonly List<Mission> _missions = new List<Mission>();
        readonly PlayerStats _stats = new PlayerStats();

        readonly Queue<Func<Awaitable>> _jobs = new Queue<Func<Awaitable>>();
        bool _pumping;
        bool _flushQueued;
        bool _refreshQueued;
        bool _disposed;

        public event Action Changed;
        public event Action<Grant> Granted;

        /// <param name="dataDirectory">Where the snapshot and the queue are kept (Application.persistentDataPath).</param>
        /// <param name="now">The clock, UTC; tests pass their own.</param>
        public ProgressionService(GameData data, ProgressApi api, string dataDirectory, Func<DateTime> now = null)
        {
            Table = data.Progression;
            CareerTable = data.Career;
            Journey = data.Journey;
            _api = api;
            _now = now ?? (() => DateTime.UtcNow);
            _store = new ProgressStore(dataDirectory);
            BuildChapters();
            Recompute();
        }

        // ---- what screens read -------------------------------------------------------------------

        public LevelInfo Level => _level;
        public IReadOnlyList<ChapterInfo> Chapters => _chapters;
        public IReadOnlyList<Mission> Missions => _missions;
        public PlayerStats Stats => _stats;

        /// <summary>Built on every read: whether a claim is open depends on the clock.</summary>
        public DailyCalendar Daily
        {
            get
            {
                var now = _now();
                var days = Table.Daily;
                var s = _view;
                return new DailyCalendar
                {
                    Days = days.Select(ToReward).ToList(),
                    NextDay = (int)(((s.DailyClaims % days.Count) + days.Count) % days.Count),
                    // Before the first answer nothing is known, and day 1 is what a new player gets.
                    ClaimableNow = !s.FromServer || s.DailyClaimable || (s.DailyNextAt != default && now >= s.DailyNextAt),
                    NextAtUtc = s.DailyNextAt,
                    TotalClaimed = (int)Math.Min(s.DailyClaims, int.MaxValue),
                };
            }
        }

        /// <summary>Built on every read: a chest banks while the phone is offline too.</summary>
        public FreeChest Chest
        {
            get
            {
                var now = _now();
                var s = _view;
                int banked = s.ChestBanked, max = s.ChestMax;
                var next = s.ChestNextAt;
                int hours = Math.Max(1, Table.FreeChest.CooldownHours);
                while (banked < max && next != default && now >= next)
                {
                    banked++;
                    next = next.AddHours(hours);
                }
                return new FreeChest { Banked = banked, MaxBanked = max, NextAtUtc = next, Contents = ToReward(Table.FreeChest.Contents) };
            }
        }

        /// <summary>The snapshot with every unconfirmed report projected on top: what the phone shows.</summary>
        public ProgressSnapshot View => _view;

        /// <summary>Reports the server has not yet confirmed.</summary>
        public IReadOnlyList<QueuedReport> Pending => _store.Queue;

        /// <summary>The server has answered at least once on this install.</summary>
        public bool HasServerSnapshot => _store.ServerProgress != null;

        /// <summary>The last flush or refresh stopped for want of a connection or a session.</summary>
        public bool Offline { get; private set; }

        public long Today => DayOf(_now());

        public static long DayOf(DateTime utc) => (long)Math.Floor((utc - Epoch).TotalDays);

        // ---- reports -----------------------------------------------------------------------------

        public void ReportGame(GameReport report)
        {
            if (report == null || _disposed) return;
            // Online games settle on the server, which sends its grants with game_over.
            if (report.Kind != "computer" && report.Kind != "pass_and_play") return;
            var item = NewItem(ReportType.Game);
            item.Game = new GameReportBody
            {
                LocalId = item.LocalId,
                Kind = report.Kind,
                Won = report.Won,
                Pieces = report.PiecesPocketed,
                Queens = report.QueensCovered,
                Shots = report.ShotsTaken,
                ComputerLevel = report.Kind == "computer" ? report.ComputerLevel : 0,
            };
            Enqueue(item);
        }

        public void ReportStage(StageResult result)
        {
            if (result == null || _disposed) return;
            var stage = Journey.Stage(result.StageId);
            if (stage == null)
            {
                Debug.LogWarning($"[progress] no Journey stage {result.StageId}; not reported");
                return;
            }
            // The server replays these exact strikes; replaying them here first means
            // the stars shown are the stars it will find, whatever the caller claimed.
            int stars;
            try
            {
                var replay = Challenge.Replay(stage, result.Shots);
                stars = replay.Status.Phase == ChallengePhase.Won ? replay.Status.Stars : 0;
            }
            catch (ShotRejectedException e)
            {
                Debug.LogWarning($"[progress] stage {stage.Id}: a strike does not replay ({e.Message}); not reported");
                return;
            }
            if (stars == 0)
            {
                Debug.LogWarning($"[progress] stage {stage.Id}: the strikes do not win it; not reported");
                return;
            }
            if (stars != result.Stars)
                Debug.LogWarning($"[progress] stage {stage.Id}: reported {result.Stars} stars, the replay earns {stars}");
            var item = NewItem(ReportType.Stage);
            item.StageId = stage.Id;
            item.Shots = new List<ShotInput>(result.Shots);
            item.Stars = stars;
            Enqueue(item);
        }

        /// <summary>A Street match, a whole tournament or a championship was won: queue career/result.</summary>
        public void ReportCareerWin(string eventId)
        {
            if (eventId == null || _disposed) return;
            var item = NewItem(ReportType.Career);
            item.EventId = eventId;
            Enqueue(item);
        }

        QueuedReport NewItem(ReportType type)
        {
            var now = _now();
            return new QueuedReport { Type = type, LocalId = ProgressStore.NewLocalId(), Day = DayOf(now), AtUtc = now };
        }

        void Enqueue(QueuedReport item)
        {
            _store.Queue.Add(item);
            _store.Save();
            Recompute();
            Changed?.Invoke();
            ScheduleFlush();
        }

        // ---- the server ---------------------------------------------------------------------------

        public void Refresh()
        {
            if (_refreshQueued || _disposed) return;
            _refreshQueued = true;
            Schedule(async () =>
            {
                _refreshQueued = false;
                if (await FlushQueue())
                {
                    try
                    {
                        Adopt(await _api.Progress());
                        Offline = false;
                    }
                    catch (ApiException e)
                    {
                        Offline = Retryable(e);
                        if (!e.IsNetwork && !e.IsUnauthorized) Debug.LogWarning($"[progress] GET /progress failed: {e}");
                    }
                    catch (Exception e)
                    {
                        Offline = true;
                        Debug.LogWarning($"[progress] GET /progress failed: {e.Message}");
                    }
                }
                // Even offline: a new UTC day brings new missions.
                Recompute();
                Changed?.Invoke();
            });
        }

        void ScheduleFlush()
        {
            if (_flushQueued) return;
            _flushQueued = true;
            Schedule(async () =>
            {
                _flushQueued = false;
                await FlushQueue();
            });
        }

        void Schedule(Func<Awaitable> job)
        {
            _jobs.Enqueue(job);
            if (!_pumping) _ = Pump();
        }

        async Awaitable Pump()
        {
            _pumping = true;
            try
            {
                while (_jobs.Count > 0 && !_disposed)
                {
                    var job = _jobs.Dequeue();
                    try
                    {
                        await job();
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                    }
                }
            }
            finally
            {
                _pumping = false;
            }
        }

        /// <summary>
        /// Sends the queue in order. A connection or session failure stops it with
        /// everything kept (and returns false); a refusal (4xx) drops that report,
        /// which the server will never accept, and moves on.
        /// </summary>
        async Awaitable<bool> FlushQueue()
        {
            bool adoptedEach = true;
            while (_store.Queue.Count > 0 && !_disposed)
            {
                var item = _store.Queue[0];
                ProgressAnswer answer;
                try
                {
                    answer = await Send(item);
                }
                catch (ApiException e) when (Retryable(e))
                {
                    Offline = true;
                    return false;
                }
                catch (Exception e) when (!(e is ApiException))
                {
                    // Not an answer at all (a request torn down mid-flight): keep the report for the next try.
                    Debug.LogWarning($"[progress] sending {item.Type} {item.LocalId} failed: {e.Message}");
                    Offline = true;
                    return false;
                }
                catch (ApiException e)
                {
                    Debug.LogWarning($"[progress] the server refused {item.Type} {item.LocalId} ({e.Code}: {e.Message}); dropping it");
                    _store.Queue.Remove(item);
                    _store.Save();
                    Recompute();
                    Changed?.Invoke();
                    continue;
                }
                Offline = false;
                _store.Queue.Remove(item);
                if (answer.Progress != null)
                {
                    Adopt(answer.Progress);
                }
                else
                {
                    adoptedEach = false;
                    _store.Save();
                    Recompute();
                }
                RaiseGrants(answer.Grants);
                Changed?.Invoke();
            }
            // An answer without a snapshot left its report's effect out of the view.
            if (!adoptedEach && !_disposed) Refresh();
            return true;
        }

        Awaitable<ProgressAnswer> Send(QueuedReport item) => item.Type switch
        {
            ReportType.Game => _api.ReportGame(item.Game),
            ReportType.Career => _api.CareerResult(item.LocalId, item.EventId),
            _ => _api.VerifyStage(item.StageId, item.Shots),
        };

        /// <summary>Worth trying again later: no connection, no session, an outdated build, or the server's own trouble.</summary>
        static bool Retryable(ApiException e) =>
            e.IsNetwork || e.Status == 401 || e.Status == 403 || e.Status == 408 || e.Status == 426 || e.Status == 429 || e.Status >= 500
            || e.Code == ErrorCodes.SignedOut || e.Code == ErrorCodes.Maintenance || e.Code == ErrorCodes.FeatureDisabled;

        /// <summary>Takes the server's snapshot as the truth (and saves it); the view is recomputed from it.</summary>
        void Adopt(JObject progress)
        {
            if (progress == null) return;
            _store.ServerProgress = (JObject)progress.DeepClone();
            _store.SyncedAtUtc = _now();
            _store.Save();
            Recompute();
        }

        /// <summary>Raises the server's grants, one by one; a listener that throws does not stop the rest.</summary>
        void RaiseGrants(IReadOnlyList<WireGrant> wire, IReadOnlyList<Grant> converted = null)
        {
            for (int i = 0; i < wire.Count; i++)
            {
                try
                {
                    Granted?.Invoke(converted != null ? converted[i] : ToGrant(wire[i]));
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        // ---- claims -------------------------------------------------------------------------------

        public void ClaimDaily(Action<Grant> done, Action<string> failed) =>
            Claim("daily", () => _api.ClaimDaily(), done, failed);

        public void OpenFreeChest(Action<Grant> done, Action<string> failed) =>
            Claim("free_chest", () => _api.OpenFreeChest(), done, failed);

        public void ClaimMission(string missionId, Action<Grant> done, Action<string> failed) =>
            Claim("mission", () => _api.ClaimMission(missionId), done, failed);

        public void ClaimCheckpoint(string stageId, Action<Grant> done, Action<string> failed) =>
            Claim("checkpoint", () => _api.ClaimCheckpoint(stageId), done, failed);

        void Claim(string source, Func<Awaitable<ProgressAnswer>> call, Action<Grant> done, Action<string> failed)
        {
            if (_disposed) return;
            Schedule(async () =>
            {
                // Reports first: a mission finished offline is complete only once the server has the game.
                await FlushQueue();
                ProgressAnswer answer;
                try
                {
                    answer = await call();
                }
                catch (Exception e)
                {
                    var api = e as ApiException;
                    if (api != null && Retryable(api)) Offline = true;
                    if (api == null) Debug.LogException(e);
                    failed?.Invoke(api != null ? ClaimError(source, api) : "Something went wrong. Try again.");
                    return;
                }
                Offline = false;
                Adopt(answer.Progress);
                var grants = answer.Grants.Select(ToGrant).ToList();
                RaiseGrants(answer.Grants, grants);
                Changed?.Invoke();
                done?.Invoke(grants.FirstOrDefault(g => g.Source == source) ?? grants.FirstOrDefault()
                             ?? new Grant { Source = source, Title = "Claimed" });
            });
        }

        /// <summary>A refused or impossible claim, in words a player can act on.</summary>
        public static string ClaimError(string source, ApiException e)
        {
            if (e.IsNetwork) return "You're offline. Rewards are claimed online, so try again when you're connected.";
            if (e.IsUnauthorized || e.Code == ErrorCodes.SignedOut)
                return "Rewards are kept on your account. Open Online play once to sign in, then claim.";
            return e.Code switch
            {
                ErrorCodes.AlreadyClaimed => source == "daily" ? Friendly.Error(e.Code) : "Already claimed.",
                "nothing_banked" => "No chest is ready yet.",
                "not_complete" => "Finish the mission first.",
                "no_such_mission" => "That mission has ended. Today's missions are up.",
                "not_cleared" => "Clear the stage first.",
                "not_a_checkpoint" => "That stage has no checkpoint reward.",
                _ => Friendly.Error(e),
            };
        }

        // ---- online games ---------------------------------------------------------------------------

        /// <summary>
        /// An online game's game_over: raises its grants and shows the new rating at
        /// once, then fetches the server's snapshot, which already counts the game.
        /// </summary>
        public void OnGameOver(ServerMsg.GameOver g)
        {
            if (g == null || _disposed) return;
            var progress = _store.ServerProgress;
            if (progress != null)
            {
                if (g.Rating != null)
                {
                    var ranked = progress["ranked"] as JObject ?? new JObject();
                    ranked["rating"] = g.Rating.After;
                    if (g.Rating.Division != null) ranked["division"] = g.Rating.Division;
                    ranked["games"] = ((int?)ranked["games"] ?? 0) + 1;
                    ranked["provisional"] = ((int?)ranked["games"] ?? 0) < Table.PlacementGames;
                    progress["ranked"] = ranked;
                }
                long xp = g.Grants?.Sum(x => Math.Max(0, x.Xp)) ?? 0;
                if (xp > 0)
                {
                    long total = ((long?)progress["level"]?["xp_total"] ?? 0) + xp;
                    // The level fields no longer describe the total; the table recomputes them until the refresh lands.
                    progress["level"] = new JObject { ["xp_total"] = total };
                }
                _store.Save();
                Recompute();
            }
            RaiseGrants(g.Grants ?? new List<WireGrant>());
            Changed?.Invoke();
            Refresh();
        }

        // ---- the view ---------------------------------------------------------------------------------

        void BuildChapters()
        {
            foreach (var c in Journey.Chapters)
            {
                var chapter = new ChapterInfo { Number = c.Number, Name = c.Name, Board = c.Board };
                foreach (var s in c.Stages)
                {
                    var checkpoint = s.IsCheckpoint ? Table.CheckpointReward(s.Number) : null;
                    Reward checkpointReward = null;
                    if (checkpoint != null)
                    {
                        checkpointReward = ToReward(checkpoint.Reward);
                        if (checkpoint.ChapterBoard && !string.IsNullOrEmpty(c.Board) && !checkpointReward.Items.Contains(c.Board))
                            checkpointReward.Items.Add(c.Board);
                    }
                    chapter.Stages.Add(new StageInfo
                    {
                        Id = s.Id,
                        Chapter = c.Number,
                        Number = s.Number,
                        Name = s.Name,
                        Goal = s.Brief,
                        Shots = s.Shots,
                        Par = s.Par,
                        IsCheckpoint = checkpoint != null,
                        CheckpointReward = checkpointReward,
                    });
                }
                _chapters.Add(chapter);
            }
        }

        /// <summary>The server's snapshot with every queued report applied in order, as the server will apply them.</summary>
        ProgressSnapshot Project()
        {
            var v = ProgressSnapshot.From(_store.ServerProgress, Table);
            long today = Today;
            long snapshotDay = v.MissionDay;
            if (v.MissionDay != today)
            {
                v.MissionDay = today;
                v.Missions = Table.MissionsForDay(today)
                    .Select(m => new MissionState { Id = m.Id, Progress = 0, Target = m.Target, Claimed = false })
                    .ToList();
            }

            // The day's computer XP so far, for the daily cap: the snapshot knows its own day's.
            var computerXp = new Dictionary<long, long>();
            if (snapshotDay >= 0) computerXp[snapshotDay] = v.Counter("computer_xp_today");
            var career = new CareerProgress(v.CareerWon);

            foreach (var item in _store.Queue)
            {
                switch (item.Type)
                {
                    case ReportType.Game:
                    {
                        var g = item.Game;
                        bool computer = g.Kind == "computer";
                        int pieces = GameReportBody.Clamp(g.Pieces, GameReportBody.MaxPieces);
                        int queens = GameReportBody.Clamp(g.Queens, GameReportBody.MaxQueens);
                        computerXp.TryGetValue(item.Day, out long already);
                        long xp = Table.GameXpFor(new ProgressionTable.GameXpInput
                        {
                            Kind = computer ? ProgressionTable.GameKind.Computer : ProgressionTable.GameKind.PassAndPlay,
                            Won = g.Won,
                            OwnPieces = pieces,
                            Queens = queens,
                            Shots = GameReportBody.Clamp(g.Shots, GameReportBody.MaxShots),
                            ComputerXpToday = already,
                        }).Total;
                        if (computer) computerXp[item.Day] = already + xp;
                        v.AddXp(xp);
                        v.AddCounter("games", 1);
                        v.AddCounter("wins", g.Won ? 1 : 0);
                        v.AddCounter("pieces", pieces);
                        v.AddCounter("queens", queens);
                        if (item.Day == v.MissionDay)
                        {
                            AdvanceMissions(v, "games", 1);
                            AdvanceMissions(v, "wins", g.Won ? 1 : 0);
                            AdvanceMissions(v, "pieces", pieces);
                            AdvanceMissions(v, "queens", queens);
                        }
                        break;
                    }
                    case ReportType.Stage:
                    {
                        v.Stars.TryGetValue(item.StageId, out int had);
                        if (item.Stars <= had) break;
                        for (int star = had + 1; star <= item.Stars; star++) v.AddXp(Table.StageStarReward(star).Xp);
                        v.Stars[item.StageId] = item.Stars;
                        if (item.Day == v.MissionDay) AdvanceMissions(v, "stars", item.Stars - had);
                        break;
                    }
                    case ReportType.Career:
                    {
                        // Exactly the server's rule: locked or already won grants nothing.
                        var reward = CareerTable.RecordWin(item.EventId, career);
                        if (reward == null) break;
                        v.CareerWon.Add(item.EventId);
                        v.AddXp(reward.Xp);
                        var e = CareerTable.FindEvent(item.EventId);
                        if (e != null && e.Kind != CareerTable.EventKind.Match && !v.Trophies.Any(t => t.EventId == e.Id))
                            v.Trophies.Add(new TrophyRecord { EventId = e.Id, WonAtUtc = item.AtUtc });
                        break;
                    }
                }
            }
            return v;
        }

        void AdvanceMissions(ProgressSnapshot v, string metric, int by)
        {
            if (by <= 0) return;
            foreach (var m in v.Missions)
            {
                var def = Table.Mission(m.Id);
                if (def != null && def.Metric == metric && !m.Claimed) m.Progress = Math.Min(m.Target, m.Progress + by);
            }
        }

        void Recompute()
        {
            var v = Project();
            _view = v;

            if (v.LevelFromServer)
            {
                _level = new LevelInfo
                {
                    Level = v.Level,
                    XpIntoLevel = v.XpIntoLevel,
                    XpForNext = v.XpForNext,
                    Rank = v.Rank ?? Table.RankFor(v.Level).Name,
                };
            }
            else
            {
                var l = Table.LevelForTotalXp(v.XpTotal);
                _level = new LevelInfo { Level = l.Level, XpIntoLevel = l.XpIntoLevel, XpForNext = l.XpForNext, Rank = Table.RankFor(l.Level).Name };
            }

            bool previousCleared = true;
            foreach (var chapter in _chapters)
            {
                // A chapter opens when the one before has its last stage cleared.
                chapter.Unlocked = chapter.Number == 1 || previousCleared;
                bool before = true;
                int earned = 0;
                foreach (var s in chapter.Stages)
                {
                    v.Stars.TryGetValue(s.Id, out int stars);
                    s.Stars = Math.Max(0, Math.Min(3, stars));
                    s.Status = s.Stars > 0 ? StageStatus.Cleared : chapter.Unlocked && before ? StageStatus.Open : StageStatus.Locked;
                    s.CheckpointClaimed = s.IsCheckpoint && v.Checkpoints.Contains(s.Id);
                    before = s.Stars > 0;
                    earned += s.Stars;
                }
                chapter.StarsEarned = earned;
                previousCleared = chapter.Stages.Count > 0 && chapter.Stages[chapter.Stages.Count - 1].Stars > 0;
            }

            _missions.Clear();
            foreach (var m in v.Missions)
            {
                var def = Table.Mission(m.Id);
                _missions.Add(new Mission
                {
                    Id = m.Id,
                    Text = def?.Text ?? m.Id,
                    Progress = Math.Min(m.Progress, m.Target),
                    Target = m.Target,
                    Reward = def == null ? new Reward() : ToReward(Table.MissionReward(m.Id)),
                    Claimed = m.Claimed,
                });
            }

            _stats.Games = (int)v.Counter("games");
            _stats.Wins = (int)v.Counter("wins");
            _stats.PiecesPocketed = (int)v.Counter("pieces");
            _stats.QueensCovered = (int)v.Counter("queens");
            _stats.BestStreak = (int)v.Counter("best_streak");
            _stats.JourneyStars = _chapters.Sum(c => c.StarsEarned);
        }

        // ---- conversions ------------------------------------------------------------------------------

        public static Reward ToReward(ProgressionTable.Reward r)
        {
            if (r == null) return new Reward();
            return new Reward { Coins = r.Coins, RoomCards = r.RoomCards, Xp = r.Xp, Items = new List<string>(r.Items) };
        }

        public static Grant ToGrant(WireGrant g) => new Grant
        {
            Source = g.Source,
            Title = g.Title,
            Reward = new Reward { Coins = g.Coins, RoomCards = g.RoomCards, Xp = g.Xp, Items = new List<string>(g.Items ?? new List<string>()) },
        };

        public void Dispose()
        {
            _disposed = true;
            _jobs.Clear();
        }
    }
}
