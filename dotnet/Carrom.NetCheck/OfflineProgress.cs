using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// The game's ProgressionService with no server: an in-memory one answers, so
/// the rules-version rules for Journey claims can be checked without Unity. A
/// claim keeps the version it was played on, is held while the server's config
/// does not list it (the rest of the queue still goes), is dropped and told
/// when the server has moved past it, and kept when the server is behind.
/// </summary>
static class OfflineProgress
{
    sealed class Server
    {
        public readonly List<(string Path, JObject Body)> Requests = new List<(string, JObject)>();
        public Exception Refuse;
        public JObject Progress = JObject.Parse("{\"level\":{\"level\":1,\"xp_total\":0},\"journey\":{\"stars\":{},\"checkpoints\":[]}}");

#pragma warning disable CS1998 // Answers are immediate on purpose.
        public async Awaitable<JToken> Call(string method, string path, JObject body)
        {
            Requests.Add((path, body == null ? null : (JObject)body.DeepClone()));
            if (path == "/journey/verify" && Refuse != null) throw Refuse;
            if (method == "GET") return Progress.DeepClone();
            return new JObject { ["grants"] = new JArray(), ["progress"] = Progress.DeepClone(), ["wallet"] = new JObject { ["coins"] = 1, ["room_cards"] = 1 }, ["stars"] = 3 };
        }
#pragma warning restore CS1998

        public int Count(string path) => Requests.Count(r => r.Path == path);
    }

    /// <summary>A 409 rules_mismatch as Api.ParseError reads it (Api itself needs UnityWebRequest).</summary>
    static ApiException Mismatch(int required, int yours) =>
        new ApiException(409, "rules_mismatch", "x", new JObject { ["error"] = "rules_mismatch", ["message"] = "x", ["required"] = required, ["yours"] = yours });

    static StageResult Solved(GameData data, string id)
    {
        var stage = data.Journey.Stage(id);
        return new StageResult { StageId = id, Shots = stage.Solution.ToList(), Stars = Challenge.Replay(stage, stage.Solution).Status.Stars };
    }

    public static Task Run(Action<bool, string> check)
    {
        var data = Data.Load();
        var served = AppConfig.Current;
        string dir = Path.Combine(Path.GetTempPath(), "carrom-netcheck-offline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A server before versions: its document has no rules, so it plays only 1.
            AppConfig.Adopt(AppConfig.From(JObject.Parse("{\"flags\":{}}")));
            var server = new Server();
            var p = new ProgressionService(data, new ProgressApi(server.Call), dir);
            p.ReportStage(Solved(data, "1-1"));
            p.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 3, ShotsTaken = 20, ComputerLevel = 2 });
            check(p.Pending.Count == 1 && p.Pending[0].Type == ReportType.Stage && p.Pending[0].Rules == Params.RulesVersion
                  && server.Count("/journey/verify") == 0 && server.Count("/games/report") == 1,
                "offline progress: a claim the server cannot replay is held, stamped with its version, and the game after it still goes");

            AppConfig.Adopt(AppConfig.From(JObject.Parse("{\"rules\":[1," + Params.RulesVersion + "]}")));
            p.OnServerConfig();
            var verify = server.Requests.LastOrDefault(r => r.Path == "/journey/verify");
            check(p.Pending.Count == 0 && verify.Body != null && (int)verify.Body["rules"] == Params.RulesVersion,
                "offline progress: once the server lists the version, the claim goes with it in its body");

            var told = new List<string>();
            p.Told += told.Add;
            server.Refuse = Mismatch(Params.RulesVersion + 1, Params.RulesVersion);
            p.ReportStage(Solved(data, "1-2"));
            check(p.Pending.Count == 0 && told.SequenceEqual(new[] { RulesVersions.ClaimDropped("1-2") }),
                "offline progress: a claim older than any version the server plays is dropped, and the player told");

            server.Refuse = Mismatch(1, Params.RulesVersion);
            p.ReportStage(Solved(data, "1-3"));
            check(p.Pending.Count == 1 && told.Count == 1 && !p.Offline,
                "offline progress: a claim newer than the server is kept, quietly, until the server catches up");
            p.Dispose();

            var again = new ProgressionService(data, new ProgressApi(server.Call), dir);
            check(again.Pending.Count == 1 && again.Pending[0].Rules == Params.RulesVersion,
                "offline progress: the claim's version survives a restart");
            again.Dispose();
        }
        finally
        {
            AppConfig.Adopt(served);
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
        return Task.CompletedTask;
    }
}
