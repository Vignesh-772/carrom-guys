// Managed stack traces as frames Crashlytics can group. The same failure
// arrives in several dialects: Unity's log ("Ns.Type:Method (args) (at
// file:line)", and "Ns.Type.Method (args)" for exceptions), Mono and IL2CPP's
// Exception.StackTrace ("at Ns.Type.Method (args) [0x00000] in <hash>:0"),
// and .NET's ("at Ns.Type.Method(args) in /path/file.cs:line 12"). All of them
// read as the same frames here, with the compiler's async and lambda types
// folded back into the method a person wrote, so a failure caught by
// .Forget and the same one seen by the log hook share a signature.
//
// Pure managed code with no Unity API, so the tests run the dialects directly.
using System;
using System.Collections.Generic;
using System.Text;

namespace Carrom.Game
{
    public static class ManagedStack
    {
        /// <summary>The frames of a stack trace in any of the dialects above; lines that are not frames are skipped.</summary>
        public static List<ManagedFrame> Parse(string stack)
        {
            var frames = new List<ManagedFrame>();
            if (string.IsNullOrEmpty(stack)) return frames;
            foreach (var raw in stack.Split('\n'))
                if (TryParseLine(raw, out var frame)) frames.Add(frame);
            return frames;
        }

        public static bool TryParseLine(string raw, out ManagedFrame frame)
        {
            frame = default;
            if (raw == null) return false;
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("---", StringComparison.Ordinal) || line.StartsWith("Rethrow as", StringComparison.Ordinal)) return false;
            if (line.StartsWith("at ", StringComparison.Ordinal)) line = line.Substring(3).TrimStart();

            string file = null;
            int lineNo = 0;
            // Unity: "... (at Assets/Carrom/Game/App.cs:55)"
            int at = line.LastIndexOf(" (at ", StringComparison.Ordinal);
            if (at >= 0 && line.EndsWith(")", StringComparison.Ordinal))
            {
                SplitLocation(line.Substring(at + 5, line.Length - at - 6), out file, out lineNo);
                line = line.Substring(0, at);
            }
            else
            {
                // Mono/IL2CPP: "... [0x0001c] in <hash>:0"; .NET: "... in /path/File.cs:line 12"
                int il = line.IndexOf(" [0x", StringComparison.Ordinal);
                int inAt = line.LastIndexOf(" in ", StringComparison.Ordinal);
                if (inAt >= 0 && inAt > line.IndexOf('('))
                {
                    SplitLocation(line.Substring(inAt + 4), out file, out lineNo);
                    line = line.Substring(0, inAt);
                }
                if (il >= 0 && il < line.Length) line = line.Substring(0, il);
            }

            int paren = line.IndexOf('(');
            string head = (paren >= 0 ? line.Substring(0, paren) : line).Trim();
            // A generic method's arguments: "Ns.Type.Method[T]".
            if (head.EndsWith("]", StringComparison.Ordinal))
            {
                int open = head.LastIndexOf('[');
                if (open > 0) head = head.Substring(0, open);
            }
            if (head.Length == 0 || head.IndexOf(' ') >= 0) return false;

            string type, method;
            int colon = head.LastIndexOf(':');
            if (colon > 0)
            {
                type = head.Substring(0, colon);
                method = head.Substring(colon + 1);
            }
            else if (head.EndsWith("..ctor", StringComparison.Ordinal) || head.EndsWith("..cctor", StringComparison.Ordinal))
            {
                int dots = head.LastIndexOf("..", StringComparison.Ordinal);
                type = head.Substring(0, dots);
                method = head.Substring(dots + 1);
            }
            else
            {
                int dot = head.LastIndexOf('.');
                if (dot <= 0 || dot == head.Length - 1) return false;
                type = head.Substring(0, dot);
                method = head.Substring(dot + 1);
            }
            if (type.Length == 0 || method.Length == 0) return false;
            Fold(ref type, ref method);
            frame = new ManagedFrame(type, method, file, lineNo);
            return true;
        }

        /// <summary>"file:12", "file:line 12" or "&lt;hash&gt;:0"; a hash is no file at all.</summary>
        static void SplitLocation(string location, out string file, out int line)
        {
            file = null;
            line = 0;
            location = location.Trim();
            int colon = location.LastIndexOf(':');
            if (colon <= 0) return;
            string number = location.Substring(colon + 1).Trim();
            if (number.StartsWith("line ", StringComparison.Ordinal)) number = number.Substring(5);
            int.TryParse(number, out line);
            file = location.Substring(0, colon);
            if (file.StartsWith("<", StringComparison.Ordinal) || file.Length == 0) file = null;
        }

        /// <summary>
        /// Folds the compiler's types back into the code a person wrote: an async method's
        /// "Type+&lt;Join&gt;d__23.MoveNext" is Type.Join, a lambda's "Type+&lt;&gt;c.&lt;Register&gt;b__3_0"
        /// is Type.Register. Nested types are joined by "+" whichever of "+", "/" (IL2CPP)
        /// or "." (.NET, before a compiler-made name) the runtime wrote.
        /// </summary>
        public static void Fold(ref string type, ref string method)
        {
            type = type.Replace('/', '+').Replace(".<", "+<");
            string fromType = null;
            int plus;
            while ((plus = type.LastIndexOf('+')) >= 0 && plus + 1 < type.Length && type[plus + 1] == '<')
            {
                string nested = type.Substring(plus + 1);
                int close = nested.IndexOf('>');
                if (close > 1 && fromType == null) fromType = nested.Substring(1, close - 1);
                type = type.Substring(0, plus);
            }
            if (method.Length > 1 && method[0] == '<')
            {
                int close = method.IndexOf('>');
                if (close > 1) method = method.Substring(1, close - 1);
            }
            else if ((method == "MoveNext" || method == "SetResult" || method == "Invoke") && fromType != null)
            {
                method = fromType;
            }
        }

        /// <summary>The game's own frames: those a person here wrote, the telemetry itself excepted.</summary>
        public static bool IsAppFrame(ManagedFrame f) =>
            f.Type != null && f.Type.StartsWith("Carrom.", StringComparison.Ordinal) && !IsTelemetryFrame(f);

        static bool IsTelemetryFrame(ManagedFrame f) =>
            f.Type == "Carrom.Game.Crash" || f.Type == "Carrom.Game.AwaitableExtensions" || f.Type == "Carrom.Game.TelemetryHooks"
            || f.Type == "Carrom.Game.Telemetry" || f.Type == "Carrom.Game.ManagedStack";

        /// <summary>Frames that only say how the log was written (Debug.Log and its machinery).</summary>
        static bool IsLoggingFrame(ManagedFrame f) =>
            f.Type != null && (f.Type.StartsWith("UnityEngine.Debug", StringComparison.Ordinal)
                               || f.Type == "UnityEngine.StackTraceUtility" || f.Type == "UnityEngine.Logger"
                               || f.Type == "UnityEngine.DebugLogHandler");

        /// <summary>The frames to send: logging and telemetry machinery removed, at most <paramref name="max"/>.</summary>
        public static IReadOnlyList<ManagedFrame> ForReport(IReadOnlyList<ManagedFrame> frames, int max)
        {
            var kept = new List<ManagedFrame>();
            if (frames == null) return kept;
            foreach (var f in frames)
            {
                if (IsLoggingFrame(f) || IsTelemetryFrame(f)) continue;
                kept.Add(f);
                if (kept.Count >= max) break;
            }
            return kept;
        }

        /// <summary>
        /// What makes two failures the same: the type, where it was caught, and the first three
        /// of the game's frames by method (lines move between builds; methods rarely do). With
        /// none of the game's frames, the message stands in, its numbers and ids blanked.
        /// </summary>
        public static string Signature(string type, string where, IReadOnlyList<ManagedFrame> frames, string message)
        {
            // Unity's log names an exception by its short name, Exception.GetType() by its full
            // one: the same failure seen both ways is still one.
            type ??= "";
            int dot = type.LastIndexOf('.');
            if (dot >= 0) type = type.Substring(dot + 1);
            var sb = new StringBuilder(type).Append('|').Append(where ?? "");
            int taken = 0;
            if (frames != null)
                foreach (var f in frames)
                {
                    if (!IsAppFrame(f)) continue;
                    sb.Append('|').Append(f.Type).Append('.').Append(f.Method);
                    if (++taken == 3) break;
                }
            if (taken == 0) sb.Append('|').Append(Shape(message, 80));
            return sb.ToString();
        }

        /// <summary>A message with its digits, hex runs and ids blanked, so "turn 12" and "turn 13" read alike.</summary>
        public static string Shape(string message, int max)
        {
            if (string.IsNullOrEmpty(message)) return "";
            var sb = new StringBuilder(Math.Min(message.Length, max));
            bool inNumber = false;
            foreach (char c in message)
            {
                if (sb.Length >= max) break;
                bool digit = c >= '0' && c <= '9';
                if (digit)
                {
                    if (!inNumber) sb.Append('#');
                    inNumber = true;
                    continue;
                }
                bool hex = c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';
                // A run like "3fa9c0" stays one '#': hex letters right after a number join it.
                if (inNumber && hex) continue;
                inNumber = false;
                if (c == '\n' || c == '\r') break;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
