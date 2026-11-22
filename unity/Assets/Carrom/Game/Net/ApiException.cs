// Every server error is {"error": code, "message": text}; this carries both,
// plus the HTTP status. Status 0 with code "network" means no answer at all.
// Some codes come with more fields (rules_mismatch's required and yours,
// retry_after, the account a deletion waits on), so the whole body is kept.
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

        /// <summary>A 429's retry_after, in seconds; null when the server gave none.</summary>
        public long? RetryAfterSeconds => Body?["retry_after"] is JToken t && t.Type == JTokenType.Integer ? (long?)(long)t : null;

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
        /// <summary>
        /// 410 on /auth/exchange: the account is waiting to be deleted (from any phone) and the
        /// request did not ask to restore it. Carries erase_at, public_id and name.
        /// </summary>
        public const string AccountDeleted = "account_deleted";

        // Play Games (and the other providers)
        /// <summary>409 on /auth/link: that Play Games player already belongs to another account.</summary>
        public const string IdentityTaken = "identity_taken";
        /// <summary>401 on /auth/link: Google refused the server auth code (on /auth/exchange the same is bad_identity).</summary>
        public const string BadIdentityToken = "bad_identity_token";
        /// <summary>501 on /auth/link: the server has no Play Games client secret.</summary>
        public const string ProviderNotConfigured = "provider_not_configured";
        /// <summary>400 on /auth/exchange: the server has no Play Games client secret, or is too old to know play_games.</summary>
        public const string UnknownProvider = "unknown_provider";
        /// <summary>503 on either: the server could not finish with Google (unreachable, or our client refused). Not the code's fault.</summary>
        public const string ProviderUnavailable = "provider_unavailable";
        /// <summary>
        /// The app's own, never the server's: a phone with no account of its own could not reach Play Games
        /// just now, so nothing was made in its place (Session.EnsureSignedIn). Try again, or Session.PlayAsGuest.
        /// </summary>
        public const string PlayGamesUnreachable = "play_games_unreachable";

        // link codes (docs/api.md, Link codes)
        /// <summary>400 on check and redeem: not 6 characters of the code alphabet.</summary>
        public const string BadLinkCodeFormat = "bad_link_code_format";
        /// <summary>404: no live code matches. Wrong, expired, used, cancelled and locked codes all read alike.</summary>
        public const string BadLinkCode = "bad_link_code";
        /// <summary>409 on redeem: this phone is already signed in to the code's account.</summary>
        public const string SameAccount = "same_account";
        /// <summary>409 on redeem: the phone's own account has progress and the request did not name it. Carries current.</summary>
        public const string LeaveBehindRequired = "leave_behind_required";
        /// <summary>429 on check and redeem: too many wrong tries. Carries retry_after.</summary>
        public const string TooManyAttempts = "too_many_attempts";
        /// <summary>429 on making a code: more than 5 in an hour. Carries retry_after.</summary>
        public const string TooManyLinkCodes = "too_many_link_codes";
        /// <summary>503 on making a code: no free code could be drawn. Try again.</summary>
        public const string LinkCodesBusy = "link_codes_busy";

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

        // tournament rooms (docs/api.md, Tournament rooms)
        /// <summary>A tournament start with fewer than 3 members.</summary>
        public const string TooFewPlayers = "too_few_players";
        /// <summary>Joining a tournament room whose tournament is running.</summary>
        public const string TournamentStarted = "tournament_started";
        /// <summary>A watch the server will not serve: not a live match of this player's own tournament, or they are seated in one.</summary>
        public const string CannotSpectate = "cannot_spectate";
        /// <summary>An app without the tournament screens in a tournament room. Its message is written to be shown as it comes.</summary>
        public const string RoomNeedsUpdate = "room_needs_update";
        public const string BadKind = "bad_kind";
        public const string BadSeats = "bad_seats";

        /// <summary>True when the stored session cannot be refreshed and the player must sign in again.</summary>
        public static bool EndsSession(string code) =>
            code == InvalidRefreshToken || code == RefreshTokenReused || code == NoSuchUser || code == SignedOut;
    }
}
