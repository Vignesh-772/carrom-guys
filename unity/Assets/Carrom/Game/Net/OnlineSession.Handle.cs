// OnlineSession: what each server message does to the match.
using System;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;

namespace Carrom.Game.Net
{
    public sealed partial class OnlineSession
    {
        /// <summary>
        /// Applies one server message, the one the socket last handed out (its arrival time is
        /// the socket's ReceivedAtMs). Main thread; normally called from Tick.
        /// </summary>
        public void Handle(ServerMsg msg) => Handle(msg, _socket.ReceivedAtMs);

        /// <summary>Applies one server message that arrived at <paramref name="receivedAtMs"/> (MatchSocket.NowMs; -1: now).</summary>
        public void Handle(ServerMsg msg, long receivedAtMs)
        {
            switch (msg)
            {
                case ServerMsg.ShotResult r: OnShotResult(r); break;
                case ServerMsg.TurnStarted t: OnTurn(t, receivedAtMs); break;
                case ServerMsg.OpponentAim a:
                    if (a.Player != Viewer)
                        AimChanged?.Invoke(a.Player, new ShotInput { Place = a.Place, DirX = a.DirX, DirY = a.DirY, Power = a.Power });
                    break;
                case ServerMsg.TurnSkipped s: OnSkipped(s); break;
                case ServerMsg.StateResume r: OnResume(r, receivedAtMs); break;
                case ServerMsg.ShotRejected r: OnRejected(r); break;
                case ServerMsg.PlayerDisconnected d:
                    Notice?.Invoke(d.GraceSeconds > 0
                        ? $"{NameOf(d.Player)} disconnected. Waiting {d.GraceSeconds}s…"
                        : $"{NameOf(d.Player)} left the game");
                    break;
                case ServerMsg.PlayerReconnected p:
                    Notice?.Invoke($"{NameOf(p.Player)} is back");
                    break;
                case ServerMsg.Emote e:
                    if (e.Player != Viewer) EmoteReceived?.Invoke(e.Player, e.Id);
                    break;
                case ServerMsg.Error e:
                    Notice?.Invoke(Friendly.Error(e.Code, e.Message));
                    break;
                case ServerMsg.GameOver g: OnGameOver(g); break;
                case ServerMsg.Pong _: break;
                default:
                    _passThrough?.Invoke(msg);
                    break;
            }
        }

        void OnShotResult(ServerMsg.ShotResult r)
        {
            if (r.Turn < State.ShotNumber)
            {
                // The answer to a shot re-sent after a reconnect whose result the
                // resume already contained. Nothing to animate or adopt.
                if (_pending.HasValue && _pending.Value.Turn <= r.Turn) _pending = null;
                return;
            }
            _pending = null;
            if (r.Turn != State.ShotNumber)
            {
                NetLog.Warn($"shot_result for turn {r.Turn} but we are at {State.ShotNumber}; adopting the server's state");
                Replace(r.State);
                return;
            }
            if (PlaysOtherRules)
            {
                // Animated from this phone's core, the shot would pot coins the server's version
                // never potted, and they would jump back: show where it really left the board.
                Replace(r.State);
                return;
            }

            var before = State.Clone();
            CheckReplay(before, r);
            State = r.State;
            ShotResolved?.Invoke(new ResolvedShot
            {
                Player = r.Player,
                Shot = r.Shot,
                Before = before,
                After = r.State.Clone(),
                Outcome = r.Outcome,
            });
        }

        /// <summary>Re-runs the shot on this device. A mismatch is logged; the server's state wins regardless.</summary>
        void CheckReplay(GameState before, ServerMsg.ShotResult r)
        {
            string local;
            try
            {
                var replay = before.Clone();
                Rules.ApplyShot(replay, r.Shot);
                local = StateHash.Of(replay);
            }
            catch (Exception e)
            {
                local = "error: " + e.Message;
            }
            if (local == r.Hash) return;
            Desyncs++;
            NetLog.Warn($"replay mismatch in match {MatchId} turn {r.Turn}: local {local}, server {r.Hash} " +
                        $"(server state hashes to {StateHash.Of(r.State)}); using the server's state");
            // The first of a match is enough to see this build and the server's physics apart.
            if (Desyncs > 1) return;
            Analytics.Event(EventNames.NetDesync, ("turn", r.Turn), ("replay_failed", local.StartsWith("error", StringComparison.Ordinal)));
            Crash.Failure("Desync", $"turn {r.Turn}: this build's replay disagrees with the server", "online.replay",
                ("match_id", MatchId), ("turn", r.Turn), ("local_hash", local), ("server_hash", r.Hash));
        }

        void OnTurn(ServerMsg.TurnStarted t, long receivedAtMs)
        {
            if (t.TurnNumber != State.ShotNumber)
            {
                // A message went missing somewhere; ask for the whole picture.
                NetLog.Warn($"turn {t.TurnNumber} announced but we are at {State.ShotNumber}; requesting state");
                _socket.Send(new ClientMsg.StateRequest());
            }
            if (_pending.HasValue && (_pending.Value.Turn != t.TurnNumber || t.Player != Viewer)) _pending = null;
            // remaining_ms counts from when the server sent it, and it includes the shot's
            // animation: the time this waited in the inbox while that played comes off.
            TurnStarted?.Invoke(t.Player, ClockAtNow(t.RemainingMs, receivedAtMs));
        }

        void OnSkipped(ServerMsg.TurnSkipped s)
        {
            if (_pending.HasValue && _pending.Value.Turn <= s.Turn) _pending = null;
            if (s.Player == Viewer) Notice?.Invoke("Out of time. Turn skipped");
            TurnSkipped?.Invoke(s.Player, s.State);
            State = s.State;
        }

        void OnResume(ServerMsg.StateResume r, long receivedAtMs)
        {
            _resumeDeadlineMs = -1;
            TurnSeconds = r.TurnSeconds;
            State = r.State;
            SetPlayers(r.Players);
            // A shot lost with the old link: send it again if its turn is still
            // open. If it was played after all, the server answers with the stored
            // shot_result instead of playing it twice.
            bool resent = false;
            if (_pending.HasValue)
            {
                var (turn, shot) = _pending.Value;
                if (State.ShotNumber == turn && State.Turn == Viewer && !State.Status.Over)
                {
                    resent = true;
                    _pendingSentAtMs = _socket.Send(new ClientMsg.Shoot { Turn = turn, Shot = shot }) ? _clock.ElapsedMilliseconds : -1;
                }
                else
                    _pending = null;
            }
            StateReplaced?.Invoke(State);
            // While that shot is on its way the turn is not announced again: it would hand back
            // a striker whose next shot is dropped, the server being about to play this one.
            if (resent) Notice?.Invoke("Sending your shot…");
            else if (!State.Status.Over) TurnStarted?.Invoke(State.Turn, ClockAtNow(r.RemainingMs, receivedAtMs));
        }

        void OnRejected(ServerMsg.ShotRejected r)
        {
            if (_pending.HasValue && _pending.Value.Turn == r.Turn) _pending = null;
            Notice?.Invoke(Friendly.ShotRejected(r.Reason));
            // Out of step with the server about whose turn it is: resynchronise. A shot the
            // rules refused on a turn still ours does the same: the resume announces the turn
            // again, which gives the striker back (it waited dead for the clock before).
            bool stillOurs = r.Turn == State.ShotNumber && State.Turn == Viewer && !State.Status.Over;
            if (r.Reason == "turn_over" || r.Reason == "not_yet" || r.Reason == "not_your_turn" || stillOurs)
                _socket.Send(new ClientMsg.StateRequest());
        }

        void OnGameOver(ServerMsg.GameOver g)
        {
            if (IsOver) return;
            IsOver = true;
            _pending = null;
            _socket.LeaveMatch(this);
            try
            {
                Settled?.Invoke(g);
            }
            catch (Exception e)
            {
                NetLog.Warn($"game_over listener failed: {e.Message}");
                Crash.Report(e, "online.settled");
            }
            string headline = null;
            if (IsTournament && TournamentHeadline != null)
            {
                try
                {
                    headline = TournamentHeadline(g.Winners.Contains(Viewer));
                }
                catch (Exception e)
                {
                    // Words around the result; the result itself must still show.
                    Crash.Report(e, "online.tournament_headline");
                }
            }
            Ended?.Invoke(new GameOverInfo
            {
                Winners = g.Winners.ToArray(),
                Reason = ReasonName(g.Reason),
                RewardCoins = g.RewardCoins,
                Friendly = IsFriendly,
                Tournament = IsTournament,
                Headline = headline,
                // The result's main button goes back to where the next game starts: the bracket for
                // a tournament's match, else the room. A resumed room match has no code, but its
                // kind says it came from a room.
                ContinueLabel = IsTournament ? BackToBracket : RoomCode != null || IsFriendly ? "Back to room" : "Online lobby",
            });
        }

        /// <summary>The main button under a tournament match's result, played or watched.</summary>
        public const string BackToBracket = "Back to bracket";

        void Replace(GameState state)
        {
            State = state;
            StateReplaced?.Invoke(State);
        }

        static string ReasonName(EndReason reason) => reason switch
        {
            EndReason.Finished => "finished",
            EndReason.Resigned => "resigned",
            EndReason.Abandoned => "abandoned",
            _ => "timed_out",
        };
    }
}
