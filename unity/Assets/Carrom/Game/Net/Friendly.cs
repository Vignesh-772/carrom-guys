// Server codes → short text a player can read on the HUD or a dialog.
using System;

namespace Carrom.Game.Net
{
    public static class Friendly
    {
        /// <summary>A REST or socket error code.</summary>
        public static string Error(string code, string serverMessage = null) => code switch
        {
            ErrorCodes.Network => "No connection. Check your internet and try again.",
            ErrorCodes.UpdateRequired => "Please update the game to keep playing online.",
            ErrorCodes.Maintenance => "The server is down for maintenance. Back shortly!",
            ErrorCodes.FeatureDisabled => "That's switched off right now. Try again later.",
            ErrorCodes.AgeBracketRequired => "Tell us your age group to play online.",
            ErrorCodes.WrongApp => "This server isn't set up for Carrom Guys.",
            ErrorCodes.InsufficientFunds => "Not enough coins.",
            ErrorCodes.AlreadyOwned => "You already own that.",
            ErrorCodes.NotOwned => "You don't own that yet.",
            ErrorCodes.AlreadyClaimed => "Already claimed today. Come back tomorrow!",
            ErrorCodes.AdCapReached => "That's all the ad rewards for today.",
            ErrorCodes.NoRoomCards => "You're out of room cards. " + AppConfig.Current.RoomCards.RefillSentence(),
            ErrorCodes.IdentityTaken => "This Play Games account already has a Carrom profile.",
            ErrorCodes.BadIdentityToken or ErrorCodes.BadIdentity => "We couldn't confirm that sign-in. Try again.",
            ErrorCodes.ProviderNotConfigured or ErrorCodes.UnknownProvider => "Play Games sign-in isn't switched on yet. You can keep playing as a guest.",
            ErrorCodes.ProviderUnavailable => "Play Games isn't answering right now. Try again in a minute.",
            ErrorCodes.PlayGamesUnreachable => "Couldn't reach Play Games. Try again.",
            ErrorCodes.AccountDeleted => "That account is being deleted.",
            ErrorCodes.BadLinkCode => BadLinkCode,
            ErrorCodes.BadLinkCodeFormat => "A link code is 6 letters and numbers. Check it and try again.",
            ErrorCodes.SameAccount => "This phone is already signed in to that account.",
            ErrorCodes.TooManyAttempts => "Too many tries. Try again later.",
            ErrorCodes.TooManyLinkCodes => "That's a lot of codes in an hour. Try again later.",
            ErrorCodes.LinkCodesBusy => "Couldn't make a code just now. Try again.",
            ErrorCodes.NoSuchRoom => "No open room with that code.",
            ErrorCodes.RoomFull => "That room is full.",
            ErrorCodes.RoomNotFull => "Waiting for every seat to fill.",
            ErrorCodes.RoomClosed => "The host closed the room.",
            ErrorCodes.AlreadyPlaying => "Finish your current game first.",
            ErrorCodes.NotHost => "Only the host can start the game.",
            ErrorCodes.TooFewPlayers => "A tournament needs at least 3 players.",
            ErrorCodes.TournamentStarted => "That tournament has already started.",
            ErrorCodes.CannotSpectate => "That match can't be watched right now.",
            // Sent to apps without the tournament screens, and written to be shown as it comes.
            ErrorCodes.RoomNeedsUpdate => string.IsNullOrEmpty(serverMessage) ? "This is a tournament room. Update Carrom Guys to join it." : Capitalise(serverMessage),
            // Classic and Disc Pool are white against black, so 3 play Freestyle only.
            "bad_players" => "3 players play Freestyle. Start as Freestyle, or wait for a fourth.",
            ErrorCodes.BadSeats => "A room has 2 or 4 seats, or 3 for Freestyle.",
            // The socket's carries no numbers, but its message says what it is about (a game in
            // progress, a room left, a member on another version), and is written to be shown as
            // it comes. REST's are told by RulesVersions with both numbers.
            RulesVersions.MismatchCode => string.IsNullOrEmpty(serverMessage) ? RulesVersions.OtherVersionHere : Capitalise(serverMessage),
            "no_such_product" => "That pack isn't sold any more.",
            "purchase_invalid" or "purchase_mismatch" => "The store couldn't confirm that purchase.",
            "purchase_not_paid" => "That purchase hasn't been paid yet.",
            "store_unavailable" => "The store isn't answering. Your purchase is safe; try again soon.",
            "order_owned_by_other" => "That purchase belongs to another account.",
            "bad_signature" => "The ad couldn't be verified.",
            "restricted" => "Online play isn't available for this account.",
            "not_playing" => "You're not in a game.",
            "internal" => "Something went wrong. Try again.",
            _ when ErrorCodes.EndsSession(code) => "Please sign in again.",
            _ => string.IsNullOrEmpty(serverMessage) ? "Something went wrong. Try again." : Capitalise(serverMessage),
        };

        public static string Error(Exception e)
        {
            if (!(e is ApiException a)) return Generic;
            // The limits say how long to wait; the sentence is built from the server's number.
            if (a.Code == ErrorCodes.TooManyAttempts) return "Too many tries. " + LinkCode.RetryIn(a.RetryAfterSeconds);
            if (a.Code == ErrorCodes.TooManyLinkCodes) return "That's a lot of codes in an hour. " + LinkCode.RetryIn(a.RetryAfterSeconds);
            return Error(a.Code, a.Message);
        }

        /// <summary>A link code no live code matches: wrong, expired, used, cancelled or locked all read alike.</summary>
        public const string BadLinkCode = "That code didn't work. Check it, or make a new one on your other phone: codes last 10 minutes.";

        /// <summary>
        /// The same words, for an action that failed at <paramref name="where"/> ("shop.buy"). Anything
        /// that is not the server's own refusal (a bug on this side, a server error, an answer
        /// that did not parse) also goes to Crashlytics: to the player it is only "Something
        /// went wrong", which a dashboard would otherwise never hear about.
        /// </summary>
        public static string Error(Exception e, string where)
        {
            Noticed(e, where);
            return Error(e);
        }

        /// <summary>Reports a failed action as <see cref="Error(Exception, string)"/> does, for a caller with words of its own.</summary>
        public static void Noticed(Exception e, string where)
        {
            if (e == null) return;
            var a = e as ApiException;
            // A refusal the server meant (no funds, room full, offline) is the game working; these are not.
            bool unexpected = a == null || a.Code == "internal" || a.Code == "bad_response" || a.Code == ErrorCodes.Unknown
                              || a.Status >= 500 && a.Code != ErrorCodes.Maintenance;
            if (unexpected) Crash.Report(e, where, ("status", a?.Status ?? 0), ("code", a?.Code ?? "client"));
            Analytics.Event(EventNames.UiError, ("where", where), ("code", a?.Code ?? "client"), ("status", a?.Status ?? 0),
                ("error", a == null ? e.GetType().Name : null));
        }

        public const string PlayGamesGeneric = "Couldn't sign in with Play Games. Try again.";

        /// <summary>
        /// A Play Games sign-in or link the server turned down, in the player's words. Never the
        /// server's own text: on these endpoints it can carry Google's raw reply.
        /// </summary>
        public static string PlayGames(Exception e)
        {
            if (!(e is ApiException a)) return PlayGamesGeneric;
            if (a.Code == ErrorCodes.BadIdentityToken || a.Code == ErrorCodes.BadIdentity) return "Play Games couldn't confirm your account. Try again.";
            string known = Error(a.Code, serverMessage: null);
            return known == Generic ? PlayGamesGeneric : known;
        }

        public const string Generic = "Something went wrong. Try again.";

        /// <summary>A shot_rejected reason: the hub's turn checks, or the rules' ShotError codes.</summary>
        public static string ShotRejected(string reason) => reason switch
        {
            "turn_over" => "Too late: that turn is over",
            "not_yet" => "Not your turn yet",
            "not_your_turn" => "Not your turn",
            "forfeited" => "You've left this game",
            "game_over" => "The game is over",
            "bad_power" => "Shot rejected: power out of range",
            "bad_direction" => "Shot rejected: aim forward",
            "off_baseline" => "Place the striker on your baseline",
            "overlap" => "The striker is touching a coin",
            _ => "Shot rejected",
        };

        static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
