// Secrets out of text that leaves the phone: Crashlytics messages, keys and
// breadcrumbs, and the log a player attaches to "Report a problem". The socket
// URL carries the access token (?token=…), sessions are bearer tokens and
// JWTs, Play Games hands out one-time "4/…" auth codes, and a player may type
// an email into anything. None of it is needed to fix a bug.
//
// Pure managed code; safe from any thread.
using System.Text.RegularExpressions;

namespace Carrom.Game
{
    public static class TelemetryScrub
    {
        static readonly (Regex pattern, string replacement)[] Rules =
        {
            (new Regex("\"(access_token|refresh_token|id_token|token|code|server_auth_code|password|secret)\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                "\"$1\":\"<redacted>\""),
            (new Regex("\\b(access_token|refresh_token|id_token|token|auth_code|server_auth_code|code|password|secret|key)=[^&\\s\"'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                "$1=<redacted>"),
            (new Regex("\\bBearer\\s+[A-Za-z0-9\\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "Bearer <redacted>"),
            // A JWT, or the start of one that a cut left without its last parts.
            (new Regex("\\beyJ[A-Za-z0-9_-]{8,}(\\.[A-Za-z0-9_-]*){0,2}", RegexOptions.CultureInvariant), "<jwt>"),
            (new Regex("\\b4/[0-9A-Za-z_-]{10,}", RegexOptions.CultureInvariant), "<auth-code>"),
            (new Regex("[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,}", RegexOptions.CultureInvariant), "<email>"),
        };

        /// <summary>The text with every secret above replaced, cut to <paramref name="max"/> characters (0: no cut).</summary>
        public static string Text(string text, int max = 0)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            // Cut first, generously: a megabyte of log must not go through six regexes whole.
            // A secret the cut splits still matches by its start (token=…, eyJ…, 4/…).
            if (max > 0 && text.Length > max * 2) text = text.Substring(0, max * 2);
            foreach (var (pattern, replacement) in Rules) text = pattern.Replace(text, replacement);
            if (max > 0 && text.Length > max) text = text.Substring(0, max);
            return text;
        }
    }
}
