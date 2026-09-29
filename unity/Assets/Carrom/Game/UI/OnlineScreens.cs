// Online play from the menus: sign in (guest first, age bracket asked once,
// as ChessMate does), then quick match or a private room by code. A match
// that starts hands over to the ordinary table via App.StartSession.
using System;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Services;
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
            var sheet = Ui.Sheet();
            Action close = null;
            void Pick(string b) { close(); done.TrySetResult(b); }
            sheet.Add(Ui.Text("How old are you?", 56, bold: true));
            sheet.Add(Ui.Text("We only ask once, to keep online play right for your age.", 32, Ui.Muted));
            sheet.Add(Ui.Button("Under 13", () => Pick("under_13"), primary: false));
            sheet.Add(Ui.Button("13 to 17", () => Pick("under_18"), primary: false));
            sheet.Add(Ui.Button("18 or older", () => Pick("adult")));
            sheet.Add(Ui.Button("Cancel", () => Pick(null), primary: false));
            close = app.Ui.Push(sheet);
            return await done.Awaitable;
        }

        public static async Awaitable Open(App app)
        {
            app.Ui.Show(Ui.Column(Ui.Text("Connecting…", 48)).Grow());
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
            var sheet = Ui.Sheet();
            void Render()
            {
                sheet.Clear();
                sheet.Add(Ui.Text("Play Online", 60, bold: true));
                var user = Session.Shared.User;
                if (user != null) sheet.Add(Ui.Text($"Playing as {user.Name}", 32, Ui.Muted));
                sheet.Add(Ui.Row(
                    Ui.Chip("Freestyle", _mode == Mode.Freestyle, () => { _mode = Mode.Freestyle; Render(); }),
                    Ui.Chip("Classic", _mode == Mode.Classic, () => { _mode = Mode.Classic; Render(); }),
                    Ui.Chip("Disc Pool", _mode == Mode.DiscPool, () => { _mode = Mode.DiscPool; Render(); })));
                sheet.Add(Ui.Row(
                    Ui.Chip("2 players", _players == 2, () => { _players = 2; Render(); }),
                    Ui.Chip("4 players", _players == 4, () => { _players = 4; Render(); })));
                sheet.Add(Ui.Button("Quick match", () => _ = QuickMatch(app)));
                sheet.Add(Ui.Row(
                    Ui.Button("Create room", () => _ = CreateRoom(app), primary: false).Grow(),
                    Ui.Button("Join room", () => AskCode(app), primary: false).Grow()));
                sheet.Add(Ui.Text("A private room costs 1 room card, charged when the game starts.", 28, Ui.Muted));
                sheet.Add(Ui.Button("Back", () => Leave(app), primary: false));
            }
            Render();
            app.Ui.Show(sheet);
        }

        static async Awaitable QuickMatch(App app)
        {
            var lobby = _pump.Lobby;
            var sheet = Ui.Sheet();
            sheet.Add(Ui.Text("Finding a player…", 52, bold: true));
            sheet.Add(Ui.Text(Screens.Describe(_mode), 30, Ui.Muted));
            sheet.Add(Ui.Button("Cancel", () => { lobby.Cancel(); ShowLobby(app); }, primary: false));
            app.Ui.Show(sheet);
            if (!await lobby.QuickMatch(_mode, _players)) ShowLobby(app);
        }

        static void OfferComputer(App app)
        {
            var sheet = Ui.Sheet();
            Action close = null;
            sheet.Add(Ui.Text("Nobody's around right now", 48, bold: true));
            sheet.Add(Ui.Button("Play the computer", () =>
            {
                close();
                _pump?.Lobby.Cancel();
                var choice = new Screens.SetupChoice { Mode = _mode, Players = 2 };
                app.StartSession(new Play.LocalSession(new GameConfig(_mode, 2), Screens.Seats(choice, vsComputer: true)));
            }));
            sheet.Add(Ui.Button("Keep waiting", () => close(), primary: false));
            close = app.Ui.Push(sheet);
        }

        static async Awaitable CreateRoom(App app)
        {
            var code = await _pump.Lobby.CreateRoom(_players, _mode);
            if (code != null) ShowRoom(app, _pump.Lobby);
        }

        static void AskCode(App app)
        {
            var sheet = Ui.Sheet();
            Action close = null;
            sheet.Add(Ui.Text("Room code", 52, bold: true));
            var field = new TextField { maxLength = 8 };
            field.style.fontSize = 64;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = new Color(0, 0, 0, 0.35f);
                input.style.color = Ui.Ink;
                input.style.unityTextAlign = TextAnchor.MiddleCenter;
                input.Round(24).Pad(20);
            }
            sheet.Add(field);
            sheet.Add(Ui.Button("Join", () =>
            {
                string code = field.value.Trim().ToUpperInvariant();
                close();
                _ = Join(app, code);
            }));
            sheet.Add(Ui.Button("Cancel", () => close(), primary: false));
            close = app.Ui.Push(sheet);
        }

        static async Awaitable Join(App app, string code)
        {
            if (await _pump.Lobby.JoinRoom(code)) ShowRoom(app, _pump.Lobby);
        }

        static void ShowRoom(App app, OnlineLobby lobby)
        {
            var sheet = Ui.Sheet();
            sheet.Add(Ui.Text("Room", 40, Ui.Muted));
            sheet.Add(Ui.Text(lobby.RoomCode ?? "…", 110, Ui.Accent, bold: true));
            sheet.Add(Ui.Text("Share this code with friends", 30, Ui.Muted));
            var room = lobby.Room;
            if (room != null)
            {
                foreach (var seat in room.Seats)
                    sheet.Add(Ui.Text(seat.Player == null ? "Waiting for a player…" : seat.Player.Name + (seat.Seat == room.Host ? "  (host)" : ""),
                        38, seat.Player == null ? Ui.Muted : Ui.Ink));
            }
            if (lobby.IsHost) sheet.Add(Ui.Button("Start game", () => { if (!lobby.StartRoom()) app.Ui.Toast("Waiting for everyone to join"); }));
            sheet.Add(Ui.Button("Leave room", () => { _ = lobby.LeaveRoom(); ShowLobby(app); }, primary: false));
            app.Ui.Show(sheet);
        }

        public static async Awaitable OpenAccount(App app)
        {
            if (!await SignIn(app)) return;
            var sheet = Ui.Sheet();
            Action close = null;
            var user = Session.Shared.User;
            sheet.Add(Ui.Text("Account", 56, bold: true));
            sheet.Add(Ui.Text(user == null ? "Not signed in" : $"{user.Name} · player ID {user.PublicId}" + (user.Guest ? " · guest" : ""), 32, Ui.Muted));
            sheet.Add(Ui.Text("Guest accounts live on this phone. Linking Google (coming soon) keeps your coins and items on a new phone.", 28, Ui.Muted));
            sheet.Add(Ui.Button("Delete account", () =>
            {
                close();
                ConfirmDelete(app);
            }, primary: false));
            sheet.Add(Ui.Button("Done", () => close()));
            close = app.Ui.Push(sheet);
        }

        static void ConfirmDelete(App app)
        {
            var sheet = Ui.Sheet();
            Action close = null;
            sheet.Add(Ui.Text("Delete your account?", 52, bold: true));
            sheet.Add(Ui.Text("Your coins, room cards, items and game history are erased after 24 hours. Signing in again before then cancels it.", 30, Ui.Muted));
            sheet.Add(Ui.Button("Delete", async () =>
            {
                close();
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
            }));
            sheet.Add(Ui.Button("Keep my account", () => close(), primary: false));
            close = app.Ui.Push(sheet);
        }
    }
}
