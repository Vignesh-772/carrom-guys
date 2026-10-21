// Every server error is {"error": code, "message": text}; this carries both,
// plus the HTTP status. Status 0 with code "network" means no answer at all.
// Some codes come with more fields (rules_mismatch's required and yours), so
// the whole body is kept.
using System;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Net
{
    public sealed class ApiException : Exception
    {
        public readonly int Status;
        public readonly string Code;
        /// <summary>The server's error body when it sent one, for the fields some codes add; else null.</summary>
        public readonly JObject Body;

        public ApiException(int status, string code, string message, JObject body = null)
            : base(string.IsNullOrEmpty(message) ? code : message)
        {
            Status = status;
            Code = code ?? ErrorCodes.Unknown;
            Body = body;
        }

        public bool IsNetwork => Code == ErrorCodes.Network;
        public bool IsUnauthorized => Status == 401;

        public override string ToString() => $"ApiException({Status} {Code}: {Message})";
    }

    /// <summary>The error codes the client acts on. The server may send others.</summary>
    public static class ErrorCodes
    {
        public const string Network = "network";
        public const string Unknown = "unknown";

        // accounts
        public const string AgeBracketRequired = "age_bracket_required";
        public const string InvalidToken = "invalid_token";
        public const string MissingToken = "missing_token";
        public const string WrongApp = "wrong_app";
        public const string InvalidRefreshToken = "invalid_refresh_token";
        public const string RefreshTokenReused = "refresh_token_reused";
        public const string NoSuchUser = "no_such_user";
        public const string BadIdentity = "bad_identity";
        public const string SignedOut = "signed_out";

        // Play Games (and the other providers)
        /// <summary>409 on /auth/link: that Play Games player already belongs to another account.</summary>
        public const string IdentityTaken = "identity_taken";
        /// <summary>400/401: Google refused the server auth code.</summary>
        public const string BadIdentityToken = "bad_identity_token";
        /// <summary>The server has no client secret for the provider (503; an older server says 501 on /auth/link).</summary>
        public const string ProviderNotConfigured = "provider_not_configured";
        /// <summary>400 from an older server's /auth/exchange, which knows no play_games.</summary>
        public const string UnknownProvider = "unknown_provider";

        // gates
        public const string UpdateRequired = "update_required";
        public const string Maintenance = "maintenance";
        public const string FeatureDisabled = "feature_disabled";
        public const string VoiceNotPermitted = "voice_not_permitted";
        public const string VoiceNotConfigured = "voice_not_configured";

        // economy
        public const string InsufficientFunds = "insufficient_funds";
        public const string AlreadyOwned = "already_owned";
        public const string NotOwned = "not_owned";
        public const string AlreadyClaimed = "already_claimed";
        public const string AdCapReached = "ad_cap_reached";
        public const string NoRoomCards = "no_room_cards";

        // rooms and matches
        public const string NoSuchRoom = "no_such_room";
        public const string RoomFull = "room_full";
        public const string RoomNotFull = "room_not_full";
        public const string RoomClosed = "room_closed";
        public const string AlreadyPlaying = "already_playing";
        public const string NotHost = "not_host";

        /// <summary>True when the stored session cannot be refreshed and the player must sign in again.</summary>
        public static bool EndsSession(string code) =>
            code == InvalidRefreshToken || code == RefreshTokenReused || code == NoSuchUser || code == SignedOut;
    }
}
