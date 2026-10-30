// Google Play Games Services v2 through Assets/Plugins/Android/PlayGames.androidlib:
// whether Play Games has signed the player in, the sign-in a player asks for,
// and the one-time server auth code the server trades for the player's id.
// There is no third-party Unity plugin: PlayGamesBridge.java is the whole
// Android side and this file the whole C# side. Anywhere but an Android player
// (the editor, the compile harness, the tests) Play Games is unavailable, and
// every call says so instead of failing.
//
// The bridge hands over facts (Google's status code, how long Google's own
// screens hid the game, how long the call took); PlayGamesFacts turns them into
// a status here, in plain C#, so the rules have EditMode tests. Play Games v2
// answers most failed sign-ins exactly as it answers a player backing out, so
// telling them apart is the whole point of those rules.
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading;
using UnityEngine.Scripting;
#endif

namespace Carrom.Game.Services
{
    public enum PlayGamesStatus
    {
        Ok,
        /// <summary>Play Games has not signed the player in (and was not asked to show anything).</summary>
        NotSignedIn,
        /// <summary>The player saw Google's own sign-in screen and backed out of it.</summary>
        Cancelled,
        /// <summary>No Play Games here: not an Android player, or no Google Play services.</summary>
        Unavailable,
        /// <summary>Anything else; <see cref="PlayGamesResult.Code"/> and the message say what, for the log.</summary>
        Failed,
        /// <summary>Google could not be reached.</summary>
        Network,
        /// <summary>This build is not set up for Play Games: its signing key, app id or package is not in the console, or the account is not a tester.</summary>
        Misconfigured,
        /// <summary>Google Play services (or the Play Store) is too old, updating or switched off.</summary>
        PlayServicesOutdated,
        /// <summary>No answer in time (PlayGamesAccount's limit, not Google's).</summary>
        Timeout,
    }

    /// <summary>Which call a result answers; the same answer means different things to different calls.</summary>
    public enum PlayGamesStep
    {
        /// <summary>isAuthenticated: shows nothing.</summary>
        Check,
        /// <summary>signIn: may show Google's screens.</summary>
        SignIn,
        /// <summary>requestServerSideAccess: a one-time server auth code.</summary>
        Code,
        /// <summary>Google's prompt to update Play services.</summary>
        Update,
        /// <summary>POST /auth/exchange with a code: the game's sign-in through Play Games.</summary>
        Exchange,
        /// <summary>POST /auth/link with a code.</summary>
        Link,
        /// <summary>POST /auth/exchange with a code, to switch to the profile Play Games already has.</summary>
        Switch,
    }

    /// <summary>Whether this phone's Google Play services can run Play Games.</summary>
    public enum PlayServicesState
    {
        Ready,
        /// <summary>Installed but too old, updating or switched off: Google's own prompt can fix it.</summary>
        NeedsUpdate,
        /// <summary>Not there (or not Google's): nothing to offer.</summary>
        Missing,
    }

    public readonly struct PlayGamesResult
    {
        public readonly PlayGamesStatus Status;
        /// <summary>The server auth code, for ServerAuthCode; null otherwise. Never logged.</summary>
        public readonly string Value;
        /// <summary>Play Games' own words on a failure (exception class and message), for the log.</summary>
        public readonly string Message;
        /// <summary>Google's status code (CommonStatusCodes / GamesClientStatusCodes), -1 for none.</summary>
        public readonly int Code;
        /// <summary>How long Google's own screens hid the game while the call ran.</summary>
        public readonly long AwayMs;

        public PlayGamesResult(PlayGamesStatus status, string value = null, string message = null, int code = -1, long awayMs = 0)
        {
            Status = status;
            Value = value;
            Message = message;
            Code = code;
            AwayMs = awayMs;
        }

        public bool Ok => Status == PlayGamesStatus.Ok;

        /// <summary>The player saw one of Google's screens during the call.</summary>
        public bool ShownUi => AwayMs > 0;

        public override string ToString() =>
            Status + (Code != -1 ? $" code={Code}" : "") + (ShownUi ? $" ui={AwayMs}ms" : "") + (Message == null ? "" : $" ({Message})");
    }

    /// <summary>What the account needs from Play Games. Tests hand in a stand-in.</summary>
    public interface IPlayGames
    {
        /// <summary>Google Play services is ready for Play Games here.</summary>
        bool Available { get; }
        /// <summary>Google Play services is here but must be updated (or switched on) first: <see cref="UpdatePlayServices"/>.</summary>
        bool PlayServicesNeedUpdate { get; }
        /// <summary>Whether Play Games has signed the player in. Shows nothing.</summary>
        Awaitable<PlayGamesResult> IsAuthenticated();
        /// <summary>Signs in on the player's request; Play Games may show its own screen.</summary>
        Awaitable<PlayGamesResult> SignIn();
        /// <summary>A new one-time server auth code for <see cref="PlayGames.WebClientId"/>. Single-use: one per request.</summary>
        /// <param name="forceRefresh">Play Games' forceRefreshToken: only after it handed back a code already spent.</param>
        /// <param name="openId">
        /// Ask for the OPEN_ID scope too, so the server can record the player's Google identity. Google
        /// shows a one-time consent screen for it, so only codes the player asked for (a button, a
        /// switch, a link code) ask; a launch never does.
        /// </param>
        Awaitable<PlayGamesResult> ServerAuthCode(bool forceRefresh, bool openId);
        /// <summary>Google's own prompt to update or switch on Google Play services.</summary>
        Awaitable<PlayGamesResult> UpdatePlayServices();
    }

    public static class PlayGames
    {
        /// <summary>
        /// The web OAuth client of the carrom-guys Google Cloud project, the one the server
        /// holds the secret for. Play Games issues server auth codes for this client only.
        /// </summary>
        public const string WebClientId = "382383627088-53mjtm70mq4g7pnhtc4b5uj98t0b9ai2.apps.googleusercontent.com";

        public static IPlayGames Shared { get; set; } = Create();

        static IPlayGames Create()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidPlayGames();
#else
            return new UnavailablePlayGames();
#endif
        }
    }

    /// <summary>
    /// The bridge's facts, read. Every number here is Google's: CommonStatusCodes,
    /// GamesClientStatusCodes and ConnectionResult of play-services 18 / games-v2 22.1.0.
    /// </summary>
    public static class PlayGamesFacts
    {
        /// <summary>
        /// Below this Google Play services version, Play Games v2 signs in through the Play Store,
        /// and with a Play Store older than <see cref="PlayStoreForSignIn"/> (or none) it fails at
        /// once, with nothing shown and nothing said (games-v2 22.1.0, GamesApiManager).
        /// </summary>
        public const int PlayServicesForSignIn = 220812000;
        public const int PlayStoreForSignIn = 82470600;

        /// <summary>
        /// A player who sees Google's screen and backs out of it takes longer than this. A
        /// shorter absence is one of Google's screens opening and failing by itself, which
        /// Play Games reports exactly as it reports a cancel.
        /// </summary>
        public const long CancelTakesMs = 700;

        /// <summary>What the bridge's answer to <paramref name="step"/> means.</summary>
        /// <param name="raw">PlayGamesBridge's status: ok, not_authenticated, error, empty or unavailable.</param>
        /// <param name="playServices">Google Play services' versionCode, -1 unknown; read only for a sign-in that showed nothing.</param>
        /// <param name="playStore">The Play Store's versionCode, -1 when it is not installed.</param>
        public static PlayGamesStatus Classify(PlayGamesStep step, string raw, int code, long awayMs, int playServices = -1, int playStore = -1)
        {
            switch (raw)
            {
                case "ok": return PlayGamesStatus.Ok;
                case "unavailable": return PlayGamesStatus.Unavailable;
                case "not_authenticated":
                    if (step == PlayGamesStep.Check) return PlayGamesStatus.NotSignedIn;
                    if (awayMs >= CancelTakesMs) return PlayGamesStatus.Cancelled;
                    return PlayStoreTooOld(playServices, playStore) ? PlayGamesStatus.PlayServicesOutdated : PlayGamesStatus.Failed;
                case "error": return FromCode(code, awayMs);
                default: return PlayGamesStatus.Failed;
            }
        }

        /// <summary>A failed task's status code.</summary>
        public static PlayGamesStatus FromCode(int code, long awayMs) => code switch
        {
            // CANCELED: also what a task gets when Play Games drops it, so only a player who saw a screen cancelled.
            16 => awayMs >= CancelTakesMs ? PlayGamesStatus.Cancelled : PlayGamesStatus.Failed,
            // SIGN_IN_REQUIRED
            4 => PlayGamesStatus.NotSignedIn,
            // NETWORK_ERROR, TIMEOUT, NETWORK_ERROR_NO_DATA, NETWORK_ERROR_OPERATION_FAILED
            7 or 15 or 26504 or 26506 => PlayGamesStatus.Network,
            // DEVELOPER_ERROR, LICENSE_CHECK_FAILED, APP_MISCONFIGURED, GAME_NOT_FOUND
            10 or 26507 or 26508 or 26509 => PlayGamesStatus.Misconfigured,
            // SERVICE_VERSION_UPDATE_REQUIRED, SERVICE_DISABLED, SERVICE_UPDATING
            2 or 3 or 18 => PlayGamesStatus.PlayServicesOutdated,
            _ => PlayGamesStatus.Failed,
        };

        /// <summary>The SDK's own test for a sign-in it will not even try.</summary>
        public static bool PlayStoreTooOld(int playServices, int playStore) =>
            playServices >= 0 && playServices < PlayServicesForSignIn && playStore < PlayStoreForSignIn;

        /// <summary>GoogleApiAvailability.isGooglePlayServicesAvailable's answer (-1: asking failed).</summary>
        public static PlayServicesState PlayServices(int connectionResult) => connectionResult switch
        {
            0 => PlayServicesState.Ready,
            // SERVICE_VERSION_UPDATE_REQUIRED, SERVICE_DISABLED, SERVICE_UPDATING: Google's prompt fixes these.
            // SERVICE_MISSING and SERVICE_INVALID are left out: on a phone without Google the prompt has nowhere to go.
            2 or 3 or 18 => PlayServicesState.NeedsUpdate,
            _ => PlayServicesState.Missing,
        };
    }

    /// <summary>Everywhere but an Android player.</summary>
    public sealed class UnavailablePlayGames : IPlayGames
    {
        public bool Available => false;
        public bool PlayServicesNeedUpdate => false;
        public Awaitable<PlayGamesResult> IsAuthenticated() => Unavailable();
        public Awaitable<PlayGamesResult> SignIn() => Unavailable();
        public Awaitable<PlayGamesResult> ServerAuthCode(bool forceRefresh, bool openId) => Unavailable();
        public Awaitable<PlayGamesResult> UpdatePlayServices() => Unavailable();

#pragma warning disable CS1998 // Answers at once.
        static async Awaitable<PlayGamesResult> Unavailable() => new PlayGamesResult(PlayGamesStatus.Unavailable, null, "Play Games needs an Android phone");
#pragma warning restore CS1998
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    sealed class AndroidPlayGames : IPlayGames
    {
        const string BridgeClass = "in.vickyapp.carromguys.playgames.PlayGamesBridge";

        // Ready is kept for the process; anything else is asked again, so a player who has just
        // updated Play services finds the button working without restarting the game.
        bool _ready;
        bool _bridgeMissing;
        int _lastStatus = int.MinValue;

        public bool Available => Services() == PlayServicesState.Ready;
        public bool PlayServicesNeedUpdate => Services() == PlayServicesState.NeedsUpdate;

        PlayServicesState Services()
        {
            if (_ready) return PlayServicesState.Ready;
            if (_bridgeMissing) return PlayServicesState.Missing;
            int status;
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                status = bridge.CallStatic<int>("playServicesStatus", activity);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[signin] Play Games bridge missing: " + e.Message);
                Crash.Report(e, "bridge.play_games");
                _bridgeMissing = true;
                return PlayServicesState.Missing;
            }
            var state = PlayGamesFacts.PlayServices(status);
            if (state == PlayServicesState.Ready) _ready = true;
            else if (status != _lastStatus) Debug.Log($"[signin] Google Play services answers {status}: {state}");
            _lastStatus = status;
            return state;
        }

        public Awaitable<PlayGamesResult> IsAuthenticated() => Call(PlayGamesStep.Check, "isAuthenticated");
        public Awaitable<PlayGamesResult> SignIn() => Call(PlayGamesStep.SignIn, "signIn");
        public Awaitable<PlayGamesResult> ServerAuthCode(bool forceRefresh, bool openId) =>
            Call(PlayGamesStep.Code, "requestServerAuthCode", PlayGames.WebClientId, forceRefresh, openId);
        public Awaitable<PlayGamesResult> UpdatePlayServices() => Call(PlayGamesStep.Update, "updatePlayServices");

        static AndroidJavaObject Activity()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return player.GetStatic<AndroidJavaObject>("currentActivity");
        }

        Awaitable<PlayGamesResult> Call(PlayGamesStep step, string method, string argument = null, bool forceRefresh = false, bool openId = false)
        {
            var source = new AwaitableCompletionSource<PlayGamesResult>();
            if (step == PlayGamesStep.Update ? _bridgeMissing : !Available)
            {
                source.SetResult(new PlayGamesResult(PlayGamesStatus.Unavailable, null, "no Google Play services"));
                return source.Awaitable;
            }
            var callback = new Callback(step, SynchronizationContext.Current, source);
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                if (argument == null) bridge.CallStatic(method, activity, callback);
                else bridge.CallStatic(method, activity, argument, forceRefresh, openId, callback);
            }
            catch (Exception e)
            {
                source.TrySetResult(new PlayGamesResult(PlayGamesStatus.Failed, null, e.GetType().Name + ": " + e.Message));
            }
            return source.Awaitable;
        }

        /// <summary>The versions the SDK's own Play Store check reads (the Play Store is -1 when it is missing).</summary>
        static (int playServices, int playStore) Versions()
        {
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                return (bridge.CallStatic<int>("packageVersion", activity, "com.google.android.gms"),
                        bridge.CallStatic<int>("packageVersion", activity, "com.android.vending"));
            }
            catch (Exception)
            {
                return (-1, -1);
            }
        }

        /// <summary>
        /// PlayGamesBridge.Callback. Java calls it on Android's main thread, which is not
        /// Unity's: the answer is posted to the context the call was made from, so whatever
        /// awaits it carries on on Unity's main thread.
        /// </summary>
        [Preserve]
        sealed class Callback : AndroidJavaProxy
        {
            readonly PlayGamesStep _step;
            readonly SynchronizationContext _context;
            readonly AwaitableCompletionSource<PlayGamesResult> _source;

            public Callback(PlayGamesStep step, SynchronizationContext context, AwaitableCompletionSource<PlayGamesResult> source)
                : base(BridgeClass + "$Callback")
            {
                _step = step;
                _context = context;
                _source = source;
            }

            // Dispatched here rather than left to AndroidJavaProxy's reflection, which picks the
            // method by the arguments' runtime types and so never matches a call with a null in it.
            // Unity unboxes Java's Integer and Long to int and long before this sees them.
            public override AndroidJavaObject Invoke(string methodName, object[] args)
            {
                if (methodName != "onResult" || args == null || args.Length != 6) return base.Invoke(methodName, args);
                string raw = args[0] as string, value = args[1] as string, detail = args[5] as string;
                int code = (int)Number(args[2]);
                long away = Number(args[3]);
                void Answer()
                {
                    // Only a sign-in that showed nothing needs the versions, and JNI is safest from Unity's thread.
                    var (playServices, playStore) = raw == "not_authenticated" && away == 0 && _step != PlayGamesStep.Check ? Versions() : (-1, -1);
                    var status = PlayGamesFacts.Classify(_step, raw, code, away, playServices, playStore);
                    if (status == PlayGamesStatus.PlayServicesOutdated && raw == "not_authenticated")
                        detail = $"Play services {playServices}, Play Store {playStore}: too old for Play Games to sign in";
                    _source.TrySetResult(new PlayGamesResult(status, value, detail, code, away));
                }
                if (_context != null) _context.Post(_ => Answer(), null);
                else Answer();
                return null;
            }

            static long Number(object o) => o switch
            {
                int i => i,
                long l => l,
                short s => s,
                _ => -1,
            };
        }
    }
#endif
}
