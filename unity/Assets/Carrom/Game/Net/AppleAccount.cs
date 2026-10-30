// Sign in with Apple and the player's account (docs/api.md, Sign in with Apple).
// iPhone only, and only when the server lists "apple" in auth_providers. It is
// how an iPhone gets its account back after a reinstall, as Play Games is on
// Android: PlayerPrefs, and with them the guest's device id, go with the app.
// Apple has no silent sign-in, so everything here starts with a player's tap:
//  - a phone with no account of its own signs in with Apple (the age gate if
//    the Apple ID is new);
//  - a phone that has an account links Apple to it; when that Apple ID already
//    has another profile, the player is offered a switch, never a move.
// The token and nonce Apple answered with are sent again, unchanged, by the
// requests the same tap leads to (the age gate's retry, a switch, a deletion
// the player keeps): the server spends the nonce only on a request that
// succeeds. After bad_identity, or once spent, they are never sent again.
//
// Words: nothing here names Play Games, Google or Android (App Review).
using System;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class AppleAccount
    {
        static AppleAccount _shared;
        public static AppleAccount Shared => _shared ??= new AppleAccount(Session.Shared, AppleSignIn.Shared);

        /// <summary>The age gate for a new Apple ID: the bracket, or null when the player stopped. Set by the interface.</summary>
        public Func<Awaitable<string>> AskAge;
        /// <summary>"This Apple ID already has a Carrom profile. Switch to it?" True switches. Set by the interface.</summary>
        public Func<Awaitable<bool>> AskSwitch;
        /// <summary>
        /// The account Apple found is being deleted: true keeps it, false lets it go, null stops.
        /// Set by the interface; unset, nothing is restored.
        /// </summary>
        public Func<DeletedAccount, Awaitable<bool?>> AskKeep;
        /// <summary>A short line for the player (a toast).</summary>
        public Action<string> Tell;
        /// <summary>The account gained Apple or became another one: screens showing it should redraw.</summary>
        public event Action Changed;

        readonly Session _session;
        readonly IAppleSignIn _apple;
        readonly Func<float> _now;
        AppleCredential _fresh;
        bool _busy;

        /// <param name="now">Unity's real-time clock; tests hand in their own.</param>
        public AppleAccount(Session session, IAppleSignIn apple, Func<float> now = null)
        {
            _session = session;
            _apple = apple;
            _now = now ?? (() => Time.realtimeSinceStartup);
        }

        /// <summary>This phone can sign in with Apple and this server takes it.</summary>
        public bool Offered => _apple.Available && AppConfig.Current.TakesProvider(Session.AppleProvider) && !_session.AppleRefused;

        /// <summary>The signed-in account can be reached with Sign in with Apple.</summary>
        public bool Linked => _session.AppleLinked;

        /// <summary>Whether the account screen shows "Sign in with Apple".</summary>
        public bool Offer => Offered && !Linked;

        /// <summary>A sign-in is running: a second tap only says so.</summary>
        public bool Busy => _busy;

        /// <summary>
        /// A credential this phone holds from a tap that did not end in a session (a new Apple ID
        /// whose age gate was closed, a declined switch), not yet spent and still inside its life.
        /// A link code's redeem attaches it; nothing ever shows Apple's sheet just for that.
        /// </summary>
        public AppleCredential? Fresh => _fresh.Usable && _now() - _fresh.At < AppleSignIn.FreshSeconds ? _fresh : (AppleCredential?)null;

        /// <summary>The server took the fresh credential (or turned it away for good): it is never sent again.</summary>
        public void Spent() => _fresh = default;

        /// <summary>
        /// The player's "Sign in with Apple". True when this phone ended signed in with Apple (or
        /// linked to it); false otherwise, having said why, except after a cancel, which says nothing.
        /// </summary>
        public async Awaitable<bool> SignInFromButton()
        {
            if (_busy)
            {
                Tell?.Invoke("Signing in with Apple…");
                return false;
            }
            _busy = true;
            try
            {
                var credential = await AskApple();
                if (credential == null) return false;
                // A phone with an account of its own links Apple to it; one with none signs in with Apple.
                bool hasAccount = _session.IsSignedIn || _session.HasStoredSession || _session.HasDeviceIdentity;
                if (hasAccount && await _session.SignInIfAny() != null) return await Link(credential.Value);
                return await Exchange(credential.Value, restore: false, ageBracket: null, step: "exchange");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{AccountLog.Prefix} Sign in with Apple stopped: {e.Message}");
                Tell?.Invoke(Says(e));
                return false;
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>Apple's sheet, with a fresh nonce. Null after a cancel (nothing said) or a failure (said).</summary>
        async Awaitable<AppleCredential?> AskApple()
        {
            var (raw, hashed) = AppleSignIn.NewNonce();
            AppleSignInResult result;
            try
            {
                result = await _apple.SignIn(hashed);
            }
            catch (Exception e)
            {
                result = new AppleSignInResult(AppleSignInStatus.Failed, default, -1, e.GetType().Name + ": " + e.Message);
            }
            AccountLog.Report(AccountLog.AppleSignIn, ("step", "sheet"), ("outcome", Outcome(result.Status)), ("code", result.Code));
            if (result.Status == AppleSignInStatus.Cancelled) return null;
            if (!result.Ok || string.IsNullOrEmpty(result.Credential.IdentityToken))
            {
                Debug.LogWarning($"{AccountLog.Prefix} Apple's sheet answered {result}");
                Tell?.Invoke(result.Status == AppleSignInStatus.Unavailable ? "Sign in with Apple needs an iPhone." : Generic);
                return null;
            }
            _fresh = new AppleCredential(result.Credential.IdentityToken, raw, result.Credential.AuthorizationCode, _now());
            return _fresh;
        }

        /// <summary>
        /// POST /auth/exchange with the credential: the age gate if the Apple ID is new, the deletion
        /// prompt if its account is waiting. <paramref name="switching"/>: this phone has an account of
        /// its own, which "Let it go" keeps (rather than forgetting this phone's way in).
        /// </summary>
        async Awaitable<bool> Exchange(AppleCredential credential, bool restore, string ageBracket, string step, bool switching = false)
        {
            try
            {
                await _session.SignInWithApple(credential, ageBracket, null, restore);
            }
            catch (ApiException e) when (e.Code == ErrorCodes.AgeBracketRequired && ageBracket == null && AskAge != null)
            {
                Report(step, e);
                string bracket = await AskAge();
                if (bracket == null) return false;
                return await Exchange(credential, restore, bracket, step, switching);
            }
            catch (ApiException e) when (e.Code == ErrorCodes.AccountDeleted && !restore)
            {
                Report(step, e);
                var deleted = DeletedAccount.From(e);
                bool? keep = AskKeep == null ? null : await AskKeep(deleted);
                if (keep == true) return await Exchange(credential, restore: true, ageBracket, step, switching);
                if (keep == false && switching) Tell?.Invoke("Staying on this profile.");
                else if (keep == false)
                {
                    _session.LetGo(deleted);
                    Tell?.Invoke("That account will be deleted. Sign in with Apple again once it's gone to start a new one.");
                }
                return false;
            }
            catch (ApiException e)
            {
                Report(step, e);
                if (TurnedAway(e)) Spent();
                throw;
            }
            Spent();
            Report(step, null);
            TakeName();
            Tell?.Invoke("Signed in with Apple. Your progress is safe on any iPhone.");
            Changed?.Invoke();
            return true;
        }

        /// <summary>POST /auth/link: Apple joins this phone's account, or the player is offered the profile that Apple ID has.</summary>
        async Awaitable<bool> Link(AppleCredential credential)
        {
            try
            {
                await _session.LinkApple(credential);
            }
            catch (ApiException e) when (e.Code == ErrorCodes.IdentityTaken)
            {
                Report("link", e);
                if (AskSwitch == null || !await AskSwitch()) return false;
                // "Switch profiles?" says nothing of a deletion: a profile waiting to be deleted,
                // perhaps from another phone, comes back only when the player keeps it.
                return await Exchange(credential, restore: false, ageBracket: null, step: "switch", switching: true);
            }
            catch (ApiException e)
            {
                Report("link", e);
                if (TurnedAway(e)) Spent();
                throw;
            }
            Spent();
            Report("link", null);
            Tell?.Invoke("Signed in with Apple. Your progress is safe on any iPhone.");
            Changed?.Invoke();
            return true;
        }

        /// <summary>The server will never take this credential: refused, or the provider is off.</summary>
        static bool TurnedAway(ApiException e) =>
            e.Code == ErrorCodes.BadIdentity || e.Code == ErrorCodes.BadIdentityToken || Session.RefusesProvider(e);

        static void Report(string step, ApiException e) =>
            AccountLog.Report(AccountLog.AppleSignIn, ("step", step), ("outcome", e == null ? "ok" : AccountLog.Reason(e)), ("code", e?.Status ?? -1));

        static string Outcome(AppleSignInStatus status) => status switch
        {
            AppleSignInStatus.Ok => "ok",
            AppleSignInStatus.Cancelled => "cancelled",
            AppleSignInStatus.Unavailable => "unavailable",
            AppleSignInStatus.Timeout => "timeout",
            _ => "failed",
        };

        public const string Generic = "Couldn't sign in with Apple. Try again.";

        /// <summary>What the player reads when the server turned the sign-in down. Never the server's own words.</summary>
        public static string Says(Exception e)
        {
            if (!(e is ApiException a)) return Generic;
            switch (a.Code)
            {
                case ErrorCodes.BadIdentity:
                case ErrorCodes.BadIdentityToken:
                    return Generic;
                case ErrorCodes.UnknownProvider:
                case ErrorCodes.ProviderNotConfigured:
                    return "Sign in with Apple isn't switched on yet. You can keep playing as a guest.";
                case ErrorCodes.ProviderUnavailable:
                    return "Sign in with Apple isn't answering right now. Try again in a minute.";
                case ErrorCodes.IdentityTaken:
                    return "This Apple ID already has a Carrom profile.";
            }
            string known = Friendly.Error(a.Code, serverMessage: null);
            return known == Friendly.Generic ? Generic : known;
        }

        /// <summary>A profile Apple brought back brings its name too.</summary>
        void TakeName()
        {
            string name = _session.User?.Name;
            if (!string.IsNullOrWhiteSpace(name)) Settings.PlayerName = name;
        }
    }
}
