// The pre-game flow the menus drive: quick match, private rooms, and picking
// a match back up after a reconnect. Owns the MatchSocket and lends it to the
// OnlineSession while a match runs.
//
// Call Tick every frame from whatever screen is up (it is not a
// MonoBehaviour). While a match is live the OnlineSession drains the socket
// instead, and the lobby resumes at game_over. The async methods never throw:
// they report failures through Error (friendly text) and return false/null.
// Dispose when leaving online play: it closes the socket.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed partial class OnlineLobby : IDisposable
    {
        readonly Session _session;
        readonly Economy _economy;

        public MatchSocket Socket { get; }
        /// <summary>The match in progress, if any (also set after one ends, until the next starts).</summary>
        public OnlineSession ActiveSession { get; private set; }
        public ServerMsg.RoomUpdate Room { get; private set; }
        public string RoomId { get; private set; }
        public string RoomCode { get; private set; }
        public bool IsHost { get; private set; }
        public bool IsQueued { get; private set; }
        /// <summary>The socket stopped for a reason it has already given (an update, a refused version, a sign-out).</summary>
        public bool StoppedWithReason { get; private set; }
        public bool InRoom => RoomId != null;

        public event Action<ServerMsg.RoomUpdate> RoomUpdated;
        public event Action<OnlineSession> MatchStarted;
        /// <summary>Nobody to play after 30 s in the queue: offer a game against the computer (still queued).</summary>
        public event Action OfferBotGame;
        /// <summary>Something failed; the text is ready to show.</summary>
        public event Action<string> Error;
        /// <summary>The room this player was in has gone (the host closed it).</summary>
        public event Action RoomClosed;
        /// <summary>This player is no longer in a room, however that came about (left, closed, or online play ended).</summary>
        public event Action RoomLeft;
        /// <summary>4001 or HTTP 426: this build is below the floor. Without a listener, it is said through Error.</summary>
        public event Action UpdateRequired;
        public event Action Replaced;
        public event Action SessionExpired;
        public event Action Restricted;
        /// <summary>
        /// 4006: the server does not play this app's rules version (null: the close named no
        /// versions). Without a listener, it is said through Error.
        /// </summary>
        public event Action<RulesRefusal?> RulesUnsupported;
        /// <summary>
        /// A room on another rules version than this app, or a server that does not play it
        /// (409 rules_mismatch), with the words for it. Without a listener, they go to Error.
        /// </summary>
        public event Action<RulesRefusal, string> RulesMismatch;

        Mode _queuedMode;
        int _queuedPlayers;

        public OnlineLobby() : this(Session.Shared, Economy.Shared)
        {
        }

        public OnlineLobby(Session session, Economy economy)
        {
            _session = session;
            _economy = economy;
            Socket = new MatchSocket(SocketUrl, RefreshForSocket);
            Socket.Connected += OnConnected;
            // The update screen says it all; a toast under it would only repeat it.
            Socket.UpdateRequired += () =>
            {
                IsQueued = false;
                StoppedWithReason = true;
                if (UpdateRequired != null) UpdateRequired();
                else Error?.Invoke(Friendly.Error(ErrorCodes.UpdateRequired));
            };
            Socket.SessionExpired += () => Stopped(SessionExpired, ErrorCodes.SignedOut);
            Socket.Restricted += () => Stopped(Restricted, "restricted");
            Socket.Replaced += () => Stopped(Replaced, "replaced");
            Socket.RulesUnsupported += r =>
            {
                IsQueued = false;
                StoppedWithReason = true;
                if (RulesUnsupported != null) RulesUnsupported(r);
                else Error?.Invoke(r?.AppBehind == false ? RulesVersions.ServerBehind : Friendly.Error(ErrorCodes.UpdateRequired));
            };
        }

        /// <summary>Opens the socket and waits (up to the timeout) for it to connect.</summary>
        public async Awaitable<bool> Connect(float timeoutSeconds = 10f)
        {
            try
            {
                await _session.EnsureSignedIn();
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
            StoppedWithReason = false;
            Socket.Start();
            var waited = Stopwatch.StartNew();
            while (!Socket.IsConnected)
            {
                if (!Socket.IsRunning)
                {
                    // Stopped for a reason (an update, a refused version): raise it now, so the
                    // caller's screen knows why before it moves on.
                    Tick(0);
                    return false;
                }
                if (waited.Elapsed.TotalSeconds > timeoutSeconds)
                {
                    Error?.Invoke(Friendly.Error(ErrorCodes.Network));
                    return false;
                }
                await Awaitable.NextFrameAsync();
            }
            return true;
        }

        /// <summary>
        /// The mode a start asks for: Freestyle when 3 of a 4-seat room's seats are taken, the
        /// only game 3 can play; otherwise none, so the room plays its own. The host's START
        /// says so before it is pressed (docs/api.md: a Classic room never turns Freestyle
        /// unasked), and a room this phone did not make has no mode it could check first.
        /// </summary>
        public static Mode? StartMode(ServerMsg.RoomUpdate room)
        {
            if (room?.Seats == null) return null;
            int present = 0;
            foreach (var seat in room.Seats)
                if (seat.Player != null) present++;
            return room.Seats.Count == 4 && present == 3 ? Mode.Freestyle : (Mode?)null;
        }

        /// <summary>Joins the quick-match queue for a mode and player count (2 or 4, or 3 in Freestyle).</summary>
        public async Awaitable<bool> QuickMatch(Mode mode, int players)
        {
            if (!await Connect()) return false;
            _queuedMode = mode;
            _queuedPlayers = players;
            IsQueued = Socket.Send(new ClientMsg.QueueJoin { Mode = mode, Players = players });
            if (!IsQueued) Error?.Invoke(Friendly.Error(ErrorCodes.Network));
            return IsQueued;
        }

        /// <summary>Stops looking for a quick match, and leaves any room this player is waiting in.</summary>
        public void Cancel()
        {
            if (IsQueued) Socket.Send(new ClientMsg.QueueLeave());
            IsQueued = false;
            if (InRoom) LeaveRoom().Forget("room.leave");
        }

        public const string ThreeSeatsNotOpen = "Rooms for 3 aren't open yet. Make a room for 2 or 4.";

        /// <summary>Creates a private room and returns its code (null on failure). Needs a room card.</summary>
        public async Awaitable<string> CreateRoom(int seats, Mode mode)
        {
            if (!await Connect()) return null;
            LeaveQueue();
            try
            {
                var room = await _economy.CreateRoom(seats, mode);
                EnterRoom(room, host: true);
                return room.Code;
            }
            catch (ApiException e) when (RulesVersions.FromError(e) is RulesRefusal r)
            {
                // A version this server does not play: the app is behind it, or it behind the app.
                Mismatch(r, r.AppBehind ? RulesVersions.UpdateLine(r) : RulesVersions.ServerBehind);
                return null;
            }
            catch (ApiException e) when (e.Code == "bad_seats" && seats == 3 && mode == Mode.Freestyle)
            {
                // A playable room refused: a server from before three-player rooms.
                NetLog.Info("lobby: " + e.Message);
                Error?.Invoke(ThreeSeatsNotOpen);
                return null;
            }
            catch (Exception e)
            {
                Fail(e);
                return null;
            }
        }

        /// <summary>
        /// Takes a seat in a friend's room, friendly or tournament (the answer's kind says which,
        /// as does every room_update). Lobby updates follow as RoomUpdated.
        /// </summary>
        public async Awaitable<bool> JoinRoom(string code)
        {
            if (!await Connect()) return false;
            LeaveQueue();
            try
            {
                var room = await _economy.JoinRoom(code);
                EnterRoom(room, host: false);
                return true;
            }
            catch (ApiException e) when (RulesVersions.FromError(e) is RulesRefusal r)
            {
                // The room took its host's version: say which of the two apps has to update.
                Mismatch(r, RulesVersions.RoomMessage(r));
                return false;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        /// <summary>
        /// The host starts the room's game: every seat filled, or 3 of a 4-seat room's, who play
        /// Freestyle (see <see cref="StartMode"/>). Refusals arrive as Error.
        /// </summary>
        public bool StartRoom()
        {
            if (!InRoom)
            {
                Error?.Invoke(Friendly.Error(ErrorCodes.NoSuchRoom));
                return false;
            }
            if (Socket.Send(new ClientMsg.RoomStart { RoomId = RoomId, Mode = StartMode(Room) })) return true;
            Error?.Invoke(Friendly.Error(ErrorCodes.Network));
            return false;
        }

        /// <summary>
        /// The host hands the room to another member; a RoomUpdated with the new host
        /// follows.
        /// </summary>
        public async Awaitable<bool> MakeHost(string publicId)
        {
            if (!InRoom || !IsHost) return false;
            try
            {
                await _economy.SetRoomHost(RoomId, publicId);
                return true;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        /// <summary>
        /// Leaves the room. It stays open for the others: a host who leaves hands it to
        /// the next member, and the last one out closes it.
        /// </summary>
        public async Awaitable<bool> LeaveRoom()
        {
            string id = RoomId;
            ClearRoom();
            if (id == null) return true;
            try
            {
                await _economy.DeleteRoom(id);
                return true;
            }
            catch (ApiException e) when (e.Code == ErrorCodes.NoSuchRoom)
            {
                return true;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        public void Dispose()
        {
            ClearRoom();
            ActiveSession?.Dispose();
            Socket.Dispose();
        }

        void LeaveQueue()
        {
            if (IsQueued) Socket.Send(new ClientMsg.QueueLeave());
            IsQueued = false;
        }

        void ClearRoom()
        {
            bool was = RoomId != null;
            RoomId = null;
            RoomCode = null;
            Room = null;
            IsHost = false;
            RoomKind = null;
            RoomMode = null;
            Tournament = null;
            TournamentReceivedAtMs = -1;
            // The server stops a watch when its watcher leaves the room (spectate_end left).
            ForgetWatch();
            if (was) RoomLeft?.Invoke();
        }

        void OnConnected()
        {
            // The server drops a socket's queue place with the socket; take it again.
            if (IsQueued) Socket.Send(new ClientMsg.QueueJoin { Mode = _queuedMode, Players = _queuedPlayers });
            // A watch belongs to one socket too: ask again, and a fresh snapshot brings the table up to date.
            if (_watching != null) Socket.Send(new ClientMsg.Spectate { MatchId = _watching });
        }

        void Stopped(Action specific, string code)
        {
            IsQueued = false;
            StoppedWithReason = true;
            specific?.Invoke();
            Error?.Invoke(code switch
            {
                "replaced" => "You're playing on another device.",
                "restricted" => "Online play isn't available for this account.",
                _ => Friendly.Error(code),
            });
        }

        void Fail(Exception e)
        {
            NetLog.Info("lobby: " + e.Message);
            Error?.Invoke(Friendly.Error(e, "lobby"));
        }

        void Mismatch(RulesRefusal r, string text)
        {
            NetLog.Info($"lobby: rules mismatch ({r})");
            if (RulesMismatch != null) RulesMismatch(r, text);
            else Error?.Invoke(text);
        }

        async Task<string> SocketUrl()
        {
            try
            {
                return ServerConfig.SocketUrl(await _session.FreshAccessToken());
            }
            catch (ApiException e) when (!e.IsNetwork && e.Status == 401)
            {
                // No refreshable session: a guest can still sign in by device id.
                return await SignInAgain() ? ServerConfig.SocketUrl(_session.AccessToken) : null;
            }
        }

        async Task<bool> RefreshForSocket()
        {
            try
            {
                await _session.Refresh();
                return true;
            }
            catch (ApiException e) when (!e.IsNetwork && (e.Status == 400 || e.Status == 401))
            {
                return await SignInAgain();
            }
        }

        async Task<bool> SignInAgain()
        {
            try
            {
                await _session.EnsureSignedIn();
                return _session.IsSignedIn;
            }
            catch (ApiException e) when (!e.IsNetwork)
            {
                return false;
            }
        }
    }
}
