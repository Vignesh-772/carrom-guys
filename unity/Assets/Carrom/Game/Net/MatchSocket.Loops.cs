// MatchSocket's loops: the supervisor (connect, reconnect, close codes) and,
// per connection, the receiver, the sender and the pinger. Only the receiver,
// sender and pinger run on the thread pool; the supervisor resumes on the
// context Start() was called from, so its callbacks run on the main thread.
using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Carrom.Core;

namespace Carrom.Game.Net
{
    public sealed partial class MatchSocket
    {
        /// <summary>A frame has arrived on the current connection (it is really up).</summary>
        volatile bool _gotFrame;
        /// <summary>The connection that owns _connected; an older one tearing down must not clear it.</summary>
        volatile ClientWebSocket _live;

        async Task Supervise(CancellationToken stop)
        {
            int authFailures = 0;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    string url;
                    try
                    {
                        url = await _connectUrl();
                    }
                    catch (Exception e)
                    {
                        NetLog.Info("no socket URL yet: " + e.Message);
                        if (!await Backoff(stop)) return;
                        continue;
                    }
                    if (stop.IsCancellationRequested) return;
                    if (url == null)
                    {
                        End(Kind.SessionExpired);
                        return;
                    }

                    int code = await RunConnection(url, stop);
                    if (stop.IsCancellationRequested) return;
                    if (_gotFrame) authFailures = 0;

                    switch (code)
                    {
                        case CloseCode.UpdateRequired:
                            End(Kind.UpdateRequired);
                            return;
                        case CloseCode.Restricted:
                            End(Kind.Restricted);
                            return;
                        case CloseCode.Replaced:
                            End(Kind.Replaced);
                            return;
                        case CloseCode.RulesUnsupported:
                            End(Kind.RulesUnsupported);
                            return;
                        case CloseCode.SessionExpired:
                            // A fresh token that is refused again means the problem is
                            // not the token's age (wrong server, deleted account).
                            if (++authFailures > 2)
                            {
                                End(Kind.SessionExpired);
                                return;
                            }
                            bool refreshed;
                            try
                            {
                                refreshed = await _refreshSession();
                            }
                            catch (Exception e)
                            {
                                NetLog.Info("refresh failed, will retry: " + e.Message);
                                if (!await Backoff(stop)) return;
                                continue;
                            }
                            if (!refreshed)
                            {
                                End(Kind.SessionExpired);
                                return;
                            }
                            continue;
                    }
                    if (!await Backoff(stop)) return;
                }
            }
            catch (Exception e)
            {
                NetLog.Warn("socket supervisor stopped: " + e);
                // Online play is over for this lobby until it is opened again (unless it was closed on purpose).
                if (!(e is OperationCanceledException && stop.IsCancellationRequested)) Crash.Report(e, "socket.supervisor");
            }
        }

        async Task<bool> Backoff(CancellationToken stop)
        {
            _attempt = Math.Min(_attempt + 1, MaxAttempt);
            int delay = BackoffMs(_attempt);
            NetLog.Info($"reconnecting in {delay} ms (attempt {_attempt})");
            try
            {
                await Task.Delay(delay, stop);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        void End(Kind why)
        {
            Post(why);
            _connected = false;
            _run?.Cancel();
        }

        /// <summary>One connection, start to finish. Returns its close code, 0 for none, -1 if it never opened.</summary>
        async Task<int> RunConnection(string url, CancellationToken stop)
        {
            var ws = new ClientWebSocket();
            var link = CancellationTokenSource.CreateLinkedTokenSource(stop);
            bool opened = false;
            int code = 0;
            try
            {
                using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    connectTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                    await ws.ConnectAsync(new Uri(url), connectTimeout.Token);
                }
                opened = true;
                while (_outbox.TryDequeue(out _))
                {
                    // Frames queued for the previous link are stale (old aims, old pings).
                }
                _gotFrame = false;
                Touch();
                _live = ws;
                _connected = true;
                _everConnected = true;
                Post(Kind.Connected);
                NetLog.Info("socket connected");
                // An early pong proves the link both ways, and resets the backoff.
                Send(new ClientMsg.Ping());
                _ = SendLoop(ws, link.Token);
                _ = PingLoop(ws, link.Token);
                code = await ReceiveLoop(ws, link.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                NetLog.Info("socket failed: " + e.Message);
                // The server's version gate answers the upgrade request itself
                // with HTTP 426, so a too-old build never gets as far as a 4001
                // close. netstandard2.1 exposes no status code; the message does.
                if (!opened && Mentions(e, "'426'")) code = CloseCode.UpdateRequired;
            }
            finally
            {
                if (ReferenceEquals(_live, ws))
                {
                    _live = null;
                    _connected = false;
                }
                // Cancelled, not disposed: the sender and pinger may still be
                // unwinding on the thread pool with this token.
                link.Cancel();
                try
                {
                    ws.Abort();
                    ws.Dispose();
                }
                catch (Exception)
                {
                    // Already torn down.
                }
            }
            if (opened && !stop.IsCancellationRequested) Post(Kind.Disconnected, code);
            return opened || code == CloseCode.UpdateRequired ? code : -1;
        }

        static bool Mentions(Exception e, string text)
        {
            for (; e != null; e = e.InnerException)
                if (e.Message != null && e.Message.Contains(text)) return true;
            return false;
        }

        async Task<int> ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[16 * 1024];
            var frame = new MemoryStream();
            while (true)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    int code = (int)(result.CloseStatus ?? 0);
                    NetLog.Info($"socket closed by server: {code} {result.CloseStatusDescription}");
                    // 4006 names the versions in its reason; kept before End() raises it.
                    _closeReason = result.CloseStatusDescription;
                    try
                    {
                        using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", bye.Token).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // The server has gone either way.
                    }
                    return code;
                }
                frame.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;

                Touch();
                if (!_gotFrame)
                {
                    _gotFrame = true;
                    _attempt = 0;
                }
                if (result.MessageType == WebSocketMessageType.Text)
                {
                    string text = Encoding.UTF8.GetString(frame.GetBuffer(), 0, (int)frame.Length);
                    ServerMsg msg = null;
                    try
                    {
                        msg = Wire.ParseServer(text);
                    }
                    catch (Exception e)
                    {
                        // The warning reaches crash breadcrumbs, and a frame can carry players' names:
                        // the text itself is for the editor's log only.
                        NetLog.Warn($"unreadable {FrameType(text)} frame of {text.Length} chars: {e.Message}");
                        NetLog.Info("unreadable frame: " + text);
                        Crash.Failure("WireParse", $"{e.GetType().Name} reading a {FrameType(text)} frame of {text.Length} chars",
                            "socket.read", ("error", TelemetryScrub.Text(e.Message, 200)));
                    }
                    // Unknown types parse to null; pongs only matter to Touch().
                    if (msg != null && !(msg is ServerMsg.Pong)) _inbox.Enqueue(new Item(Kind.Message, msg, 0, NowMs));
                }
                frame.SetLength(0);
            }
        }

        async Task SendLoop(ClientWebSocket ws, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await _outSignal.WaitAsync(ct).ConfigureAwait(false);
                    while (_outbox.TryDequeue(out var text))
                    {
                        var bytes = Encoding.UTF8.GetBytes(text);
                        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                NetLog.Info("send failed: " + e.Message);
                try { ws.Abort(); } catch (Exception) { }
            }
        }

        async Task PingLoop(ClientWebSocket ws, CancellationToken ct)
        {
            var sincePing = TimeSpan.Zero;
            // Fine enough for the in-match check; a one-second wake-up costs nothing.
            var step = TimeSpan.FromSeconds(1);
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(step, ct).ConfigureAwait(false);
                    bool inMatch = InMatch;
                    if (SilentTooLong(SilentSeconds(), inMatch))
                    {
                        // A phone that changed networks can leave a socket open on
                        // a path that no longer exists; nothing would ever wake it.
                        NetLog.Info("socket silent too long; dropping it");
                        ws.Abort();
                        return;
                    }
                    sincePing += step;
                    if (sincePing.TotalSeconds >= PingEvery(inMatch))
                    {
                        sincePing = TimeSpan.Zero;
                        Send(new ClientMsg.Ping());
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                NetLog.Info("pinger stopped: " + e.Message);
            }
        }

        void Touch() => Interlocked.Exchange(ref _lastFrameTicks, DateTime.UtcNow.Ticks);

        double SilentSeconds() => (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastFrameTicks)) / (double)TimeSpan.TicksPerSecond;

        static readonly Regex TypeField = new Regex("\"t\"\\s*:\\s*\"([a-z0-9_]{1,40})\"", RegexOptions.CultureInvariant);

        /// <summary>The message type a frame names in its "t" ("shot_result"), or "untyped".</summary>
        static string FrameType(string text)
        {
            var m = text == null ? null : TypeField.Match(text);
            return m != null && m.Success ? m.Groups[1].Value : "untyped";
        }
    }
}
