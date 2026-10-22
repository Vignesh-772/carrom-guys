// "Report player": a report about another player's name, voice or play, for
// the admin dashboard (App Store guideline 1.2 asks for a way to report
// objectionable content). It rides on "Report a problem" (POST
// /support/reports), whose server accepts the category "player" and keeps
// the message for the dashboard; the reported player's public id and name and
// the room go in the message, since that route has no fields for them yet
// (docs/ios-release.md lists the server work).
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public static class PlayerReport
    {
        /// <summary>The reasons offered, as sent; <see cref="ReasonNames"/> are their labels.</summary>
        public static readonly string[] Reasons = { "name", "voice", "cheating", "other" };
        public static readonly string[] ReasonNames = { "Name", "Voice", "Cheating", "Other" };

        /// <summary>What the player may add in their own words (the route takes 2000 characters in all).</summary>
        public const int MaxDetails = 1000;

        /// <summary>The request body for POST /support/reports.</summary>
        public static JObject Body(string publicId, string name, string reason, string details, string roomCode, string platform, int build)
        {
            details = (details ?? "").Trim();
            if (details.Length > MaxDetails) details = details.Substring(0, MaxDetails);
            string message =
                $"Player report: {reason}\n" +
                $"Player: {Clip(name, 40)} ({publicId})\n" +
                (string.IsNullOrEmpty(roomCode) ? "" : $"Room: {roomCode}\n") +
                $"App: {platform} build {build}" +
                (details.Length > 0 ? "\n\n" + details : "");
            return new JObject
            {
                ["category"] = "player",
                ["message"] = message,
                ["app_version"] = Application.version,
                ["device"] = SystemInfo.deviceModel,
            };
        }

        /// <summary>Sends it. Throws ApiException as the route answers (429 too_many_reports a day).</summary>
        public static async Awaitable Send(string publicId, string name, string reason, string details, string roomCode)
        {
            await Session.Shared.Authed("POST", "/support/reports",
                Body(publicId, name, reason, details, roomCode, ServerConfig.Platform, ServerConfig.Build));
        }

        static string Clip(string s, int most) => string.IsNullOrEmpty(s) ? "?" : s.Length <= most ? s : s.Substring(0, most);
    }
}
