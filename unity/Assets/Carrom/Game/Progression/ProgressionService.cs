// IProgression for the real game: the server's Progress is the truth, and the
// phone shows it plus whatever it has played since and not yet had confirmed.
//
// Offline, a finished game, a won Journey stage or a career win is queued
// (with its local_id) and projected on top of the last snapshot with the same
// tables the server uses (ProgressionTable, CareerTable): XP and level,
// missions, stars. A report carries no date, so the server applies its
// missions and computer cap on the day it arrives; the projection counts every
// queued report against today for the same reason. Online, the queue is sent
// in order, each answer's Progress replaces the snapshot, and the server's
// grants are what Granted raises. A projection never pays coins or raises a
// grant, so nothing shown offline can be taken back except provisional XP and
// stars the server then refuses.
//
// A report leaves the queue only when the server takes it (an answer with its
// Progress) or refuses it with one of the contract's refusals. Anything else,
// from a lost connection to a route an older server lacks, keeps the whole
// queue in order for the next try: a report dropped by mistake is play the
// player has lost for good.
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

        /// <summary>Faults on the phone itself (not an answer) before a report is set aside, so one cannot stall the rest for ever.</summary>
        public const int MaxFaults = 3;

        public event Action Changed;
        public event Action<Grant> Granted;
        /// <summary>Something the player should hear that no screen asked for (a Journey win that could not be kept).</summary>
        public event Action<string> Told;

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
                CushionPots = report.CushionPots,
                MultiPots = report.MultiPots,
                CleanSweep = report.CleanSweep,
                Fouled = report.Fouled,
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
            // Played, and replayed above, on this app's core: the claim keeps that version
            // through any update, so the server replays it on the same core.
            item.Rules = RulesVersions.Mine;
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
            RaiseChanged();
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
                        var snapshot = await _api.Progress();
                        Adopt(snapshot);
                        Offline = false;
                        // Only the first GET after an account is made carries grants: its welcome.
                        if (snapshot["grants"] is JArray welcome)
                        {
                            var grants = new List<WireGrant>();
                            foreach (var t in welcome)
                            {
                                var g = ProgressAnswer.GrantFrom(t);
                                if (g != null) grants.Add(g);
                            }
                            RaiseGrants(grants);
                        }
                    }
                    catch (ApiException e)
                    {
                        Offline = Transient(e);
                        if (!e.IsNetwork && !e.IsUnauthorized) Debug.LogWarning($"[progress] GET /progress failed: {e}");
                    }
                    catch (Exception e)
                    {
                        // Not the server's answer: a bug on this side, shown to the player as offline.
                        Offline = true;
                        Debug.LogWarning($"[progress] GET /progress failed: {e.Message}");
                        Crash.Report(e, "progress.refresh");
                    }
                }
                // Even offline: a new UTC day brings new missions.
                Recompute();
                RaiseChanged();
            });
        }

        /// <summary>
        /// A session was made or refreshed. The service's own requests refresh the
        /// token too, mid-request, and that request then goes on with the new one:
        /// so a sign-in while work is under way asks for nothing more, and one at
        /// rest syncs only when something is waiting (a queue, a failed try, no
        /// snapshot yet).
        /// </summary>
        public void OnSignedIn()
        {
            if (_disposed || _pumping) return;
            if (Offline || _store.Queue.Count > 0 || !HasServerSnapshot) Refresh();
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
            if (!_pumping) Pump().Forget("progress.pump");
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
        /// Sends the queue in order, adopting each answer's snapshot. Only the
        /// contract's refusals drop a report; any other failure stops here with the
        /// queue kept, in order, and returns false. A Journey claim the server
        /// cannot replay yet (its rules version is not one the server plays) is
        /// passed over and kept: the server would refuse it as not_won and the
        /// stars would be lost, and the reports after it are not held up for it.
        /// </summary>
        async Awaitable<bool> FlushQueue()
        {
            int next = 0;
            while (next < _store.Queue.Count && !_disposed)
            {
                var item = _store.Queue[next];
                if (Held(item, AppConfig.Current))
                {
                    next++;
                    continue;
                }
                ProgressAnswer answer;
                try
                {
                    answer = await Send(item);
                }
                catch (ApiException e) when (Refused(item, e))
                {
                    Debug.LogWarning($"[progress] the server refused {item.Type} {item.LocalId} ({e.Status} {e.Code}: {e.Message}); dropping it");
                    _store.Queue.Remove(item);
                    _store.Save();
                    Recompute();
                    RaiseChanged();
                    if (RulesVersions.FromError(e) != null) Tell(RulesVersions.ClaimDropped(item.StageId));
                    continue;
                }
                catch (ApiException e) when (RulesVersions.FromError(e) is RulesRefusal behind)
                {
                    // The server is behind the claim's version (deployed out of order): it will
                    // play it once it catches up.
                    Debug.LogWarning($"[progress] the server does not play {item.Type} {item.LocalId}'s rules yet ({behind}); keeping it");
                    Offline = false;
                    next++;
                    continue;
                }
                catch (ApiException e)
                {
                    Offline = Transient(e);
                    if (!Offline)
                        Debug.LogWarning($"[progress] the server could not take {item.Type} {item.LocalId} ({e.Status} {e.Code}: {e.Message}); keeping it for the next try");
                    return false;
                }
                catch (OperationCanceledException)
                {
                    // The request was torn down (the app is closing): nothing was answered.
                    Offline = true;
                    return false;
                }
                catch (Exception e)
                {
                    // A fault on the phone, not an answer. It may well happen every time, so it
                    // is counted, and a report that keeps faulting is set aside for the rest.
                    Debug.LogException(e);
                    Offline = false;
                    item.Faults++;
                    if (item.Faults >= MaxFaults)
                    {
                        Debug.LogError($"[progress] {item.Type} {item.LocalId} failed {item.Faults} times on the phone; setting it aside");
                        _store.Queue.Remove(item);
                        _store.Save();
                        Recompute();
                        RaiseChanged();
                        continue;
                    }
                    _store.Save();
                    return false;
                }

                Offline = false;
                if (answer.Progress == null)
                {
                    // Every answer the contract describes carries the new Progress. Without it there
                    // is nothing to replace the projection with, so the report stays and goes again;
                    // its local_id keeps the server from counting it twice.
                    Debug.LogWarning($"[progress] the answer to {item.Type} {item.LocalId} has no progress; keeping it for the next try");
                    return false;
                }
                _store.Queue.Remove(item);
                Adopt(answer.Progress);
                RaiseGrants(answer.Grants);
                RaiseChanged();
            }
            return !_disposed;
        }

        Awaitable<ProgressAnswer> Send(QueuedReport item) => item.Type switch
        {
            ReportType.Game => _api.ReportGame(item.Game),
            ReportType.Career => _api.CareerResult(item.LocalId, item.EventId),
            _ => _api.VerifyStage(item.StageId, item.Shots, item.Rules),
        };

        /// <summary>
        /// A Journey claim whose rules version the server does not list. A server from before
        /// versions lists none and plays only 1, so it would replay a later version's win on
        /// the wrong physics and refuse it (docs/api.md, What the app does with the version).
        /// </summary>
        public static bool Held(QueuedReport item, AppConfig served) =>
            item.Type == ReportType.Stage && !served.PlaysRules(item.Rules);

        /// <summary>
        /// The server's config was replaced: claims held for a version it did not list may
        /// go now. Main thread (AppConfig.Changed).
        /// </summary>
        public void OnServerConfig()
        {
            if (_disposed || _store.Queue.Count == 0) return;
            if (_store.Queue.Any(q => q.Type == ReportType.Stage && AppConfig.Current.PlaysRules(q.Rules))) ScheduleFlush();
        }

        void Tell(string text)
        {
            try
            {
                Told?.Invoke(text);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>No connection or session, an outdated build, or the server's own trouble: worth trying again later.</summary>
        static bool Transient(ApiException e) =>
            e.IsNetwork || e.Status == 401 || e.Status == 403 || e.Status == 408 || e.Status == 426 || e.Status == 429 || e.Status >= 500
            || e.Code == ErrorCodes.SignedOut || e.Code == ErrorCodes.Maintenance || e.Code == ErrorCodes.FeatureDisabled;

        /// <summary>
        /// The refusals docs/api.md gives for the report, which the server will give
        /// every time: 409 locked (career), 404 no_such_stage, 422 not_won or
        /// bad_shot, and 409 rules_mismatch for a version older than any the server
        /// plays (Journey), or a 400 with the server's own error body. A bare
        /// status (http_404 from a route this server does not have yet, a proxy's
        /// page) or a code the contract does not name is not a refusal.
        /// </summary>
        public static bool Refused(QueuedReport item, ApiException e)
        {
            if (Transient(e)) return false;
            if (e.Status == 400 && FromServer(e)) return true;
            switch (item.Type)
            {
                case ReportType.Career:
                    return e.Status == 409 && e.Code == "locked";
                case ReportType.Stage:
                    // A claim played on a version the server has stopped playing can never be
                    // replayed; one the server has not reached yet is only waiting.
                    return (e.Status == 404 && e.Code == "no_such_stage")
                           || (e.Status == 422 && (e.Code == "not_won" || e.Code == "bad_shot"))
                           || (e.Status == 409 && RulesVersions.FromError(e) is RulesRefusal r && r.AppBehind);
                default:
                    return false;
            }
        }

        /// <summary>The error came in the server's own {error, message} body, not as a bare status.</summary>
        static bool FromServer(ApiException e) =>
            !string.IsNullOrEmpty(e.Code) && e.Code != ErrorCodes.Unknown && e.Code != "bad_response"
            && !e.Code.StartsWith("http_", StringComparison.Ordinal);

        /// <summary>Takes the server's snapshot as the truth (and saves it); the view is recomputed from it.</summary>
        void Adopt(JObject progress)
        {
            if (progress == null) return;
            _store.ServerProgress = (JObject)progress.DeepClone();
            _store.SyncedAtUtc = _now();
            _store.Save();
            Recompute();
        }

        /// <summary>A screen that throws while redrawing must not stop the queue it was told about.</summary>
        void RaiseChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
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
                    if (api != null && Transient(api)) Offline = true;
                    if (api == null) Debug.LogException(e);
                    failed?.Invoke(api != null ? ClaimError(source, api) : "Something went wrong. Try again.");
                    return;
                }
                Offline = false;
                Adopt(answer.Progress);
                var grants = answer.Grants.Select(ToGrant).ToList();
                RaiseGrants(answer.Grants, grants);
                RaiseChanged();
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
                    int games = (Lenient.Int(ranked["games"]) ?? 0) + 1;
                    ranked["rating"] = g.Rating.After;
                    if (g.Rating.Division != null) ranked["division"] = g.Rating.Division;
                    ranked["games"] = games;
                    ranked["provisional"] = games < Table.PlacementGames;
                    progress["ranked"] = ranked;
                }
                long xp = g.Grants?.Sum(x => Math.Max(0, x.Xp)) ?? 0;
                if (xp > 0)
                {
                    long total = (Lenient.Long((progress["level"] as JObject)?["xp_total"]) ?? 0) + xp;
                    // The level fields no longer describe the total; the table recomputes them until the refresh lands.
                    progress["level"] = new JObject { ["xp_total"] = total };
                }
                _store.Save();
                Recompute();
            }
            RaiseGrants(g.Grants ?? new List<WireGrant>());
            RaiseChanged();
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

        /// <summary>
        /// The server's snapshot with every queued report applied in order, as the
        /// server will apply them when they reach it: today, whatever day each was
        /// played, since a report carries no date. So the day's computer cap is
        /// shared by every queued game, and every queued computer game and star
        /// counts toward today's missions. Pass and play counts nothing.
        /// </summary>
        ProgressSnapshot Project()
        {
            var v = ProgressSnapshot.From(_store.ServerProgress, Table);
            long today = Today;
            // The snapshot's own day's computer XP, for the cap; a later day starts from none.
            long computerXp = v.MissionDay == today ? v.Counter("computer_xp_today") : 0;
            if (v.MissionDay != today)
            {
                v.MissionDay = today;
                v.Missions = Table.MissionsForDay(today)
                    .Select(m => new MissionState { Id = m.Id, Progress = 0, Target = m.Target, Claimed = false })
                    .ToList();
            }

            var career = new CareerProgress(v.CareerWon);

            foreach (var item in _store.Queue)
            {
                switch (item.Type)
                {
                    case ReportType.Game:
                    {
                        var g = item.Game;
                        // The server records pass and play and credits nothing for it, not even a
                        // game played: one person can play both sides, and every counter feeds a
                        // mission or a badge.
                        if (g.Kind != "computer") break;
                        int pieces = g.CreditedPieces;
                        int queens = g.CreditedQueens;
                        long xp = Table.GameXpFor(new ProgressionTable.GameXpInput
                        {
                            Kind = ProgressionTable.GameKind.Computer,
                            Won = g.Won,
                            OwnPieces = pieces,
                            Queens = queens,
                            Shots = g.CreditedShots,
                            ComputerXpToday = computerXp,
                        }).Total;
                        computerXp += xp;
                        v.AddXp(xp);
                        v.AddCounter("games", 1);
                        v.AddCounter("wins", g.Won ? 1 : 0);
                        v.AddCounter("pieces", pieces);
                        v.AddCounter("queens", queens);
                        v.AddCounter("cushion_pots", g.CreditedCushionPots);
                        v.AddCounter("multi_pots", g.CreditedMultiPots);
                        v.AddCounter("clean_sweeps", g.CreditedCleanSweep ? 1 : 0);
                        AdvanceMissions(v, "games", 1);
                        AdvanceMissions(v, "wins", g.Won ? 1 : 0);
                        AdvanceMissions(v, "pieces", pieces);
                        AdvanceMissions(v, "queens", queens);
                        break;
                    }
                    case ReportType.Stage:
                    {
                        v.Stars.TryGetValue(item.StageId, out int had);
                        if (item.Stars <= had) break;
                        for (int star = had + 1; star <= item.Stars; star++) v.AddXp(Table.StageStarReward(star).Xp);
                        v.Stars[item.StageId] = item.Stars;
                        AdvanceMissions(v, "stars", item.Stars - had);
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
