// OnlineLobby: the socket messages that arrive outside a match, and the
// hand-over to an OnlineSession when one starts.
using System.Linq;
using Carrom.Core;

namespace Carrom.Game.Net
{
    public sealed partial class OnlineLobby
    {
        /// <summary>A match is live and reading the socket itself.</summary>
        bool MatchDraining => ActiveSession != null && !ActiveSession.IsOver && !ActiveSession.IsDisposed;

        /// <summary>Pumps the socket while no match is. Main thread, every frame.</summary>
        public void Tick(float deltaSeconds)
        {
            if (MatchDraining) return;
            while (Socket.TryDequeue(out var msg))
            {
                Handle(msg);
                // Everything after match_found / state_resume is the match's.
                if (MatchDraining) return;
            }
        }

        /// <summary>
        /// Applies one server message as Tick does with each the socket delivers. The tests feed
        /// the lobby frames through it; nothing else needs to.
        /// </summary>
        public void Receive(ServerMsg msg)
        {
            if (msg != null) Handle(msg);
        }

        void Handle(ServerMsg msg)
        {
            switch (msg)
            {
                case ServerMsg.MatchFound m:
                    Begin(OnlineSession.FromMatchFound(Socket, m, Aside));
                    break;
                case ServerMsg.StateResume r:
                    if (ActiveSession != null && ActiveSession.MatchId == r.MatchId && !ActiveSession.IsOver && !ActiveSession.IsDisposed)
                        ActiveSession.Handle(r);
                    else
                        Begin(OnlineSession.FromResume(Socket, r, Aside));
                    break;
                default:
                    Aside(msg);
                    break;
            }
        }

        /// <summary>Messages that are not about a running match; also what the session passes back.</summary>
        void Aside(ServerMsg msg)
        {
            switch (msg)
            {
                case ServerMsg.RoomUpdate u:
                    if (u.RoomId != RoomId)
                    {
                        Tournament = null;
                        TournamentReceivedAtMs = -1;
                        RoomMode = null;
                    }
                    Room = u;
                    RoomId = u.RoomId;
                    RoomCode = u.Code;
                    RoomKind = u.Kind ?? Carrom.Core.RoomKind.Friendly;
                    string me = _session.User?.PublicId;
                    if (me != null)
                    {
                        var mine = u.Seats.FirstOrDefault(s => s.Player?.PublicId == me);
                        if (mine != null) IsHost = mine.Seat == u.Host;
                    }
                    RoomUpdated?.Invoke(u);
                    break;
                case ServerMsg.OfferBotGame _:
                    if (IsQueued) OfferBotGame?.Invoke();
                    break;
                case ServerMsg.WalletUpdate w:
                    Economy.PublishCounts(w.Coins, w.RoomCards);
                    break;
                case ServerMsg.MatchFound m:
                    // A new match while the old session was still open (it was
                    // abandoned without a game_over reaching it).
                    Begin(OnlineSession.FromMatchFound(Socket, m, Aside));
                    break;
                case ServerMsg.TournamentUpdate t:
                    OnTournament(t);
                    break;
                case ServerMsg.SpectateSnapshot snapshot:
                    OnSnapshot(snapshot);
                    break;
                case ServerMsg.Spectated watched:
                    OnSpectated(watched);
                    break;
                case ServerMsg.SpectateEnd end:
                    OnSpectateEnd(end);
                    break;
                case ServerMsg.Error e:
                    if (e.Code == ErrorCodes.RoomClosed)
                    {
                        ClearRoom();
                        RoomClosed?.Invoke();
                    }
                    // A watch the server refused is not coming, and the table leaves any it was showing.
                    if (e.Code == ErrorCodes.CannotSpectate) RefusedWatch();
                    if (e.Code == ErrorCodes.AlreadyPlaying || e.Code == "bad_players") IsQueued = false;
                    Error?.Invoke(Friendly.Error(e.Code, e.Message));
                    break;
                default:
                    // Stragglers from a finished match (a late turn, an aim): nothing to do.
                    break;
            }
        }

        void Begin(OnlineSession session)
        {
            IsQueued = false;
            OwnMatchStarting(session);
            if (ActiveSession != null && ActiveSession != session) ActiveSession.Dispose();
            ActiveSession = session;
            MatchStarted?.Invoke(session);
        }
    }
}
