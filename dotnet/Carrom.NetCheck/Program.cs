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

class Player
{
    public string Name, Token;
    public MatchSocket Socket;
    public OnlineSession Session;
    public bool WantShot, ReplacedEvent;
    public int Shots, Resolved, Replaced, Skipped, AimsSeen, Turns;
    public GameOverInfo Over;
    /// <summary>This player's own game_over, as OnlineSession.Settled raised it.</summary>
    public ServerMsg.GameOver Settled;
    public List<string> Notices = new List<string>();
    public List<ServerMsg> Aside = new List<ServerMsg>();
}

static class Program
{
    static int failures;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }
    static string Url(string token, int build = 1, int rules = Params.RulesVersion) => $"{Http.Ws}/ws?token={Uri.EscapeDataString(token)}&platform=android&build={build}&rules={rules}";

    static void Pump(MatchSocket s, Action<ServerMsg> onMsg = null) { while (s.TryDequeue(out var m)) onMsg?.Invoke(m); }

    static bool Until(Func<bool> cond, double seconds, Action pump)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds) { pump(); if (cond()) return true; Thread.Sleep(10); }
        return cond();
    }

    static async Task<int> Main(string[] args)
    {
        Offline.Run(Check);
        MainThread.Run(() => OfflineProgress.Run(Check));
        if (args.Length > 0 && args[0] == "offline") { Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED"); return failures == 0 ? 0 : 1; }
        var a = await Http.Guest("NetCheckA");
        var b = await Http.Guest("NetCheckB");
        await Rest.Run(a, b, Check);
        await Accounts.Run(Check);
        // On one thread, as in Unity: the progression service is main-thread only.
        MainThread.Run(() => Progress.Run(Check));
        MainThread.Run(() => Service.Run(Check));

        // ---- close codes ----
        var bad = new MatchSocket(() => Task.FromResult(Url("garbage")), () => Task.FromResult(false));
        bool expired = false; bad.SessionExpired += () => expired = true; bad.Start();
        Until(() => expired, 10, () => Pump(bad));
        Check(expired && !bad.IsRunning, "close 4002 + refresh refused -> SessionExpired, socket stopped");

        int refreshes = 0; bool expired2 = false;
        var bad2 = new MatchSocket(() => Task.FromResult(Url("garbage")), () => { refreshes++; return Task.FromResult(true); });
        bad2.SessionExpired += () => expired2 = true; bad2.Start();
        Until(() => expired2, 15, () => Pump(bad2));
        Check(expired2 && refreshes == 2, $"4002 loop is bounded: {refreshes} refreshes then SessionExpired");

        bool update = false;
        var old = new MatchSocket(() => Task.FromResult(Url((string)a["access_token"], build: 0)), () => Task.FromResult(true));
        old.UpdateRequired += () => update = true; old.Start();
        Until(() => update, 10, () => Pump(old));
        Check(update && !old.IsRunning, "close 4001 (build 0) -> UpdateRequired, socket stopped");

        // A version no server plays yet: 4006, naming both, with this app the one ahead.
        RulesRefusal? refused = null; bool unsupported = false;
        var ahead = new MatchSocket(() => Task.FromResult(Url((string)a["access_token"], rules: 999)), () => Task.FromResult(true));
        ahead.RulesUnsupported += r => { unsupported = true; refused = r; }; ahead.Start();
        Until(() => unsupported, 10, () => Pump(ahead));
        Check(unsupported && !ahead.IsRunning && refused?.Yours == 999 && refused?.AppBehind == false,
            $"close 4006 (rules 999) -> RulesUnsupported ({refused}), the server behind, socket stopped");

        await Match.Run(a, b, Check);
        Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        return failures == 0 ? 0 : 1;
    }
}
