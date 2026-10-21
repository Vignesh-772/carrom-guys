// Crashlytics non-fatals, custom keys and breadcrumbs, the game's side. An
// unexpected failure the game survives (an exception a catch swallowed, a
// replay that disagreed with the server, a painter that threw) is reported
// here so it reaches a dashboard instead of only the phone's log.
//
// A session reports each failure once: two reports are the same failure when
// they share a signature (the type, where it was caught, and the first three
// frames of the game's own code); repeats are only counted. At most SessionCap
// different failures are sent per launch (Crashlytics keeps eight a session
// anyway); the rest are counted in the key nonfatals_dropped.
//
// Safe from any thread and never throws or logs: a log line would come back
// through the crash hook and report itself.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace Carrom.Game
{
    public static class Crash
    {
        public const int MaxMessage = 600;
        public const int MaxBreadcrumb = 300;
        public const int MaxFrames = 48;
        const int Ring = 32;

        /// <summary>Distinct non-fatals sent per launch at most (ClientConfig's nonfatal_session_cap).</summary>
        public static int SessionCap = 8;

        static readonly object Gate = new object();
        static readonly Dictionary<string, int> Seen = new Dictionary<string, int>();
        static readonly string[] Crumbs = new string[Ring];
        static int _crumb;
        static int _reported, _repeats, _dropped;

        [ThreadStatic] static bool _quiet;

        /// <summary>Distinct reports queued this launch.</summary>
        public static int Reported => _reported;
        /// <summary>Reports that matched one already sent.</summary>
        public static int Repeats => _repeats;
        /// <summary>New failures past the session cap.</summary>
        public static int Dropped => _dropped;

        /// <summary>True while the current thread is logging a failure it has already reported (the log hook skips it).</summary>
        public static bool Quiet => _quiet;

        /// <summary>Forget the session's reports and breadcrumbs (tests).</summary>
        public static void Reset()
        {
            lock (Gate)
            {
                Seen.Clear();
                Array.Clear(Crumbs, 0, Crumbs.Length);
                _crumb = 0;
                _reported = _repeats = _dropped = 0;
            }
        }

        /// <summary>A breadcrumb: the last lines before a report travel with it.</summary>
        public static void Log(string line)
        {
            if (!Telemetry.Active || string.IsNullOrEmpty(line)) return;
            try
            {
                line = TelemetryScrub.Text(line, MaxBreadcrumb);
                lock (Gate)
                {
                    Crumbs[_crumb % Ring] = line;
                    _crumb++;
                }
                Telemetry.EnqueueCrash(sink => sink.Log(line));
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>The newest breadcrumbs, oldest first (the watchdog's report carries them).</summary>
        public static string[] RecentBreadcrumbs(int count)
        {
            lock (Gate)
            {
                int n = Math.Min(Math.Min(count, Ring), _crumb);
                var lines = new string[n];
                for (int i = 0; i < n; i++) lines[i] = Crumbs[(_crumb - n + i) % Ring];
                return lines;
            }
        }

        /// <summary>The last breadcrumb, or null.</summary>
        public static string LastBreadcrumb
        {
            get
            {
                lock (Gate) return _crumb == 0 ? null : Crumbs[(_crumb - 1) % Ring];
            }
        }

        /// <summary>A custom key every later report of this launch carries (the screen, the build, the match).</summary>
        public static void Key(string key, object value)
        {
            if (!Telemetry.Active || string.IsNullOrEmpty(key)) return;
            string text = Text(value);
            Telemetry.EnqueueCrash(sink => sink.Key(key, text));
        }

        /// <summary>
        /// An exception the game caught and survived. <paramref name="where"/> names the place
        /// ("online.join", "art.paint"); <paramref name="keys"/> go on this report only.
        /// </summary>
        public static void Report(Exception e, string where, params (string key, object value)[] keys)
        {
            if (!Telemetry.Active || e == null) return;
            try
            {
                e = Innermost(e);
                var frames = ManagedStack.Parse(e.StackTrace);
                Queue(e.GetType().FullName, e.Message, frames, where, keys);
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>
        /// A failure that is not an exception: a replay that disagreed, a planner that planned a
        /// foul, a frame nobody could read. Crashlytics groups these by type and where.
        /// </summary>
        public static void Failure(string type, string message, string where, params (string key, object value)[] keys)
        {
            if (!Telemetry.Active || string.IsNullOrEmpty(type)) return;
            try
            {
                Queue(type, message, Array.Empty<ManagedFrame>(), where, keys);
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>
        /// What Unity logged as an exception or an error (the log hook). The exception's type is
        /// the condition's first word; an error is a LoggedError.
        /// </summary>
        public static void FromLog(string condition, string stackTrace, bool exception)
        {
            if (!Telemetry.Active || _quiet) return;
            try
            {
                condition ??= "";
                string type = "LoggedError", message = condition;
                if (exception)
                {
                    type = "UnhandledException";
                    int colon = condition.IndexOf(": ", StringComparison.Ordinal);
                    string head = colon > 0 ? condition.Substring(0, colon) : condition;
                    if (head.Length > 0 && head.IndexOf(' ') < 0)
                    {
                        type = head;
                        message = colon > 0 ? condition.Substring(colon + 2) : "";
                    }
                }
                Queue(type, message, ManagedStack.Parse(stackTrace), "log", null);
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>
        /// Builds the report a direct send needs (the watchdog, a dying thread) and counts it
        /// against the session like any other. Null when it repeats one or the cap is reached.
        /// </summary>
        public static NonFatalReport Build(string type, string message, IReadOnlyList<ManagedFrame> frames, string where, params (string key, object value)[] keys)
        {
            if (!Telemetry.Active) return null;
            try
            {
                return Admit(type, message, frames ?? Array.Empty<ManagedFrame>(), where, keys);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Runs <paramref name="log"/> with the log hook told to skip it: for a failure already reported.</summary>
        public static void Quietly(Action log)
        {
            bool was = _quiet;
            _quiet = true;
            try
            {
                log?.Invoke();
            }
            finally
            {
                _quiet = was;
            }
        }

        static void Queue(string type, string message, IReadOnlyList<ManagedFrame> frames, string where, (string key, object value)[] keys)
        {
            var report = Admit(type, message, frames, where, keys);
            if (report != null) Telemetry.EnqueueCrash(sink => sink.NonFatal(report));
        }

        static NonFatalReport Admit(string type, string message, IReadOnlyList<ManagedFrame> frames, string where, (string key, object value)[] keys)
        {
            type = string.IsNullOrEmpty(type) ? "Unknown" : type;
            where = string.IsNullOrEmpty(where) ? "unknown" : where;
            string signature = ManagedStack.Signature(type, where, frames, message);
            int dropped;
            lock (Gate)
            {
                if (Seen.TryGetValue(signature, out int n))
                {
                    Seen[signature] = n + 1;
                    _repeats++;
                    return null;
                }
                if (Seen.Count >= SessionCap)
                {
                    dropped = ++_dropped;
                }
                else
                {
                    Seen[signature] = 1;
                    _reported++;
                    dropped = -1;
                }
            }
            if (dropped >= 0)
            {
                Key("nonfatals_dropped", dropped);
                return null;
            }

            var trimmed = ManagedStack.ForReport(frames, MaxFrames);
            // Crashlytics groups by the stack; a failure with none is grouped by where it was noticed.
            if (trimmed.Count == 0) trimmed = new[] { new ManagedFrame("Carrom.Noticed." + Identifier(where), Identifier(type)) };
            var reportKeys = new Dictionary<string, string> { ["where"] = where };
            string screen = Analytics.CurrentScreen;
            if (screen != null) reportKeys["screen_at_report"] = screen;
            if (keys != null)
                foreach (var (key, value) in keys)
                    if (!string.IsNullOrEmpty(key) && reportKeys.Count < 24) reportKeys[key] = Text(value);
            return new NonFatalReport
            {
                Type = type,
                Message = TelemetryScrub.Text(message ?? "", MaxMessage),
                Frames = trimmed,
                Keys = reportKeys,
                Signature = signature,
            };
        }

        /// <summary>The exception that says what went wrong: the one inside a lone wrapper.</summary>
        static Exception Innermost(Exception e)
        {
            for (int depth = 0; depth < 8; depth++)
            {
                if (e is AggregateException a && a.InnerExceptions.Count == 1) e = a.InnerExceptions[0];
                else if (e is System.Reflection.TargetInvocationException t && t.InnerException != null) e = t.InnerException;
                else if (e is TypeInitializationException ti && ti.InnerException != null) e = ti.InnerException;
                else break;
            }
            return e;
        }

        static string Identifier(string s)
        {
            var chars = (s ?? "").ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_') chars[i] = '_';
            return chars.Length == 0 ? "unknown" : new string(chars);
        }

        static string Text(object value)
        {
            switch (value)
            {
                case null: return "";
                case bool b: return b ? "true" : "false";
                case string s: return TelemetryScrub.Text(s, 1000);
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return TelemetryScrub.Text(value.ToString(), 1000);
            }
        }
    }
}
