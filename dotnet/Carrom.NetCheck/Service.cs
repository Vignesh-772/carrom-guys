using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// The game's own ProgressionService against the live server, as one fresh
/// guest: what it projects while offline must be what the server credits once
/// the queue is sent, and an online game's game_over must move its view the
/// way the server's next snapshot does.
/// </summary>
static class Service
{
    static Action<bool, string> check;
    static GameData data;
    static ProgressionTable table;
    static LiveApi live;
    static ProgressionService service;
    static readonly List<Grant> granted = new List<Grant>();

    public static async Task Run(Action<bool, string> c)
    {
        check = c;
        data = Data.Load();
        table = data.Progression;
        var guest = await Http.Guest("NetCheckQ");
        live = new LiveApi((string)guest["access_token"]);
        string dir = Path.Combine(Path.GetTempPath(), "carrom-netcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        service = new ProgressionService(data, live.Progress, dir);
        service.Granted += granted.Add;
        int errors = UnityEngine.Debug.Errors;
        try
        {
            await Sync();
            await Claims();
            await Sparring();
        }
        finally
        {
            service.Dispose();
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
        check(UnityEngine.Debug.Errors == errors, $"the service logged no error or exception ({UnityEngine.Debug.Errors - errors})");
    }

    /// <summary>Waits until no request is out and cond has held for a few polls: the service has settled.</summary>
    static async Task<bool> Quiet(Func<bool> cond, double seconds = 20)
    {
        int calm = 0;
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            calm = live.InFlight == 0 && cond() ? calm + 1 : 0;
            if (calm >= 3) return true;
            await Task.Delay(30);
        }
        return false;
    }

    static bool RefreshedLast => live.Sent.Count > 0 && live.Sent[live.Sent.Count - 1] == "GET /progress";

    static readonly string[] Projected = { "games", "wins", "pieces", "queens", "cushion_pots", "multi_pots", "clean_sweeps" };

    static async Task Sync()
    {
        service.Refresh();
        bool ok = await Quiet(() => service.HasServerSnapshot && RefreshedLast);
        check(ok && !service.Offline && service.View.FromServer, "ProgressionService.Refresh adopts the server's snapshot");

        live.Online = false;
        var stage = data.Journey.Stage("1-1");
        service.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 9, QueensCovered = 1, ShotsTaken = 30, ComputerLevel = 2 });
        service.ReportGame(new GameReport { Kind = "computer", Won = false, PiecesPocketed = 4, ShotsTaken = 25, ComputerLevel = 2 });
        service.ReportGame(new GameReport { Kind = "pass_and_play", Won = true, PiecesPocketed = 9, QueensCovered = 1, ShotsTaken = 30 });
        service.ReportGame(new GameReport { Kind = "online", Won = true, PiecesPocketed = 9, ShotsTaken = 30 });
        service.ReportStage(new StageResult { StageId = stage.Id, Shots = new List<ShotInput>(stage.Solution), Stars = 3 });
        service.ReportCareerWin("street-1");
        service.ReportCareerWin("street-3");
        ok = await Quiet(() => service.Offline);
        check(ok && service.Pending.Count == 6, $"offline, six reports wait in the queue and the online game is left to the server ({service.Pending.Count})");
        var projected = service.View;
        var projectedLevel = service.Level;
        var projectedMissions = service.Missions.ToDictionary(m => m.Id, m => m.Progress);

        live.Online = true;
        int answered = live.GrantsAnswered;
        granted.Clear();
        service.Refresh();
        ok = await Quiet(() => service.Pending.Count == 0 && !service.Offline && RefreshedLast);
        check(ok, $"online, Refresh sends the queue in order and reads /progress ({Shapes.Join(live.Sent.Skip(1))})");
        check(live.Sent.Count(s => s == "POST /career/result") == 2 && service.Pending.Count == 0,
            "street-3, locked, is refused with 409 locked and dropped; nothing is left queued");

        var view = service.View;
        var diffs = new List<string>();
        void Same(string what, object phone, object server)
        {
            if (!Equals(phone, server)) diffs.Add($"{what}: projected {phone}, server {server}");
        }
        Same("xp_total", projected.XpTotal, view.XpTotal);
        Same("level", projectedLevel.Level, service.Level.Level);
        foreach (var n in Projected) Same("counters." + n, projected.Counter(n), view.Counter(n));
        foreach (var m in service.Missions) Same("mission " + m.Id, projectedMissions.TryGetValue(m.Id, out var p) ? p : -1, m.Progress);
        Same("journey.stars", Shapes.Join(projected.Stars.Select(x => $"{x.Key}={x.Value}")), Shapes.Join(view.Stars.Select(x => $"{x.Key}={x.Value}")));
        Same("career.won", Shapes.Join(projected.CareerWon), Shapes.Join(view.CareerWon));
        Same("career.trophies", projected.Trophies.Count, view.Trophies.Count);
        check(diffs.Count == 0, $"what the phone projected offline is what the server credited (level {service.Level.Level}, {view.XpTotal} XP)" + Shapes.Report(diffs));
        int expected = live.GrantsAnswered - answered;
        check(granted.Count == expected && expected > 0,
            $"Granted raised every grant the answers carried ({granted.Count} of {expected}: {Shapes.Join(granted.Select(g => g.Source))})");
    }

    static async Task Claims()
    {
        Grant done = null;
        string failed = null;
        service.ClaimDaily(g => done = g, m => failed = m);
        bool ok = await Quiet(() => done != null || failed != null);
        var daily = service.Daily;
        check(ok && done?.Source == "daily" && daily.TotalClaimed == 1 && !daily.ClaimableNow && daily.NextDay == 1,
            $"ProgressionService.ClaimDaily: grant '{done?.Title ?? failed}', the calendar moves to day 2");
        done = null;
        service.ClaimDaily(g => done = g, m => failed = m);
        ok = await Quiet(() => done != null || failed != null);
        check(ok && done == null && failed == Friendly.Error(ErrorCodes.AlreadyClaimed), $"a second claim fails with \"{failed}\"");
    }

    // ---- a quick match against the server's sparring bot ----------------------------------------

    static string Url(string token) => $"{Http.Ws}/ws?token={Uri.EscapeDataString(token)}&platform=android&build=1&rules={Params.RulesVersion}";

    static async Task Sparring()
    {
        string bot = Environment.GetEnvironmentVariable("NETCHECK_SPARRING");
        if (string.IsNullOrEmpty(bot))
        {
            Console.WriteLine("INFO no sparring bot: set NETCHECK_SPARRING to the server's carrom_sparring binary for a quick match against it");
            return;
        }
        var before = service.View;
        int rating = before.Rating, games = before.RankedGames;
        long xp = before.XpTotal, onlineGames = before.Counter("online_games"), allGames = before.Counter("games");

        ServerMsg.GameOver over = null;
        ProgressSnapshot projected = null;
        int projectedLevel = 0;
        void Settled(ServerMsg.GameOver g)
        {
            over = g;
            service.OnGameOver(g);
            projected = service.View;
            projectedLevel = service.Level.Level;
        }
        OnlineSession.Settled += Settled;

        var p = new Player { Name = "Q", Token = live.Token };
        p.Socket = new MatchSocket(() => Task.FromResult(Url(p.Token)), () => Task.FromResult(true));
        var output = new List<string>();
        Process proc = null;
        try
        {
            p.Socket.Start();
            bool connected = await MainThread.Until(() => p.Socket.IsConnected, 10);
            check(connected, "Q's socket connects");
            string server = Http.Root.Substring(0, Http.Root.Length - "/carrom/v1".Length);
            var start = new ProcessStartInfo(bot, $"--queue --server {server}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            proc = Process.Start(start);
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            p.Socket.Send(new ClientMsg.QueueJoin { Mode = Mode.Freestyle, Players = 2 });

            int seed = 1000;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalMinutes < 5 && !(p.Over != null && over != null))
            {
                Match.Step(p, null, seed++);
                await Task.Delay(5);
            }
        }
        finally
        {
            OnlineSession.Settled -= Settled;
            p.Socket.Stop();
        }

        bool exited = proc != null && proc.WaitForExit(15000);
        if (proc != null && !exited) proc.Kill();
        lock (output) foreach (var line in output.Where(l => l.Contains("GAME OVER") || l.Contains("rating") || l.Contains("unrated") || l.Contains("match found")))
            Console.WriteLine("  [sparring] " + line);
        check(exited && proc.ExitCode == 0, $"the sparring bot played to game over and exited ({(exited ? proc.ExitCode.ToString() : "killed")})");
        check(over != null && p.Over != null, $"game_over against the sparring bot after {p.Shots} of Q's strikes ({p.Over?.Reason})");
        if (over == null) return;

        bool won = p.Over.Winners.Contains(p.Session.Viewer);
        var r = over.Rating;
        check(r != null && r.Before == rating && r.Division == table.DivisionFor(r.After).Id && (won ? r.After > r.Before : r.After < r.Before),
            $"game_over.rating for a {(won ? "win" : "loss")}: {r?.Before} -> {r?.After} ({r?.Division}), the client's table says {(r == null ? "-" : table.DivisionFor(r.After).Id)}");
        var odd = over.Grants.Where(g => !Shapes.Sources.Contains(g.Source) || string.IsNullOrEmpty(g.Title)).Select(g => g.Source).ToList();
        var match = over.Grants.FirstOrDefault(g => g.Source == "match");
        bool debut = over.Grants.Any(g => g.Badge == "online_debut");
        check(odd.Count == 0 && match != null && match.Xp > 0 && match.Coins == (over.RewardCoins ?? 0) && debut,
            $"game_over.grants: {string.Join(", ", over.Grants.Select(g => $"{g.Source} '{g.Title}' {Shapes.Line(g)}{(g.Badge != null ? " badge " + g.Badge : "")}"))}");

        long earned = over.Grants.Sum(g => Math.Max(0, g.Xp));
        check(projected != null && projected.Rating == r?.After && projected.RankedGames == games + 1 && projected.Division == r?.Division
              && projected.XpTotal == xp + earned,
            $"OnGameOver shows the new standing at once: rating {projected?.Rating}, {projected?.RankedGames} ranked games, {projected?.XpTotal} XP");

        bool ok = await Quiet(() => RefreshedLast && service.View.RankedGames == games + 1 && service.View.LevelFromServer);
        var view = service.View;
        var diffs = new List<string>();
        void Same(string what, object phone, object server)
        {
            if (!Equals(phone, server)) diffs.Add($"{what}: shown {phone}, server {server}");
        }
        Same("rating", projected?.Rating, view.Rating);
        Same("ranked games", projected?.RankedGames, view.RankedGames);
        Same("division", projected?.Division, view.Division);
        Same("provisional", projected?.Provisional, view.Provisional);
        Same("xp_total", projected?.XpTotal, view.XpTotal);
        Same("level", projectedLevel, service.Level.Level);
        check(ok && diffs.Count == 0, "the refresh after game_over agrees with what OnGameOver showed" + Shapes.Report(diffs));
        check(view.Counter("online_games") == onlineGames + 1 && view.Counter("games") == allGames + 1 && view.Counter("online_wins") == (won ? 1 : 0),
            $"progress.counters count the match: online_games {view.Counter("online_games")}, online_wins {view.Counter("online_wins")}, games {view.Counter("games")}");
    }
}
