// Stand-ins for the tests: a server that answers in memory (no network), a
// board that ends when told, and a progression that records what it is told.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    /// <summary>
    /// The progression endpoints answered from memory. Offline, every call fails as
    /// a dropped connection does. Answers complete at once, so a service's whole
    /// exchange runs inside the call that started it.
    /// </summary>
    public sealed class FakeServer
    {
        public sealed class Request
        {
            public string Method;
            public string Path;
            public JObject Body;
        }

        public bool Online = true;
        /// <summary>Requests that reached the server, in order.</summary>
        public readonly List<Request> Requests = new List<Request>();
        /// <summary>Every call, including those that failed for want of a connection.</summary>
        public readonly List<Request> Attempts = new List<Request>();
        /// <summary>The Progress every answer carries.</summary>
        public JObject Progress = Snapshot(level: 7, xpTotal: 2310);
        /// <summary>Grants the next mutating answers carry, by path.</summary>
        public readonly Dictionary<string, List<JObject>> GrantsFor = new Dictionary<string, List<JObject>>();
        /// <summary>Failures by path: an ApiException (or any exception) to throw instead of answering.</summary>
        public readonly Dictionary<string, Exception> Refuse = new Dictionary<string, Exception>();
        /// <summary>Answers by path in place of the usual one; the function may return null (an empty 2xx).</summary>
        public readonly Dictionary<string, Func<JToken>> AnswerWith = new Dictionary<string, Func<JToken>>();
        /// <summary>Runs as each request reaches the server, before it is answered.</summary>
        public Action<Request> OnRequest;

        public ProgressApi Api => new ProgressApi(Call);

#pragma warning disable CS1998 // Answers are immediate on purpose.
        public async Awaitable<JToken> Call(string method, string path, JObject body)
        {
            var request = new Request { Method = method, Path = path, Body = body == null ? null : (JObject)body.DeepClone() };
            Attempts.Add(request);
            if (!Online) throw new ApiException(0, ErrorCodes.Network, "offline");
            Requests.Add(request);
            OnRequest?.Invoke(request);
            if (Refuse.TryGetValue(path, out var refusal)) throw refusal;
            if (AnswerWith.TryGetValue(path, out var custom)) return custom();
            if (method == "GET" && path == "/progress") return Progress.DeepClone();
            var answer = new JObject
            {
                ["grants"] = new JArray(GrantsFor.TryGetValue(path, out var g) ? g.Cast<JToken>().ToArray() : new JToken[0]),
                ["progress"] = Progress.DeepClone(),
                ["wallet"] = new JObject { ["coins"] = 500, ["room_cards"] = 2 },
            };
            if (path == "/journey/verify") answer["stars"] = 3;
            return answer;
        }
#pragma warning restore CS1998

        public IEnumerable<string> Paths => Requests.Select(r => r.Path);

        public int Count(string path) => Requests.Count(r => r.Path == path);

        public static JObject Grant(string source, string title, long coins = 0, long xp = 0) => new JObject
        {
            ["source"] = source,
            ["title"] = title,
            ["reward"] = new JObject { ["coins"] = coins, ["room_cards"] = 0, ["xp"] = xp, ["items"] = new JArray() },
        };

        /// <summary>A Progress as docs/api.md shapes it.</summary>
        public static JObject Snapshot(int level = 1, long xpTotal = 0, IEnumerable<string> won = null, int rating = 1000,
            long missionDay = -1, long claims = 0, bool claimable = true)
        {
            var o = new JObject
            {
                ["level"] = new JObject { ["level"] = level, ["xp_total"] = xpTotal, ["xp_into_level"] = 0, ["xp_for_next"] = 500, ["rank"] = "Club Player" },
                ["daily"] = new JObject { ["claims"] = claims, ["claimable"] = claimable, ["next_at"] = "2026-10-04T00:00:00Z" },
                ["free_chest"] = new JObject { ["banked"] = 1, ["max_banked"] = 2, ["next_at"] = "2026-10-03T20:00:00Z" },
                ["missions"] = new JObject { ["day"] = missionDay, ["list"] = new JArray() },
                ["journey"] = new JObject { ["stars"] = new JObject(), ["checkpoints"] = new JArray() },
                ["career"] = new JObject { ["won"] = new JArray((won ?? new string[0]).ToArray()), ["trophies"] = new JArray() },
                ["ranked"] = new JObject { ["rating"] = rating, ["rd"] = 350, ["games"] = 0, ["division"] = "silver", ["provisional"] = true },
                ["badges"] = new JArray(),
                ["counters"] = new JObject { ["games"] = 12, ["wins"] = 7 },
            };
            return o;
        }
    }

    /// <summary>A board that ends when the test says so; resigning ends it as LocalSession does.</summary>
    public sealed class StubBoard : IMatchSession
    {
        public GameState State { get; }
        public SeatInfo[] Seats { get; }
        public int Viewer => 0;
        public GameConfig Config { get; }
        public bool Disposed { get; private set; }

#pragma warning disable CS0067
        public event Action<ResolvedShot> ShotResolved;
        public event Action<int, long> TurnStarted;
        public event Action<int, ShotInput> AimChanged;
        public event Action<int, GameState> TurnSkipped;
        public event Action<GameState> StateReplaced;
        public event Action<string> Notice;
#pragma warning restore CS0067
        public event Action<GameOverInfo> Ended;

        public StubBoard(GameConfig config, SeatInfo[] seats)
        {
            Config = config;
            Seats = seats;
            State = new GameState(config);
        }

        public GameOverInfo Finish(bool playerWins)
        {
            var info = new GameOverInfo { Winners = new[] { playerWins ? 0 : 1 }, Reason = "finished" };
            Ended?.Invoke(info);
            return info;
        }

        public bool SubmitShot(ShotInput shot) => false;
        public void ReportAim(ShotInput aim) { }
        public void Resign() => Ended?.Invoke(new GameOverInfo { Winners = new[] { 1 }, Reason = "resigned" });
        public void Tick(float deltaSeconds) { }
        public void Dispose() => Disposed = true;
    }

    /// <summary>An IProgression that only records what it is told.</summary>
    public sealed class RecordingProgression : IProgression
    {
        public readonly List<StageResult> Stages = new List<StageResult>();
        public readonly List<GameReport> Games = new List<GameReport>();

        public LevelInfo Level => new LevelInfo { Level = 1 };
        public IReadOnlyList<ChapterInfo> Chapters => new List<ChapterInfo>();
        public DailyCalendar Daily => new DailyCalendar();
        public FreeChest Chest => new FreeChest();
        public IReadOnlyList<Mission> Missions => new List<Mission>();
        public PlayerStats Stats => new PlayerStats();
#pragma warning disable CS0067
        public event Action Changed;
        public event Action<Grant> Granted;
#pragma warning restore CS0067
        public void Refresh() { }
        public void ClaimDaily(Action<Grant> done, Action<string> failed) { }
        public void OpenFreeChest(Action<Grant> done, Action<string> failed) { }
        public void ClaimMission(string missionId, Action<Grant> done, Action<string> failed) { }
        public void ClaimCheckpoint(string stageId, Action<Grant> done, Action<string> failed) { }
        public void ReportGame(GameReport report) => Games.Add(report);
        public void ReportStage(StageResult result) => Stages.Add(result);
    }

    /// <summary>A fresh data directory per test, removed afterwards.</summary>
    public sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "carrom-progress-tests", Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
