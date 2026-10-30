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
// the account screen says what went wrong in a toast, in words chosen per
// outcome (Says), never the server's or Google's own.
//
// Every step's outcome goes to SignInLog with its code and time, cancels
// included: Play Games v2 reports most failures as a cancel, so the log is how
// the real reason is found. Every call to Play Games has a time limit, and the
// button runs one sign-in at a time.
//
// Codes the player asked for (the button, a switch, a link code's redeem) ask
// for the OPEN_ID scope too, so the server can record the player's Google
// identity for a later cross-platform sign-in. Google shows a one-time consent
// screen for it, so a launch never asks; and when asking with it fails in any
// way but a cancel, the code is asked for again without it: a Google identity
// is never worth a failed sign-in.
using System;
using System.Collections.Generic;
using System.Threading;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class PlayGamesAccount
    {
        const string DeclinedKey = "net.play_games_declined";

        /// <summary>isAuthenticated and server codes: Play Games answers these without showing anything.</summary>
        public const float CallSeconds = 20;
        /// <summary>
        /// signIn may sit on Google's account screens. Unity's clock stands still while they pause
        /// the game's activity, so this counts only the time the game is on screen, waiting.
        /// </summary>
        public const float SignInSeconds = 120;

        static PlayGamesAccount _shared;
        public static PlayGamesAccount Shared => _shared ??= new PlayGamesAccount(Session.Shared, PlayGames.Shared);

        /// <summary>
        /// Asks whether to switch to the profile this phone's Play Games player already has.
        /// True switches. Set by the interface; while it is unset no switch is offered.
        /// </summary>
        public Func<Awaitable<bool>> AskSwitch;
        /// <summary>
        /// The profile a switch found is waiting to be deleted: true keeps it (and switches), false
        /// or null stays on this phone's account. Set by the interface; unset, nothing is restored.
        /// </summary>
        public Func<DeletedAccount, Awaitable<bool?>> AskKeep;
        /// <summary>
        /// The game's own sign-in, with its age gate, for a button pressed on a phone with no
        /// session yet. True when signed in; false when the player stopped (having been told why).
        /// Set by the interface; unset, the button signs in with Session.EnsureSignedIn.
        /// </summary>
        public Func<Awaitable<bool>> SignInToGame;
        /// <summary>A short line for the player (a toast). Only what the player asked for speaks; launches stay quiet.</summary>
        public Action<string> Tell;
        /// <summary>The account gained Play Games or became another one: screens showing it should redraw.</summary>
        public event Action Changed;

        readonly Session _session;
        readonly IPlayGames _games;
        readonly string _prefix;
        readonly Func<float, CancellationToken, Awaitable> _delay;
        readonly HashSet<string> _triedLink = new HashSet<string>();
        bool _connected;
        bool _linking;
        bool _button;
        /// <summary>A launch or the button is running and links at its own end: sign-ins on the way do not.</summary>
        int _flows;
        int _launches;
        /// <summary>A flow the player started is asking for codes: they carry OPEN_ID.</summary>
        int _asked;

        /// <param name="delay">Waits out a time limit (Awaitable.WaitForSecondsAsync); tests hand in a clock they turn.</param>
        public PlayGamesAccount(Session session, IPlayGames games, string prefsPrefix = "", Func<float, CancellationToken, Awaitable> delay = null)
        {
            _session = session;
            _games = games;
            _prefix = prefsPrefix ?? "";
            _delay = delay ?? Awaitable.WaitForSecondsAsync;
            _session.SignedIn += OnSignedIn;
        }

        /// <summary>Whether this phone can use Play Games at all.</summary>
        public bool Available => _games.Available;

        /// <summary>The signed-in account carries this phone's Play Games player.</summary>
        public bool Linked => _session.PlayGamesLinked;

        /// <summary>
        /// Whether the account screen should offer "Sign in with Play Games". A phone whose Play
        /// services only needs an update is offered it too: the button offers the update.
        /// </summary>
        public bool Offer => (_games.Available || _games.PlayServicesNeedUpdate) && !Linked;

        /// <summary>The button's sign-in is running: a second press only says so.</summary>
        public bool Busy => _button;

        // Once per process: the scene loads again for every test. After the first frame: asking
        // Play services is a synchronous binder call, and the loading view comes first.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartAtLaunch() => AfterFirstFrame.Run("Play Games", () => Shared.OnLaunch().Forget("play_games.launch"));

        /// <summary>What a launch does with Play Games. Never throws.</summary>
        public async Awaitable OnLaunch()
        {
            _flows++;
            _launches++;
            Label();
            try
            {
                if (!_games.Available)
                {
                    if (_games.PlayServicesNeedUpdate)
                        SignInLog.Report(SignInLog.Launch, PlayGamesStep.Check, new PlayGamesResult(PlayGamesStatus.PlayServicesOutdated, null, "Google Play services needs an update"), 0);
                    else Debug.Log($"{SignInLog.Prefix} Play Games unavailable on this device");
                    return;
                }
                if (!ClientConfig.Current.PlayGamesAutoSignIn)
                {
                    Debug.Log($"{SignInLog.Prefix} Play Games at launch: switched off in Remote Config");
                    return;
                }
                var auth = await Ask(PlayGamesStep.Check, _games.IsAuthenticated, CallSeconds);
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
                            Debug.Log($"{SignInLog.Prefix} signed in with Play Games at launch");
                            TakeName();
                            Changed?.Invoke();
                        }
                    }
                    catch (Exception e) when (Session.NeedsAgeBracket(e))
                    {
                        Debug.Log($"{SignInLog.Prefix} new player: Play Games sign-in waits for the age gate");
                    }
                    catch (Exception e) when (Session.PlayGamesUnreachable(e))
                    {
                        Debug.Log($"{SignInLog.Prefix} Play Games could not be reached at launch; no guest was made, the next sign-in tries again");
                    }
                    return;
                }
                await _session.EnsureSignedIn();
                await LinkIfGuest(interactive: false);
            }
            catch (Exception e)
            {
                Debug.Log($"{SignInLog.Prefix} Play Games at launch: {e.Message}");
            }
            finally
            {
                _flows--;
                _launches--;
                Label();
            }
        }

        /// <summary>
        /// Names the flow the session's Play Games steps are logged under. A press during a launch
        /// overlaps it, and either can end first: the label follows what is still running.
        /// </summary>
        void Label() => _session.PlayGamesFlow = _button ? SignInLog.Button : _launches > 0 ? SignInLog.Launch : SignInLog.GameSignIn;

        /// <summary>
        /// The account screen's "Sign in with Play Games": signs in to Play Games if it has
        /// not, then to the game if it has not (through Play Games, so a reinstall gets its
        /// account back), then links this account or offers the profile the player already
        /// has. Says what happened either way. One at a time: a second press while one runs
        /// only says it is on its way.
        /// </summary>
        public async Awaitable SignInFromButton()
        {
            if (_button)
            {
                Tell?.Invoke("Signing in with Play Games…");
                return;
            }
            _button = true;
            _flows++;
            _asked++;
            Label();
            try
            {
                if (!_games.Available)
                {
                    if (_games.PlayServicesNeedUpdate) OfferPlayServicesUpdate();
                    else Tell?.Invoke(Says(PlayGamesStatus.Unavailable));
                    return;
                }
                var auth = await Ask(PlayGamesStep.Check, _games.IsAuthenticated, CallSeconds);
                // A Play Games that does not answer even this would not answer a sign-in either.
                if (!auth.Ok && auth.Status != PlayGamesStatus.Timeout) auth = await Ask(PlayGamesStep.SignIn, _games.SignIn, SignInSeconds);
                if (!auth.Ok)
                {
                    if (auth.Status == PlayGamesStatus.PlayServicesOutdated) OfferPlayServicesUpdate();
                    else Tell?.Invoke(Says(auth.Status));
                    return;
                }
                Connect();
                bool hadAccount = _session.IsSignedIn || _session.HasStoredSession;
                if (SignInToGame != null)
                {
                    if (!await SignInToGame()) return;
                }
                else await _session.EnsureSignedIn();
                if (!hadAccount && _session.PlayGamesLinked)
                {
                    // The game's sign-in went through Play Games: this is the Play Games profile, new or brought back.
                    TakeName();
                    Tell?.Invoke("Signed in with Play Games. Your progress is safe on any phone.");
                    Changed?.Invoke();
                    return;
                }
                await LinkIfGuest(interactive: true);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{SignInLog.Prefix} flow=button stopped: {e.Message}");
                Tell?.Invoke(Friendly.PlayGames(e));
            }
            finally
            {
                _button = false;
                _flows--;
                _asked--;
                Label();
            }
        }

        /// <summary>
        /// Runs <paramref name="work"/> (a link code's check or redeem) without the automatic link
        /// that follows other sign-ins: a switch prompt must not open in the middle of that flow, and
        /// the redeem itself says what became of this phone's Play Games player.
        /// </summary>
        public async Awaitable<T> Quietly<T>(Func<Awaitable<T>> work)
        {
            _flows++;
            try
            {
                return await work();
            }
            finally
            {
                _flows--;
            }
        }

        /// <summary>
        /// A fresh code the player asked for (a link code's redeem), with OPEN_ID; Unavailable when
        /// Play Games has not signed the player in. Never a code already sent.
        /// </summary>
        public async Awaitable<PlayGamesResult> CodeForPlayer()
        {
            if (!_games.Available || _session.PlayGamesCodes == null)
                return new PlayGamesResult(PlayGamesStatus.Unavailable, null, "Play Games is not signed in");
            _asked++;
            try
            {
                return await _session.NextPlayGamesCode();
            }
            finally
            {
                _asked--;
            }
        }

        /// <summary>
        /// Launches stop offering a switch to the profile this phone's Play Games player has, for
        /// this account: a link code's redeem found that player on another account and left it there.
        /// </summary>
        public void RememberDeclined(string userId)
        {
            if (!string.IsNullOrEmpty(userId)) Remember(userId);
        }

        /// <summary>
        /// What the button says when Play Games itself did not sign the player in. Short, and
        /// each says what the player can do; a player who backed out hears only a gentle note.
        /// </summary>
        public static string Says(PlayGamesStatus status) => status switch
        {
            PlayGamesStatus.Ok => null,
            PlayGamesStatus.Cancelled => "Play Games sign-in didn't finish. You can try again any time.",
            PlayGamesStatus.Network => Friendly.Error(ErrorCodes.Network),
            PlayGamesStatus.Timeout => "Play Games is taking too long to answer. Try again.",
            PlayGamesStatus.Misconfigured => "Play Games sign-in isn't available for this version of the game yet. You can keep playing as a guest.",
            PlayGamesStatus.PlayServicesOutdated => "Update Google Play services to sign in with Play Games.",
            PlayGamesStatus.Unavailable => "Play Games isn't available on this phone.",
            _ => "Couldn't sign in with Play Games. Try again, or keep playing as a guest.",
        };

        /// <summary>Says why, and opens Google's own prompt to update Play services.</summary>
        void OfferPlayServicesUpdate()
        {
            Tell?.Invoke(Says(PlayGamesStatus.PlayServicesOutdated));
            UpdatePlayServices().Forget("play_games.update_services");
        }

        async Awaitable UpdatePlayServices()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            PlayGamesResult result;
            try
            {
                result = await _games.UpdatePlayServices();
            }
            catch (Exception e)
            {
                result = new PlayGamesResult(PlayGamesStatus.Failed, null, e.GetType().Name + ": " + e.Message);
            }
            SignInLog.Report(SignInLog.Button, PlayGamesStep.Update, result, clock.ElapsedMilliseconds);
        }

        /// <summary>
        /// One call to Play Games (whether it has signed the player in, or the sign-in), with a time
        /// limit, reported to SignInLog. A sign-in Play Games confirms only after the limit is still
        /// taken up: on a slow first launch after a reinstall, the next sign-in then goes through
        /// Play Games and brings the account back, instead of making a guest in its place.
        /// </summary>
        async Awaitable<PlayGamesResult> Ask(PlayGamesStep step, Func<Awaitable<PlayGamesResult>> call, float seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string flow = _session.PlayGamesFlow;
            var result = await Timed(call, seconds, late =>
            {
                SignInLog.Report(flow, step, new PlayGamesResult(late.Status, null,
                    "answered after the time limit" + (late.Message == null ? "" : ": " + late.Message), late.Code, late.AwayMs), clock.ElapsedMilliseconds);
                if (late.Ok) Connect();
            });
            SignInLog.Report(_session.PlayGamesFlow, step, result, clock.ElapsedMilliseconds);
            return result;
        }

        /// <summary>
        /// The call's answer, or Timeout after <paramref name="seconds"/>: a Play Games task that
        /// never completes must not hold the button, or the links waiting behind it, for good.
        /// An answer that comes after the limit goes to <paramref name="late"/>, if any, and is
        /// otherwise dropped (a server code that comes late is never sent).
        /// </summary>
        async Awaitable<PlayGamesResult> Timed(Func<Awaitable<PlayGamesResult>> call, float seconds, Action<PlayGamesResult> late = null)
        {
            var answer = new AwaitableCompletionSource<PlayGamesResult>();
            var answered = new CancellationTokenSource();
            Relay(call, answer, answered, late).Forget("play_games.call");
            if (!answered.IsCancellationRequested) Expire(seconds, answer, answered.Token).Forget("play_games.time_limit");
            return await answer.Awaitable;
        }

        static async Awaitable Relay(Func<Awaitable<PlayGamesResult>> call, AwaitableCompletionSource<PlayGamesResult> answer, CancellationTokenSource answered,
                                     Action<PlayGamesResult> late)
        {
            PlayGamesResult result;
            try
            {
                result = await call();
            }
            catch (Exception e)
            {
                result = new PlayGamesResult(PlayGamesStatus.Failed, null, e.GetType().Name + ": " + e.Message);
            }
            // Stop the clock before answering: the answer runs the rest of the flow.
            answered.Cancel();
            if (!answer.TrySetResult(result)) late?.Invoke(result);
        }

        async Awaitable Expire(float seconds, AwaitableCompletionSource<PlayGamesResult> answer, CancellationToken answered)
        {
            try
            {
                await _delay(seconds, answered);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (answered.IsCancellationRequested) return;
            answer.TrySetResult(new PlayGamesResult(PlayGamesStatus.Timeout, null, $"no answer in {seconds:0} s"));
        }

        /// <summary>Lets the session ask Play Games for codes: one fresh code per request.</summary>
        void Connect()
        {
            if (_connected) return;
            _connected = true;
            _session.PlayGamesCodes = Code;
        }

        /// <summary>One code: with OPEN_ID while a flow the player started asks, else as a launch asks.</summary>
        async Awaitable<PlayGamesResult> Code(bool force)
        {
            if (_asked == 0) return await Timed(() => _games.ServerAuthCode(force, openId: false), CallSeconds);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var withOpenId = await Timed(() => _games.ServerAuthCode(force, openId: true), CallSeconds);
            if (withOpenId.Ok || withOpenId.Status == PlayGamesStatus.Cancelled) return withOpenId;
            SignInLog.Report(_session.PlayGamesFlow, PlayGamesStep.Code, new PlayGamesResult(withOpenId.Status, null,
                "with OPEN_ID: " + (withOpenId.Message ?? withOpenId.Status.ToString()) + "; asking again without it", withOpenId.Code, withOpenId.AwayMs),
                clock.ElapsedMilliseconds);
            return await Timed(() => _games.ServerAuthCode(force, openId: false), CallSeconds);
        }

        /// <summary>Any other sign-in (the age gate's, a refresh): a guest made then is linked then.</summary>
        void OnSignedIn(UserInfo user)
        {
            if (_connected && !_linking && _flows == 0) LinkIfGuest(interactive: false).Forget("play_games.link");
        }

        async Awaitable LinkIfGuest(bool interactive)
        {
            var user = _session.User;
            if (user?.Id == null) return;
            if (_linking)
            {
                if (interactive) Tell?.Invoke("Signing in with Play Games…");
                return;
            }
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
            // The profile Play Games would offer may be the one the player let go while it waits to be erased.
            if (!interactive && _session.LettingGo) return;
            _triedLink.Add(user.Id);
            _linking = true;
            try
            {
                await _session.WithFreshPlayGamesCode(PlayGamesStep.Link, code => _session.LinkPlayGames(code));
                if (interactive) Tell?.Invoke("Signed in with Play Games. Your progress is safe on any phone.");
                Changed?.Invoke();
            }
            catch (PlayGamesCodeException e)
            {
                if (interactive) Tell?.Invoke(Says(e.Result.Status));
            }
            catch (ApiException e) when (e.Code == ErrorCodes.IdentityTaken)
            {
                await OfferSwitch(user, interactive);
            }
            catch (ApiException e)
            {
                if (interactive) Tell?.Invoke(Friendly.PlayGames(e));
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
                Debug.Log($"{SignInLog.Prefix} kept the guest; the Play Games profile stays where it is");
                return;
            }
            _asked++;
            try
            {
                // The link spent the last code; the exchange gets its own. "Switch profiles?" says
                // nothing of a deletion (a launch may ask it), so a profile waiting to be deleted,
                // perhaps from another phone, comes back only when the player keeps it here.
                try
                {
                    await _session.WithFreshPlayGamesCode(PlayGamesStep.Switch, code => _session.SignInWithPlayGames(code));
                }
                catch (ApiException e) when (e.Code == ErrorCodes.AccountDeleted)
                {
                    bool? keep = AskKeep == null ? null : await AskKeep(DeletedAccount.From(e));
                    if (keep != true)
                    {
                        GameEvents.SignIn("play_games", "switch", "kept_guest", ErrorCodes.AccountDeleted);
                        Remember(guest.Id);
                        Debug.Log($"{SignInLog.Prefix} the Play Games profile is being deleted and was not kept; the guest stays");
                        if (keep == false) Tell?.Invoke("Staying on this profile.");
                        return;
                    }
                    await _session.WithFreshPlayGamesCode(PlayGamesStep.Switch, code => _session.SignInWithPlayGames(code, restore: true));
                }
                TakeName();
                Tell?.Invoke("Welcome back! You're on your Play Games profile.");
                Changed?.Invoke();
            }
            catch (PlayGamesCodeException e)
            {
                Tell?.Invoke(Says(e.Result.Status));
            }
            catch (ApiException e)
            {
                Tell?.Invoke(Friendly.PlayGames(e));
            }
            finally
            {
                _asked--;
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
