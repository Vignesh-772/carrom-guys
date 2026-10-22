using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;

// OnlineSession's message handling with no server: a socket that is never
// started (Send returns false), and server messages built here, round-tripped
// through Wire as the socket would deliver them.
static class Offline
{
    static ServerMsg Wired(ServerMsg m) => Wire.ParseServer(Wire.ToJson(m).ToString());

    public static void Run(Action<bool, string> check)
    {
        var socket = new MatchSocket(() => Task.FromResult<string>(null), () => Task.FromResult(false));
        var start = new GameState(new GameConfig(Mode.Freestyle, 2));
        var players = new List<PlayerView>
        {
            new PlayerView { Player = 0, PublicId = "a", Name = "Ann" },
            new PlayerView { Player = 1, PublicId = "b", Name = "Bob", StrikerSkin = "striker.ember" },
        };
        var found = (ServerMsg.MatchFound)Wired(new ServerMsg.MatchFound { MatchId = "m1", You = 0, Players = players, State = start, TurnSeconds = 20, Kind = MatchKind.Quick, Rules = Params.RulesVersion });
        var passed = new List<ServerMsg>();
        var s = OnlineSession.FromMatchFound(socket, found, passed.Add);
        check(socket.InMatch, "offline: a match checks its link at the in-match rate");
        check(s.Viewer == 0 && s.Seats.Length == 2 && s.Seats[0].Kind == SeatKind.Local && s.Seats[1].Kind == SeatKind.Remote
              && s.Seats[1].Name == "Bob" && s.Seats[1].StrikerSkin == "striker.ember", "offline: seats from match_found");

        var resolved = new List<ResolvedShot>(); var notices = new List<string>(); var turns = new List<(int, long)>();
        var skipped = new List<int>(); var replaced = 0; var aims = new List<int>(); GameOverInfo over = null;
        s.ShotResolved += resolved.Add; s.Notice += notices.Add; s.TurnStarted += (p, ms) => turns.Add((p, ms));
        s.TurnSkipped += (p, st) => skipped.Add(p); s.StateReplaced += st => replaced++; s.AimChanged += (p, a) => aims.Add(p);
        s.Ended += i => over = i;

        long margin = TurnRules.LatencyMarginMs;
        s.Handle(Wired(new ServerMsg.TurnStarted { TurnNumber = 0, Player = 0, RemainingMs = 20000 }));
        check(turns.Count == 1 && turns[0] == (0, 20000 - margin), $"offline: turn -> TurnStarted, less the trip to the server ({turns.LastOrDefault().Item2})");
        s.Handle(Wired(new ServerMsg.TurnStarted { TurnNumber = 0, Player = 0, RemainingMs = 20000 }), MatchSocket.NowMs - 1500);
        long late = turns.Last().Item2;
        check(turns.Count == 2 && late <= 20000 - 1500 - margin && late > 20000 - 1500 - margin - 200,
            $"offline: a turn read 1500 ms after it arrived (the animation played meanwhile) has 1500 ms less on its clock ({late})");
        s.Handle(Wired(new ServerMsg.TurnStarted { TurnNumber = 0, Player = 0, RemainingMs = -1 }), MatchSocket.NowMs - 1500);
        check(turns.Last().Item2 == -1, "offline: an untimed turn stays untimed");

        var bad = new ShotInput { Place = 0, DirX = 0, DirY = 100_000, Power = 0 };
        check(!s.SubmitShot(bad) && !s.AwaitingServer, "offline: a shot the rules refuse is not taken (the table gives the striker back)");
        var shot = ShotPlanner.Plan(start.Clone(), 1, 7);
        int noticesBefore = notices.Count;
        bool taken = s.SubmitShot(shot);
        check(taken && s.AwaitingServer && s.State.ShotNumber == 0 && notices.Skip(noticesBefore).Any(n => n.StartsWith("Reconnecting")), "offline: SubmitShot waits for the server (state untouched)");
        bool again = s.SubmitShot(shot);
        check(again && s.AwaitingServer && notices.Last() == "Sending your shot…", "offline: a second SubmitShot while waiting sends nothing and says the first is on its way");

        // A reconnect while that shot is out: the resume sends it again and does not hand the turn back.
        int turnsBefore = turns.Count;
        s.Handle(Wired(new ServerMsg.StateResume { MatchId = "m1", You = 0, Players = players, State = start, TurnSeconds = 20, RemainingMs = 15000 }));
        check(turns.Count == turnsBefore && s.AwaitingServer && notices.Last() == "Sending your shot…",
            "offline: state_resume with our shot still out resends it and does not announce our turn (no striker to aim a dropped shot with)");

        var after = start.Clone();
        var outcome = Rules.ApplyShot(after, shot);
        s.Handle(Wired(new ServerMsg.ShotResult { Turn = 0, Player = 0, Shot = shot, Outcome = outcome, State = after, Hash = StateHash.Of(after) }));
        check(resolved.Count == 1 && resolved[0].Before.ShotNumber == 0 && StateHash.Of(resolved[0].After) == StateHash.Of(after)
              && StateHash.Of(resolved[0].Before) == StateHash.Of(start) && !s.AwaitingServer && s.Desyncs == 0
              && StateHash.Of(s.State) == StateHash.Of(after), "offline: shot_result -> ShotResolved(Before, After), replay agrees");

        s.Handle(Wired(new ServerMsg.ShotResult { Turn = 0, Player = 0, Shot = shot, Outcome = outcome, State = after, Hash = StateHash.Of(after) }));
        check(resolved.Count == 1, "offline: a stale shot_result (re-sent shot) is ignored");

        int mover = s.State.Turn;
        s.Handle(Wired(new ServerMsg.OpponentAim { Player = 1, Place = 5, DirX = 0, DirY = 100, Power = 300 }));
        s.Handle(Wired(new ServerMsg.OpponentAim { Player = 0, Place = 5, DirX = 0, DirY = 100, Power = 300 }));
        check(aims.SequenceEqual(new[] { 1 }), "offline: opponent_aim -> AimChanged (own echoes ignored)");

        var next = s.State.Clone();
        var shot2 = ShotPlanner.Plan(next.Clone(), 1, 9);
        var after2 = next.Clone();
        var outcome2 = Rules.ApplyShot(after2, shot2);
        s.Handle(Wired(new ServerMsg.ShotResult { Turn = next.ShotNumber, Player = mover, Shot = shot2, Outcome = outcome2, State = after2, Hash = "0000000000000000" }));
        check(resolved.Count == 2 && s.Desyncs == 1 && StateHash.Of(s.State) == StateHash.Of(after2), "offline: hash mismatch -> warning, server state still adopted");

        var skip = s.State.Clone(); int skipper = skip.Turn; long skipTurn = skip.ShotNumber; skip.SkipTurn();
        s.Handle(Wired(new ServerMsg.TurnSkipped { Turn = skipTurn, Player = skipper, State = skip, Hash = StateHash.Of(skip) }));
        check(skipped.SequenceEqual(new[] { skipper }) && s.State.ShotNumber == skip.ShotNumber, "offline: turn_skipped -> TurnSkipped + state adopted");

        s.Handle(Wired(new ServerMsg.PlayerDisconnected { Player = 1, GraceSeconds = 60 }));
        s.Handle(Wired(new ServerMsg.PlayerReconnected { Player = 1 }));
        s.Handle(Wired(new ServerMsg.ShotRejected { Turn = 3, Reason = "overlap" }));
        s.Handle(Wired(new ServerMsg.Error { Code = "not_playing", Message = "you are not in a game" }));
        check(notices.Contains("Bob disconnected. Waiting 60s…") && notices.Contains("Bob is back") && notices.Contains("The striker is touching a coin")
              && notices.Contains("You're not in a game."), "offline: disconnect/reconnect/rejected/error -> Notice");

        s.Handle(Wired(new ServerMsg.StateResume { MatchId = "m1", You = 0, Players = players, State = after2, TurnSeconds = 20, RemainingMs = 12345, Rules = Params.RulesVersion }));
        check(replaced == 2 && turns.Last() == (after2.Turn, 12345 - margin) && StateHash.Of(s.State) == StateHash.Of(after2), "offline: state_resume -> StateReplaced + TurnStarted(remaining)");

        s.Handle(Wired(new ServerMsg.WalletUpdate { Coins = 10, RoomCards = 2 }));
        s.Handle(Wired(new ServerMsg.RoomUpdate { RoomId = "r", Code = "ABCDE", Host = 0, Seats = new List<SeatView>() }));
        check(passed.Count == 2 && passed[0] is ServerMsg.WalletUpdate && passed[1] is ServerMsg.RoomUpdate, "offline: wallet_update/room_update passed to the lobby");

        s.Handle(Wired(new ServerMsg.GameOver { MatchId = "m1", Winners = new List<int> { 1 }, Reason = EndReason.Resigned, RewardCoins = null }));
        check(over != null && s.IsOver && over.Winners.SequenceEqual(new[] { 1 }) && over.Reason == "resigned" && over.RewardCoins == null, "offline: game_over -> Ended");
        check(!socket.InMatch, "offline: after game_over the link is checked at the lobby's rate again");
        check(!over.Friendly, "offline: a match with no room and no kind is not a friendly");

        var room = OnlineSession.FromMatchFound(socket, (ServerMsg.MatchFound)Wired(new ServerMsg.MatchFound
            { MatchId = "m3", You = 0, Players = players, State = start, TurnSeconds = 20, RoomCode = "K7Q2P", Kind = MatchKind.Friendly }));
        GameOverInfo roomOver = null;
        room.Ended += i => roomOver = i;
        room.Handle(Wired(new ServerMsg.GameOver { MatchId = "m3", Winners = new List<int> { 0 }, Reason = EndReason.Finished }));
        check(room.IsFriendly && roomOver != null && roomOver.Friendly && roomOver.RewardCoins == null, "offline: a room's game_over ends as a friendly that paid nothing");
        check(room.KindName == "friendly" && OnlineSession.KindNameOf(MatchKind.Quick, null) == "quick" && OnlineSession.KindNameOf(null, "K7Q2P") == "friendly"
              && OnlineSession.KindNameOf(MatchKind.Tournament, "K7Q2P") == "tournament" && OnlineSession.KindNameOf(null, null) == "quick",
            "offline: match events name the kind the server gave (an older server's room code is a friendly)");
        room.Dispose();

        // A server from before rules versions sends no rules: it plays 1, which this core does not.
        // Telemetry hears of it once (a server deployed out of order is worth an alert).
        var heard = new HeardSink();
        Carrom.Game.Telemetry.Install(heard);
        Carrom.Game.Telemetry.Consent(new Carrom.Game.TelemetryConsent(true, true, null));
        var behind = OnlineSession.FromMatchFound(socket, (ServerMsg.MatchFound)Wired(new ServerMsg.MatchFound
            { MatchId = "m4", You = 0, Players = players, State = start, TurnSeconds = 20 }));
        Carrom.Game.Telemetry.Drain();
        Carrom.Game.Telemetry.Install(null);
        check(heard.Events.Count(e => e.name == Carrom.Game.EventNames.NetRulesMismatch) == 1
              && heard.Events.First(e => e.name == Carrom.Game.EventNames.NetRulesMismatch).p.Any(kv => kv.Key == "match_rules" && Equals(kv.Value, 1L))
              && heard.NonFatals.Count(t => t == "RulesMismatchMatch") == 1,
            "offline: a match on another rules version is one net_rules_mismatch event and one non-fatal");
        int animated = 0, shown = 0;
        behind.ShotResolved += _ => animated++;
        behind.StateReplaced += _ => shown++;
        var oldShot = start.Clone();
        var oldOutcome = Rules.ApplyShot(oldShot, shot);
        behind.Handle(Wired(new ServerMsg.ShotResult { Turn = 0, Player = 0, Shot = shot, Outcome = oldOutcome, State = oldShot, Hash = "0000000000000000" }));
        check(behind.RulesVersion == 1 && behind.PlaysOtherRules && animated == 0 && shown == 1 && behind.Desyncs == 0
              && StateHash.Of(behind.State) == StateHash.Of(oldShot),
            "offline: a match on another rules version shows the server's result unanimated and counts no desync");
        behind.Dispose();

        var resumed = OnlineSession.FromResume(socket, (ServerMsg.StateResume)Wired(new ServerMsg.StateResume
            { MatchId = "m2", You = 1, Players = players, State = after, TurnSeconds = 20, RemainingMs = 999 }));
        var t2 = new List<(int, long)>(); resumed.TurnStarted += (p, ms) => t2.Add((p, ms));
        resumed.Tick(0.016f); resumed.Tick(0.016f);
        check(resumed.Viewer == 1 && resumed.Seats[1].Kind == SeatKind.Local && t2.Count == 1 && t2[0] == (after.Turn, 999 - margin), "offline: FromResume announces the turn once on the first Tick");
        var newer = OnlineSession.FromMatchFound(socket, (ServerMsg.MatchFound)Wired(new ServerMsg.MatchFound { MatchId = "m3", You = 1, Players = players, State = start, TurnSeconds = 20 }));
        check(start.Turn != 1 && !newer.SubmitShot(shot) && !newer.AwaitingServer, "offline: a shot when it is not our turn is not taken");
        resumed.Dispose();
        check(socket.InMatch, "offline: an old match let go after a newer one started leaves the newer one's link check alone");
        newer.Dispose();
        check(!socket.InMatch, "offline: and the newer one's end returns it to the lobby's rate");

        check(MatchSocket.BackoffMs(1) == 400 && MatchSocket.BackoffMs(2) == 800 && MatchSocket.BackoffMs(6) == 12800 && MatchSocket.BackoffMs(9) == 12800, "offline: backoff 400ms*2^(n-1), capped at attempt 6");
        check(MatchSocket.SilentTooLong(11, inMatch: true) && !MatchSocket.SilentTooLong(9, inMatch: true) && !MatchSocket.SilentTooLong(30, inMatch: false)
              && MatchSocket.PingEvery(true) * 2 < MatchSocket.MatchSilenceSeconds && MatchSocket.MatchSilenceSeconds < 20,
            "offline: in a match a dead link is dropped within half a 20 s turn (two missed pongs), in the lobby only after 40 s");

        // app-config read as the game reads it: an old server's document (no room_cards) keeps the defaults.
        var old = AppConfig.From(Newtonsoft.Json.Linq.JObject.Parse("{\"config_version\":3,\"turn_seconds\":25,\"economy\":{\"win_coins\":60}}"));
        check(old.TurnSeconds == 25 && old.Economy.WinCoins == 60 && old.Economy.AdCoins == 50 && old.RoomCards.TopUpTo == 10 && old.RoomCards.PriceCoins == 100,
            "offline: app-config without room_cards keeps the compiled defaults");
        var four = AppConfig.From(Newtonsoft.Json.Linq.JObject.Parse("{\"room_cards\":{\"refill_when_below\":4,\"refill_to\":4,\"refill_step\":1}}"));
        check(four.RoomCards.TopUpTo == 4 && four.RoomCards.RefillSentence() == "While you hold fewer than 4, a free card comes back every 30 minutes.",
            $"offline: the old rule reads as the old rule ({four.RoomCards.RefillSentence()})");
    }
}

/// <summary>The events and non-fatals the online layer reports, as a telemetry sink hears them.</summary>
sealed class HeardSink : Carrom.Game.ITelemetrySink
{
    public readonly List<(string name, IReadOnlyList<KeyValuePair<string, object>> p)> Events = new List<(string, IReadOnlyList<KeyValuePair<string, object>>)>();
    public readonly List<string> NonFatals = new List<string>();
    public void Configure(bool analytics, bool crashes, string userId) { }
    public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters) => Events.Add((name, parameters));
    public void UserProperty(string name, string value) { }
    public void Key(string key, string value) { }
    public void Log(string line) { }
    public void NonFatal(Carrom.Game.NonFatalReport report) => NonFatals.Add(report.Type);
    public void Flush() { }
}
