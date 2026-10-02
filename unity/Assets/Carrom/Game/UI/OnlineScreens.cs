// Online play from the menus: sign in (guest first, age bracket asked once,
// as ChessMate does), then quick match or a private room by code. A match
// that starts hands over to the ordinary table via App.StartSession.
// The lobby, the search and the room are drawn by Lobby()/Searching()/Room()
// from plain data, so their look can be rendered without a server.
using System;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    /// <summary>Ticks the lobby while online screens are up; disposes it when leaving online play.</summary>
    sealed class LobbyPump : MonoBehaviour
    {
        public OnlineLobby Lobby;
        void Update() => Lobby?.Tick(Time.deltaTime);
        void OnDestroy() => Lobby?.Dispose();
    }

    public static class OnlineScreens
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenOnline = app => _ = Open(app);
            App.OpenShop = app => _ = ShopScreen.Open(app);
            App.OpenAccount = app => _ = OpenAccount(app);
        }

        static LobbyPump _pump;

        /// <summary>Signs in if needed. Returns false (having told the player why) if that failed.</summary>
        public static async Awaitable<bool> SignIn(App app)
        {
            try
            {
                await Session.Shared.EnsureSignedIn();
                return true;
            }
            catch (Exception e) when (Session.NeedsAgeBracket(e))
            {
                string bracket = await AskAgeBracket(app);
                if (bracket == null) return false;
                try
                {
                    await Session.Shared.EnsureSignedIn(bracket, Settings.PlayerName);
                    return true;
                }
                catch (Exception again)
                {
                    app.Ui.Toast(Friendly.Error(again));
                    return false;
                }
            }
            catch (Exception e)
            {
                app.Ui.Toast(Friendly.Error(e));
                return false;
            }
        }

        static async Awaitable<string> AskAgeBracket(App app)
        {
            var done = new AwaitableCompletionSource<string>();
            var box = PopupPanel.Build("WELCOME", out var content, "blue", 900);
            content.Add(Ui.Title("How old are you?", 56, Ui.Ink));
            var why = Ui.Body("We ask once, to keep online play right for your age.", 30, Ui.Muted);
            why.style.marginTop = 4;
            why.style.marginBottom = 26;
            content.Add(why);
            Action close = null;
            void Pick(string b)
            {
                done.TrySetResult(b);
                close?.Invoke();
            }
            foreach (var (label, value, look) in new[] { ("Under 13", "under_13", Ui.Look.Cream), ("13 to 17", "under_18", Ui.Look.Cream), ("18 or older", "adult", Ui.Look.Primary) })
            {
                var b = Ui.KitButton(label, () => Pick(value), look, null, 130, 44);
                b.style.marginTop = 16;
                content.Add(b);
            }
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(null));
            return await done.Awaitable;
        }

        public static async Awaitable Open(App app)
        {
            app.Ui.Show(ShopScreen.Loading("ONLINE", "Connecting…", app.GoHome));
            if (!await SignIn(app))
            {
                app.GoHome();
                return;
            }
            if (_pump == null)
            {
                _pump = app.gameObject.AddComponent<LobbyPump>();
                _pump.Lobby = new OnlineLobby();
                var lobby = _pump.Lobby;
                lobby.Error += text => app.Ui.Toast(text);
                lobby.MatchStarted += session => app.StartSession(session);
                lobby.RoomUpdated += _ => { if (lobby.InRoom) ShowRoom(app, lobby); };
                lobby.RoomClosed += () => { app.Ui.Toast("The host closed the room"); ShowLobby(app); };
                lobby.OfferBotGame += () => OfferComputer(app);
                lobby.UpdateRequired += () => app.Ui.Toast("Please update Carrom Guys to play online");
                lobby.Replaced += () => app.Ui.Toast("You signed in on another device");
            }
            if (!await _pump.Lobby.Connect())
            {
                app.Ui.Toast("Couldn't reach the server");
                app.GoHome();
                return;
            }
            ShowLobby(app);
        }

        /// <summary>Leaves online play entirely: closes the socket.</summary>
        public static void Leave(App app)
        {
            if (_pump != null) UnityEngine.Object.Destroy(_pump);
            _pump = null;
            app.GoHome();
        }

        static Mode _mode = Mode.Freestyle;
        static int _players = 2;

        static void ShowLobby(App app)
        {
            var lobby = _pump?.Lobby;
            if (lobby == null) return;
            DevServices.Ensure();
            app.Ui.Show(Lobby(new LobbyView
            {
                PlayerName = Session.Shared.User?.Name ?? Settings.PlayerName,
                Ranked = CareerMode.Service?.Ranked,
                Mode = _mode,
                Players = _players,
                Changed = (m, p) =>
                {
                    _mode = m;
                    _players = p;
                },
                QuickMatch = () => _ = QuickMatch(app),
                CreateRoom = () => _ = CreateRoom(app),
                JoinRoom = () => AskCode(app),
                Back = () => Leave(app),
            }));
        }

        /// <summary>What the lobby shows and what its buttons do.</summary>
        public sealed class LobbyView
        {
            public string PlayerName;
            public RankedInfo Ranked;
            public Mode Mode;
            public int Players;
            public Action<Mode, int> Changed;
            public Action QuickMatch, CreateRoom, JoinRoom, Back;
        }

        static readonly Mode[] Modes = { Mode.Freestyle, Mode.Classic, Mode.DiscPool };

        /// <summary>The online lobby: ranked standing, game choice, quick match and private rooms.</summary>
        public static VisualElement Lobby(LobbyView v)
        {
            var view = Page.Build("ONLINE", v.Back);
            var body = view.Body;
            Mode mode = v.Mode;
            int players = v.Players;

            // Ranked standing.
            var hero = new Kit.Surface("panel");
            hero.style.paddingTop = 36;
            hero.style.paddingBottom = 40;
            hero.style.paddingLeft = 34;
            hero.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            var ranked = v.Ranked;
            row.Add(Widgets.DivisionBadge(ranked?.Division ?? "silver", 210));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 36;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.Add(CareerWidgets.Caps("Ranked", 24, Ui.Gold));
            if (ranked != null)
            {
                var name = Ui.Title(ranked.DivisionName ?? Divisions.Name(ranked.Division), 74, ProfileScreen.DivisionColour(ranked.Division), TextAnchor.MiddleLeft);
                name.style.marginTop = -8;
                text.Add(name);
                var pts = Ui.Row().NoPick();
                pts.style.alignItems = Align.FlexEnd;
                pts.Add(Ui.Title(ranked.Rating.ToString("N0"), 46, Ui.Ink, TextAnchor.LowerLeft));
                var p = Ui.Body("points", 26, Ui.Muted, semibold: true);
                p.style.marginLeft = 10;
                p.style.marginBottom = 9;
                pts.Add(p);
                text.Add(pts);
                if (ranked.NextDivisionAt > 0)
                {
                    int from = Divisions.From(ranked.Division);
                    var bar = Widgets.Bar(ranked.NextDivisionAt > from ? (ranked.Rating - from) / (float)(ranked.NextDivisionAt - from) : 1, "gold", 28, out _);
                    bar.style.marginTop = 8;
                    text.Add(bar);
                    var to = Ui.Body($"{Math.Max(0, ranked.NextDivisionAt - ranked.Rating):N0} to {Divisions.NameAt(ranked.NextDivisionAt)}", 24, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
                    to.style.marginTop = 6;
                    text.Add(to);
                }
            }
            else
            {
                text.Add(Ui.Title("Unranked", 64, Ui.Ink, TextAnchor.MiddleLeft));
                text.Add(Ui.Body("Win quick matches to climb from Bronze to Champion.", 26, Ui.Muted, align: TextAnchor.MiddleLeft));
            }
            row.Add(text);
            hero.Add(row);
            var who = Ui.Row().NoPick();
            who.style.marginTop = 26;
            who.style.justifyContent = Justify.Center;
            who.Add(Widgets.Portrait(Portraits.Player, 64, "gold"));
            var playing = Ui.Body($"Playing as {v.PlayerName}", 28, Ui.Muted, semibold: true);
            playing.style.marginLeft = 14;
            who.Add(playing);
            hero.Add(who);
            body.Add(hero);

            body.Add(Page.Section("GAME", "sports_esports"));
            var describe = Ui.Body(Screens.Describe(mode), 28, Ui.Muted);
            describe.style.minHeight = 84;
            describe.style.marginTop = 14;
            body.Add(Ui.Segmented(new[] { "Freestyle", "Classic", "Disc Pool" }, Math.Max(0, Array.IndexOf(Modes, mode)), i =>
            {
                mode = Modes[i];
                describe.text = Screens.Describe(mode);
                v.Changed?.Invoke(mode, players);
            }));
            body.Add(describe);
            var seats = Ui.Segmented(new[] { "2 Players", "4 Players" }, players == 4 ? 1 : 0, i =>
            {
                players = i == 0 ? 2 : 4;
                v.Changed?.Invoke(mode, players);
            });
            seats.style.marginTop = 12;
            body.Add(seats);

            var quick = Ui.KitButton("QUICK MATCH", v.QuickMatch, Ui.Look.Primary, "bolt", 176, 64);
            quick.style.marginTop = 44;
            body.Add(quick);
            Tween.Pulse(quick, 0.025f, 1400);
            var note = Ui.Body("Ranked: a win climbs, a loss slips.", 26, Ui.Dim, semibold: true);
            note.style.marginTop = 10;
            body.Add(note);

            body.Add(Page.Section("PLAY WITH FRIENDS", "groups"));
            var friends = new Kit.Surface("card");
            friends.style.paddingTop = 30;
            friends.style.paddingBottom = 36;
            friends.style.paddingLeft = friends.style.paddingRight = 32;
            var buttons = Ui.Row();
            var create = Ui.KitButton("Create room", v.CreateRoom, Ui.Look.Secondary, "add", 136, 40);
            create.style.flexGrow = 1;
            create.style.flexBasis = 0;
            buttons.Add(create);
            var join = Ui.KitButton("Join room", v.JoinRoom, Ui.Look.Cream, "group", 136, 40);
            join.style.flexGrow = 1;
            join.style.flexBasis = 0;
            join.style.marginLeft = 22;
            buttons.Add(join);
            friends.Add(buttons);
            var cost = Ui.Row().NoPick();
            cost.style.marginTop = 22;
            cost.style.justifyContent = Justify.Center;
            cost.Add(Kit.ImageWidth("icon_card", 54));
            var cl = Ui.Body("A private room costs 1 room card, charged when the game starts.", 25, Ui.Muted, align: TextAnchor.MiddleLeft);
            cl.style.marginLeft = 12;
            cl.style.flexShrink = 1;
            cost.Add(cl);
            friends.Add(cost);
            body.Add(friends);
            Page.Enter(view);
            return view.Screen;
        }

        /// <summary>Looking for an opponent: a turning striker, the game being looked for, Cancel.</summary>
        public static VisualElement Searching(Mode mode, int players, Action cancel)
        {
            var view = Page.Build("QUICK MATCH", cancel, null, null, scroll: false);
            var body = view.Body;
            body.style.justifyContent = Justify.Center;
            body.style.paddingBottom = Page.HeaderHeight;
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 60;
            card.style.paddingBottom = 50;
            card.style.paddingLeft = card.style.paddingRight = 50;
            card.Content.style.alignItems = Align.Center;
            var spin = new VisualElement { pickingMode = PickingMode.Ignore };
            spin.Size(300, 300);
            spin.style.alignItems = Align.Center;
            spin.style.justifyContent = Justify.Center;
            var glow = Widgets.Glow(420, Ui.Hex("#3a9cf2", 0.6f));
            glow.style.position = Position.Absolute;
            glow.style.left = glow.style.top = -60;
            spin.Add(glow);
            Tween.Pulse(glow, 0.12f, 1200);
            var striker = Kit.ImageWidth("striker", 230);
            spin.Add(striker);
            Tween.Spin(striker, 200);
            card.Add(spin);
            card.Add(Ui.Title("Finding a player…", 60, Ui.Ink));
            var what = Ui.Body($"{ModeName(mode)} · {players} players", 30, Ui.Gold, semibold: true);
            card.Add(what);
            var describe = Ui.Body(Screens.Describe(mode), 26, Ui.Muted);
            describe.style.marginTop = 14;
            card.Add(describe);
            var c = Ui.KitButton("Cancel", cancel, Ui.Look.Cream, "close", 130, 42);
            c.style.marginTop = 40;
            c.style.minWidth = 360;
            card.Add(c);
            body.Add(card);
            Tween.PopIn(card, 60);
            return view.Screen;
        }

        static string ModeName(Mode m) => m switch
        {
            Mode.Freestyle => "Freestyle",
            Mode.Classic => "Classic",
            _ => "Disc Pool",
        };

        static async Awaitable QuickMatch(App app)
        {
            var lobby = _pump.Lobby;
            app.Ui.Show(Searching(_mode, _players, () =>
            {
                lobby.Cancel();
                ShowLobby(app);
            }));
            if (!await lobby.QuickMatch(_mode, _players)) ShowLobby(app);
        }

        static void OfferComputer(App app)
        {
            var box = PopupPanel.Build("NOBODY'S AROUND", out var content, "blue", 900);
            var art = Kit.ImageWidth("art_break", 240);
            art.style.alignSelf = Align.Center;
            content.Add(art);
            content.Add(Ui.Body("Play the computer while you wait?", 34, Ui.Ink, semibold: true));
            Action close = null;
            var play = Ui.KitButton("Play the computer", () =>
            {
                close?.Invoke();
                _pump?.Lobby.Cancel();
                var choice = new Screens.SetupChoice { Mode = _mode, Players = 2 };
                app.StartSession(new Play.LocalSession(new GameConfig(_mode, 2), Screens.Seats(choice, vsComputer: true)));
            }, Ui.Look.Primary, "smart_toy", 140, 46);
            play.style.marginTop = 30;
            content.Add(play);
            var wait = Ui.KitButton("Keep waiting", () => close?.Invoke(), Ui.Look.Cream, "hourglass_top", 130, 42);
            wait.style.marginTop = 16;
            content.Add(wait);
            close = PopupPanel.Open(box, tapOutsideCloses: false);
        }

        static async Awaitable CreateRoom(App app)
        {
            var code = await _pump.Lobby.CreateRoom(_players, _mode);
            if (code != null) ShowRoom(app, _pump.Lobby);
        }

        static void AskCode(App app)
        {
            var box = PopupPanel.Build("JOIN A ROOM", out var content, "blue", 900);
            content.Add(Ui.Body("Type the code your friend shared.", 32, Ui.Muted));
            var field = new TextField { maxLength = 8 };
            field.style.marginTop = 26;
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 76;
            field.style.unityFontDefinition = Fonts.Title;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = Color.clear;
                input.style.color = Ui.Gold;
                input.style.unityTextAlign = TextAnchor.MiddleCenter;
                input.style.height = 150;
                input.style.borderLeftWidth = input.style.borderRightWidth = input.style.borderTopWidth = input.style.borderBottomWidth = 0;
                input.style.letterSpacing = 18;
                input.Skin("well");
            }
            content.Add(field);
            Action close = null;
            var join = Ui.KitButton("JOIN", () =>
            {
                string code = field.value.Trim().ToUpperInvariant();
                close?.Invoke();
                _ = Join(app, code);
            }, Ui.Look.Primary, "arrow_forward", 140, 50);
            join.style.marginTop = 34;
            content.Add(join);
            close = PopupPanel.Open(box);
        }

        static async Awaitable Join(App app, string code)
        {
            if (await _pump.Lobby.JoinRoom(code)) ShowRoom(app, _pump.Lobby);
        }

        static void ShowRoom(App app, OnlineLobby lobby)
        {
            var seats = new List<(string name, bool host)>();
            var room = lobby.Room;
            if (room != null)
                foreach (var seat in room.Seats)
                    seats.Add((seat.Player?.Name, seat.Seat == room.Host));
            app.Ui.Show(Room(lobby.RoomCode, seats, lobby.IsHost,
                () => { if (!lobby.StartRoom()) app.Ui.Toast("Waiting for everyone to join"); },
                () => { _ = lobby.LeaveRoom(); ShowLobby(app); }));
        }

        /// <summary>A private room: the code to share, who has sat down, and Start (host) or Leave.</summary>
        public static VisualElement Room(string code, IReadOnlyList<(string name, bool host)> seats, bool isHost, Action start, Action leave)
        {
            var view = Page.Build("PRIVATE ROOM", leave);
            var body = view.Body;
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 40;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            card.Add(CareerWidgets.Caps("Room code", 26, Ui.Gold, TextAnchor.MiddleCenter));
            var codeBox = Ui.Row().NoPick();
            codeBox.style.marginTop = 14;
            codeBox.Pad(10, 50);
            codeBox.Skin("well");
            var c = Ui.Title(code ?? "…", 120, Ui.Gold);
            c.style.letterSpacing = 16;
            codeBox.Add(c);
            card.Add(codeBox);
            var copy = Ui.KitButton("Copy code", () =>
            {
                GUIUtility.systemCopyBuffer = code ?? "";
                App.Instance?.Ui.Toast("Code copied");
            }, Ui.Look.Cream, "content_copy", 110, 34);
            copy.style.marginTop = 24;
            copy.style.minWidth = 340;
            card.Add(copy);
            var hint = Ui.Body("Share it with friends. The room starts when the host taps Start.", 26, Ui.Muted);
            hint.style.marginTop = 16;
            card.Add(hint);
            body.Add(card);

            body.Add(Page.Section("PLAYERS", "groups"));
            foreach (var (name, host) in seats)
            {
                var row = new Kit.Surface(name == null ? "card" : "card");
                row.style.marginBottom = 18;
                row.style.paddingTop = 20;
                row.style.paddingBottom = 26;
                row.style.paddingLeft = row.style.paddingRight = 28;
                row.Content.style.flexDirection = FlexDirection.Row;
                row.Content.style.alignItems = Align.Center;
                if (name != null)
                {
                    bool me = name == Settings.PlayerName || name == Session.Shared.User?.Name;
                    row.Add(Widgets.Portrait(me ? Portraits.Player : Portraits.ForComputer(name), 110, host ? "gold" : "wood"));
                    var n = Ui.Title(name, 46, Ui.Ink, TextAnchor.MiddleLeft);
                    n.style.marginLeft = 24;
                    n.style.flexGrow = 1;
                    row.Add(n);
                    if (host)
                    {
                        row.Add(Ui.Icon("crown", 48, Ui.Gold));
                        var h = CareerWidgets.Caps("Host", 24, Ui.Gold);
                        h.style.marginLeft = 6;
                        row.Add(h);
                    }
                }
                else
                {
                    var empty = new VisualElement { pickingMode = PickingMode.Ignore };
                    empty.Size(110, 110);
                    empty.Skin("ring_track", 110f / 248f);
                    empty.style.alignItems = Align.Center;
                    empty.style.justifyContent = Justify.Center;
                    empty.Add(Ui.Icon("person_add", 56, Ui.Dim));
                    row.Add(empty);
                    var w = Ui.Body("Waiting for a player…", 32, Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft);
                    w.style.marginLeft = 24;
                    row.Add(w);
                    Tween.Pulse(empty, 0.06f, 1200);
                }
                body.Add(row);
            }

            var buttons = Ui.Row();
            buttons.style.marginTop = 30;
            var leaveButton = Ui.KitButton("Leave", leave, Ui.Look.Danger, "logout", 140, 42);
            leaveButton.style.flexGrow = 1;
            leaveButton.style.flexBasis = 0;
            buttons.Add(leaveButton);
            if (isHost)
            {
                var go = Ui.KitButton("START", start, Ui.Look.Primary, "play_arrow", 140, 50);
                go.style.flexGrow = 1.5f;
                go.style.flexBasis = 0;
                go.style.marginLeft = 22;
                buttons.Add(go);
            }
            body.Add(buttons);
            Page.Enter(view);
            return view.Screen;
        }

        public static async Awaitable OpenAccount(App app)
        {
            if (!await SignIn(app)) return;
            var user = Session.Shared.User;
            var box = PopupPanel.Build("ACCOUNT", out var content, "blue", 900);
            var face = Widgets.Portrait(Portraits.Player, 180, "gold");
            face.style.alignSelf = Align.Center;
            content.Add(face);
            content.Add(Ui.Title(user?.Name ?? "Not signed in", 56, Ui.Ink));
            if (user != null)
            {
                var id = Ui.Body($"Player ID {user.PublicId}" + (user.Guest ? " · guest" : ""), 28, Ui.Gold, semibold: true);
                content.Add(id);
            }
            var note = Ui.Body("Guest accounts live on this phone. Linking Google (coming soon) keeps your coins and items on a new phone.", 26, Ui.Muted);
            note.style.marginTop = 18;
            content.Add(note);
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var delete = Ui.KitButton("Delete", () =>
            {
                close?.Invoke();
                ConfirmDelete(app);
            }, Ui.Look.Danger, "block", 130, 40);
            delete.style.flexGrow = 1;
            delete.style.flexBasis = 0;
            buttons.Add(delete);
            var done = Ui.KitButton("Done", () => close?.Invoke(), Ui.Look.Primary, "check", 130, 44);
            done.style.flexGrow = 1.4f;
            done.style.flexBasis = 0;
            done.style.marginLeft = 20;
            buttons.Add(done);
            content.Add(buttons);
            close = PopupPanel.Open(box);
        }

        static void ConfirmDelete(App app)
        {
            var box = PopupPanel.Build("DELETE ACCOUNT?", out var content, "red", 900);
            content.Add(Ui.Body("Your coins, room cards, items and game history are erased after 24 hours. Signing in again before then cancels it.", 30, Ui.Ink));
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 36;
            var delete = Ui.KitButton("Delete", async () =>
            {
                close?.Invoke();
                try
                {
                    await Session.Shared.DeleteAccount();
                    app.Ui.Toast("Account deleted");
                    Leave(app);
                }
                catch (Exception e)
                {
                    app.Ui.Toast(Friendly.Error(e));
                }
            }, Ui.Look.Danger, "block", 130, 40);
            delete.style.flexGrow = 1;
            delete.style.flexBasis = 0;
            buttons.Add(delete);
            var keep = Ui.KitButton("Keep it", () => close?.Invoke(), Ui.Look.Primary, "check", 130, 44);
            keep.style.flexGrow = 1.4f;
            keep.style.flexBasis = 0;
            keep.style.marginLeft = 20;
            buttons.Add(keep);
            content.Add(buttons);
            close = PopupPanel.Open(box);
        }
    }
}
