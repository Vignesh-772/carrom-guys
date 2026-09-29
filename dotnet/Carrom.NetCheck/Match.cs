using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Newtonsoft.Json.Linq;

static class Match
{
    static string Url(string token) => $"{Http.Ws}/ws?token={Uri.EscapeDataString(token)}&platform=android&build=1";

    static Player Make(JToken signIn, string name)
    {
        var p = new Player { Name = name, Token = (string)signIn["access_token"] };
        p.Socket = new MatchSocket(() => Task.FromResult(Url(p.Token)), () => Task.FromResult(true));
        p.Socket.Replaced += () => p.ReplacedEvent = true;
        return p;
    }

    static void Wire(Player p, Player other)
    {
        var s = p.Session;
        s.TurnStarted += (player, ms) => { p.Turns++; if (player == s.Viewer) p.WantShot = true; };
        s.ShotResolved += r =>
        {
            p.Resolved++;
            if (r.Before.ShotNumber + 1 != r.After.ShotNumber) Console.WriteLine($"FAIL {p.Name}: Before/After shot numbers {r.Before.ShotNumber}/{r.After.ShotNumber}");
            if (StateHash.Of(r.After) != StateHash.Of(s.State)) Console.WriteLine($"FAIL {p.Name}: After != State");
        };
        s.AimChanged += (player, aim) => p.AimsSeen++;
        s.TurnSkipped += (player, st) => p.Skipped++;
        s.StateReplaced += st => p.Replaced++;
        s.Notice += t => { p.Notices.Add(t); Console.WriteLine($"  [{p.Name} notice] {t}"); };
        s.Ended += info => { p.Over = info; Console.WriteLine($"  [{p.Name}] ended: winners [{string.Join(",", info.Winners)}] {info.Reason} reward {info.RewardCoins}"); };
    }

    static void Step(Player p, Player other, int seed)
    {
        if (p.Session == null)
        {
            while (p.Socket.TryDequeue(out var m))
            {
                if (m is ServerMsg.MatchFound mf)
                {
                    p.Session = OnlineSession.FromMatchFound(p.Socket, mf, x => p.Aside.Add(x));
                    Wire(p, other);
                    Console.WriteLine($"  [{p.Name}] match {mf.MatchId} as player {mf.You}, seats: {string.Join(", ", p.Session.Seats.Select(x => x.Name + "/" + x.Kind))}");
                    break;
                }
            }
            return;
        }
        p.Session.Tick(0.016f);
        var st = p.Session.State;
        if (p.WantShot && !p.Session.IsOver && st.Turn == p.Session.Viewer && !p.Session.AwaitingServer)
        {
            p.WantShot = false;
            var plan = ShotPlanner.Plan(st.Clone(), 2, seed);
            for (int i = 0; i < 5; i++) p.Session.ReportAim(plan);
            p.Session.SubmitShot(plan);
            p.Shots++;
        }
    }

    public static async Task Run(JToken a, JToken b, Action<bool, string> check)
    {
        await Task.Yield();
        var A = Make(a, "A");
        var B = Make(b, "B");
        A.Socket.Start();
        B.Socket.Start();
        var sw = Stopwatch.StartNew();
        while (!(A.Socket.IsConnected && B.Socket.IsConnected) && sw.Elapsed.TotalSeconds < 10) Thread.Sleep(20);
        check(A.Socket.IsConnected && B.Socket.IsConnected, "both sockets connect");
        A.Socket.Send(new ClientMsg.QueueJoin { Mode = Mode.Freestyle, Players = 2 });
        Thread.Sleep(50);
        B.Socket.Send(new ClientMsg.QueueJoin { Mode = Mode.Freestyle, Players = 2 });

        bool dropped = false, resigned = false;
        int seed = 1;
        sw.Restart();
        while (sw.Elapsed.TotalMinutes < 6)
        {
            Step(A, B, seed++);
            Step(B, A, seed++);
            int played = A.Resolved;
            if (!dropped && played >= 5 && B.Session != null && !B.Session.AwaitingServer)
            {
                dropped = true;
                Console.WriteLine("  -- dropping B's socket and reconnecting --");
                B.Socket.Stop();
                Thread.Sleep(300);
                B.Socket.Start();
            }
            if (!resigned && played >= 150 && A.Session != null && !A.Session.IsOver)
            {
                resigned = true;
                Console.WriteLine("  -- A resigns --");
                A.Session.Resign();
            }
            if (A.Over != null && B.Over != null) break;
            Thread.Sleep(5);
        }
        Thread.Sleep(500);
        Pump(A); Pump(B);

        int desyncs = (A.Session?.Desyncs ?? 0) + (B.Session?.Desyncs ?? 0);
        Console.WriteLine($"  shots A {A.Shots} B {B.Shots}; resolved A {A.Resolved} B {B.Resolved}; skipped A {A.Skipped} B {B.Skipped}; " +
                          $"replaced A {A.Replaced} B {B.Replaced}; aims seen A {A.AimsSeen} B {B.AimsSeen}; turns A {A.Turns} B {B.Turns}; desyncs {desyncs}");
        check(A.Over != null && B.Over != null, "both players got game_over (Ended)");
        check(A.Resolved > 5 && Math.Abs(A.Resolved - B.Resolved) <= 1, $"every shot resolved on both sides (A {A.Resolved}, B {B.Resolved}; one may be lost to the drop)");
        check(desyncs == 0, $"local replay hash == server hash on every shot ({A.Resolved + B.Resolved} replays)");
        check(B.Replaced >= 1, "B got state_resume after the drop (StateReplaced)");
        check(A.Notices.Any(n => n.Contains("disconnected")) && A.Notices.Any(n => n.Contains("is back")), "A was told B dropped and came back");
        check(A.AimsSeen + B.AimsSeen > 0 && A.AimsSeen <= B.Shots + 1 && B.AimsSeen <= A.Shots + 1, "aim relayed, throttled to one per burst");
        var winner = A.Over?.Winners.Contains(A.Session.Viewer) == true ? A : B;
        check(winner.Over?.RewardCoins > 0, $"winner {winner.Name} rewarded {winner.Over?.RewardCoins} coins");
        check(winner.Aside.Any(m => m is ServerMsg.WalletUpdate) || HasWalletUpdate(winner), "winner's wallet_update left for the lobby");
        check(StateHash.Of(A.Session.State) == StateHash.Of(B.Session.State), "both ended on the same state");

        // 4005: a second socket for A replaces the first.
        var A2 = new MatchSocket(() => Task.FromResult(Url(A.Token)), () => Task.FromResult(true));
        A2.Start();
        sw.Restart();
        while (!(A.ReplacedEvent && A2.IsConnected) && sw.Elapsed.TotalSeconds < 10) { Pump(A); Pump(A2); Thread.Sleep(20); }
        check(A.ReplacedEvent && !A.Socket.IsRunning && A2.IsConnected, "close 4005 -> Replaced, old socket stopped, new one live");
        A2.Stop(); B.Socket.Stop();
    }

    static readonly List<ServerMsg> Drained = new List<ServerMsg>();
    static void Pump(Player p) { while (p.Socket.TryDequeue(out var m)) { Drained.Add(m); p.Aside.Add(m); } }
    static void Pump(MatchSocket s) { while (s.TryDequeue(out var m)) Drained.Add(m); }
    static bool HasWalletUpdate(Player p) => p.Aside.Any(m => m is ServerMsg.WalletUpdate);
    static int CountLostToDrop(Player b) => 0;
}
