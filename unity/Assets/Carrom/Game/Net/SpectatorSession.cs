// Watching another tournament match on this phone's table (docs/api.md,
// Spectating). The server sends a spectate_snapshot, then every event of
// that match exactly as its players get it, wrapped in `spectated`. The
// lobby, which owns the socket, pushes them here; Tick hands them to the table
// in order, only once it has caught up (MatchController ticks the session
// only between animations), as OnlineSession does with its own match.
//
// Watchers cannot act: every seat is Remote and Viewer is -1, so the table
// never hands anyone the striker, and SubmitShot, ReportAim and Resign do
// nothing. Leaving the table (back to the bracket, home) disposes the session,
// and the lobby then tells the server to stop sending (spectate_stop) unless a
// newer watch has already replaced this one.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;

namespace Carrom.Game.Net
{
    public sealed class SpectatorSession : ISpectatorSession
    {
        public GameState State { get; private set; }
        public SeatInfo[] Seats { get; private set; }
        /// <summary>Nobody's: this phone is not at the table.</summary>
        public int Viewer => -1;
        public string MatchId { get; }
        public int TurnSeconds { get; private set; }
        public int RulesVersion { get; }
        /// <summary>The server plays the watched match on another version than this phone's core: shots are shown as it sends them, unanimated.</summary>
        public bool PlaysOtherRules => RulesVersion != RulesVersions.Mine;
        public IReadOnlyList<PlayerView> Players { get; private set; }
        public string Headline { get; private set; }
        public int Watchers { get; private set; }
        /// <summary>The match's game_over has been shown, or the watch ended.</summary>
        public bool IsOver { get; private set; }
        public bool IsDisposed { get; private set; }

        public event Action<ResolvedShot> ShotResolved;
        public event Action<int, long> TurnStarted;
        public event Action<int, ShotInput> AimChanged;
        public event Action<int, GameState> TurnSkipped;
        public event Action<GameState> StateReplaced;
        public event Action<string> Notice;
        public event Action<GameOverInfo> Ended;
        public event Action<int> WatchersChanged;
        /// <summary>(player, emote id): the players' emotes, shown to watchers too.</summary>
        public event Action<int, int> EmoteReceived;

        /// <summary>The line under the watched match's result, given the winner's name (the lobby sets it: it holds the bracket).</summary>
        public Func<string, string> ResultHeadline;

        readonly Queue<(object Msg, long At)> _inbox = new Queue<(object, long)>();
        readonly Action<SpectatorSession> _disposed;
        readonly Func<long> _now;
        long _turnRemainingMs = -1, _turnReceivedAtMs = -1;
        bool _started;

        /// <summary>A watch ended without the match's game_over (the server's spectate_end).</summary>
        sealed class WatchEnd
        {
            public SpectateEndReason? Reason;
        }

        /// <param name="receivedAtMs">When the snapshot arrived (MatchSocket.NowMs), so the turn clock it carries is read from then.</param>
        /// <param name="disposed">Told once, when the table lets go of this session.</param>
        public SpectatorSession(ServerMsg.SpectateSnapshot snapshot, long receivedAtMs, Action<SpectatorSession> disposed = null, Func<long> now = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            MatchId = snapshot.MatchId;
            RulesVersion = snapshot.Rules <= 0 ? 1 : snapshot.Rules;
            _disposed = disposed;
            _now = now ?? (() => MatchSocket.NowMs);
            Adopt(snapshot, receivedAtMs);
        }

        void Adopt(ServerMsg.SpectateSnapshot s, long receivedAtMs)
        {
            State = s.State;
            TurnSeconds = s.TurnSeconds;
            Players = s.Players ?? new List<PlayerView>();
            int count = Math.Max(State.Config.Players, Players.Count == 0 ? 0 : Players.Max(p => p.Player) + 1);
            Seats = Enumerable.Range(0, count).Select(i =>
            {
                var p = Players.FirstOrDefault(v => v.Player == i);
                return new SeatInfo
                {
                    Name = (p == null ? null : OnlineSession.ShownName(p.PublicId, p.Name)) ?? $"Player {i + 1}",
                    Kind = SeatKind.Remote,
                    StrikerSkin = p?.StrikerSkin,
                };
            }).ToArray();
            Headline = TournamentBracket.Watching(Seats.Length > 0 ? Seats[0].Name : null, Seats.Length > 1 ? Seats[1].Name : null);
            _turnRemainingMs = s.RemainingMs;
            _turnReceivedAtMs = receivedAtMs;
        }

        /// <summary>
        /// One message for this watch, in the order it arrived: a `spectated` event, or a fresh
        /// snapshot (a reconnect's spectate is answered with one). Played out by Tick.
        /// </summary>
        public void Push(ServerMsg msg, long receivedAtMs)
        {
            if (msg == null || IsDisposed) return;
            _inbox.Enqueue((msg, receivedAtMs));
        }

        /// <summary>The server stopped sending this match. Said once whatever is still queued has played.</summary>
        public void EndWatch(SpectateEndReason? reason)
        {
            if (IsDisposed) return;
            _inbox.Enqueue((new WatchEnd { Reason = reason }, _now()));
        }

        public void SetWatchers(int watchers)
        {
            watchers = Math.Max(0, watchers);
            if (watchers == Watchers) return;
            Watchers = watchers;
            WatchersChanged?.Invoke(watchers);
        }

        // Watchers cannot act (docs/api.md: they are in no match).
        public bool SubmitShot(ShotInput shot) => false;
        public void ReportAim(ShotInput aim) { }
        public void Resign() { }

        public void Tick(float deltaSeconds)
        {
            if (IsDisposed) return;
            if (!_started)
            {
                _started = true;
                AnnounceTurn();
            }
            while (!IsDisposed && _inbox.Count > 0)
            {
                var (msg, at) = _inbox.Dequeue();
                Handle(msg, at);
            }
        }

        void AnnounceTurn()
        {
            if (IsOver || State.Status.Over || _turnRemainingMs < 0) return;
            TurnStarted?.Invoke(State.Turn, ClockAtNow(_turnRemainingMs, _turnReceivedAtMs));
        }

        long ClockAtNow(long remainingMs, long receivedAtMs)
        {
            long waited = receivedAtMs < 0 ? 0 : _now() - receivedAtMs;
            return TurnRules.ClockLeft(remainingMs, waited + TurnRules.LatencyMarginMs);
        }

        void Handle(object msg, long at)
        {
            if (IsOver && !(msg is ServerMsg.SpectateSnapshot)) return;
            switch (msg)
            {
                case ServerMsg.SpectateSnapshot s:
                    // A reconnect's fresh copy of the same match: the table jumps to it.
                    IsOver = false;
                    Adopt(s, at);
                    StateReplaced?.Invoke(State);
                    AnnounceTurn();
                    break;
                case ServerMsg.ShotResult r:
                    OnShot(r);
                    break;
                case ServerMsg.TurnStarted t:
                    _turnRemainingMs = t.RemainingMs;
                    _turnReceivedAtMs = at;
                    TurnStarted?.Invoke(t.Player, ClockAtNow(t.RemainingMs, at));
                    break;
                case ServerMsg.OpponentAim a:
                    AimChanged?.Invoke(a.Player, new ShotInput { Place = a.Place, DirX = a.DirX, DirY = a.DirY, Power = a.Power });
                    break;
                case ServerMsg.TurnSkipped k:
                    TurnSkipped?.Invoke(k.Player, k.State);
                    State = k.State;
                    break;
                case ServerMsg.Emote e:
                    EmoteReceived?.Invoke(e.Player, e.Id);
                    break;
                case ServerMsg.PlayerDisconnected d:
                    Notice?.Invoke(d.GraceSeconds > 0 ? $"{NameOf(d.Player)} disconnected. Waiting {d.GraceSeconds}s…" : $"{NameOf(d.Player)} left the game");
                    break;
                case ServerMsg.PlayerReconnected p:
                    Notice?.Invoke($"{NameOf(p.Player)} is back");
                    break;
                case ServerMsg.GameOver g:
                    Finish(g.Winners?.ToArray() ?? new int[0], ReasonName(g.Reason));
                    break;
                case WatchEnd w:
                    // Over without its game_over reaching this phone: the result is in the bracket, and
                    // the table says the match is over. Any other end (your own match is being dealt, or
                    // no longer in the room) leaves the table to the screen that follows.
                    if (w.Reason == SpectateEndReason.Over || w.Reason == null) Finish(new int[0], "watch_ended");
                    else IsOver = true;
                    break;
            }
        }

        void OnShot(ServerMsg.ShotResult r)
        {
            if (r.Turn != State.ShotNumber || PlaysOtherRules)
            {
                // Out of step (a frame lost) or another core: show where the server left the board.
                State = r.State;
                StateReplaced?.Invoke(State);
                return;
            }
            var before = State.Clone();
            State = r.State;
            ShotResolved?.Invoke(new ResolvedShot { Player = r.Player, Shot = r.Shot, Before = before, After = r.State.Clone(), Outcome = r.Outcome });
        }

        void Finish(int[] winners, string reason)
        {
            if (IsOver) return;
            IsOver = true;
            string winner = winners.Length == 1 ? NameOf(winners[0]) : null;
            string headline = null;
            try
            {
                headline = ResultHeadline?.Invoke(winner);
            }
            catch (Exception e)
            {
                Crash.Report(e, "spectate.headline");
            }
            Ended?.Invoke(new GameOverInfo
            {
                Winners = winners,
                Reason = reason,
                Tournament = true,
                Headline = headline,
                ContinueLabel = OnlineSession.BackToBracket,
            });
        }

        string NameOf(int player) => Seats != null && player >= 0 && player < Seats.Length ? Seats[player].Name : "A player";

        static string ReasonName(EndReason reason) => reason switch
        {
            EndReason.Finished => "finished",
            EndReason.Resigned => "resigned",
            EndReason.Abandoned => "abandoned",
            _ => "timed_out",
        };

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _inbox.Clear();
            _disposed?.Invoke(this);
        }
    }
}
