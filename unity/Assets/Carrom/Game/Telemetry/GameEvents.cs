// The game's analytics that need more than one line: a match from its start
// to its end or its abandonment, with the shots, fouls, pots, simulation and
// planning times and frame rate folded into one match_end (never an event per
// shot); Journey stages as GA4's level_start/level_end; career events; the
// art painter's times. The table never calls these with anything it would not
// have anyway: App and MatchController hand over the session and the shots.
//
// Main thread, except PlannerTimed and Count (any thread).
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Services;

namespace Carrom.Game
{
    public static class GameEvents
    {
        sealed class MatchRun
        {
            public IMatchSession Session;
            public string Kind;
            public DateTime Started;
            public int Shots, MyShots, Fouls, Pots;
            public double SimMaxMs, SimTotalMs;
            public int SimCount;
            public long PlanMaxMs, PlanTotalMs;
            public int PlanCount;
            public readonly Dictionary<string, int> Counters = new Dictionary<string, int>();
            public bool Over;
        }

        public const int MaxArtEvents = 16;

        static readonly object Gate = new object();
        static MatchRun _run;
        static int _matches, _artEvents;
        static volatile bool _inMatch;
        static bool _boardArtMarked;

        /// <summary>A match is on the table (any thread may read it).</summary>
        public static bool InMatch => _inMatch;

        /// <summary>What kind of match a session is, as every match event names it.</summary>
        public static string KindOf(IMatchSession s)
        {
            switch (s)
            {
                case null: return "none";
                case IChallengeSession _: return "journey";
                // Someone else's tournament match on this table: watching, not playing.
                case ISpectatorSession _: return "spectate";
                case ICareerSession _: return "career";
                // The server's word for what the match pays: quick, friendly (a room's) or tournament.
                case OnlineSession o: return o.KindName;
                default: return s.Seats != null && s.Seats.Any(seat => seat.Kind == SeatKind.Computer) ? "computer" : "pass_play";
            }
        }

        /// <summary>App.StartSession: a match is starting on the table.</summary>
        public static void MatchStarted(IMatchSession session)
        {
            // A watch is not a match played: it has its own event (tournament_spectate), and a
            // match_start for it would count the players' match once per watcher.
            if (!Telemetry.Active || session == null || session is ISpectatorSession) return;
            try
            {
                if (_run != null && !_run.Over) MatchLeft(_run.Session, "new_match");
                var run = new MatchRun { Session = session, Kind = KindOf(session), Started = DateTime.UtcNow };
                lock (Gate) _run = run;
                _matches++;
                _inMatch = true;
                session.ShotResolved += r => OnShot(run, r);
                PerfStats.BeginMatch();
                var state = session.State;
                int level = 0;
                string style = null;
                foreach (var seat in session.Seats)
                    if (seat.Kind == SeatKind.Computer && seat.Level >= level)
                    {
                        level = seat.Level;
                        style = seat.Style;
                    }
                Analytics.Event(EventNames.MatchStart, ("kind", run.Kind), ("mode", state.Config.Mode), ("players", session.Seats.Length),
                    ("cpu_level", level), ("cpu_style", level > 0 ? style ?? "steady" : null), ("nth", _matches));
                if (session is IChallengeSession c) Analytics.Event(EventNames.LevelStart, ("level_name", c.StageId));
                if (session is ICareerSession k) Analytics.Event(EventNames.CareerEventStart, ("event_id", k.EventId));
                Crash.Key("in_match", true);
                Crash.Key("match_kind", run.Kind);
                Crash.Log($"match start: {run.Kind}, {state.Config.Mode}, {session.Seats.Length} players");
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        static void OnShot(MatchRun run, ResolvedShot r)
        {
            try
            {
                run.Shots++;
                if (r.Player == run.Session.Viewer) run.MyShots++;
                if (r.Outcome == null) return;
                if (r.Outcome.Foul) run.Fouls++;
                foreach (var id in r.Outcome.Pocketed)
                    if (id != Layout.Striker) run.Pots++;
            }
            catch (Exception)
            {
            }
        }

        /// <summary>MatchController: how long the table's replay of one shot took (ShotPlayer.Record, on the main thread).</summary>
        public static void ShotSimulated(double ms)
        {
            var run = _run;
            if (run == null) return;
            run.SimCount++;
            run.SimTotalMs += ms;
            if (ms > run.SimMaxMs) run.SimMaxMs = ms;
        }

        /// <summary>LocalSession: how long the computer took to plan one shot. Any thread.</summary>
        public static void PlannerTimed(long ms)
        {
            lock (Gate)
            {
                var run = _run;
                if (run == null) return;
                run.PlanCount++;
                run.PlanTotalMs += ms;
                if (ms > run.PlanMaxMs) run.PlanMaxMs = ms;
            }
        }

        /// <summary>
        /// Counts something in the current match; it goes in match_end under
        /// <paramref name="name"/> (snake_case: "ignored_taps", "aim_aborts"). Any thread.
        /// </summary>
        public static void Count(string name, int by = 1)
        {
            if (!Telemetry.Active || !Analytics.IsValidParameterName(name)) return;
            lock (Gate)
            {
                var run = _run;
                if (run == null || run.Over) return;
                run.Counters.TryGetValue(name, out int n);
                run.Counters[name] = n + by;
            }
        }

        /// <summary>MatchController.MatchEnded: the result is in.</summary>
        public static void MatchEnded(GameOverInfo info, IMatchSession session)
        {
            var run = _run;
            if (!Telemetry.Active || run == null || run.Session != session || run.Over) return;
            try
            {
                run.Over = true;
                _inMatch = false;
                var frames = PerfStats.EndMatch();
                int me = session.Viewer;
                string result = info?.Winners == null || info.Winners.Length == 0 ? "none"
                    : me < 0 ? "pass_play"
                    : Array.IndexOf(info.Winners, me) >= 0 ? "win" : "loss";
                var p = new List<(string, object)>
                {
                    ("kind", run.Kind), ("mode", session.State.Config.Mode), ("players", session.Seats.Length),
                    ("result", result), ("reason", info?.Reason ?? "unknown"),
                    ("shots", run.Shots), ("my_shots", run.MyShots), ("fouls", run.Fouls), ("pots", run.Pots),
                    ("secs", (long)(DateTime.UtcNow - run.Started).TotalSeconds),
                    ("sim_ms_max", Math.Round(run.SimMaxMs, 1)),
                    ("sim_ms_avg", run.SimCount > 0 ? Math.Round(run.SimTotalMs / run.SimCount, 1) : 0.0),
                };
                if (session is OnlineSession online) p.Add(("desyncs", online.Desyncs));
                if (frames != null && frames.Frames > 0)
                {
                    p.Add(("fps_avg", Math.Round(frames.AverageFps, 1)));
                    p.Add(("slow_pct", Math.Round(frames.SlowPercent, 1)));
                    p.Add(("jank", frames.Jank));
                    p.Add(("worst_ms", (long)frames.WorstMs));
                }
                lock (Gate)
                {
                    if (run.PlanCount > 0)
                    {
                        p.Add(("plan_ms_max", run.PlanMaxMs));
                        p.Add(("plan_ms_avg", run.PlanTotalMs / run.PlanCount));
                    }
                    // Other tracks' counters go last: past GA4's 25 parameters they are what is cut.
                    foreach (var kv in run.Counters) p.Add((kv.Key, kv.Value));
                }
                Analytics.Event(EventNames.MatchEnd, p.ToArray());
                PerfStats.ReportMatch(run.Kind, frames);
                if (session is IChallengeSession c)
                    Analytics.Event(EventNames.LevelEnd, ("level_name", c.StageId), ("success", info != null && info.Stars > 0),
                        ("stars", info?.Stars ?? 0), ("shots", c.ShotsUsed));
                if (session is ICareerSession k) Analytics.Event(EventNames.CareerEventEnd, ("event_id", k.EventId), ("result", result));
                Crash.Key("in_match", false);
                Crash.Log($"match end: {result} after {run.Shots} shots");
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>
        /// The player left a match before its result (<paramref name="via"/>: "home", "new_match").
        /// Nothing when the match had already ended.
        /// </summary>
        public static void MatchLeft(IMatchSession session, string via)
        {
            var run = _run;
            if (!Telemetry.Active || run == null || run.Session != session || run.Over) return;
            try
            {
                run.Over = true;
                _inMatch = false;
                PerfStats.ReportMatch(run.Kind, PerfStats.EndMatch());
                Analytics.Event(EventNames.MatchQuit, ("kind", run.Kind), ("shots", run.Shots), ("via", via),
                    ("secs", (long)(DateTime.UtcNow - run.Started).TotalSeconds));
                Crash.Key("in_match", false);
                Crash.Log($"match left ({via}) after {run.Shots} shots");
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// ArtCache: a texture set finished painting (key "board:classic:2048" and the like).
        /// The first board also marks the start-up phase board_art.
        /// </summary>
        public static void ArtPainted(string key, long paintMs, double uploadMs, bool ok)
        {
            if (!Telemetry.Active || string.IsNullOrEmpty(key)) return;
            try
            {
                string[] parts = key.Split(':');
                string what = parts[0];
                if (what == "board" && !_boardArtMarked)
                {
                    _boardArtMarked = true;
                    StartupTimings.Mark("board_art");
                }
                if (!Telemetry.PerfSampled || _artEvents >= MaxArtEvents) return;
                _artEvents++;
                int size = parts.Length > 2 && int.TryParse(parts[parts.Length - 1], out int s) ? s : 0;
                Analytics.Event(EventNames.ArtPaint, ("what", what), ("size", size), ("paint_ms", paintMs),
                    ("upload_ms", Math.Round(uploadMs, 1)), ("ok", ok), ("in_match", _inMatch));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>A sign-in's outcome: method guest|device|play_games, flow launch|button|link|switch|age_gate, status ok|cancelled|failed|….</summary>
        public static void SignIn(string method, string flow, string status, string code = null)
        {
            Analytics.Event(EventNames.SignInResult, ("method", method), ("flow", flow), ("status", status), ("code", code));
            Crash.Log($"sign-in {method}/{flow}: {status}{(code == null ? "" : " " + code)}");
        }

        /// <summary>One rewarded-ad step (AdFunnel.Step) as rewarded_ad: what the ads funnel in docs/analytics.md counts.</summary>
        public static void AdStep(in Services.Online.AdFunnelStep step) =>
            Analytics.Event(EventNames.RewardedAd, ("step", step.Step), ("reward", step.Reward), ("placement", step.Placement), ("detail", step.Detail));

        /// <summary>
        /// One Play Games step (SignInLog.Reported) as sign_in_result: method play_games, the flow
        /// that started it and the step, SignInLog's one-word outcome, and Google's status code or
        /// the server's HTTP status. A failure outside the player's hands is a non-fatal too.
        /// </summary>
        public static void PlayGamesStep(in SignInOutcome o)
        {
            string step = SignInLog.Name(o.Step);
            Analytics.Event(EventNames.SignInResult, ("method", "play_games"), ("flow", o.Flow), ("step", step), ("status", o.Classification),
                ("code", o.Code >= 0 ? o.Code.ToString(System.Globalization.CultureInfo.InvariantCulture) : null), ("ui", o.ShownUi), ("ms", o.ElapsedMs));
            if (!SignInNeedsReport(o)) return;
            // Detail is Google's or the server's own words: Crash scrubs and cuts it.
            Crash.Failure("PlayGamesSignIn", $"{step}: {o.Classification} (code {o.Code}){(string.IsNullOrEmpty(o.Detail) ? "" : " " + o.Detail)}",
                "sign_in." + step, ("flow", o.Flow), ("outcome", o.Classification), ("code", o.Code), ("ui", o.ShownUi));
        }

        /// <summary>
        /// A Play Games step that failed for a reason the player cannot fix: the console's setup
        /// (misconfigured), Google or the server refusing (failed), or a call that never answered
        /// (timeout). A backed-out screen, no network, an old Play services or a phone without
        /// Play Games is the player's world working as it should, not a fault to report.
        /// </summary>
        public static bool SignInNeedsReport(in SignInOutcome o) =>
            o.IsFailure && (o.Status == PlayGamesStatus.Misconfigured || o.Status == PlayGamesStatus.Failed || o.Status == PlayGamesStatus.Timeout);

        /// <summary>"Online quick match" → "online_quick_match": a feature or label as a parameter value.</summary>
        public static string Slug(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var chars = new List<char>(text.Length);
            foreach (char c in text.Trim().ToLowerInvariant())
            {
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') chars.Add(c);
                else if (chars.Count > 0 && chars[chars.Count - 1] != '_') chars.Add('_');
            }
            while (chars.Count > 0 && chars[chars.Count - 1] == '_') chars.RemoveAt(chars.Count - 1);
            return new string(chars.ToArray());
        }
    }
}
