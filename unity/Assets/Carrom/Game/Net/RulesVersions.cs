// The phone's half of rules versions (docs/api.md, Rules versions): which
// version this app plays, the server's refusals that name two versions, and
// what each one tells the player. A refusal is either this app being behind
// (update it) or the other side being behind: the server, which is then still
// being deployed, or a room's host, whose app made the room.
//
// Pure managed code with no Unity API: Carrom.NetCheck compiles this file.
using System;
using Carrom.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Net
{
    /// <summary>Two versions that do not meet: the one the request needed and the one this app sent.</summary>
    public readonly struct RulesRefusal : IEquatable<RulesRefusal>
    {
        public readonly int Required;
        public readonly int Yours;

        public RulesRefusal(int required, int yours)
        {
            Required = required;
            Yours = yours;
        }

        /// <summary>This app is the one behind: only an update brings it back.</summary>
        public bool AppBehind => Yours < Required;

        public bool Equals(RulesRefusal o) => Required == o.Required && Yours == o.Yours;
        public override bool Equals(object obj) => obj is RulesRefusal o && Equals(o);
        public override int GetHashCode() => Required * 397 ^ Yours;
        public override string ToString() => $"required {Required}, yours {Yours}";
    }

    public static class RulesVersions
    {
        /// <summary>The version this app plays and sends: the core's.</summary>
        public static int Mine => Params.RulesVersion;

        public const string MismatchCode = "rules_mismatch";

        /// <summary>The server is behind this app (deployed out of order): nothing to update here.</summary>
        public const string ServerBehind = "Online play is being updated. Try again in a little while.";

        /// <summary>
        /// The socket's rules_mismatch when it comes without a message (it carries no numbers): a
        /// room or a match on another version than this socket's. The server's own message, which
        /// says which, is shown when there is one (Friendly.Error).
        /// </summary>
        public const string OtherVersionHere = "This room is on another version of Carrom Guys. Everyone in it needs the same version to play.";

        /// <summary>The 4006 close reason, <c>{"required": R, "yours": Y}</c>; null for anything else.</summary>
        public static RulesRefusal? FromCloseReason(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return null;
            try
            {
                return From(JToken.Parse(reason) as JObject);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>A REST 409 rules_mismatch with both numbers; null for any other error.</summary>
        public static RulesRefusal? FromError(ApiException e) =>
            e != null && e.Code == MismatchCode ? From(e.Body) : null;

        static RulesRefusal? From(JObject o)
        {
            if (o == null || o["required"]?.Type != JTokenType.Integer) return null;
            long required = (long)o["required"];
            // The server reads an absent version as 1, and says so; trust what it says it read.
            long yours = o["yours"]?.Type == JTokenType.Integer ? (long)o["yours"] : 1;
            if (required < 1 || required > int.MaxValue || yours < 1 || yours > int.MaxValue) return null;
            return new RulesRefusal((int)required, (int)yours);
        }

        /// <summary>A room on another version than this app: which side should update, with both numbers.</summary>
        public static string RoomMessage(RulesRefusal r) =>
            $"This room is on version {r.Required} of the game rules; you have {r.Yours}. " +
            (r.AppBehind ? "Update the app to join." : "Ask the host to update the app.");

        /// <summary>What the update screen says when the server has moved past this app's version.</summary>
        public static string UpdateLine(RulesRefusal r) =>
            $"Online play is on version {r.Required} of the game rules, and this app plays version {r.Yours}. Update the app to play online again.";

        /// <summary>A Journey win played on a version the server no longer replays: its stars cannot be checked, so they are not kept.</summary>
        public static string ClaimDropped(string stageId) =>
            $"Stage {stageId} was won on an older version of the game, which can no longer be checked, so its stars weren't saved. Play it again to earn them.";
    }
}
