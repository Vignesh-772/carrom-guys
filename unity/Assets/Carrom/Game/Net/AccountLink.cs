// Link codes, the player's way to carry one account to another phone, Android
// or iPhone (docs/api.md, Link codes; docs/adr/0008-account-linking.md).
//  - The phone that has the account makes a code and shows it (LinkCodeShow):
//    six characters, ten minutes, one use, polled until used, and cancelled
//    when the popup closes unused.
//  - The other phone types it: it signs in to its own account first, if it has
//    one (never making one for this), so the server can say what it would leave
//    behind; the player confirms; the redeem signs this phone in to the code's
//    account and attaches this phone's own sign-in where nothing is lost (a fresh
//    device id always, Play Games with OPEN_ID when it is signed in, Apple only
//    when a tap already holds a fresh token: Apple's sheet never shows just for
//    this).
// Two accounts are never merged. The player-facing words are chosen here
// (Says) and never the server's own.
using System;
using System.Linq;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class AccountLink
    {
        static AccountLink _shared;
        public static AccountLink Shared => _shared ??= new AccountLink(Session.Shared, PlayGamesAccount.Shared, AppleAccount.Shared);

        readonly Session _session;
        readonly PlayGamesAccount _playGames;
        readonly AppleAccount _apple;

        public AccountLink(Session session, PlayGamesAccount playGames, AppleAccount apple)
        {
            _session = session;
            _playGames = playGames;
            _apple = apple;
        }

        /// <summary>The server has link codes and has not switched them off.</summary>
        public static bool Offered => AppConfig.Current.LinkCodes;

        // ---- the phone that has the account ---------------------------------------------------

        /// <summary>POST /auth/link-code: a new code for this account (any earlier live one is cancelled).</summary>
        public async Awaitable<LinkCodeIssued> Create()
        {
            try
            {
                var issued = LinkCodeIssued.From(await _session.Authed("POST", "/auth/link-code", new JObject()));
                if (!LinkCode.IsComplete(issued.Code)) throw new ApiException(200, "bad_response", "no code in the answer");
                AccountLog.Report(AccountLog.LinkCodeShown, ("expires_in", issued.ExpiresIn));
                return issued;
            }
            catch (Exception e)
            {
                Failed("create", e);
                throw;
            }
        }

        /// <summary>GET /auth/link-code: how the newest code is doing.</summary>
        public async Awaitable<LinkCodeState> Status() => LinkCodeState.From(await _session.Authed("GET", "/auth/link-code"));

        /// <summary>DELETE /auth/link-code: the live code stops working (fine when there is none).</summary>
        public async Awaitable Cancel() => await _session.Authed("DELETE", "/auth/link-code");

        // ---- the other phone -------------------------------------------------------------------

        /// <summary>
        /// Whose the code is, and what this phone would leave behind. Signs this phone in to its own
        /// account first when it has one, never making one, and without the automatic Play Games
        /// link (no switch prompt in the middle of this flow). Spends nothing.
        /// </summary>
        public async Awaitable<LinkCodeCheck> Check(string typed)
        {
            string code = LinkCode.Clean(typed);
            try
            {
                if (!LinkCode.IsComplete(code)) throw new ApiException(400, ErrorCodes.BadLinkCodeFormat, "not a link code");
                await _playGames.Quietly(() => _session.SignInIfAny());
                var check = await _session.CheckLinkCode(code);
                if (check.Account == null) throw new ApiException(200, "bad_response", "no account in the answer");
                return check;
            }
            catch (Exception e)
            {
                Failed("check", e);
                throw;
            }
        }

        /// <summary>
        /// Signs this phone in to the code's account. <paramref name="leaving"/> is the account this
        /// phone holds, named because the player confirmed leaving it (the check's Current when it said
        /// leave_behind_required, or the one a 409 leave_behind_required carried). Throws the server's
        /// error; a 409 leave_behind_required carries <c>current</c> for the confirmation.
        /// </summary>
        public async Awaitable<LinkRedeemed> Redeem(string typed, LinkAccount leaving = null)
        {
            string code = LinkCode.Clean(typed);
            try
            {
                var identity = await IdentityToAttach();
                string provider = (string)identity?["provider"];
                LinkRedeemed result;
                try
                {
                    result = await _playGames.Quietly(() => _session.RedeemLinkCode(code, identity, leaving?.PublicId));
                }
                finally
                {
                    // Apple's token went with this request, whatever came of it: never sent again.
                    if (provider == Session.AppleProvider) _apple.Spent();
                }
                // That Play Games player stays on its other account: launches must not offer a switch to it.
                if (result.TakenElsewhere(Session.PlayGamesProvider)) _playGames.RememberDeclined(_session.User?.Id);
                foreach (var (p, reason) in result.NotAttached)
                    Debug.Log($"{AccountLog.Prefix} the redeem left {p} where it was ({reason})");
                string name = _session.User?.Name;
                if (!string.IsNullOrWhiteSpace(name)) Settings.PlayerName = name;
                AccountLog.Report(AccountLog.LinkCodeRedeemed, ("left_behind", leaving != null), ("identity", provider ?? "none"),
                    ("attached", string.Join(",", result.Attached.OrderBy(a => a, StringComparer.Ordinal))));
                return result;
            }
            catch (Exception e)
            {
                Failed("redeem", e);
                throw;
            }
        }

        /// <summary>This phone's own sign-in, to attach to the account it joins: never one that needs a screen just for this.</summary>
        async Awaitable<JObject> IdentityToAttach()
        {
            if (_playGames.Available && _session.PlayGamesCodes != null)
            {
                var code = await _playGames.CodeForPlayer();
                if (code.Ok) return new JObject { ["provider"] = Session.PlayGamesProvider, ["token"] = code.Value };
                Debug.Log($"{AccountLog.Prefix} no Play Games code for the redeem ({code.Status}); the phone joins without it");
                return null;
            }
            var apple = _apple.Fresh;
            if (apple == null) return null;
            var c = apple.Value;
            var identity = new JObject { ["provider"] = Session.AppleProvider, ["token"] = c.IdentityToken, ["nonce"] = c.Nonce };
            if (!string.IsNullOrEmpty(c.AuthorizationCode)) identity["authorization_code"] = c.AuthorizationCode;
            return identity;
        }

        static void Failed(string step, Exception e)
        {
            AccountLog.Report(AccountLog.LinkCodeFailed, ("step", step), ("reason", AccountLog.Reason(e)), ("status", (e as ApiException)?.Status ?? -1));
        }

        // ---- words ------------------------------------------------------------------------------

        public const string Generic = "Couldn't link this phone. Try again.";

        /// <summary>What the player reads when a link-code step failed. Never the server's own words.</summary>
        public static string Says(Exception e)
        {
            if (!(e is ApiException a)) return Generic;
            if (a.Code == ErrorCodes.FeatureDisabled) return "Link codes are switched off right now. Try again later.";
            // The limits say how long to wait, from the server's retry_after.
            if (a.Code == ErrorCodes.TooManyAttempts || a.Code == ErrorCodes.TooManyLinkCodes) return Friendly.Error(a);
            string known = Friendly.Error(a.Code, serverMessage: null);
            return known == Friendly.Generic ? Generic : known;
        }
    }

    /// <summary>
    /// "Link another device": one code on screen, its countdown, and what became of it. Driven by the
    /// screen's clock (Tick, in seconds), so a test turns it by hand. The countdown runs from the
    /// server's expires_in, not the phone's clock, so a phone set to the wrong time still shows the
    /// right one. Closing it cancels a code that was not used.
    /// </summary>
    public sealed class LinkCodeShow
    {
        public enum Phase
        {
            /// <summary>Asking the server for a code.</summary>
            Making,
            /// <summary>A code is on screen and can be typed.</summary>
            Live,
            /// <summary>The other phone used it.</summary>
            Used,
            /// <summary>It expired, was locked by wrong tries or cancelled: a new one can be made.</summary>
            Ended,
            /// <summary>No code could be made (Message says why).</summary>
            Failed,
        }

        public Phase State { get; private set; } = Phase.Making;
        /// <summary>The code while it is Live; null otherwise.</summary>
        public string Code { get; private set; }
        public double SecondsLeft { get; private set; }
        /// <summary>What the screen says under the code; null while it is live and quiet.</summary>
        public string Message { get; private set; }
        /// <summary>Anything above changed.</summary>
        public event Action Changed;

        readonly AccountLink _link;
        double _now;
        double _expiresAt;
        double _nextPoll;
        bool _polling;
        bool _closed;

        public LinkCodeShow(AccountLink link) => _link = link;

        /// <summary>Makes a code (a new one, cancelling any earlier). <paramref name="now"/> is the screen's clock.</summary>
        public async Awaitable Start(double now)
        {
            _now = now;
            Code = null;
            Message = null;
            Set(Phase.Making);
            LinkCodeIssued issued;
            try
            {
                issued = await _link.Create();
            }
            catch (Exception e)
            {
                Message = AccountLink.Says(e);
                Set(Phase.Failed);
                return;
            }
            if (_closed)
            {
                // The popup went while the code was on its way: it must not stay live unseen.
                await CancelQuietly();
                return;
            }
            Code = issued.Code;
            _expiresAt = _now + Math.Max(1, issued.ExpiresIn);
            SecondsLeft = issued.ExpiresIn;
            _nextPoll = _now + LinkCode.PollSeconds;
            Set(Phase.Live);
        }

        /// <summary>The screen's clock moved on: counts down, and asks every <see cref="LinkCode.PollSeconds"/> whether the code was used.</summary>
        public void Tick(double now)
        {
            _now = now;
            if (State != Phase.Live) return;
            SecondsLeft = Math.Max(0, _expiresAt - now);
            if (SecondsLeft <= 0)
            {
                End("That code expired. Make a new one to link another phone.");
                return;
            }
            if (now >= _nextPoll && !_polling)
            {
                _nextPoll = now + LinkCode.PollSeconds;
                Poll().Forget("account.link_code_poll");
            }
            Changed?.Invoke();
        }

        async Awaitable Poll()
        {
            _polling = true;
            LinkCodeState state;
            try
            {
                state = await _link.Status();
            }
            catch (Exception e)
            {
                // A missed poll is only a later answer; the countdown goes on.
                Debug.Log($"{AccountLog.Prefix} link code status: {AccountLog.Reason(e)}");
                return;
            }
            finally
            {
                _polling = false;
            }
            if (State != Phase.Live) return;
            switch (state.Status)
            {
                case LinkCodeState.Used:
                    Code = null;
                    Message = "Your account is on your other phone too.";
                    Set(Phase.Used);
                    break;
                case LinkCodeState.Locked:
                    End("Too many wrong tries locked that code. Make a new one.");
                    break;
                case LinkCodeState.Expired:
                    End("That code expired. Make a new one to link another phone.");
                    break;
                case LinkCodeState.Cancelled:
                case LinkCodeState.None:
                    // Made again elsewhere (another phone of this account), or gone.
                    End("That code no longer works. Make a new one.");
                    break;
            }
        }

        void End(string message)
        {
            Code = null;
            Message = message;
            Set(Phase.Ended);
        }

        /// <summary>The popup closed: a code that was not used stops working now.</summary>
        public async Awaitable Close()
        {
            if (_closed) return;
            _closed = true;
            if (State == Phase.Live) await CancelQuietly();
        }

        /// <summary>The "Cancel code" button: the code stops working, and the screen says so.</summary>
        public async Awaitable CancelCode()
        {
            if (State != Phase.Live) return;
            End("Code cancelled.");
            await CancelQuietly();
        }

        async Awaitable CancelQuietly()
        {
            try
            {
                await _link.Cancel();
            }
            catch (Exception e)
            {
                // It still dies in ten minutes.
                Debug.Log($"{AccountLog.Prefix} could not cancel the link code: {AccountLog.Reason(e)}");
            }
        }

        void Set(Phase phase)
        {
            State = phase;
            Changed?.Invoke();
        }
    }
}
