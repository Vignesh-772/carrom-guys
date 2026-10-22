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

/// <summary>The shared tables, read from Resources on disk as the Unity tests read them.</summary>
static class Data
{
    static GameData _data;

    public static string Repo
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "unity", "Assets", "Carrom"))) return dir.FullName;
            throw new DirectoryNotFoundException("no unity/Assets/Carrom above " + AppContext.BaseDirectory);
        }
    }

    public static GameData Load()
    {
        if (_data != null) return _data;
        string dir = Path.Combine(Repo, "unity", "Assets", "Carrom", "Resources", "Carrom", "Data");
        string Text(string name) => File.ReadAllText(Path.Combine(dir, name + ".json"));
        return _data = GameData.Parse(Text("progression"), Text("career"), Text("characters"), Text("story"), Text("journey"));
    }
}

/// <summary>
/// Every progression endpoint, driven through the game's own ProgressApi as one
/// fresh guest, with each answer held against the shape the client reads and
/// the rules the client projects with offline.
/// </summary>
static class Progress
{
    static Action<bool, string> check;
    static GameData data;
    static ProgressionTable table;
    static LiveApi live;
    static ProgressApi api;
    /// <summary>The newest Progress any answer carried.</summary>
    static JObject latest;

    public static async Task Run(Action<bool, string> c)
    {
        check = c;
        data = Data.Load();
        table = data.Progression;
        var guest = await Http.Guest("NetCheckP");
        live = new LiveApi((string)guest["access_token"]);
        api = live.Progress;

        await FreshProgress();
        await Daily();
        await Chest();
        string mission = await MissionBefore();
        await Journey();
        await Reports();
        await Career();
        await MissionAfter(mission);
        await Ledger();
    }

    // ---- helpers ---------------------------------------------------------------------------------

    static async Task<ApiException> Refusal<T>(Func<Awaitable<T>> call)
    {
        try
        {
            await call();
            return null;
        }
        catch (ApiException e)
        {
            return e;
        }
    }

    static string Said(ApiException e) => e == null ? "200" : $"{e.Status} {e.Code}";

    /// <summary>Checks one mutating answer's shape and what ProgressAnswer made of it; keeps its Progress.</summary>
    static bool Answered(string what, ProgressAnswer a, params (string, string)[] extra)
    {
        var raw = live.LastBody as JObject;
        var problems = Shapes.Answer(raw, extra);
        if (problems.Count == 0) problems.AddRange(Shapes.Parsed(a, raw));
        bool published = Economy.LastWallet != null && a.Wallet != null && Economy.LastWallet.Coins == a.Wallet.Coins
                         && Economy.LastWallet.RoomCards == a.Wallet.RoomCards;
        if (!published) problems.Add("the answer's wallet did not reach Economy.Publish");
        check(problems.Count == 0, $"{what} -> {{grants, progress, wallet}} as ProgressAnswer reads it ({a.Grants.Count} grants){Shapes.Report(problems)}");
        if (raw?["progress"] is JObject p) latest = p;
        return problems.Count == 0;
    }

    static JObject Counters => (JObject)latest["counters"];
    static long Counter(JObject p, string name) => (long?)p["counters"]?[name] ?? -1;

    static WireGrant Find(ProgressAnswer a, string source) => a.Grants.FirstOrDefault(g => g.Source == source);

    static string Grants(ProgressAnswer a) => string.Join(", ", a.Grants.Select(g => $"{g.Source} '{g.Title}' {Shapes.Line(g)}{(g.Badge != null ? " badge " + g.Badge : "")}"));

    static QueuedReport Item(ReportType type) => new QueuedReport { Type = type };

    // ---- the steps -------------------------------------------------------------------------------

    static async Task FreshProgress()
    {
        var p = await api.Progress();
        var problems = Shapes.Progress(p);
        check(problems.Count == 0, "GET /progress -> every field the client reads, with its type" + Shapes.Report(problems));
        if (problems.Count > 0) throw new Exception("GET /progress is not the client's shape; nothing after it can be read");
        latest = p;
        var unread = Shapes.Unread(p).ToList();
        if (unread.Count > 0) Console.WriteLine("INFO Progress fields the client does not read: " + string.Join(", ", unread));
        var snapshot = ProgressSnapshot.From(p, table);
        problems = Shapes.Parsed(snapshot, p);
        check(problems.Count == 0, "ProgressSnapshot.From keeps every value GET /progress sent" + Shapes.Report(problems));
        problems = Shapes.Rules(p, table, ProgressionService.DayOf(DateTime.UtcNow));
        check(problems.Count == 0, $"the client's tables agree: level, today's missions ({Shapes.Join(snapshot.Missions.Select(m => m.Id))}), division, chest" + Shapes.Report(problems));
        check(snapshot.Level == 1 && snapshot.XpTotal == 0 && snapshot.DailyClaims == 0 && snapshot.DailyClaimable && snapshot.Rating == table.StartRating
              && snapshot.RankedGames == 0 && snapshot.Provisional && snapshot.Badges.Count == 0 && snapshot.Counters.Values.All(v => v == 0),
            $"a fresh guest: level 1, no XP, day 1 claimable, rating {snapshot.Rating} ({snapshot.Division}), nothing counted");
    }

    static async Task Daily()
    {
        var a = await api.ClaimDaily();
        Answered("POST /daily/claim", a, ("granted", Shapes.Obj), ("next_claim_at", Shapes.Time));
        var raw = (JObject)live.LastBody;
        var grant = Find(a, "daily");
        var day1 = table.DailyReward(0);
        check(grant != null && Shapes.Line(grant) == Shapes.Line(day1), $"daily grant is the client table's day 1: {Shapes.Line(day1)} (server {(grant == null ? "none" : Shapes.Line(grant))})");
        var old = DailyClaim.From(raw);
        check(old.GrantedCoins == day1.Coins && old.GrantedRoomCards == day1.RoomCards && old.NextClaimAt > DateTime.UtcNow,
            $"the old DailyClaim still reads the answer (+{old.GrantedCoins} coins, +{old.GrantedRoomCards} cards)");
        var s = ProgressSnapshot.From(a.Progress, table);
        check(s.DailyClaims == 1 && !s.DailyClaimable && s.DailyNextAt > DateTime.UtcNow, $"progress.daily after the claim: claims {s.DailyClaims}, claimable {s.DailyClaimable}");

        var e = await Refusal(() => api.ClaimDaily());
        check(e?.Status == 409 && e.Code == ErrorCodes.AlreadyClaimed && ProgressionService.ClaimError("daily", e) == Friendly.Error(e.Code),
            $"daily claim twice -> {Said(e)}, shown as \"{(e == null ? "" : ProgressionService.ClaimError("daily", e))}\"");
    }

    static async Task Chest()
    {
        int banked = (int)latest["free_chest"]["banked"];
        int opened = 0;
        string contents = Shapes.Line(table.FreeChest.Contents);
        while (banked > 0 && opened < 5)
        {
            var a = await api.OpenFreeChest();
            Answered("POST /chest/free/open", a);
            var grant = Find(a, "free_chest");
            check(grant != null && Shapes.Line(grant) == contents, $"chest grant is the client table's contents: {contents} (server {(grant == null ? "none" : Shapes.Line(grant))})");
            int now = (int)latest["free_chest"]["banked"];
            check(now == banked - 1, $"progress.free_chest.banked {banked} -> {now}");
            banked = now;
            opened++;
        }
        if (opened == 0) Console.WriteLine("INFO a new account has no chest banked; only the refusal is checked");
        var e = await Refusal(() => api.OpenFreeChest());
        check(e?.Status == 409 && e.Code == "nothing_banked" && ProgressionService.ClaimError("free_chest", e) == "No chest is ready yet.",
            $"open with nothing banked -> {Said(e)}");
    }

    /// <summary>The metrics the steps below complete: 3 won computer games of 12 pieces and a queen, and Journey stars.</summary>
    static readonly string[] Doable = { "games", "wins", "pieces", "queens", "stars" };

    static async Task<string> MissionBefore()
    {
        var today = latest["missions"]["list"].Select(m => (string)m["id"]).ToList();
        string id = today.FirstOrDefault(m => Doable.Contains(table.Mission(m)?.Metric));
        check(id != null, $"one of today's missions ({Shapes.Join(today)}) can be completed by this check");
        var e = await Refusal(() => api.ClaimMission(id));
        check(e?.Status == 409 && e.Code == "not_complete" && ProgressionService.ClaimError("mission", e) == "Finish the mission first.",
            $"claim {id} before it is complete -> {Said(e)}");
        string other = table.MissionPool.Select(m => m.Id).First(m => !today.Contains(m));
        e = await Refusal(() => api.ClaimMission(other));
        check(e?.Status == 404 && e.Code == "no_such_mission", $"claim {other}, not one of today's -> {Said(e)}");
        return id;
    }

    static async Task Journey()
    {
        var stage = data.Journey.Stage("1-1");
        var local = Challenge.Replay(stage, stage.Solution).Status;

        var e = await Refusal(() => api.VerifyStage("9-99", stage.Solution, Params.RulesVersion));
        check(e?.Status == 404 && e.Code == "no_such_stage" && ProgressionService.Refused(Item(ReportType.Stage), e),
            $"verify an unknown stage -> {Said(e)}, which the queue drops");
        e = await Refusal(() => api.VerifyStage("1-1", new ShotInput[0], Params.RulesVersion));
        check(e?.Status == 422 && e.Code == "not_won" && ProgressionService.Refused(Item(ReportType.Stage), e),
            $"verify 1-1 with no strikes -> {Said(e)} ({live.LastBody?["reason"]}), which the queue drops");
        var bad = stage.Solution[0];
        bad.Power = 5000;
        e = await Refusal(() => api.VerifyStage("1-1", new[] { bad }, Params.RulesVersion));
        check(e?.Status == 422 && e.Code == "bad_shot" && live.LastBody?["index"]?.Type == JTokenType.Integer
              && ProgressionService.Refused(Item(ReportType.Stage), e),
            $"verify 1-1 with power 5000 -> {Said(e)} (index {live.LastBody?["index"]}, reason {live.LastBody?["reason"]}), which the queue drops");

        var a = await api.VerifyStage("1-1", stage.Solution, Params.RulesVersion);
        Answered("POST /journey/verify 1-1", a, Shapes.Verified);
        check((int?)live.LastBody?["rules"] == Params.RulesVersion,
            $"the verify answer names the version that replayed the claim: the claim's own, {Params.RulesVersion} (server {live.LastBody?["rules"]})");
        check(local.Phase == ChallengePhase.Won && a.Stars == local.Stars,
            $"server's replay of 1-1's solution = the client's Challenge.Replay: {a.Stars} stars (client {local})");
        var stageGrants = a.Grants.Where(g => g.Source == "stage").ToList();
        string expected = Shapes.Join(Enumerable.Range(1, local.Stars).Select(n => Shapes.Line(table.StageStarReward(n))));
        string got = Shapes.Join(stageGrants.Select(Shapes.Line));
        check(got == expected, $"stage grants are the client table's star rewards: {expected} (server {got})");
        check((int?)latest["journey"]["stars"]["1-1"] == a.Stars, $"progress.journey.stars[1-1] = {latest["journey"]["stars"]["1-1"]}");
        a = await api.VerifyStage("1-1", stage.Solution, Params.RulesVersion);
        Answered("POST /journey/verify 1-1 again", a, Shapes.Verified);
        check(a.Grants.Count == 0 && a.Stars == local.Stars, $"verifying a held stage again grants nothing ({a.Grants.Count} grants)");

        e = await Refusal(() => api.ClaimCheckpoint("1-1"));
        check(e?.Status == 404 && e.Code == "not_a_checkpoint" && ProgressionService.ClaimError("checkpoint", e) == "That stage has no checkpoint reward.",
            $"checkpoint 1-1 -> {Said(e)}");
        e = await Refusal(() => api.ClaimCheckpoint("1-4"));
        check(e?.Status == 409 && e.Code == "not_cleared" && ProgressionService.ClaimError("checkpoint", e) == "Clear the stage first.",
            $"checkpoint 1-4 before clearing it -> {Said(e)}");

        var four = data.Journey.Stage("1-4");
        var local4 = Challenge.Replay(four, four.Solution).Status;
        a = await api.VerifyStage("1-4", four.Solution, Params.RulesVersion);
        Answered("POST /journey/verify 1-4", a, Shapes.Verified);
        check(local4.Phase == ChallengePhase.Won && a.Stars == local4.Stars, $"server's replay of 1-4's solution = the client's: {a.Stars} stars (client {local4})");

        a = await api.ClaimCheckpoint("1-4");
        Answered("POST /journey/checkpoint 1-4", a);
        var cp = table.CheckpointReward(four.Number);
        var reward = cp?.Reward;
        string board = data.Journey.Chapters[0].Board;
        if (cp != null && cp.ChapterBoard && !reward.Items.Contains(board)) reward.Items.Add(board);
        var grant = Find(a, "checkpoint");
        check(grant != null && Shapes.Line(grant) == Shapes.Line(reward),
            $"checkpoint grant is the client's StageInfo.CheckpointReward: {Shapes.Line(reward)} (server {(grant == null ? "none" : Shapes.Line(grant) + " '" + grant.Title + "'")})");
        check(latest["journey"]["checkpoints"].Any(x => (string)x == "1-4"), "progress.journey.checkpoints has 1-4");
        e = await Refusal(() => api.ClaimCheckpoint("1-4"));
        check(e?.Status == 409 && e.Code == ErrorCodes.AlreadyClaimed && ProgressionService.ClaimError("checkpoint", e) == "Already claimed.",
            $"checkpoint 1-4 twice -> {Said(e)}");
    }

    static GameReportBody Won(string localId) => new GameReportBody
    {
        LocalId = localId,
        Kind = "computer",
        Won = true,
        Pieces = 12,
        Queens = 1,
        CushionPots = 1,
        MultiPots = 1,
        CleanSweep = false,
        Shots = 40,
        ComputerLevel = 3,
    };

    static async Task Reports()
    {
        var before = latest;
        var body = Won(ProgressStore.NewLocalId());
        var a = await api.ReportGame(body);
        Answered("POST /games/report (computer, won)", a);
        long xp = table.GameXpFor(new ProgressionTable.GameXpInput
        {
            Kind = ProgressionTable.GameKind.Computer,
            Won = true,
            OwnPieces = body.Pieces,
            Queens = body.Queens,
            Shots = body.Shots,
            ComputerXpToday = Counter(before, "computer_xp_today"),
        }).Total;
        var match = Find(a, "match");
        check(match != null && match.Xp == xp, $"report XP = the client table's game_xp: {xp} (server {match?.Xp}); grants: {Grants(a)}");
        var after = latest;
        string[] counted = { "games", "wins", "pieces", "queens", "cushion_pots", "multi_pots", "clean_sweeps", "computer_xp_today" };
        long[] by = { 1, 1, body.Pieces, body.Queens, body.CushionPots, body.MultiPots, 0, xp };
        var wrong = counted.Where((n, i) => Counter(after, n) - Counter(before, n) != by[i]).Select(n => $"{n} {Counter(before, n)}->{Counter(after, n)}").ToList();
        check(wrong.Count == 0, "the report's counts reach progress.counters" + Shapes.Report(wrong));
        bool sharpshooter = after["badges"].Any(b => (string)b["id"] == "sharpshooter");
        check(sharpshooter, $"a game with a multi-pot earns Sharpshooter, as the client's badge progress shows it (badges: {Shapes.Join(after["badges"].Select(b => (string)b["id"]))})");

        var first = a;
        a = await api.ReportGame(body);
        Answered("POST /games/report replayed (same local_id)", a);
        check(Grants(a) == Grants(first), $"a replay returns the first answer's grants ({a.Grants.Count})");
        var same = counted.Where(n => Counter(latest, n) != Counter(after, n)).ToList();
        check(same.Count == 0, "a replay counts nothing twice" + Shapes.Report(same));

        // Two more won games: enough for today's games, wins, pieces and queens missions.
        for (int i = 0; i < 2; i++)
        {
            a = await api.ReportGame(Won(ProgressStore.NewLocalId()));
            Answered($"POST /games/report (computer, won, {i + 2} of 3)", a);
        }

        var hot = new GameReportBody { LocalId = ProgressStore.NewLocalId(), Kind = "pass_and_play", Won = true, Pieces = 9, Queens = 1, Shots = 30 };
        var mark = latest;
        a = await api.ReportGame(hot);
        Answered("POST /games/report (pass_and_play)", a);
        var moved = Shapes.Counters.Where(n => Counter(latest, n) != Counter(mark, n)).ToList();
        check(a.Grants.Count == 0 && moved.Count == 0, $"pass and play earns and counts nothing ({a.Grants.Count} grants{Shapes.Report(moved)})");

        // More than one game holds: what ToJson sends must be what the server credits.
        var wild = new GameReportBody
        {
            LocalId = ProgressStore.NewLocalId(), Kind = "computer", Won = false, Pieces = 5, Queens = 2, CushionPots = 9, MultiPots = 4,
            CleanSweep = true, Shots = 30,
        };
        mark = latest;
        a = await api.ReportGame(wild);
        Answered("POST /games/report (counts past one game's worth)", a);
        var sent = wild.ToJson();
        string[] clamped = { "pieces", "queens", "cushion_pots", "multi_pots" };
        var off = clamped.Where(n => Counter(latest, n) - Counter(mark, n) != (int)sent[n])
            .Select(n => $"{n}: sent {sent[n]}, credited {Counter(latest, n) - Counter(mark, n)}").ToList();
        if (Counter(latest, "clean_sweeps") - Counter(mark, "clean_sweeps") != ((bool)sent["clean_sweep"] ? 1 : 0)) off.Add($"clean_sweep: sent {sent["clean_sweep"]}");
        check(off.Count == 0, $"GameReportBody clamps as the server does (sent {sent.ToString(Newtonsoft.Json.Formatting.None)})" + Shapes.Report(off));

        var odd = new GameReportBody { LocalId = ProgressStore.NewLocalId(), Kind = "online", Won = true };
        var e = await Refusal(() => api.ReportGame(odd));
        check(e?.Status == 400 && e.Code == "bad_kind" && ProgressionService.Refused(Item(ReportType.Game), e),
            $"report kind online -> {Said(e)}, which the queue drops");
    }

    static async Task Career()
    {
        var career = data.Career;
        var progress = new CareerProgress();
        var e = await Refusal(() => api.CareerResult(ProgressStore.NewLocalId(), "street-2"));
        check(e?.Status == 409 && e.Code == "locked" && (string)live.LastBody?["needs"] == "street-1" && !career.IsUnlocked("street-2", progress)
              && ProgressionService.Refused(Item(ReportType.Career), e),
            $"street-2 before street-1 -> {Said(e)} needs {live.LastBody?["needs"]}; the client's table agrees it is locked");

        string firstId = null;
        ProgressAnswer firstAnswer = null;
        for (int n = 1; n <= 6; n++)
        {
            string id = "street-" + n;
            string localId = ProgressStore.NewLocalId();
            var expected = career.RecordWin(id, progress);
            var a = await api.CareerResult(localId, id);
            Answered("POST /career/result " + id, a);
            var grant = Find(a, "career");
            check(grant != null && Shapes.Line(grant) == Shapes.Line(expected),
                $"{id} grant is the client's CareerTable.GrantFor: {Shapes.Line(expected)} (server {(grant == null ? "none" : Shapes.Line(grant) + " '" + grant.Title + "'")})" +
                (a.Grants.Count > 1 ? "; also " + Grants(a) : ""));
            if (n == 1)
            {
                firstId = localId;
                firstAnswer = a;
            }
        }
        string won = Shapes.Join(latest["career"]["won"].Select(x => (string)x));
        check(won == "street-1,street-2,street-3,street-4,street-5,street-6", $"progress.career.won = {won}");
        bool king = latest["badges"].Any(b => (string)b["id"] == "street_king");
        check(king, "beating the Street boss earns street_king, as the client's badge progress shows it");

        var again = await api.CareerResult(firstId, "street-1");
        Answered("POST /career/result street-1 replayed (same local_id)", again);
        check(Grants(again) == Grants(firstAnswer), $"a replay returns the first answer's grants ({again.Grants.Count})");
        var repeat = await api.CareerResult(ProgressStore.NewLocalId(), "street-1");
        Answered("POST /career/result street-1 won again (new local_id)", repeat);
        check(repeat.Grants.Count == 0, $"an event already won answers 200 with no grants ({repeat.Grants.Count})");

        e = await Refusal(() => api.CareerResult(ProgressStore.NewLocalId(), "district-champ"));
        string needs = (string)live.LastBody?["needs"];
        check(e?.Status == 409 && e.Code == "locked" && needs == "5 district titles" && !career.IsUnlocked("district-champ", progress)
              && ProgressionService.Refused(Item(ReportType.Career), e),
            $"district championship after the Street -> {Said(e)} needs \"{needs}\"; the client's table agrees it is locked");
    }

    static async Task MissionAfter(string id)
    {
        var m = latest["missions"]["list"].FirstOrDefault(x => (string)x["id"] == id);
        check(m != null && (int)m["progress"] >= (int)m["target"], $"mission {id} is complete: {m?["progress"]}/{m?["target"]}");
        var a = await api.ClaimMission(id);
        Answered("POST /missions/claim " + id, a);
        var grant = Find(a, "mission");
        var expected = table.MissionReward(id);
        check(grant != null && Shapes.Line(grant) == Shapes.Line(expected), $"mission grant is the client table's: {Shapes.Line(expected)} (server {(grant == null ? "none" : Shapes.Line(grant))})");
        bool claimed = latest["missions"]["list"].Any(x => (string)x["id"] == id && (bool)x["claimed"]);
        check(claimed, $"progress shows {id} claimed");
        var e = await Refusal(() => api.ClaimMission(id));
        check(e?.Status == 409 && e.Code == ErrorCodes.AlreadyClaimed, $"claim {id} twice -> {Said(e)}");

        var s = ProgressSnapshot.From(latest, table);
        var problems = Shapes.Rules(latest, table, ProgressionService.DayOf(DateTime.UtcNow));
        check(problems.Count == 0, $"after it all, the client's tables still agree (level {s.Level}, {s.XpTotal} XP, {s.TotalStars} stars)" + Shapes.Report(problems));
        problems = Shapes.Parsed(s, latest);
        check(problems.Count == 0, "and ProgressSnapshot.From still keeps every value" + Shapes.Report(problems));
    }

    static async Task Ledger()
    {
        var (status, body) = await Http.Send("GET", "/wallet", null, live.Token);
        var w = Wallet.From(body);
        var zero = w.Recent.Where(l => l.DeltaCoins == 0 && l.DeltaRoomCards == 0).Select(l => l.Reason).ToList();
        check(status == 200 && w.Recent.Count > 0 && zero.Count == 0 && w.Coins == Economy.LastWallet?.Coins,
            $"GET /wallet lists only coin and card moves ({w.Recent.Count} lines: {Shapes.Join(w.Recent.Select(l => l.Reason).Distinct())}), and the coins the answers published ({w.Coins})" + Shapes.Report(zero));
    }
}
