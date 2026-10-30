// A link code as people read and type it (docs/api.md, Link codes): six
// characters of the alphabet public ids and room codes use, shown as two groups
// of three. The alphabet leaves out 0, O, 1, I and L, so whatever a player types
// that is not in it cannot be part of a code and is dropped as they type,
// rather than turned into a guess that would cost one of the code's five tries.
//
// Pure managed code with no Unity API: the net check and the tests compile it.
using System;
using System.Text;

namespace Carrom.Game.Net
{
    public static class LinkCode
    {
        public const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
        public const int Length = 6;
        /// <summary>What a code lives for, when the server's answer does not say (it always does).</summary>
        public const long LifetimeSeconds = 600;
        /// <summary>How often the phone showing a code asks whether it has been used.</summary>
        public const float PollSeconds = 5;

        /// <summary>
        /// What the code field keeps of what was typed or pasted: the alphabet's characters,
        /// upper-cased, at most <see cref="Length"/>. Spaces, hyphens and anything else go.
        /// </summary>
        public static string Clean(string typed)
        {
            if (string.IsNullOrEmpty(typed)) return "";
            var sb = new StringBuilder(Length);
            foreach (char c in typed)
            {
                char u = char.ToUpperInvariant(c);
                if (Alphabet.IndexOf(u) < 0) continue;
                sb.Append(u);
                if (sb.Length == Length) break;
            }
            return sb.ToString();
        }

        /// <summary>Six characters of the alphabet, nothing else: worth sending.</summary>
        public static bool IsComplete(string code)
        {
            if (code == null || code.Length != Length) return false;
            foreach (char c in code)
                if (Alphabet.IndexOf(c) < 0) return false;
            return true;
        }

        /// <summary>"7KQ2MX" as it is shown: "7KQ 2MX". A partial code is grouped as far as it goes.</summary>
        public static string Grouped(string code)
        {
            code = code ?? "";
            return code.Length <= 3 ? code : code.Substring(0, 3) + " " + code.Substring(3);
        }

        /// <summary>Seconds left as a countdown: "9:59", "0:05". Never negative.</summary>
        public static string Countdown(double secondsLeft)
        {
            long s = (long)Math.Ceiling(Math.Max(0, secondsLeft));
            return $"{s / 60}:{s % 60:00}";
        }

        /// <summary>"Try again in 3 minutes." for a 429's retry_after; at least a minute, rounded up.</summary>
        public static string RetryIn(long? retryAfterSeconds)
        {
            long minutes = Math.Max(1, (long)Math.Ceiling((retryAfterSeconds ?? 60) / 60.0));
            return minutes == 1 ? "Try again in a minute." : $"Try again in {minutes} minutes.";
        }
    }
}
