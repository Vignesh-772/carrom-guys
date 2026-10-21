// Google Play Games Services v2 through Assets/Plugins/Android/PlayGames.androidlib:
// whether Play Games has signed the player in, the sign-in a player asks for,
// and the one-time server auth code the server trades for the player's id.
// There is no third-party Unity plugin: PlayGamesBridge.java is the whole
// Android side and this file the whole C# side. Anywhere but an Android player
// (the editor, the compile harness, the tests) Play Games is unavailable, and
// every call says so instead of failing.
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
        /// <summary>The player closed Play Games' own sign-in screen.</summary>
        Cancelled,
        /// <summary>No Play Games here: not an Android player, or no Google Play services.</summary>
        Unavailable,
        Failed,
    }

    public readonly struct PlayGamesResult
    {
        public readonly PlayGamesStatus Status;
        /// <summary>The server auth code, for ServerAuthCode; null otherwise.</summary>
        public readonly string Value;
        /// <summary>Play Games' own words on a failure, for the log.</summary>
        public readonly string Message;

        public PlayGamesResult(PlayGamesStatus status, string value = null, string message = null)
        {
            Status = status;
            Value = value;
            Message = message;
        }

        public bool Ok => Status == PlayGamesStatus.Ok;

        public override string ToString() => Message == null ? Status.ToString() : $"{Status} ({Message})";
    }

    /// <summary>What the account needs from Play Games. Tests hand in a stand-in.</summary>
    public interface IPlayGames
    {
        bool Available { get; }
        /// <summary>Whether Play Games has signed the player in. Shows nothing.</summary>
        Awaitable<PlayGamesResult> IsAuthenticated();
        /// <summary>Signs in on the player's request; Play Games may show its own screen.</summary>
        Awaitable<PlayGamesResult> SignIn();
        /// <summary>A new one-time server auth code for <see cref="PlayGames.WebClientId"/>. Single-use: one per request.</summary>
        Awaitable<PlayGamesResult> ServerAuthCode();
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

    /// <summary>Everywhere but an Android player.</summary>
    public sealed class UnavailablePlayGames : IPlayGames
    {
        public bool Available => false;
        public Awaitable<PlayGamesResult> IsAuthenticated() => Unavailable();
        public Awaitable<PlayGamesResult> SignIn() => Unavailable();
        public Awaitable<PlayGamesResult> ServerAuthCode() => Unavailable();

#pragma warning disable CS1998 // Answers at once.
        static async Awaitable<PlayGamesResult> Unavailable() => new PlayGamesResult(PlayGamesStatus.Unavailable, null, "Play Games needs an Android phone");
#pragma warning restore CS1998
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    sealed class AndroidPlayGames : IPlayGames
    {
        const string BridgeClass = "in.vickyapp.carromguys.playgames.PlayGamesBridge";

        bool? _available;

        public bool Available
        {
            get
            {
                if (_available == null)
                {
                    try
                    {
                        using var bridge = new AndroidJavaClass(BridgeClass);
                        using var activity = Activity();
                        _available = bridge.CallStatic<bool>("isAvailable", activity);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[carrom] Play Games bridge missing: " + e.Message);
                        Crash.Report(e, "bridge.play_games");
                        _available = false;
                    }
                }
                return _available.Value;
            }
        }

        public Awaitable<PlayGamesResult> IsAuthenticated() => Call("isAuthenticated");
        public Awaitable<PlayGamesResult> SignIn() => Call("signIn");
        public Awaitable<PlayGamesResult> ServerAuthCode() => Call("requestServerAuthCode", PlayGames.WebClientId);

        static AndroidJavaObject Activity()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return player.GetStatic<AndroidJavaObject>("currentActivity");
        }

        Awaitable<PlayGamesResult> Call(string method, string argument = null)
        {
            var source = new AwaitableCompletionSource<PlayGamesResult>();
            if (!Available)
            {
                source.SetResult(new PlayGamesResult(PlayGamesStatus.Unavailable, null, "no Google Play services"));
                return source.Awaitable;
            }
            var callback = new Callback(SynchronizationContext.Current, source);
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                if (argument == null) bridge.CallStatic(method, activity, callback);
                else bridge.CallStatic(method, activity, argument, callback);
            }
            catch (Exception e)
            {
                source.TrySetResult(new PlayGamesResult(PlayGamesStatus.Failed, null, e.Message));
            }
            return source.Awaitable;
        }

        /// <summary>
        /// PlayGamesBridge.Callback. Java calls it on Android's main thread, which is not
        /// Unity's: the answer is posted to the context the call was made from, so whatever
        /// awaits it carries on on Unity's main thread.
        /// </summary>
        [Preserve]
        sealed class Callback : AndroidJavaProxy
        {
            readonly SynchronizationContext _context;
            readonly AwaitableCompletionSource<PlayGamesResult> _source;

            public Callback(SynchronizationContext context, AwaitableCompletionSource<PlayGamesResult> source)
                : base(BridgeClass + "$Callback")
            {
                _context = context;
                _source = source;
            }

            // Dispatched here rather than left to AndroidJavaProxy's reflection, which picks the
            // method by the arguments' runtime types and so never matches a call with a null in it.
            public override AndroidJavaObject Invoke(string methodName, object[] args)
            {
                if (methodName != "onResult" || args == null || args.Length != 3) return base.Invoke(methodName, args);
                var result = new PlayGamesResult(Parse(args[0] as string), args[1] as string, args[2] as string);
                if (_context != null) _context.Post(_ => _source.TrySetResult(result), null);
                else _source.TrySetResult(result);
                return null;
            }

            static PlayGamesStatus Parse(string status) => status switch
            {
                "ok" => PlayGamesStatus.Ok,
                "not_signed_in" => PlayGamesStatus.NotSignedIn,
                "cancelled" => PlayGamesStatus.Cancelled,
                "unavailable" => PlayGamesStatus.Unavailable,
                _ => PlayGamesStatus.Failed,
            };
        }
    }
#endif
}
