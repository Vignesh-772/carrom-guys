// An online match: the server decides, this relays. A local shot is sent as
// `shoot` and nothing changes until the server's shot_result arrives; then the
// shot is replayed here from the state before it, only to check this build's
// physics agrees (StateHash). The server's state is adopted either way.
//
// Built by OnlineLobby from match_found or state_resume. The lobby owns the
// socket; this drains it from Tick while the match lasts and hands anything
// that is not about the match (wallet_update, room_update…) back to the lobby.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;

namespace Carrom.Game.Net
{
    public sealed partial class OnlineSession : IMatchSession, IWatchedMatch
    {
        /// <summary>Aim frames per second at most (the server relays no more than this).</summary>
        public const int AimsPerSecond = 10;
        /// <summary>After a reconnect, how long to wait for state_resume before calling the match lost.</summary>
        public const int ResumeTimeoutMs = 8000;
        /// <summary>
        /// The server answers a shot at once (shot_result or shot_rejected). No answer in this
        /// long on a link that looks up means it is not up: drop it, and the reconnect's
        /// state_resume sends the shot again (the server answers a retry from what it played).
        /// </summary>
        public const int ShotAnswerTimeoutMs = 5000;

        public GameState State { get; private set; }
        public SeatInfo[] Seats { get; private set; }
        public int Viewer { get; }

        public string MatchId { get; }
        public int TurnSeconds { get; private set; }
        /// <summary>The private room's code, or null for a quick match.</summary>
        public string RoomCode { get; }
        /// <summary>What the server says this match is; null from servers before kinds.</summary>
        public MatchKind? Kind { get; }
        /// <summary>
        /// A friendly room's match, which earns and counts nothing. Servers before kinds
        /// send only the room code, which then means friendly; a tournament match settles
        /// like a friendly but is not one.
        /// </summary>
        public bool IsFriendly => Kind == MatchKind.Friendly || (Kind == null && RoomCode != null);

        /// <summary>A tournament room's bracket match: it settles like a friendly, and its result leads back to the bracket.</summary>
        public bool IsTournament => Kind == MatchKind.Tournament;

        /// <summary>How many are watching this match, from the bracket (tournament matches only).</summary>
        public int Watchers { get; private set; }

        public event Action<int> WatchersChanged;

        /// <summary>The bracket's count of watchers for this match (OnlineLobby, at each tournament_update).</summary>
        public void SetWatchers(int watchers)
        {
            watchers = Math.Max(0, watchers);
            if (watchers == Watchers) return;
            Watchers = watchers;
            WatchersChanged?.Invoke(watchers);
        }

        /// <summary>
        /// The line under a tournament match's result, given whether this player won: through to
        /// which round, or out. The lobby sets it, since only it holds the bracket.
        /// </summary>
        public Func<bool, string> TournamentHeadline;

        /// <summary>The kind as every match event names it (docs/analytics.md): quick, friendly or tournament.</summary>
        public string KindName => KindNameOf(Kind, RoomCode);

        /// <summary>A server before kinds sends only a room code, which means friendly.</summary>
        public static string KindNameOf(MatchKind? kind, string roomCode) => kind switch
        {
            MatchKind.Quick => "quick",
            MatchKind.Friendly => "friendly",
            MatchKind.Tournament => "tournament",
            _ => roomCode != null ? "friendly" : "quick",
        };
        /// <summary>The rules version the server plays this match on; a server before versions plays 1.</summary>
        public int RulesVersion { get; }
        /// <summary>
        /// The server plays this match on another version than this phone's core (it was
        /// deployed out of order). The phone then cannot animate a shot the way the server
        /// played it, so each shot's result is shown as the server sends it.
        /// </summary>
        public bool PlaysOtherRules => RulesVersion != RulesVersions.Mine;
        public IReadOnlyList<PlayerView> Players { get; private set; }
        /// <summary>game_over has arrived; the socket belongs to the lobby again.</summary>
        public bool IsOver { get; private set; }
        /// <summary>Disposed: no longer reading the socket, whether or not the match ended.</summary>
        public bool IsDisposed => _disposed;
        /// <summary>A local shot is on its way and the server has not answered yet.</summary>
        public bool AwaitingServer => _pending.HasValue;
        public bool IsConnected => _socket.IsConnected;
        /// <summary>Hash mismatches seen: this build's physics disagreeing with the server's.</summary>
        public int Desyncs { get; private set; }

        public event Action<ResolvedShot> ShotResolved;
        public event Action<int, long> TurnStarted;
        public event Action<int, ShotInput> AimChanged;
        public event Action<int, GameState> TurnSkipped;
        public event Action<GameState> StateReplaced;
        public event Action<string> Notice;
        public event Action<GameOverInfo> Ended;
        /// <summary>Not in IMatchSession yet: (player, emote id) from someone else.</summary>
        public event Action<int, int> EmoteReceived;

        /// <summary>
        /// Every game_over, just before Ended: its grants and rating change go to the
        /// progression service, which raises Granted and shows the new standing.
        /// Static, so the service hears every match without knowing the lobby.
        /// </summary>
        public static event Action<ServerMsg.GameOver> Settled;

        readonly MatchSocket _socket;
        readonly Action<ServerMsg> _passThrough;
        readonly Stopwatch _clock = Stopwatch.StartNew();

        (long Turn, ShotInput Shot)? _pending;
        long _pendingSentAtMs = -1;
        long _resumeRemainingMs = -1;
        long _resumeReceivedAtMs = -1;
        long _resumeDeadlineMs = -1;
        bool _started;
        bool _disposed;
        long _lastAimMs = -1000;
        ShotInput? _unsentAim;

        OnlineSession(MatchSocket socket, Action<ServerMsg> passThrough, string matchId, int you,
            List<PlayerView> players, GameState state, int turnSeconds, string roomCode, MatchKind? kind, int? rules)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _passThrough = passThrough;
            MatchId = matchId;
            Viewer = you;
            State = state;
            TurnSeconds = turnSeconds;
            RoomCode = roomCode;
            Kind = kind;
            RulesVersion = rules ?? 1;
            if (PlaysOtherRules)
            {
                NetLog.Warn($"match {matchId} is played on rules {RulesVersion} and this app plays {RulesVersions.Mine}; " +
                            "showing each shot's result as the server sends it, unanimated");
                // Only a server deployed out of order (docs/api.md, Deploy order) does this: worth an alert.
                Analytics.Event(EventNames.NetRulesMismatch, ("match_rules", RulesVersion), ("app_rules", RulesVersions.Mine),
                    ("kind", KindNameOf(kind, roomCode)));
                Crash.Failure("RulesMismatchMatch", $"the server plays this match on rules {RulesVersion}; this app plays {RulesVersions.Mine}",
                    "online.rules", ("match_rules", RulesVersion), ("app_rules", RulesVersions.Mine));
            }
            SetPlayers(players);
            _socket.Connected += OnConnected;
            _socket.Disconnected += OnDisconnected;
            _socket.Replaced += OnReplaced;
            _socket.UpdateRequired += OnUpdateRequired;
            _socket.SessionExpired += OnSessionExpired;
            _socket.Restricted += OnRestricted;
            _socket.RulesUnsupported += OnRulesUnsupported;
            _socket.EnterMatch(this);
        }

        /// <summary>A new match. Its first `turn` message follows on the socket.</summary>
        public static OnlineSession FromMatchFound(MatchSocket socket, ServerMsg.MatchFound m, Action<ServerMsg> passThrough = null) =>
            new OnlineSession(socket, passThrough, m.MatchId, m.You, m.Players, m.State, m.TurnSeconds, m.RoomCode, m.Kind, m.Rules);

        /// <summary>
        /// A match in progress (reconnect or relaunch). The first Tick announces the turn.
        /// <paramref name="m"/> is the message the socket last handed out, so its arrival
        /// time is the socket's ReceivedAtMs.
        /// </summary>
        public static OnlineSession FromResume(MatchSocket socket, ServerMsg.StateResume m, Action<ServerMsg> passThrough = null) =>
            new OnlineSession(socket, passThrough, m.MatchId, m.You, m.Players, m.State, m.TurnSeconds, null, m.Kind, m.Rules)
            {
                _resumeRemainingMs = m.RemainingMs,
                _resumeReceivedAtMs = socket.ReceivedAtMs,
            };

        /// <summary>
        /// The name a seat shows for a player, by public id and name. The interface sets it so a
        /// blocked player's name stays hidden in matches too (Services/Blocklist); as it stands,
        /// the name.
        /// </summary>
        public static Func<string, string, string> ShownName = (publicId, name) => name;

        void SetPlayers(List<PlayerView> players)
        {
            Players = players ?? new List<PlayerView>();
            int count = Math.Max(State.Config.Players, Players.Count == 0 ? 0 : Players.Max(p => p.Player) + 1);
            Seats = Enumerable.Range(0, count).Select(i =>
            {
                var p = Players.FirstOrDefault(v => v.Player == i);
                return new SeatInfo
                {
                    Name = (p == null ? null : ShownName(p.PublicId, p.Name)) ?? $"Player {i + 1}",
                    Kind = i == Viewer ? SeatKind.Local : SeatKind.Remote,
                    StrikerSkin = p?.StrikerSkin,
                };
            }).ToArray();
        }

        string NameOf(int player) => player >= 0 && player < Seats.Length ? Seats[player].Name : "Opponent";

        public bool SubmitShot(ShotInput shot)
        {
            if (IsOver || State.Status.Over) return false;
            if (State.Turn != Viewer)
            {
                Notice?.Invoke("Not your turn");
                return false;
            }
            if (_pending.HasValue)
            {
                // This turn's shot is already on its way; this one is not sent.
                Notice?.Invoke("Sending your shot…");
                return true;
            }
            var error = State.Validate(shot);
            if (error.HasValue)
            {
                Notice?.Invoke(Friendly.ShotRejected(error.Value.Code()));
                return false;
            }
            _pending = (State.ShotNumber, shot);
            _unsentAim = null;
            if (_socket.Send(new ClientMsg.Shoot { Turn = State.ShotNumber, Shot = shot })) _pendingSentAtMs = _clock.ElapsedMilliseconds;
            else
            {
                // Sent again by the reconnect's state_resume, which stamps it then.
                _pendingSentAtMs = -1;
                Notice?.Invoke("Reconnecting… your shot will be sent");
            }
            return true;
        }

        public void ReportAim(ShotInput aim)
        {
            if (IsOver || State.Turn != Viewer || _pending.HasValue) return;
            _unsentAim = aim;
            FlushAim();
        }

        void FlushAim()
        {
            if (!_unsentAim.HasValue) return;
            long now = _clock.ElapsedMilliseconds;
            if (now - _lastAimMs < 1000 / AimsPerSecond) return;
            var a = _unsentAim.Value;
            _unsentAim = null;
            _lastAimMs = now;
            _socket.Send(new ClientMsg.Aim { Turn = State.ShotNumber, Place = a.Place, DirX = a.DirX, DirY = a.DirY, Power = a.Power });
        }

        public void Resign()
        {
            if (IsOver) return;
            if (!_socket.Send(new ClientMsg.Resign())) Notice?.Invoke("Not connected: can't resign right now");
        }

        /// <summary>Sends an emote (not in IMatchSession yet).</summary>
        public void SendEmote(int id) => _socket.Send(new ClientMsg.Emote { Id = id });

        public void Tick(float deltaSeconds)
        {
            if (_disposed) return;
            if (!_started)
            {
                _started = true;
                if (_resumeRemainingMs >= 0 && !State.Status.Over) TurnStarted?.Invoke(State.Turn, ClockAtNow(_resumeRemainingMs, _resumeReceivedAtMs));
            }
            // Stops at game_over: whatever follows belongs to the lobby.
            while (!IsOver && !_disposed && _socket.TryDequeue(out var msg)) Handle(msg);
            FlushAim();
            if (_resumeDeadlineMs >= 0 && !IsOver && _clock.ElapsedMilliseconds > _resumeDeadlineMs) MatchLost();
            if (_pending.HasValue && _pendingSentAtMs >= 0 && !IsOver && _socket.IsConnected
                && _clock.ElapsedMilliseconds - _pendingSentAtMs > ShotAnswerTimeoutMs)
            {
                NetLog.Warn($"no answer to the shot for turn {_pending.Value.Turn} in {ShotAnswerTimeoutMs} ms; reconnecting");
                _pendingSentAtMs = -1;
                _socket.Drop();
            }
        }

        /// <summary>
        /// A turn clock that arrived at <paramref name="receivedAtMs"/> (MatchSocket.NowMs; -1:
        /// unknown, taken as now), as it stands now, less the trip to the server.
        /// </summary>
        static long ClockAtNow(long remainingMs, long receivedAtMs)
        {
            long waited = receivedAtMs < 0 ? 0 : MatchSocket.NowMs - receivedAtMs;
            return TurnRules.ClockLeft(remainingMs, waited + TurnRules.LatencyMarginMs);
        }

        /// <summary>
        /// Reconnected, but the server had no match to resume: it restarted (the
        /// hub is in memory), or the match ended while we were away and its
        /// game_over went nowhere.
        /// </summary>
        void MatchLost() => EndHere("lost_connection", "This match ended while you were away");

        // The socket has stopped for good: this device cannot play on. The
        // server still runs the match (another device may be playing it).
        void OnReplaced() => EndHere("replaced", "You're playing on another device");
        void OnUpdateRequired() => EndHere("update_required", Friendly.Error(ErrorCodes.UpdateRequired));
        void OnSessionExpired() => EndHere("signed_out", Friendly.Error(ErrorCodes.SignedOut));
        void OnRestricted() => EndHere("restricted", Friendly.Error("restricted"));
        void OnRulesUnsupported(RulesRefusal? r) =>
            EndHere("rules_unsupported", r?.AppBehind == false ? RulesVersions.ServerBehind : Friendly.Error(ErrorCodes.UpdateRequired));

        /// <summary>Ends the match on this device only, with no winners: the result is not known here.</summary>
        void EndHere(string reason, string text)
        {
            if (IsOver || _disposed) return;
            _resumeDeadlineMs = -1;
            IsOver = true;
            _pending = null;
            _socket.LeaveMatch(this);
            Notice?.Invoke(text);
            // A tournament's match lost this way (a restart abandons the tournament, ADR 0007) still
            // pays nothing and still leads back to the bracket, where the room says what happened.
            Ended?.Invoke(new GameOverInfo
            {
                Winners = new int[0],
                Reason = reason,
                Tournament = IsTournament,
                ContinueLabel = IsTournament ? BackToBracket : null,
            });
        }

        void OnConnected()
        {
            if (IsOver) return;
            Notice?.Invoke("Connected");
            // The server sends state_resume before anything else when the match
            // is still on; it decides whether a shot lost with the old link is
            // sent again. No resume means no match (see MatchLost).
            _resumeDeadlineMs = _clock.ElapsedMilliseconds + ResumeTimeoutMs;
        }

        void OnDisconnected(int code)
        {
            _resumeDeadlineMs = -1;
            if (!IsOver) Notice?.Invoke("Connection lost. Reconnecting…");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _socket.LeaveMatch(this);
            _socket.Connected -= OnConnected;
            _socket.Disconnected -= OnDisconnected;
            _socket.Replaced -= OnReplaced;
            _socket.UpdateRequired -= OnUpdateRequired;
            _socket.SessionExpired -= OnSessionExpired;
            _socket.Restricted -= OnRestricted;
            _socket.RulesUnsupported -= OnRulesUnsupported;
        }
    }
}
