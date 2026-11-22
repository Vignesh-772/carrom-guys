// OnlineLobby: tournament rooms (docs/api.md, Tournament rooms). A tournament
// room is a room of kind "tournament": made, joined, shared and left like any
// room, started by its host for one room card, and run by the server as a
// knockout it describes, whole, in every tournament_update. The lobby keeps
// the newest one, says when the player's gate opens or a watch begins, and
// passes the bracket's watcher counts to the match on the table. It works out
// nothing about the bracket itself.
using System;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed partial class OnlineLobby
    {
        /// <summary>What the room this player is in is; null outside a room. A server before tournament rooms says nothing: friendly.</summary>
        public RoomKind? RoomKind { get; private set; }

        public bool InTournamentRoom => InRoom && RoomKind == Carrom.Core.RoomKind.Tournament;

        /// <summary>The room's knockout as the server last sent it: running, or the last one played. Null before the first.</summary>
        public TournamentView Tournament { get; private set; }

        /// <summary>When <see cref="Tournament"/> arrived (MatchSocket.NowMs): its gates' clocks count from then.</summary>
        public long TournamentReceivedAtMs { get; private set; } = -1;

        /// <summary>
        /// Every match's mode in this room, when this phone knows it: it made the room, or a
        /// tournament has been played in it (room_update carries no mode). Null otherwise.
        /// </summary>
        public Mode? RoomMode { get; private set; }

        /// <summary>This player's public id, to find them in the bracket.</summary>
        public string MyPublicId => _session.User?.PublicId;

        /// <summary>The watch on the table, while there is one.</summary>
        public SpectatorSession Spectating { get; private set; }

        /// <summary>A newer tournament_update has replaced <see cref="Tournament"/>.</summary>
        public event Action<TournamentView> TournamentUpdated;

        /// <summary>A watch has begun (spectate_snapshot): put it on the table.</summary>
        public event Action<SpectatorSession> SpectateStarted;

        /// <summary>The server stopped a watch: over, your_match (your own match_found follows) or left.</summary>
        public event Action<string, SpectateEndReason?> SpectateEnded;

        public const string TournamentsNotOpen = "Tournaments aren't open yet. Make a room for friends meanwhile.";

        /// <summary>The match this phone last asked to watch; null when not watching.</summary>
        string _watching;

        /// <summary>
        /// Makes a tournament room for 3 to 8 and returns its code (null on failure, said through
        /// Error). Free: the host's one card goes when the tournament starts. A server from before
        /// tournaments makes a friendly room of it (or refuses more than 4 seats): that room is left
        /// again and the player is told tournaments are not open.
        /// </summary>
        public async Awaitable<string> CreateTournament(int seats, Mode mode)
        {
            if (!await Connect()) return null;
            LeaveQueue();
            seats = Math.Max(TournamentBracket.MinPlayers, Math.Min(TournamentBracket.MaxPlayers, seats));
            RoomInfo room;
            try
            {
                room = await _economy.CreateTournament(seats, mode);
            }
            catch (ApiException e) when (RulesVersions.FromError(e) is RulesRefusal r)
            {
                Mismatch(r, r.AppBehind ? RulesVersions.UpdateLine(r) : RulesVersions.ServerBehind);
                return null;
            }
            catch (ApiException e) when (e.Code == ErrorCodes.BadSeats || e.Code == ErrorCodes.BadKind || e.Code == ErrorCodes.FeatureDisabled)
            {
                // More than 4 seats from a server before tournaments, a kind it does not know, or the flag off.
                NetLog.Info("lobby: tournament refused: " + e.Code);
                Error?.Invoke(TournamentsNotOpen);
                return null;
            }
            catch (Exception e)
            {
                Fail(e);
                return null;
            }
            if (!room.IsTournament)
            {
                NetLog.Info($"lobby: the server made a {room.Kind ?? "friendly"} room for a tournament; leaving it");
                if (room.RoomId != null)
                {
                    try
                    {
                        await _economy.DeleteRoom(room.RoomId);
                    }
                    catch (Exception e)
                    {
                        NetLog.Info("lobby: leaving the stray room failed: " + e.Message);
                    }
                }
                Error?.Invoke(TournamentsNotOpen);
                return null;
            }
            EnterRoom(room, host: true);
            RoomMode = mode;
            return room.Code;
        }

        /// <summary>A room this player has just made or joined, with its kind from the answer.</summary>
        void EnterRoom(RoomInfo room, bool host)
        {
            if (room.RoomId != RoomId)
            {
                Tournament = null;
                TournamentReceivedAtMs = -1;
                RoomMode = null;
                ForgetWatch();
            }
            RoomId = room.RoomId;
            RoomCode = room.Code;
            IsHost = host;
            RoomKind = room.IsTournament ? Carrom.Core.RoomKind.Tournament : Carrom.Core.RoomKind.Friendly;
        }

        /// <summary>
        /// The host starts a tournament with whoever is in the room (3 at least). The server charges
        /// one room card and draws the bracket; refusals (too_few_players, no_room_cards…) come as
        /// Error. The room's mode is every match's, so none is sent.
        /// </summary>
        public bool StartTournament()
        {
            if (!InTournamentRoom)
            {
                Error?.Invoke(Friendly.Error(ErrorCodes.NoSuchRoom));
                return false;
            }
            if (Socket.Send(new ClientMsg.RoomStart { RoomId = RoomId })) return true;
            Error?.Invoke(Friendly.Error(ErrorCodes.Network));
            return false;
        }

        /// <summary>At this match's ready gate: it is dealt once both players have said so.</summary>
        public bool SendReady(string matchId)
        {
            if (!InTournamentRoom || string.IsNullOrEmpty(matchId)) return false;
            if (Socket.Send(new ClientMsg.TournamentReady { MatchId = matchId })) return true;
            Error?.Invoke(Friendly.Error(ErrorCodes.Network));
            return false;
        }

        /// <summary>
        /// Asks to watch a live match of this room's tournament, instead of any watched before.
        /// The snapshot that answers raises <see cref="SpectateStarted"/>.
        /// </summary>
        public bool Spectate(string matchId)
        {
            if (!InTournamentRoom || string.IsNullOrEmpty(matchId)) return false;
            _watching = matchId;
            if (Socket.Send(new ClientMsg.Spectate { MatchId = matchId })) return true;
            // Sent again when the socket comes back (OnConnected).
            Error?.Invoke(Friendly.Error(ErrorCodes.Network));
            return false;
        }

        /// <summary>Stops watching: the table has let go of the watch. Nothing comes back.</summary>
        public void StopSpectating()
        {
            bool was = _watching != null;
            ForgetWatch();
            if (was) Socket.Send(new ClientMsg.SpectateStop());
        }

        /// <summary>Forgets the watch here only (the server has already stopped it, or never will send it).</summary>
        void ForgetWatch()
        {
            _watching = null;
            Spectating = null;
        }

        /// <summary>The table let go of a watch: unless a newer one replaced it, the server is told to stop.</summary>
        void ReleaseWatch(SpectatorSession session)
        {
            if (Spectating != session) return;
            Spectating = null;
            if (_watching != session.MatchId) return;
            _watching = null;
            Socket.Send(new ClientMsg.SpectateStop());
        }

        void OnTournament(ServerMsg.TournamentUpdate u)
        {
            if (u?.Tournament == null) return;
            // A straggler from a room this player has since left.
            if (RoomId != null && u.RoomId != null && u.RoomId != RoomId) return;
            Tournament = u.Tournament;
            TournamentReceivedAtMs = Socket.ReceivedAtMs >= 0 ? Socket.ReceivedAtMs : MatchSocket.NowMs;
            RoomMode = Tournament.Mode;
            if (InRoom) RoomKind = Carrom.Core.RoomKind.Tournament;
            var live = ActiveSession;
            if (live != null && !live.IsOver && !live.IsDisposed) live.SetWatchers(TournamentBracket.WatchersOf(Tournament, live.MatchId));
            if (Spectating != null && !Spectating.IsDisposed) Spectating.SetWatchers(TournamentBracket.WatchersOf(Tournament, Spectating.MatchId));
            TournamentUpdated?.Invoke(Tournament);
        }

        void OnSnapshot(ServerMsg.SpectateSnapshot s)
        {
            // The answer to a watch since switched for another: the newer one's snapshot follows.
            if (s?.MatchId == null || s.MatchId != _watching) return;
            long at = Socket.ReceivedAtMs;
            var current = Spectating;
            if (current != null && current.MatchId == s.MatchId && !current.IsDisposed && !current.IsOver)
            {
                // A reconnect asked again: the same table, brought up to date.
                current.Push(s, at);
                return;
            }
            var session = new SpectatorSession(s, at, ReleaseWatch);
            session.ResultHeadline = winner => TournamentBracket.AfterWatchedMatch(Tournament, session.MatchId, winner);
            session.SetWatchers(TournamentBracket.WatchersOf(Tournament, s.MatchId));
            Spectating = session;
            SpectateStarted?.Invoke(session);
        }

        void OnSpectated(ServerMsg.Spectated s)
        {
            // Frames of a match no longer watched are dropped: no spectate_end comes for a switch.
            var session = Spectating;
            if (session == null || s?.MatchId == null || s.MatchId != _watching || s.MatchId != session.MatchId) return;
            session.Push(s.Event, Socket.ReceivedAtMs);
        }

        void OnSpectateEnd(ServerMsg.SpectateEnd e)
        {
            if (e?.MatchId == null || e.MatchId != _watching) return;
            var session = Spectating;
            _watching = null;
            session?.EndWatch(e.Reason);
            SpectateEnded?.Invoke(e.MatchId, e.Reason);
        }

        void RefusedWatch()
        {
            var session = Spectating;
            string id = session?.MatchId ?? _watching;
            ForgetWatch();
            if (id == null) return;
            session?.EndWatch(SpectateEndReason.Left);
            SpectateEnded?.Invoke(id, SpectateEndReason.Left);
        }

        /// <summary>A tournament match of this player's own is starting: any watch is over (the server ended it first).</summary>
        void OwnMatchStarting(OnlineSession session)
        {
            ForgetWatch();
            if (!session.IsTournament) return;
            session.SetWatchers(TournamentBracket.WatchersOf(Tournament, session.MatchId));
            session.TournamentHeadline = won => TournamentBracket.AfterMyMatch(Tournament, session.MatchId, won);
        }
    }
}
