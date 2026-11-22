// Tournament rooms on screen (owner's item 14: a room knockout with spectating
// and voice for everyone; docs/api.md, Tournament rooms). A tournament room is
// made, shared and joined like any room; its pages are these:
//  - the room, before a tournament (and between them): the code to share, who
//    is in, and the host's START TOURNAMENT once 3 are present;
//  - the bracket while one runs: where this player stands (their gate's
//    I'M READY, through, out, champion), the live matches to watch, every
//    round's results, and the final standings once it is over;
//  - the champion's moment once, when the final is decided.
// A match of one's own plays on the table like any room match and its result
// leads back to the bracket; a watched one plays there too, through a
// SpectatorSession, with no input at all. The room's voice stays on through
// every page, match and watch: only leaving the room ends it.
//
// The pages are drawn from plain data (Room, Bracket, Champion), so their look
// can be rendered without a server. Everything about the bracket is the
// server's: the screens read it through TournamentBracket and decide nothing.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class TournamentScreens
    {
        // ---- words (tests read them) --------------------------------------------------------------

        public const string EntryLabel = "Tournament room";
        public const string CreateLabel = "Create";
        public const string StartLabel = "START TOURNAMENT";
        public const string ReadyLabel = "I'M READY";
        public const string WatchLabel = "Watch";
        public const string SeeBracketLabel = "See the bracket";
        public const string BackToRoomLabel = "Back to room";
        public const string PrizeLine = "A knockout for 3 to 8 friends. Every match is friendly: no XP, coins or rating. The champion takes a trophy.";
        public const string CostLine = "Free to open. The host uses 1 room card when the tournament starts; its matches are free.";
        public const string NeedThree = "A tournament starts with at least 3 players.";
        public const string WaitingForHost = "Waiting for the host to start the tournament.";
        public const string LeaveWarning = "Leaving the room withdraws you from the tournament: your current or next match is lost by walkover.";
        public const string NoOtherMatch = "No other match is live right now.";

        /// <summary>screen_view names.</summary>
        public const string RoomScreen = "tournament_room", BracketScreen = "tournament_bracket", ChampionScreen = "tournament_champion";

        /// <summary>Element names the tests find.</summary>
        public const string MemberRowName = "tournament-member", MatchCardName = "tournament-match", LiveRowName = "tournament-live",
            MyCardName = "tournament-me", StandingRowName = "tournament-standing", EndedName = "tournament-ended", StartName = "tournament-start";

        enum Kind
        {
            None,
            Room,
            Bracket,
            Champion,
        }

        /// <summary>What the player last asked to see once a tournament is over: its bracket, or the room.</summary>
        static Kind _wanted = Kind.None;
        static VisualElement _shown;
        static Kind _shownKind;
        static string _celebrated, _calledGate, _reportedEnd;
        static readonly HashSet<string> SawRunning = new HashSet<string>();

        // ---- plain data views ---------------------------------------------------------------------

        /// <summary>A member of the room as its page lists them.</summary>
        public sealed class Member
        {
            public string Name;
            public string PublicId;
            public bool Host;
            public bool Me;
            /// <summary>Connected right now (room_update's ready).</summary>
            public bool Connected = true;
            public int Trophies;
        }

        public sealed class RoomView
        {
            public string Code;
            /// <summary>The most it takes, 3 to 8.</summary>
            public int Seats = TournamentBracket.MaxPlayers;
            /// <summary>Every match's mode, when this phone knows it (it made the room, or a tournament has been played here); null draws none.</summary>
            public Mode? Mode;
            public IReadOnlyList<Member> Members = new List<Member>();
            public bool IsHost;
            /// <summary>The last tournament played here, finished or stopped; null before the first.</summary>
            public TournamentView Last;
            public Action Start, Leave, Invite, ShowLast;
            /// <summary>Another member's card (Report, Block); null draws no card button.</summary>
            public Action<string> MemberCard;
            /// <summary>The host hands the room to a member; null draws no handover.</summary>
            public Action<string> MakeHost;
        }

        public sealed class BracketView
        {
            public TournamentView Tournament;
            public string MyPublicId;
            /// <summary>Milliseconds since the bracket arrived: a gate's clock counts from then.</summary>
            public Func<long> Elapsed = () => 0;
            /// <summary>I'M READY at the player's gate, by match id.</summary>
            public Action<string> Ready;
            /// <summary>Watch a live match, by match id; null draws no Watch buttons.</summary>
            public Action<string> Watch;
            public Action Leave;
            /// <summary>Back to the room page, once the tournament is over.</summary>
            public Action Room;
        }

        public sealed class ChampionView
        {
            public TournamentView Tournament;
            public string MyPublicId;
            /// <summary>The player's own trophy count from /me, when known.</summary>
            public int? MyTrophies;
            public Action Bracket, Room;
        }

        // ---- the flow -------------------------------------------------------------------------------

        /// <summary>The lobby's Tournament room: the mode and the most players, then the room is made.</summary>
        public static void AskCreate(App app, OnlineLobby lobby)
        {
            Action close = null;
            var box = CreatePopup((mode, seats) =>
            {
                close?.Invoke();
                Create(app, lobby, mode, seats).Forget("tournament.create");
            });
            close = PopupPanel.Open(box, screen: "tournament_create");
        }

        /// <summary>The create popup: mode (every match plays it), players (3 to 8), and what it costs and pays.</summary>
        public static VisualElement CreatePopup(Action<Mode, int> create)
        {
            var box = PopupPanel.Build("TOURNAMENT ROOM", out var content, "gold", 960);
            Mode mode = Mode.Freestyle;
            int seats = TournamentBracket.MaxPlayers;
            content.Add(Ui.Body(Ui.NoOrphan(PrizeLine), 30, Ui.Muted));
            content.Add(Section("EVERY MATCH PLAYS"));
            var describe = Ui.Body(Ui.NoOrphan(Screens.Describe(mode)), 28, Ui.Dim);
            describe.style.minHeight = 80;
            describe.style.marginTop = 10;
            content.Add(Ui.Segmented(GamePicker.ModeNames, 0, i =>
            {
                mode = GamePicker.Modes[i];
                describe.text = Ui.NoOrphan(Screens.Describe(mode));
            }, 110, 36));
            content.Add(describe);
            content.Add(Section("UP TO"));
            var counts = Enumerable.Range(TournamentBracket.MinPlayers, TournamentBracket.MaxPlayers - TournamentBracket.MinPlayers + 1).ToArray();
            content.Add(Ui.Segmented(counts.Select(n => n.ToString()).ToArray(), counts.Length - 1, i => seats = counts[i], 110, 40));
            var players = Ui.Body("players. It starts with whoever is in when the host starts, 3 at least.", 28, Ui.Dim);
            players.style.marginTop = 10;
            players.style.whiteSpace = WhiteSpace.Normal;
            content.Add(players);
            var cost = CostRow();
            cost.style.marginTop = 24;
            content.Add(cost);
            var go = Ui.KitButton(CreateLabel, () => create(mode, seats), Ui.Look.Primary, "emoji_events", 140, 48);
            go.name = "tournament-create";
            go.style.marginTop = 30;
            content.Add(go);
            return box;
        }

        static async Awaitable Create(App app, OnlineLobby lobby, Mode mode, int seats)
        {
            app.Ui.Show(ShopScreen.Loading("TOURNAMENT", "Opening your room…", () => OnlineScreens.ShowLobbyOf(app)));
            var code = await lobby.CreateTournament(seats, mode);
            Analytics.Event(EventNames.TournamentCreate, ("seats", seats), ("mode", mode), ("result", code != null ? "ok" : "failed"));
            _wanted = Kind.None;
            if (code != null) Show(app, lobby);
            else OnlineScreens.ShowLobbyOf(app);
        }

        /// <summary>
        /// The tournament room's page as things stand: the bracket while one runs, the champion
        /// once when one is decided, else the room (or the last bracket, when asked for).
        /// </summary>
        public static void Show(App app, OnlineLobby lobby) => Draw(app, lobby, inPlace: false);

        /// <summary>
        /// A newer room_update or bracket: the page is drawn again in place when it is up (popups
        /// above it stay), and a gate that opened elsewhere is called out.
        /// </summary>
        public static void Refresh(App app, OnlineLobby lobby)
        {
            var t = lobby.Tournament;
            if (t?.Id != null && TournamentBracket.Running(t)) SawRunning.Add(t.Id);
            ReportEnd(lobby);
            if (Up(app)) Draw(app, lobby, inPlace: true);
            else CallToGate(app, lobby);
        }

        static bool Up(App app) => _shown != null && _shown.parent == app.Ui.Overlay;

        static void Draw(App app, OnlineLobby lobby, bool inPlace)
        {
            if (!lobby.InTournamentRoom)
            {
                OnlineScreens.ShowLobbyOf(app);
                return;
            }
            RoomVoice.Shared.Enter(lobby.RoomId).Forget("voice.enter");
            var t = lobby.Tournament;
            bool running = TournamentBracket.Running(t);
            // The champion's moment stays until the player moves on: a room_update that follows
            // the final must not swap it for the room.
            if (inPlace && Up(app) && _shownKind == Kind.Champion && !running && t?.Id == _celebrated) return;
            Kind kind;
            if (running)
            {
                kind = Kind.Bracket;
                _wanted = Kind.None;
            }
            else if (t != null && t.Status == TournamentStatus.Finished && t.Id != _celebrated) kind = Kind.Champion;
            else if (t != null && _wanted == Kind.Bracket) kind = Kind.Bracket;
            else kind = Kind.Room;
            if (kind == Kind.Champion)
            {
                _celebrated = t.Id;
                RefreshTrophies(app, lobby, t);
            }

            // The same page drawn again keeps still: no entrance, and the scroll where it was.
            bool same = inPlace && Up(app) && kind == _shownKind;
            VisualElement screen;
            string name;
            switch (kind)
            {
                case Kind.Bracket:
                    screen = Bracket(BracketFor(app, lobby), entrance: !same);
                    name = BracketScreen;
                    break;
                case Kind.Champion:
                    screen = Champion(new ChampionView
                    {
                        Tournament = t,
                        MyPublicId = lobby.MyPublicId,
                        MyTrophies = Session.Shared.TournamentTrophies,
                        Bracket = () => Want(app, lobby, Kind.Bracket),
                        Room = () => Want(app, lobby, Kind.Room),
                    }, entrance: !same);
                    name = ChampionScreen;
                    break;
                default:
                    screen = Room(RoomFor(app, lobby), entrance: !same);
                    name = RoomScreen;
                    break;
            }
            if (same)
            {
                var scroll = _shown.Q<DragScroll>();
                if (scroll != null && scroll.Offset > 0) screen.Q<DragScroll>()?.JumpWhenReady(scroll.Offset);
                app.Ui.Replace(_shown, screen);
            }
            else if (inPlace && Up(app))
            {
                // Another page in the same place (the tournament started, or ended): seen as a new screen.
                app.Ui.Replace(_shown, screen);
                Analytics.Screen(name);
            }
            else app.Ui.Show(screen, name);
            _shown = screen;
            _shownKind = kind;
        }

        static void Want(App app, OnlineLobby lobby, Kind kind)
        {
            _wanted = kind;
            Show(app, lobby);
        }

        static RoomView RoomFor(App app, OnlineLobby lobby)
        {
            var blocks = Blocklist.Shared;
            var room = lobby.Room;
            string me = lobby.MyPublicId;
            var members = new List<Member>();
            var names = new Dictionary<string, string>();
            if (room?.Seats != null)
                foreach (var seat in room.Seats)
                {
                    var p = seat.Player;
                    if (p == null) continue;
                    if (p.PublicId != null) names[p.PublicId] = p.Name;
                    members.Add(new Member
                    {
                        Name = blocks.Shown(p.PublicId, p.Name),
                        PublicId = p.PublicId,
                        Host = seat.Seat == room.Host,
                        Me = me != null && p.PublicId == me,
                        Connected = seat.Ready,
                        Trophies = p.TournamentTrophies,
                    });
                }
            var last = lobby.Tournament;
            return new RoomView
            {
                Code = lobby.RoomCode,
                Seats = room?.Seats?.Count > 0 ? room.Seats.Count : TournamentBracket.MaxPlayers,
                Mode = lobby.RoomMode,
                Members = members,
                IsHost = lobby.IsHost,
                Last = last != null && !TournamentBracket.Running(last) ? last : null,
                Start = () =>
                {
                    int present = members.Count;
                    bool can = TournamentBracket.CanStart(present);
                    bool sent = can && lobby.StartTournament();
                    Analytics.Event(EventNames.TournamentStart, ("players", present), ("result", sent ? "ok" : can ? "failed" : "too_few"));
                    if (!can) app.Ui.Toast(NeedThree);
                    else if (sent) app.Ui.Toast("Starting the tournament…");
                },
                Leave = () => Leave(app, lobby),
                Invite = () => FriendsScreen.InviteToRoom(app, lobby.RoomId),
                ShowLast = () => Want(app, lobby, Kind.Bracket),
                MemberCard = publicId => MemberCard.Show(publicId, names.TryGetValue(publicId, out var real) ? real : null, lobby.RoomCode,
                    () => { if (lobby.InRoom && !app.Match.InMatch) Show(app, lobby); }),
                MakeHost = lobby.IsHost ? publicId => lobby.MakeHost(publicId).Forget("room.make_host") : (Action<string>)null,
            };
        }

        static BracketView BracketFor(App app, OnlineLobby lobby) => new BracketView
        {
            Tournament = lobby.Tournament,
            MyPublicId = lobby.MyPublicId,
            Elapsed = () => lobby.TournamentReceivedAtMs < 0 ? 0 : MatchSocket.NowMs - lobby.TournamentReceivedAtMs,
            Ready = matchId => Ready(app, lobby, matchId),
            Watch = matchId => RequestWatch(app, lobby, matchId, "bracket"),
            Leave = () => Leave(app, lobby),
            Room = () => Want(app, lobby, Kind.Room),
        };

        static void Ready(App app, OnlineLobby lobby, string matchId)
        {
            var at = TournamentBracket.Find(lobby.Tournament, matchId);
            bool sent = lobby.SendReady(matchId);
            Analytics.Event(EventNames.TournamentReady, ("round", at?.Round ?? -1), ("rounds", lobby.Tournament?.Rounds?.Count ?? 0), ("result", sent ? "ok" : "failed"));
            if (sent) app.Ui.Toast("Ready! Your match starts when you're both in");
        }

        /// <summary>Leaving: while the player is still in a running tournament, it costs them their match, so it asks first.</summary>
        static void Leave(App app, OnlineLobby lobby)
        {
            var t = lobby.Tournament;
            var me = TournamentBracket.Where(t, lobby.MyPublicId);
            bool stillIn = TournamentBracket.Running(t) && me.State != MemberState.Out && me.State != MemberState.NotEntrant;
            if (!stillIn)
            {
                LeaveNow(app, lobby);
                return;
            }
            var box = PopupPanel.Build("LEAVE THE TOURNAMENT?", out var content, "red", 900);
            var line = Ui.Body(Ui.NoOrphan(LeaveWarning), 32, Ui.Ink);
            line.style.whiteSpace = WhiteSpace.Normal;
            content.Add(line);
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var leave = Ui.KitButton("Leave", () =>
            {
                close?.Invoke();
                LeaveNow(app, lobby);
            }, Ui.Look.Danger, "logout", 130, 40);
            leave.style.flexGrow = 1;
            leave.style.flexBasis = 0;
            buttons.Add(leave);
            var stay = Ui.KitButton("Stay", () => close?.Invoke(), Ui.Look.Primary, "check", 130, 44);
            stay.style.flexGrow = 1.4f;
            stay.style.flexBasis = 0;
            stay.style.marginLeft = 20;
            buttons.Add(stay);
            content.Add(buttons);
            close = PopupPanel.Open(box, screen: "tournament_leave");
        }

        static void LeaveNow(App app, OnlineLobby lobby)
        {
            Analytics.Event(EventNames.RoomLeave, ("players", TournamentBracket.Present(lobby.Room)), ("kind", "tournament"));
            _shown = null;
            _wanted = Kind.None;
            lobby.LeaveRoom().Forget("room.leave");
            OnlineScreens.ShowLobbyOf(app);
        }

        // ---- watching -------------------------------------------------------------------------------

        static void RequestWatch(App app, OnlineLobby lobby, string matchId, string via)
        {
            var at = TournamentBracket.Find(lobby.Tournament, matchId);
            bool sent = lobby.Spectate(matchId);
            Analytics.Event(EventNames.TournamentSpectate, ("round", at?.Round ?? -1), ("rounds", lobby.Tournament?.Rounds?.Count ?? 0), ("via", via),
                ("result", sent ? "ok" : "failed"));
            if (sent) app.Ui.Toast("Opening the match…", 1f);
        }

        /// <summary>A watch has begun: the match goes on the table, the room's voice stays on, and nothing on it takes input.</summary>
        public static void Watch(App app, OnlineLobby lobby, SpectatorSession session)
        {
            _shown = null;
            var hud = app.Ui.Hud;
            hud.SpectatorBack = () => BackFromTable(app, lobby);
            hud.SpectatorSwitch = () => PickMatch(app, lobby, session.MatchId);
            RoomVoice.Shared.Enter(lobby.RoomId).Forget("voice.enter");
            app.StartSession(session, rematch: () => BackFromTable(app, lobby));
        }

        /// <summary>From the table (a watch, or a result) to the bracket: the table lets go of its match first.</summary>
        public static void BackFromTable(App app, OnlineLobby lobby)
        {
            app.Match.End();
            if (lobby.InRoom) Show(app, lobby);
            else OnlineScreens.ShowLobbyOf(app);
        }

        /// <summary>"Switch match": the other live matches, each with Watch.</summary>
        static void PickMatch(App app, OnlineLobby lobby, string current)
        {
            var t = lobby.Tournament;
            var others = TournamentBracket.Live(t).Where(l => l.Match.MatchId != current).ToList();
            if (others.Count == 0)
            {
                app.Ui.Toast(NoOtherMatch);
                return;
            }
            var box = PopupPanel.Build("LIVE MATCHES", out var content, "blue", 900);
            Action close = null;
            foreach (var (round, _, m) in others)
            {
                var row = LiveRow(t, round, m, id =>
                {
                    close?.Invoke();
                    RequestWatch(app, lobby, id, "switch");
                });
                row.style.marginTop = 14;
                content.Add(row);
            }
            close = PopupPanel.Open(box, screen: "tournament_switch");
        }

        // ---- the player's gate, wherever they are ---------------------------------------------------

        /// <summary>
        /// The player's ready gate opened while they are not looking at the bracket (watching,
        /// reading a result, at home): a popup asks, once per gate, and goes when the gate does.
        /// </summary>
        static void CallToGate(App app, OnlineLobby lobby)
        {
            var t = lobby.Tournament;
            var me = TournamentBracket.Where(t, lobby.MyPublicId);
            string id = me.Match?.MatchId;
            if (me.State != MemberState.AtGate || id == null || id == _calledGate) return;
            _calledGate = id;
            int rounds = t.Rounds.Count;
            string round = TournamentBracket.RoundName(me.Round, rounds);
            var box = PopupPanel.Build("YOUR MATCH", out var content, "gold", 900);
            content.Add(Ui.Title($"Your {round.ToLowerInvariant()} is ready", 52, Ui.Ink));
            var against = Ui.Body(Ui.NoOrphan($"Against {TournamentBracket.SideName(t, me.Match, me.Opponent)}. It starts when you're both ready; miss the gate and it's a walkover."), 30, Ui.Muted);
            against.style.whiteSpace = WhiteSpace.Normal;
            against.style.marginTop = 8;
            content.Add(against);
            var clock = GateClock(me.Match, () => lobby.TournamentReceivedAtMs < 0 ? 0 : MatchSocket.NowMs - lobby.TournamentReceivedAtMs);
            clock.style.marginTop = 16;
            content.Add(clock);
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 30;
            var bracket = Ui.KitButton("Bracket", () =>
            {
                close?.Invoke();
                BackFromTable(app, lobby);
            }, Ui.Look.Cream, "route", 130, 40);
            bracket.style.flexGrow = 1;
            bracket.style.flexBasis = 0;
            buttons.Add(bracket);
            var ready = Ui.KitButton(ReadyLabel, () =>
            {
                close?.Invoke();
                Ready(app, lobby, id);
            }, Ui.Look.Primary, "check_circle", 130, 46);
            ready.style.flexGrow = 1.4f;
            ready.style.flexBasis = 0;
            ready.style.marginLeft = 20;
            buttons.Add(ready);
            Tween.Pulse(ready, 0.03f, 1100);
            content.Add(buttons);
            close = PopupPanel.Open(box, screen: "tournament_gate");
            // Gone with the gate: dealt, closed, or answered from the bracket.
            box.schedule.Execute(() =>
            {
                var now = TournamentBracket.Where(lobby.Tournament, lobby.MyPublicId);
                if (now.State != MemberState.AtGate || now.Match?.MatchId != id) close?.Invoke();
            }).Every(500).Until(() => box.panel == null);
        }

        // ---- telemetry ------------------------------------------------------------------------------

        /// <summary>The player's own tournament match ended: how far it took them.</summary>
        public static void Played(OnlineLobby lobby, OnlineSession session, GameOverInfo info)
        {
            var t = lobby.Tournament;
            var at = TournamentBracket.Find(t, session.MatchId);
            int rounds = t?.Rounds?.Count ?? 0;
            bool won = info?.Winners != null && Array.IndexOf(info.Winners, session.Viewer) >= 0;
            bool final = at != null && at.Value.Round >= rounds - 1;
            string result = won ? (final ? "champion" : "through") : (final ? "runner_up" : "out");
            Analytics.Event(EventNames.TournamentResult, ("round", at?.Round ?? -1), ("rounds", rounds), ("result", result), ("reason", info?.Reason));
        }

        /// <summary>Once per tournament seen running here: how it ended and where this player finished.</summary>
        static void ReportEnd(OnlineLobby lobby)
        {
            var t = lobby.Tournament;
            if (t?.Id == null || TournamentBracket.Running(t) || t.Id == _reportedEnd || !SawRunning.Contains(t.Id)) return;
            _reportedEnd = t.Id;
            var me = TournamentBracket.Where(t, lobby.MyPublicId);
            Analytics.Event(EventNames.TournamentEnd, ("status", t.Status == TournamentStatus.Finished ? "finished" : "abandoned"),
                ("ended", Ended(t.Ended)), ("entrants", t.Entrants.Count), ("place", me.Place ?? 0), ("champion", me.State == MemberState.Champion));
        }

        static string Ended(TournamentEnded? e) => e switch
        {
            TournamentEnded.ServerRestart => "server_restart",
            TournamentEnded.Closed => "closed",
            TournamentEnded.EveryoneLeft => "everyone_left",
            _ => null,
        };

        /// <summary>A champion's count went up on the server: ask /me, and show it when it answers.</summary>
        static void RefreshTrophies(App app, OnlineLobby lobby, TournamentView t)
        {
            if (TournamentBracket.Where(t, lobby.MyPublicId).State != MemberState.Champion) return;
            Fetch().Forget("tournament.trophies");

            async Awaitable Fetch()
            {
                try
                {
                    await Session.Shared.Me();
                }
                catch (Exception e)
                {
                    Debug.Log("[carrom] trophies: /me " + e.Message);
                    return;
                }
                if (Up(app) && _shownKind == Kind.Champion && lobby.Tournament?.Id == t.Id)
                {
                    var fresh = Champion(new ChampionView
                    {
                        Tournament = t,
                        MyPublicId = lobby.MyPublicId,
                        MyTrophies = Session.Shared.TournamentTrophies,
                        Bracket = () => Want(app, lobby, Kind.Bracket),
                        Room = () => Want(app, lobby, Kind.Room),
                    }, entrance: false);
                    app.Ui.Replace(_shown, fresh);
                    _shown = fresh;
                }
            }
        }

        // ---- the room -------------------------------------------------------------------------------

        /// <summary>The tournament room before (and between) tournaments: the code, who is in, the host's START.</summary>
        public static VisualElement Room(RoomView v, bool entrance = true)
        {
            var view = Page.Build("TOURNAMENT ROOM", v.Leave);
            var body = view.Body;
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 36;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            var cup = Kit.ImageWidth("trophy_gold", 150);
            cup.style.marginBottom = 10;
            card.Add(cup);
            card.Add(CareerWidgets.Caps("Room code", 30, Ui.Gold, TextAnchor.MiddleCenter));
            var codeBox = Ui.Row().NoPick();
            codeBox.style.marginTop = 14;
            codeBox.Pad(10, 50);
            codeBox.Skin("well");
            var c = Ui.Title(v.Code ?? "…", 120, Ui.Gold);
            c.style.letterSpacing = 16;
            codeBox.Add(c);
            card.Add(codeBox);
            var share = Ui.Row();
            share.style.marginTop = 28;
            share.style.alignSelf = Align.Stretch;
            var invite = Ui.KitButton("Share invite", () => OnlineScreens.ShareRoomInvite(v.Code), Ui.Look.Claim, "share", 130, 42);
            invite.style.flexGrow = 1.3f;
            invite.style.flexBasis = 0;
            share.Add(invite);
            var copy = Ui.KitButton("Copy", () =>
            {
                GUIUtility.systemCopyBuffer = v.Code ?? "";
                App.Instance?.Ui.Toast("Code copied");
            }, Ui.Look.Cream, "content_copy", 130, 40);
            copy.style.flexGrow = 1;
            copy.style.flexBasis = 0;
            copy.style.marginLeft = 20;
            share.Add(copy);
            card.Add(share);
            if (v.Invite != null)
            {
                var friend = Ui.KitButton("Invite a friend", v.Invite, Ui.Look.Secondary, "person_add", 130, 40);
                friend.name = "room-invite-friend";
                friend.style.marginTop = 20;
                friend.style.alignSelf = Align.Stretch;
                card.Add(friend);
            }
            var prize = Ui.Body(Ui.NoOrphan(PrizeLine), 30, Ui.Muted);
            prize.style.marginTop = 18;
            prize.style.whiteSpace = WhiteSpace.Normal;
            card.Add(prize);
            if (v.Mode is Mode known)
            {
                var mode = Widgets.Tag(GamePicker.ModeNames[Math.Max(0, Array.IndexOf(GamePicker.Modes, known))] + " · every match", new Color(0, 0, 0, 0.35f), Ui.Muted, 28);
                mode.style.marginTop = 14;
                card.Add(mode);
            }
            body.Add(card);

            if (v.Last != null)
            {
                body.Add(Page.Section("LAST TOURNAMENT", "emoji_events"));
                body.Add(EndedCard(v.Last, v.ShowLast));
            }

            int present = v.Members?.Count ?? 0;
            body.Add(Page.Section($"PLAYERS · {present} / {v.Seats}", "groups"));
            var list = new Kit.Surface("card");
            list.style.paddingTop = list.style.paddingBottom = 18;
            list.style.paddingLeft = list.style.paddingRight = 28;
            if (v.Members != null)
                foreach (var m in v.Members) list.Add(MemberRow(m, v.MemberCard));
            for (int i = present; i < v.Seats; i++) list.Add(EmptyRow());
            body.Add(list);
            bool canStart = TournamentBracket.CanStart(present);
            var note = Ui.Body(Ui.NoOrphan(v.IsHost ? (canStart ? CostLine : NeedThree) : WaitingForHost), 30, v.IsHost && !canStart ? Ui.Gold : Ui.Muted, semibold: true);
            note.name = "tournament-note";
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginTop = 16;
            body.Add(note);

            if (v.IsHost && v.MakeHost != null)
            {
                var others = (v.Members ?? new List<Member>()).Where(m => !m.Me && !m.Host && m.PublicId != null).ToList();
                if (others.Count > 0)
                {
                    body.Add(Page.Section("HAND THE ROOM OVER", "crown"));
                    foreach (var m in others)
                    {
                        var row = Ui.Row();
                        row.style.alignItems = Align.Center;
                        row.style.marginTop = 14;
                        row.Add(Ui.Body(m.Name, 36, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow());
                        string id = m.PublicId;
                        row.Add(Ui.KitButton("Make host", () => v.MakeHost(id), Ui.Look.Cream, "crown", 120, 36));
                        body.Add(row);
                    }
                }
            }
            body.Add(Ui.Space(260));

            var dock = Dock(view);
            var leave = LeaveButton(v.Leave);
            dock.Add(leave);
            if (v.IsHost)
            {
                var go = Ui.KitButton(StartLabel, v.Start, canStart ? Ui.Look.Primary : Ui.Look.Disabled, "play_arrow", 150, 42);
                go.name = StartName;
                go.style.flexGrow = 1.6f;
                go.style.flexBasis = 0;
                go.style.marginLeft = 22;
                dock.Add(go);
                if (canStart) Tween.Pulse(go, 0.025f, 1300);
            }
            if (entrance) Page.Enter(view);
            return view.Screen;
        }

        static VisualElement MemberRow(Member m, Action<string> memberCard)
        {
            var row = Ui.Row().NoPick();
            row.name = MemberRowName;
            row.style.alignItems = Align.Center;
            row.style.height = 132;
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.Size(108, 108);
            face.Add(Widgets.Portrait(m.Me ? Portraits.Player : Portraits.ForComputer(m.Name), 108, m.Host ? "gold" : "wood"));
            VoiceUi.SpeakingRing(face, m.PublicId, 108);
            row.Add(face);
            var who = Ui.Column().NoPick().Grow();
            who.style.marginLeft = 22;
            who.style.flexShrink = 1;
            var name = Ui.Body(m.Name ?? "Player", 36, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            who.Add(name);
            var tags = Ui.Row().NoPick();
            tags.Add(CareerWidgets.Caps(m.Host ? "Host" : m.Me ? "You" : m.Connected ? "Here" : "Away", 28, m.Host ? Ui.Gold : m.Connected ? Ui.Good : Ui.Dim));
            if (m.Trophies > 0)
            {
                var cups = Ui.Row().NoPick();
                cups.style.marginLeft = 16;
                cups.Add(Ui.Icon("emoji_events", 30, Ui.Gold));
                var n = Ui.Body(m.Trophies.ToString(), 28, Ui.Gold, semibold: true);
                n.style.marginLeft = 4;
                cups.Add(n);
                tags.Add(cups);
            }
            who.Add(tags);
            row.Add(who);
            if (!m.Me && m.PublicId != null)
            {
                row.Add(VoiceUi.MuteButton(m.PublicId, 72));
                if (memberCard != null)
                {
                    string id = m.PublicId;
                    var more = Ui.IconButton("more_vert", () => memberCard(id), "cream", 72);
                    more.name = "room-member-card";
                    more.style.marginLeft = 12;
                    row.Add(more);
                }
            }
            return row;
        }

        static VisualElement EmptyRow()
        {
            var row = Ui.Row().NoPick();
            row.style.alignItems = Align.Center;
            row.style.height = 112;
            row.style.opacity = 0.7f;
            var empty = new VisualElement { pickingMode = PickingMode.Ignore };
            empty.Size(96, 96);
            empty.Skin("ring_track", 96f / 248f);
            empty.style.alignItems = Align.Center;
            empty.style.justifyContent = Justify.Center;
            empty.style.marginLeft = 6;
            empty.Add(Ui.Icon("person_add", 46, Ui.Dim));
            row.Add(empty);
            var w = Ui.Body("Waiting…", 32, Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft);
            w.style.marginLeft = 28;
            row.Add(w);
            return row;
        }

        static VisualElement EndedCard(TournamentView t, Action showBracket)
        {
            var card = new Kit.Surface("card");
            card.name = EndedName;
            card.style.paddingTop = 26;
            card.style.paddingBottom = 32;
            card.style.paddingLeft = card.style.paddingRight = 34;
            bool restart = t.Status == TournamentStatus.Abandoned;
            var head = Ui.Row().NoPick();
            head.Add(Ui.Icon(restart ? "info" : "emoji_events", 44, restart ? Ui.Muted : Ui.Gold));
            var line = Ui.Body(Ui.NoOrphan(TournamentBracket.EndedLine(t) ?? ""), 32, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.marginLeft = 16;
            line.style.flexShrink = 1;
            head.Add(line);
            card.Add(head);
            if (showBracket != null)
            {
                var see = Ui.KitButton(SeeBracketLabel, showBracket, Ui.Look.Cream, "route", 120, 38);
                see.style.marginTop = 20;
                see.style.alignSelf = Align.FlexStart;
                card.Add(see);
            }
            return card;
        }

        // ---- the bracket ----------------------------------------------------------------------------

        /// <summary>The knockout as the server last sent it: where this player stands, what is live, every round, and the standings.</summary>
        public static VisualElement Bracket(BracketView v, bool entrance = true)
        {
            var t = v.Tournament ?? new TournamentView();
            bool running = TournamentBracket.Running(t);
            var view = Page.Build("TOURNAMENT", running ? v.Leave : v.Room ?? v.Leave);
            var body = view.Body;
            int rounds = t.Rounds?.Count ?? 0;
            var me = TournamentBracket.Where(t, v.MyPublicId);

            // A small header line: the mode and how many are in it.
            var facts = Ui.Row().NoPick();
            facts.style.justifyContent = Justify.Center;
            facts.Add(Widgets.Tag(GamePicker.ModeNames[Math.Max(0, Array.IndexOf(GamePicker.Modes, t.Mode))], new Color(0, 0, 0, 0.35f), Ui.Muted, 28));
            var count = Widgets.Tag($"{t.Entrants?.Count ?? 0} players", new Color(0, 0, 0, 0.35f), Ui.Muted, 28);
            count.style.marginLeft = 10;
            facts.Add(count);
            if (running && t.Round is int r && r >= 0 && r < rounds)
            {
                var now = Widgets.Tag(TournamentBracket.RoundName(r, rounds), Ui.AccentDark, Color.white, 28);
                now.style.marginLeft = 10;
                facts.Add(now);
            }
            body.Add(facts);

            if (running) body.Add(MyCard(t, me, v));
            else body.Add(OverCard(t, me));

            var live = TournamentBracket.Live(t).Where(l => !(me.Match != null && l.Match == me.Match && me.State == MemberState.Playing)).ToList();
            if (running && live.Count > 0)
            {
                body.Add(Page.Section("LIVE NOW", "visibility"));
                foreach (var (round, _, m) in live)
                {
                    var row = LiveRow(t, round, m, v.Watch);
                    row.style.marginBottom = 14;
                    body.Add(row);
                }
            }

            if (!running && t.Standings != null && t.Standings.Count > 0)
            {
                body.Add(Page.Section("FINAL STANDINGS", "military_tech"));
                body.Add(Standings(t, me.Seed));
            }

            for (int round = 0; round < rounds; round++)
            {
                body.Add(Page.Section(TournamentBracket.RoundTitle(round, rounds), round == rounds - 1 ? "emoji_events" : "route"));
                var matches = t.Rounds[round] ?? new List<BracketMatchView>();
                foreach (var m in matches)
                {
                    var card = MatchCard(t, m, me.Seed, running ? v.Watch : null);
                    card.style.marginBottom = 16;
                    body.Add(card);
                }
            }
            body.Add(Ui.Space(260));

            var dock = Dock(view);
            dock.Add(LeaveButton(v.Leave));
            if (!running && v.Room != null)
            {
                var back = Ui.KitButton(BackToRoomLabel, v.Room, Ui.Look.Primary, "groups", 150, 42);
                back.style.flexGrow = 1.5f;
                back.style.flexBasis = 0;
                back.style.marginLeft = 22;
                dock.Add(back);
            }
            if (entrance) Page.Enter(view);
            return view.Screen;
        }

        /// <summary>Where this player stands while it runs, with I'M READY at their gate.</summary>
        static VisualElement MyCard(TournamentView t, MemberView me, BracketView v)
        {
            int rounds = t.Rounds?.Count ?? 0;
            var card = new Kit.Surface(me.State == MemberState.AtGate ? "panel_gold" : "panel");
            card.name = MyCardName;
            card.style.marginTop = 22;
            card.style.paddingTop = 30;
            card.style.paddingBottom = 36;
            card.style.paddingLeft = card.style.paddingRight = 36;
            card.Content.style.alignItems = Align.Center;
            string round = me.Round >= 0 ? TournamentBracket.RoundName(me.Round, rounds) : null;
            string opponent = me.Match != null ? TournamentBracket.SideName(t, me.Match, me.Opponent) : null;
            switch (me.State)
            {
                case MemberState.AtGate:
                    card.Add(CareerWidgets.Caps($"Your {round}", 30, Ui.Brown, TextAnchor.MiddleCenter));
                    card.Add(Ui.Title($"vs {opponent}", 64, Ui.Brown));
                    var gate = GateClock(me.Match, v.Elapsed);
                    gate.style.color = Ui.Brown;
                    card.Add(gate);
                    var ready = Ui.KitButton(ReadyLabel, () => v.Ready?.Invoke(me.Match.MatchId), Ui.Look.Primary, "check_circle", 150, 50);
                    ready.name = "tournament-ready";
                    ready.style.marginTop = 22;
                    ready.style.alignSelf = Align.Stretch;
                    card.Add(ready);
                    Tween.Pulse(ready, 0.03f, 1100);
                    break;
                case MemberState.Ready:
                    card.Add(CareerWidgets.Caps($"Your {round}", 30, Ui.Gold, TextAnchor.MiddleCenter));
                    card.Add(Ui.Title("You're ready", 64, Ui.Ink));
                    card.Add(Ui.Body($"Waiting for {opponent}…", 32, Ui.Muted, semibold: true));
                    card.Add(GateClock(me.Match, v.Elapsed));
                    break;
                case MemberState.Playing:
                    card.Add(CareerWidgets.Caps($"Your {round}", 30, Ui.Gold, TextAnchor.MiddleCenter));
                    card.Add(Ui.Title($"vs {opponent}", 64, Ui.Ink));
                    card.Add(Ui.Body("Your match is on.", 32, Ui.Muted, semibold: true));
                    break;
                case MemberState.Waiting:
                    bool bye = me.Match?.Result?.How == Decided.Bye || me.Match?.Result?.How == Decided.Walkover;
                    card.Add(Ui.Icon("hourglass_top", 72, Ui.Gold));
                    card.Add(Ui.Title(round != null ? $"You're in the {round.ToLowerInvariant()}" : "You're through", 56, Ui.Ink));
                    var wait = Ui.Body(Ui.NoOrphan((bye ? "You go through without playing this round. " : "") +
                                                  "Your next match opens when every match of this round is done. Watch one meanwhile."), 30, Ui.Muted);
                    wait.style.whiteSpace = WhiteSpace.Normal;
                    card.Add(wait);
                    break;
                case MemberState.Out:
                    bool left = TournamentBracket.Entrant(t, me.Seed)?.Left == true;
                    card.Add(Ui.Title(left ? "You left this tournament" : TournamentBracket.KnockedOut, 50, Ui.Ink));
                    var watch = Ui.Body(Ui.NoOrphan("Every live match is yours to watch, and the room's voice stays on."), 30, Ui.Muted);
                    watch.style.whiteSpace = WhiteSpace.Normal;
                    card.Add(watch);
                    break;
                case MemberState.Champion:
                    card.Add(Kit.ImageWidth("trophy_gold", 150));
                    card.Add(Ui.Title(TournamentBracket.ChampionLine, 60, Ui.Gold));
                    break;
                default:
                    card.Add(Ui.Title("You're watching", 56, Ui.Ink));
                    var late = Ui.Body(Ui.NoOrphan("This tournament started before you joined. Watch any live match; the next one is yours to play."), 30, Ui.Muted);
                    late.style.whiteSpace = WhiteSpace.Normal;
                    card.Add(late);
                    break;
            }
            return card;
        }

        /// <summary>A tournament that is over: the champion, or why it stopped (a restart says the card came back).</summary>
        static VisualElement OverCard(TournamentView t, MemberView me)
        {
            var card = new Kit.Surface(t.Status == TournamentStatus.Finished ? "panel_gold" : "panel");
            card.name = EndedName;
            card.style.marginTop = 22;
            card.style.paddingTop = 30;
            card.style.paddingBottom = 36;
            card.style.paddingLeft = card.style.paddingRight = 36;
            card.Content.style.alignItems = Align.Center;
            if (t.Status == TournamentStatus.Finished && t.Champion != null)
            {
                card.Add(Kit.ImageWidth("trophy_gold", 140));
                card.Add(CareerWidgets.Caps("Champion", 30, Ui.Brown, TextAnchor.MiddleCenter));
                card.Add(Ui.Title(TournamentBracket.Entrant(t, t.Champion)?.Name ?? "Player", 64, Ui.Brown));
                if (me.State == MemberState.Champion) card.Add(Ui.Body("That's you!", 32, Ui.Brown, semibold: true));
            }
            else
            {
                var line = Ui.Body(Ui.NoOrphan(TournamentBracket.EndedLine(t) ?? ""), 32, Ui.Ink, semibold: true);
                line.style.whiteSpace = WhiteSpace.Normal;
                card.Add(line);
            }
            return card;
        }

        /// <summary>The gate's time left, ticking: "42s to say you're ready".</summary>
        static Label GateClock(BracketMatchView m, Func<long> elapsed)
        {
            string Text()
            {
                int s = TournamentBracket.GateSecondsLeft(m, elapsed?.Invoke() ?? 0);
                return s > 0 ? $"{s}s to say you're ready" : "The gate is closing…";
            }
            var l = Ui.Body(Text(), 32, Ui.Gold, semibold: true);
            l.name = "tournament-gate-clock";
            l.style.marginTop = 10;
            l.schedule.Execute(() =>
            {
                string now = Text();
                if (now == l.text) return;
                l.text = now;
                FramePace.Poke();
            }).Every(250);
            return l;
        }

        /// <summary>A live match, with how many watch and Watch.</summary>
        static VisualElement LiveRow(TournamentView t, int round, BracketMatchView m, Action<string> watch)
        {
            var row = new Kit.Surface("card");
            row.name = LiveRowName;
            row.style.paddingTop = row.style.paddingBottom = 18;
            row.style.paddingLeft = row.style.paddingRight = 28;
            row.Content.style.flexDirection = FlexDirection.Row;
            row.Content.style.alignItems = Align.Center;
            var dot = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Bad).Round(12);
            dot.Size(24, 24);
            Tween.Pulse(dot, 0.25f, 900);
            row.Add(dot);
            var text = Ui.Column().NoPick().Grow();
            text.style.marginLeft = 18;
            text.style.flexShrink = 1;
            var names = Ui.Body($"{TournamentBracket.SideName(t, m, m.A)} vs {TournamentBracket.SideName(t, m, m.B)}", 34, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            names.style.whiteSpace = WhiteSpace.NoWrap;
            names.style.overflow = Overflow.Hidden;
            names.style.textOverflow = TextOverflow.Ellipsis;
            text.Add(names);
            string sub = TournamentBracket.RoundName(round, t.Rounds.Count);
            if (m.Watchers > 0) sub += " · " + TournamentBracket.WatcherLine(m.Watchers);
            text.Add(Ui.Body(sub, 28, Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft));
            row.Add(text);
            if (watch != null)
            {
                string id = m.MatchId;
                var go = Ui.KitButton(WatchLabel, () => watch(id), Ui.Look.Secondary, "visibility", 110, 34);
                go.name = "tournament-watch";
                go.style.marginLeft = 16;
                row.Add(go);
            }
            return row;
        }

        /// <summary>One match of the bracket: both sides, the winner lit, and how it stands or was decided.</summary>
        static VisualElement MatchCard(TournamentView t, BracketMatchView m, int mySeed, Action<string> watch)
        {
            bool mine = mySeed > 0 && (m.A == mySeed || m.B == mySeed);
            var card = new Kit.Surface(mine ? "panel" : "card");
            card.name = MatchCardName;
            card.style.paddingTop = 18;
            card.style.paddingBottom = 22;
            card.style.paddingLeft = card.style.paddingRight = 28;
            if (m.Status == MatchStatus.Waiting) card.style.opacity = 0.85f;
            var r = m.Result;
            bool done = m.Status == MatchStatus.Done;
            bool played = done && r?.How == Decided.Played && r.Score != null && r.Score.Count >= 2;
            card.Add(SideRow(t, m, m.A, mySeed, done && r?.Winner != null && r.Winner == m.A, done && !(r?.Winner == m.A && m.A != null), played ? r.Score[0].ToString() : null));
            card.Add(SideRow(t, m, m.B, mySeed, done && r?.Winner != null && r.Winner == m.B, done && !(r?.Winner == m.B && m.B != null), played ? r.Score[1].ToString() : null));
            var foot = Ui.Row().NoPick();
            foot.style.marginTop = 8;
            foot.style.alignItems = Align.Center;
            var (text, colour) = m.Status switch
            {
                MatchStatus.ReadyCheck => ($"Ready check · {m.Ready?.Count ?? 0} / 2 ready", Ui.Accent),
                MatchStatus.Playing => ("LIVE" + (m.Watchers > 0 ? " · " + TournamentBracket.WatcherLine(m.Watchers) : ""), Ui.Bad),
                MatchStatus.Done => (played ? "Played" : TournamentBracket.ResultLine(m), Ui.Dim),
                _ => ("Waiting", Ui.Dim),
            };
            if (done && r?.How == Decided.Played && r.Reason == EndReason.Resigned) text += " · resigned";
            if (done && r?.How == Decided.Played && r.Reason == EndReason.TimedOut) text += " · timed out";
            foot.Add(CareerWidgets.Caps(text, 28, colour).Grow());
            if (watch != null && m.Status == MatchStatus.Playing && !mine && !string.IsNullOrEmpty(m.MatchId))
            {
                string id = m.MatchId;
                foot.Add(Ui.KitButton(WatchLabel, () => watch(id), Ui.Look.Secondary, "visibility", 100, 32));
            }
            card.Add(foot);
            return card;
        }

        static VisualElement SideRow(TournamentView t, BracketMatchView m, int? seed, int mySeed, bool winner, bool beaten, string score)
        {
            var row = Ui.Row().NoPick();
            row.style.alignItems = Align.Center;
            row.style.height = 70;
            var icon = Ui.Icon(winner ? "check_circle" : seed == null ? "schedule" : "person", 36, winner ? Ui.Good : Ui.Dim);
            row.Add(icon);
            string name = TournamentBracket.SideName(t, m, seed);
            if (seed != null && seed == mySeed) name += " (you)";
            var label = Ui.Body(name, 34, winner ? Ui.Gold : beaten && seed != null ? Ui.Dim : Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
            label.style.marginLeft = 14;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Ellipsis;
            label.style.flexShrink = 1;
            row.Add(label);
            if (TournamentBracket.Entrant(t, seed)?.Left == true)
            {
                var gone = Widgets.Tag("Left", new Color(0, 0, 0, 0.4f), Ui.Dim, 26);
                gone.style.marginLeft = 10;
                row.Add(gone);
            }
            if (score != null) row.Add(Ui.Title(score, 46, winner ? Ui.Gold : Ui.Muted));
            return row;
        }

        static VisualElement Standings(TournamentView t, int mySeed)
        {
            var card = new Kit.Surface("card");
            card.style.paddingTop = card.style.paddingBottom = 20;
            card.style.paddingLeft = card.style.paddingRight = 30;
            foreach (var (place, e) in TournamentBracket.Places(t))
            {
                var row = Ui.Row().NoPick();
                row.name = StandingRowName;
                row.style.alignItems = Align.Center;
                row.style.height = 88;
                var p = Ui.Title(TournamentBracket.Ordinal(place), 40, place == 1 ? Ui.Gold : Ui.Dim);
                p.name = "standing-place";
                p.style.width = 110;
                row.Add(p);
                var n = Ui.Body(e.Name + (e.Seed == mySeed ? " (you)" : ""), 34, place == 1 ? Ui.Ink : Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft).Grow();
                n.style.whiteSpace = WhiteSpace.NoWrap;
                n.style.overflow = Overflow.Hidden;
                n.style.textOverflow = TextOverflow.Ellipsis;
                row.Add(n);
                if (place == 1) row.Add(Kit.ImageWidth("trophy_gold", 56));
                card.Add(row);
            }
            return card;
        }

        // ---- the champion ---------------------------------------------------------------------------

        /// <summary>The final is decided: the cup, the champion, the standings, and the trophy count for a champion on this phone.</summary>
        public static VisualElement Champion(ChampionView v, bool entrance = true)
        {
            var t = v.Tournament ?? new TournamentView();
            var view = Page.Build("CHAMPION", v.Room);
            var body = view.Body;
            var me = TournamentBracket.Where(t, v.MyPublicId);
            bool mine = me.State == MemberState.Champion;
            var hero = new Kit.Surface("panel_gold");
            hero.style.paddingTop = 30;
            hero.style.paddingBottom = 44;
            hero.style.paddingLeft = hero.style.paddingRight = 40;
            hero.Content.style.alignItems = Align.Center;
            hero.Add(Carrom.Game.UI.Bracket.TrophyStage(true));
            var champ = TournamentBracket.Entrant(t, t.Champion);
            if (champ != null)
            {
                hero.Add(CareerWidgets.Caps("Champion", 30, Ui.Brown, TextAnchor.MiddleCenter));
                var name = Ui.Title(champ.Name ?? "Player", 84, Ui.Brown);
                name.name = "tournament-champion";
                hero.Add(name);
                var line = Ui.Title(mine ? TournamentBracket.ChampionLine : $"{champ.Name} takes the trophy", 44, Ui.Brown);
                line.style.marginTop = 6;
                hero.Add(line);
                if (mine && v.MyTrophies is int n && n > 0)
                {
                    var count = Ui.Body(n == 1 ? "Your first tournament trophy" : $"Tournament trophies: {n}", 32, Ui.Brown, semibold: true);
                    count.name = "tournament-trophy-count";
                    count.style.marginTop = 8;
                    hero.Add(count);
                }
            }
            else hero.Add(Ui.Title(TournamentBracket.EndedLine(t) ?? "", 44, Ui.Brown));
            body.Add(hero);
            if (t.Standings != null && t.Standings.Count > 0)
            {
                body.Add(Page.Section("FINAL STANDINGS", "military_tech"));
                body.Add(Standings(t, me.Seed));
            }
            var buttons = Ui.Row();
            buttons.style.marginTop = 36;
            var see = Ui.KitButton(SeeBracketLabel, v.Bracket, Ui.Look.Cream, "route", 140, 40);
            see.style.flexGrow = 1;
            see.style.flexBasis = 0;
            buttons.Add(see);
            var back = Ui.KitButton(BackToRoomLabel, v.Room, Ui.Look.Primary, "groups", 140, 44);
            back.style.flexGrow = 1.3f;
            back.style.flexBasis = 0;
            back.style.marginLeft = 20;
            buttons.Add(back);
            body.Add(buttons);
            body.Add(Ui.Space(120));
            if (entrance)
            {
                Page.Enter(view);
                if (mine) Fx.Confetti(view.Screen, 80, 0.2f, 300);
            }
            return view.Screen;
        }

        // ---- shared pieces --------------------------------------------------------------------------

        static VisualElement Section(string text)
        {
            var l = CareerWidgets.Caps(text, 28, Ui.Gold, TextAnchor.MiddleCenter);
            l.style.marginTop = 26;
            l.style.marginBottom = 12;
            return l;
        }

        static VisualElement CostRow()
        {
            var cost = Ui.Row().NoPick();
            cost.style.justifyContent = Justify.Center;
            cost.Add(Kit.ImageWidth("icon_card", 58));
            var cl = Ui.Body(Ui.NoOrphan(CostLine), 28, Ui.Muted, align: TextAnchor.MiddleLeft);
            cl.style.marginLeft = 12;
            cl.style.flexShrink = 1;
            cl.style.whiteSpace = WhiteSpace.Normal;
            cost.Add(cl);
            return cost;
        }

        /// <summary>Leave and the page's main button at the bottom, over a fade, with the mic in reach.</summary>
        static VisualElement Dock(Page.View view)
        {
            var dock = Ui.Row();
            dock.AddToClassList(UiRoot.ChromeClass);
            dock.style.position = Position.Absolute;
            dock.style.left = dock.style.right = dock.style.bottom = 0;
            dock.style.height = 250;
            dock.style.alignItems = Align.FlexEnd;
            dock.style.paddingLeft = dock.style.paddingRight = 40;
            dock.style.paddingBottom = 44;
            dock.pickingMode = PickingMode.Ignore;
            var fade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_up"));
            fade.style.position = Position.Absolute;
            fade.style.left = fade.style.right = fade.style.top = fade.style.bottom = 0;
            dock.Add(fade);
            // The room's one voice call for the whole tournament: the mic sits by Leave on every page.
            var mic = VoiceUi.MicButton(110);
            mic.style.marginRight = 22;
            mic.style.alignSelf = Align.FlexEnd;
            dock.Add(mic);
            view.Screen.Add(dock);
            return dock;
        }

        static Button LeaveButton(Action leave)
        {
            var b = Ui.KitButton("Leave", leave, Ui.Look.Cream, "logout", 150, 44);
            b.name = "tournament-leave";
            b.Query<Label>().First().style.color = Ui.Hex("#c7261b");
            b.style.flexGrow = 1;
            b.style.flexBasis = 0;
            return b;
        }
    }
}
