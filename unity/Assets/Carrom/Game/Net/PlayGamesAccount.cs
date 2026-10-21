// Google Play Games and the player's account (docs/api.md, Accounts). Play
// Games signs the phone in by itself at launch; when it has:
//  - a phone with no session signs in with it, so a reinstall gets its account
//    back. A new player is asked their age first, as always: the server answers
//    age_bracket_required, and the age gate's sign-in then goes through Play
//    Games with a fresh code (Session.EnsureSignedIn prefers it);
//  - a guest not linked yet is linked, after any sign-in;
//  - a Play Games player that already has another profile is offered as a
//    switch, never moved. Declining keeps the guest, and launches stop asking.
// Nothing here blocks play. Failures at launch are only logged; the button on
// the account screen says what went wrong in a toast.
using System;
using System.Collections.Generic;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class PlayGamesAccount
    {
        const string DeclinedKey = "net.play_games_declined";

        static PlayGamesAccount _shared;
        public static PlayGamesAccount Shared => _shared ??= new PlayGamesAccount(Session.Shared, PlayGames.Shared);

        /// <summary>
        /// Asks whether to switch to the profile this phone's Play Games player already has.
        /// True switches. Set by the interface; while it is unset no switch is offered.
        /// </summary>
        public Func<Awaitable<bool>> AskSwitch;
        /// <summary>A short line for the player (a toast). Only what the player asked for speaks; launches stay quiet.</summary>
        public Action<string> Tell;
        /// <summary>The account gained Play Games or became another one: screens showing it should redraw.</summary>
        public event Action Changed;

        readonly Session _session;
        readonly IPlayGames _games;
        readonly string _prefix;
        readonly HashSet<string> _triedLink = new HashSet<string>();
        bool _connected;
        bool _linking;
        /// <summary>A launch or the button is running and links at its own end: sign-ins on the way do not.</summary>
        int _flows;

        public PlayGamesAccount(Session session, IPlayGames games, string prefsPrefix = "")
        {
            _session = session;
            _games = games;
            _prefix = prefsPrefix ?? "";
            _session.SignedIn += OnSignedIn;
        }

        /// <summary>Whether this phone can use Play Games at all.</summary>
        public bool Available => _games.Available;

        /// <summary>The signed-in account carries this phone's Play Games player.</summary>
        public bool Linked => _session.PlayGamesLinked;

        /// <summary>Whether the account screen should offer "Sign in with Play Games".</summary>
        public bool Offer => Available && !Linked;

        // Once per process: the scene loads again for every test.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartAtLaunch() => Shared.OnLaunch().Forget("play_games.launch");

        /// <summary>What a launch does with Play Games. Never throws.</summary>
        public async Awaitable OnLaunch()
        {
            _flows++;
            try
            {
                if (!_games.Available)
                {
                    Debug.Log("[carrom] Play Games unavailable on this device");
                    return;
                }
                if (!ClientConfig.Current.PlayGamesAutoSignIn)
                {
                    Debug.Log("[carrom] Play Games at launch: switched off in Remote Config");
                    return;
                }
                var auth = await _games.IsAuthenticated();
                Debug.Log($"[carrom] Play Games at launch: {auth}");
                GameEvents.SignIn("play_games", "launch", Outcome(auth));
                if (!auth.Ok) return;
                Connect();
                if (!_session.HasStoredSession)
                {
                    // A guest of this install signs in as itself when it next plays online (and is linked then);
                    // after a deletion nothing signs in until the player does.
                    if (_session.HasDeviceIdentity || !_session.MaySignInUnasked) return;
                    try
                    {
                        await _session.EnsureSignedIn();
                        if (_session.PlayGamesLinked)
                        {
                            Debug.Log("[carrom] signed in with Play Games at launch");
                            TakeName();
                            Changed?.Invoke();
                        }
                    }
                    catch (Exception e) when (Session.NeedsAgeBracket(e))
                    {
                        Debug.Log("[carrom] new player: Play Games sign-in waits for the age gate");
                    }
                    return;
                }
                await _session.EnsureSignedIn();
                await LinkIfGuest(interactive: false);
            }
            catch (Exception e)
            {
                Debug.Log($"[carrom] Play Games at launch: {e.Message}");
            }
            finally
            {
                _flows--;
            }
        }

        /// <summary>
        /// The account screen's "Sign in with Play Games": signs in to Play Games if it has
        /// not, then links this account or offers the profile the player already has.
        /// Says what happened either way. The player must be signed in to the game already.
        /// </summary>
        public async Awaitable SignInFromButton()
        {
            _flows++;
            try
            {
                if (!_games.Available)
                {
                    Tell?.Invoke("Play Games isn't available on this phone.");
                    return;
                }
                var auth = await _games.IsAuthenticated();
                if (!auth.Ok) auth = await _games.SignIn();
                GameEvents.SignIn("play_games", "button", Outcome(auth));
                if (auth.Status == PlayGamesStatus.Cancelled)
                {
                    Tell?.Invoke("Play Games sign-in cancelled.");
                    return;
                }
                if (!auth.Ok)
                {
                    Debug.Log($"[carrom] Play Games sign-in: {auth}");
                    Tell?.Invoke("Couldn't sign in to Play Games. Try again.");
                    return;
                }
                Connect();
                await _session.EnsureSignedIn();
                await LinkIfGuest(interactive: true);
            }
            catch (Exception e)
            {
                Debug.Log($"[carrom] Play Games sign-in: {e.Message}");
                GameEvents.SignIn("play_games", "button", "failed", (e as ApiException)?.Code ?? e.GetType().Name);
                Tell?.Invoke(Friendly.PlayGames(e));
            }
            finally
            {
                _flows--;
            }
        }

        /// <summary>A Play Games answer as sign_in_result's status: ok, not_signed_in, cancelled, unavailable, failed.</summary>
        static string Outcome(PlayGamesResult r) => Analytics.Snake(r.Status.ToString());

        /// <summary>Lets the session ask Play Games for codes: one fresh code per request.</summary>
        void Connect()
        {
            if (_connected) return;
            _connected = true;
            _session.PlayGamesCodes = async () =>
            {
                var r = await _games.ServerAuthCode();
                if (!r.Ok) Debug.Log($"[carrom] Play Games code: {r}");
                return r.Ok ? r.Value : null;
            };
        }

        /// <summary>Any other sign-in (the age gate's, a refresh): a guest made then is linked then.</summary>
        void OnSignedIn(UserInfo user)
        {
            if (_connected && !_linking && _flows == 0) LinkIfGuest(interactive: false).Forget("play_games.link");
        }

        async Awaitable LinkIfGuest(bool interactive)
        {
            var user = _session.User;
            if (user?.Id == null || _linking) return;
            if (_session.PlayGamesLinked)
            {
                if (interactive) Tell?.Invoke("You're signed in with Play Games.");
                return;
            }
            if (_session.PlayGamesRefused)
            {
                if (interactive) Tell?.Invoke(Friendly.Error(ErrorCodes.ProviderNotConfigured));
                return;
            }
            // Unasked, only a guest is linked, once a process, and never one that said no to switching.
            if (!interactive && (!user.Guest || _triedLink.Contains(user.Id) || Declined(user.Id))) return;
            _triedLink.Add(user.Id);
            _linking = true;
            try
            {
                string code = await _session.NextPlayGamesCode();
                if (code == null)
                {
                    GameEvents.SignIn("play_games", "link", "no_code");
                    if (interactive) Tell?.Invoke("Play Games didn't answer. Try again.");
                    return;
                }
                try
                {
                    await _session.LinkPlayGames(code);
                    Debug.Log("[carrom] Play Games linked to this account");
                    GameEvents.SignIn("play_games", "link", "ok");
                    if (interactive) Tell?.Invoke("Signed in with Play Games. Your progress is safe on any phone.");
                    Changed?.Invoke();
                }
                catch (ApiException e) when (e.Code == ErrorCodes.IdentityTaken)
                {
                    GameEvents.SignIn("play_games", "link", "identity_taken");
                    await OfferSwitch(user, interactive);
                }
                catch (ApiException e)
                {
                    Debug.Log($"[carrom] Play Games link refused: {e}");
                    GameEvents.SignIn("play_games", "link", "refused", e.Code);
                    if (interactive) Tell?.Invoke(Friendly.PlayGames(e));
                }
            }
            finally
            {
                _linking = false;
            }
        }

        async Awaitable OfferSwitch(UserInfo guest, bool interactive)
        {
            if (AskSwitch == null) return;
            if (!await AskSwitch())
            {
                GameEvents.SignIn("play_games", "switch", "kept_guest");
                Remember(guest.Id);
                Debug.Log("[carrom] kept the guest; the Play Games profile stays where it is");
                return;
            }
            // The link spent the last code; the exchange needs its own.
            string code = await _session.NextPlayGamesCode();
            if (code == null)
            {
                GameEvents.SignIn("play_games", "switch", "no_code");
                Tell?.Invoke("Play Games didn't answer. Try again from your account.");
                return;
            }
            try
            {
                await _session.SignInWithPlayGames(code);
                GameEvents.SignIn("play_games", "switch", "ok");
                TakeName();
                Tell?.Invoke("Welcome back! You're on your Play Games profile.");
                Changed?.Invoke();
            }
            catch (ApiException e)
            {
                Debug.Log($"[carrom] switch to the Play Games profile failed: {e}");
                GameEvents.SignIn("play_games", "switch", "refused", e.Code);
                Tell?.Invoke(Friendly.PlayGames(e));
            }
        }

        /// <summary>A profile brought back by Play Games brings its name too (this phone's copy was "You", or the guest's).</summary>
        void TakeName()
        {
            string name = _session.User?.Name;
            if (!string.IsNullOrWhiteSpace(name)) Settings.PlayerName = name;
        }

        bool Declined(string userId) => PlayerPrefs.GetString(_prefix + DeclinedKey, "") == userId;

        void Remember(string userId)
        {
            PlayerPrefs.SetString(_prefix + DeclinedKey, userId);
            PlayerPrefs.Save();
        }

        /// <summary>Removes what this keeps in PlayerPrefs (tests clean up with it).</summary>
        public void Forget()
        {
            PlayerPrefs.DeleteKey(_prefix + DeclinedKey);
            PlayerPrefs.Save();
            _session.SignedIn -= OnSignedIn;
        }
    }
}
