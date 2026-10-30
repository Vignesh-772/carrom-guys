// The realtime socket: one per signed-in player, owned by OnlineLobby and lent
// to the OnlineSession during a match.
//
// Threads: frames are received and parsed off the main thread into a queue;
// the main thread drains it from Tick. Every event here is raised from
// Drain/TryDequeue, so on the main thread. Start() must be called on the main
// thread too: the supervisor loop resumes on Unity's synchronization context,
// which is what lets it call back into the Session (UnityWebRequest) safely.
//
// Close codes (Carrom.Core.CloseCode): 4001 stops and raises UpdateRequired
// (the server actually refuses an old build's upgrade with HTTP 426, which is
// treated the same);
// 4002 refreshes the session and reconnects; 4003 stops (Restricted); 4005
// stops and raises Replaced; 4006 stops and raises RulesUnsupported with the
// two versions its close reason names. Anything else reconnects with backoff
// 400 ms · 2^(n-1), n capped at 6, for as long as the socket is running.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Carrom.Core;

namespace Carrom.Game.Net
{
    public sealed partial class MatchSocket : IDisposable
    {
        public const int PingSeconds = 15;
        /// <summary>No frame for this long (pongs included) means the link is dead.</summary>
        public const int SilenceSeconds = 40;
        /// <summary>
        /// During a match a dead link must show within a turn (20 s): on our own turn the
        /// opponent sends nothing, so pongs are all that arrive, and at 15 s / 40 s a shot
        /// sent down a link that died with a network change went nowhere until the server
        /// had timed the player out.
        /// </summary>
        public const int MatchPingSeconds = 4;
        public const int MatchSilenceSeconds = 10;
        public const int MaxAttempt = 6;
        public const int BaseBackoffMs = 400;

        enum Kind
        {
            Message,
            Connected,
            Disconnected,
            UpdateRequired,
            SessionExpired,
            Restricted,
            Replaced,
            RulesUnsupported,
        }

        readonly struct Item
        {
            public readonly Kind Kind;
            public readonly ServerMsg Msg;
            public readonly int Code;
            /// <summary>When the frame arrived (NowMs), for a message.</summary>
            public readonly long ReceivedAtMs;

            public Item(Kind kind, ServerMsg msg = null, int code = 0, long receivedAtMs = -1)
            {
                Kind = kind;
                Msg = msg;
                Code = code;
                ReceivedAtMs = receivedAtMs;
            }
        }

        /// <summary>A monotonic clock in milliseconds, safe on any thread.</summary>
        public static long NowMs => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

        /// <summary>
        /// When the message TryDequeue last returned arrived on the socket (NowMs; -1 before
        /// any). Messages wait in the inbox while the table animates, and a turn's clock
        /// started when it arrived, not when it is read.
        /// </summary>
        public long ReceivedAtMs { get; private set; } = -1;

        readonly Func<Task<string>> _connectUrl;
        readonly Func<Task<bool>> _refreshSession;
        readonly ConcurrentQueue<Item> _inbox = new ConcurrentQueue<Item>();
        readonly ConcurrentQueue<string> _outbox = new ConcurrentQueue<string>();
        readonly SemaphoreSlim _outSignal = new SemaphoreSlim(0);

        CancellationTokenSource _run;
        volatile bool _connected;
        volatile bool _everConnected;
        volatile int _attempt;
        long _lastFrameTicks;

        /// <param name="connectUrl">
        /// The full ws(s):// URL with a fresh token. Return null when there is no
        /// session to connect with (raises SessionExpired and stops); throw for a
        /// transient failure (retried with backoff).
        /// </param>
        /// <param name="refreshSession">
        /// Called after close 4002. True: refreshed, reconnect. False: the session
        /// is over (SessionExpired, stop). Throwing counts as a transient failure.
        /// </param>
        public MatchSocket(Func<Task<string>> connectUrl, Func<Task<bool>> refreshSession)
        {
            _connectUrl = connectUrl ?? throw new ArgumentNullException(nameof(connectUrl));
            _refreshSession = refreshSession ?? (() => Task.FromResult(false));
        }

        object _match;

        /// <summary>A match is reading this socket: the link is checked more often (MatchPingSeconds).</summary>
        public bool InMatch => Volatile.Read(ref _match) != null;

        /// <summary>The match <paramref name="owner"/> is on. Main thread.</summary>
        public void EnterMatch(object owner) => Volatile.Write(ref _match, owner);

        /// <summary>The match <paramref name="owner"/> is over; a newer match keeps the faster check. Main thread.</summary>
        public void LeaveMatch(object owner)
        {
            if (ReferenceEquals(Volatile.Read(ref _match), owner)) Volatile.Write(ref _match, null);
        }

        /// <summary>Seconds between pings.</summary>
        public static int PingEvery(bool inMatch) => inMatch ? MatchPingSeconds : PingSeconds;

        /// <summary>No frame for <paramref name="silentSeconds"/>: the link is dead and is dropped.</summary>
        public static bool SilentTooLong(double silentSeconds, bool inMatch) => silentSeconds > (inMatch ? MatchSilenceSeconds : SilenceSeconds);

        public bool IsRunning => _run != null && !_run.IsCancellationRequested;
        public bool IsConnected => _connected;
        /// <summary>Running, not connected, and either it was connected before or an attempt has failed.</summary>
        public bool IsReconnecting => IsRunning && !_connected && (_everConnected || _attempt > 0);
        /// <summary>Consecutive failed attempts (0 while healthy), capped at MaxAttempt.</summary>
        public int Attempt => _attempt;

        public event Action Connected;
        /// <summary>The link dropped. The argument is the close code, or 0 when there was none.</summary>
        public event Action<int> Disconnected;
        /// <summary>4001: this build is too old. The socket has stopped.</summary>
        public event Action UpdateRequired;
        /// <summary>The session could not be refreshed: sign in again. The socket has stopped.</summary>
        public event Action SessionExpired;
        /// <summary>4003: the account is restricted. The socket has stopped.</summary>
        public event Action Restricted;
        /// <summary>4005: another device signed in to this account. The socket has stopped.</summary>
        public event Action Replaced;
        /// <summary>
        /// 4006: the server does not play this app's rules version. The versions are the close
        /// reason's, null when it named none: then which side is behind is not known. The
        /// socket has stopped; retrying would only be refused again.
        /// </summary>
        public event Action<RulesRefusal?> RulesUnsupported;

        /// <summary>The last close's reason text, read when 4006 is raised (the socket has stopped by then).</summary>
        volatile string _closeReason;

        /// <summary>Starts connecting (and keeps reconnecting). Main thread. Idempotent.</summary>
        public void Start()
        {
            if (IsRunning) return;
            _run = new CancellationTokenSource();
            _attempt = 0;
            _ = Supervise(_run.Token);
        }

        /// <summary>Closes the socket for good (until Start is called again).</summary>
        public void Stop()
        {
            var run = _run;
            if (run == null) return;
            if (!run.IsCancellationRequested) run.Cancel();
            _connected = false;
        }

        public void Dispose() => Stop();

        /// <summary>
        /// Drops the current connection (it reconnects as after any drop): the link looks up
        /// but the server has stopped answering. Main thread.
        /// </summary>
        public void Drop()
        {
            var ws = _live;
            if (ws == null) return;
            NetLog.Info("dropping a link that stopped answering");
            try
            {
                ws.Abort();
            }
            catch (Exception)
            {
                // Already torn down.
            }
        }

        /// <summary>Queues a message for sending. False (and dropped) when not connected.</summary>
        public bool Send(ClientMsg msg)
        {
            if (!_connected) return false;
            _outbox.Enqueue(Wire.Serialize(msg));
            _outSignal.Release();
            return true;
        }

        /// <summary>
        /// The next server message, raising any connection events queued before
        /// it on the way. Main thread.
        /// </summary>
        public bool TryDequeue(out ServerMsg msg)
        {
            while (_inbox.TryDequeue(out var item))
            {
                if (item.Kind == Kind.Message)
                {
                    msg = item.Msg;
                    ReceivedAtMs = item.ReceivedAtMs;
                    return true;
                }
                Raise(item);
            }
            msg = null;
            return false;
        }

        /// <summary>Hands every queued message to <paramref name="handle"/>. Main thread.</summary>
        public void Drain(Action<ServerMsg> handle)
        {
            while (TryDequeue(out var msg)) handle(msg);
        }

        void Raise(Item item)
        {
            switch (item.Kind)
            {
                case Kind.Connected: Connected?.Invoke(); break;
                case Kind.Disconnected: Disconnected?.Invoke(item.Code); break;
                case Kind.UpdateRequired: UpdateRequired?.Invoke(); break;
                case Kind.SessionExpired: SessionExpired?.Invoke(); break;
                case Kind.Restricted: Restricted?.Invoke(); break;
                case Kind.Replaced: Replaced?.Invoke(); break;
                case Kind.RulesUnsupported: RulesUnsupported?.Invoke(RulesVersions.FromCloseReason(_closeReason)); break;
            }
        }

        void Post(Kind kind, int code = 0) => _inbox.Enqueue(new Item(kind, null, code));

        /// <summary>Backoff before attempt n (1-based): 400, 800, … 12 800 ms.</summary>
        public static int BackoffMs(int attempt) => BaseBackoffMs << (Math.Max(1, Math.Min(attempt, MaxAttempt)) - 1);
    }
}
