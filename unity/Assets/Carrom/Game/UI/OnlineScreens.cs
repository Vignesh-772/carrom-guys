// Online play from the menus: sign in (guest first, age bracket asked once,
// as ChessMate does), then quick match or a private room by code. A match
// that starts hands over to the ordinary table via App.StartSession.
// The lobby, the search and the room are drawn by Lobby()/Searching()/Room()
// from plain data, so their look can be rendered without a server.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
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
            App.OpenOnline = app => Open(app).Forget("online.open");
            // The shop follows the server's `shop` flag (owner, 6 October 2026: open it for
            // coins). Off, every way into it says "Coming soon", so it can be closed again from
            // the admin dashboard without a build.
            App.OpenShop = app =>
            {
                if (AppConfig.Current.Flag("shop")) ShopScreen.Open(app).Forget("shop.open");
                else if (PlatformRules.Teasers) ComingSoon.Show("The store", "Strikers, boards and room cards go on sale here soon. Until then, " +
                    LowerFirst(AppConfig.Current.RoomCards.RefillSentence()), "storefront");
                else app.Ui.Toast("The store is closed right now");
            };
            App.OpenAccount = app => OpenAccount(app).Forget("account.open");
            // A blocked player's name never shows in a match either (HUD, result).
            OnlineSession.ShownName = (publicId, name) => Blocklist.Shared.Shown(publicId, name);
            var playGames = PlayGamesAccount.Shared;
            playGames.AskSwitch = AskSwitchToPlayGames;
            playGames.SignInToGame = SignInForPlayGames;
            playGames.Tell = text => App.Instance?.Ui.Toast(text);
        }

        static async Awaitable<bool> SignInForPlayGames()
        {
            if (App.Instance == null)
            {
                await Session.Shared.EnsureSignedIn();
                return true;
            }
            return await SignIn(App.Instance);
        }

        static string LowerFirst(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        // Any request answered 426 (below the build floor) means the same update. Unasked for (a
        // background sync), it does not come back once dismissed; trying online again shows it.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void WatchForUpdates()
        {
            Api.UpdateRequired -= ShowUpdateUnasked;
            Api.UpdateRequired += ShowUpdateUnasked;
        }

        static void ShowUpdateUnasked() => UpdateScreen.Show(unlessDismissed: true);

        /// <summary>
        /// 4006: this app's version is behind the server's (update), or ahead of it (the
        /// server is still being deployed: try again later). With no versions named, update.
        /// </summary>
        static void ShowRulesRefusal(App app, RulesRefusal? refusal)
        {
            if (refusal is RulesRefusal r && !r.AppBehind) Say(app, RulesVersions.ServerBehind, 4f);
            else UpdateScreen.Show(refusal is RulesRefusal behind ? RulesVersions.UpdateLine(behind) : null);
        }

        // The last toast online play gave. Ui.Show clears every toast with the screen under it, and
        // a failed step behind the Connecting screen (sign-in, the socket, joining by an invite)
        // moves to another screen straight after saying why: it says it again over that screen.
        static (string Text, float Seconds)? _said;

        static void Say(App app, string text, float seconds = 1.8f)
        {
            _said = (text, seconds);
            app.Ui.Toast(text, seconds);
        }

        static void SayAgain(App app, (string Text, float Seconds)? said)
        {
            if (said is { } s) app.Ui.Toast(s.Text, s.Seconds);
        }

        static LobbyPump _pump;

        /// <summary>
        /// Signs in if needed. Returns false (having told the player why) if that failed. A
        /// phone whose account Play Games may hold, but which could not reach Play Games just
        /// now, asks before making a guest in its place. A new install is offered its other ways
        /// in (Sign in with Apple, a link code) before the age gate makes a new account, and an
        /// account found waiting to be deleted is kept or let go only as the player says.
        /// </summary>
        public static async Awaitable<bool> SignIn(App app)
        {
            // Only a sign-in that happened is an outcome; an open session passes silently.
            bool was = Session.Shared.IsSignedIn;
            string method = Session.Shared.HasStoredSession ? "stored" : "new";
            string bracket = null;
            bool restore = false;
            while (true)
            {
                string flow = bracket == null ? "online" : "age_gate";
                try
                {
                    if (bracket == null) await Session.Shared.EnsureSignedIn(null, null, restore);
                    else await Session.Shared.EnsureSignedIn(bracket, Settings.PlayerName, restore);
                    if (!was) SignedIn(method, flow);
                    return true;
                }
                catch (Exception e) when (bracket == null && Session.NeedsAgeBracket(e))
                {
                    GameEvents.SignIn(method, flow, "age_gate");
                    // Nothing signs this phone in yet: whoever has played before brings their account here
                    // rather than making one just to type a code or tap Apple's button later.
                    while (AccountScreens.OffersAnotherWayIn)
                    {
                        var way = await AccountScreens.AskWayIn();
                        if (way == null) return false;
                        if (way == AccountScreens.WayIn.New) break;
                        if (way == AccountScreens.WayIn.Apple && await AccountScreens.SignInWithApple())
                        {
                            GameEvents.SignIn("apple", "way_in", "ok");
                            return true;
                        }
                        if (way == AccountScreens.WayIn.LinkCode && await AccountScreens.EnterLinkCode(app))
                        {
                            GameEvents.SignIn("link_code", "way_in", "ok");
                            return true;
                        }
                    }
                    bracket = await AskAgeBracket(app);
                    if (bracket == null) return false;
                }
                catch (Exception e) when (Session.AccountDeleted(e))
                {
                    // Deleted on another phone (or this one): only the player's answer may bring it back.
                    GameEvents.SignIn(method, flow, "account_deleted");
                    var deleted = DeletedAccount.From((ApiException)e);
                    bool? keep = await AccountScreens.AskKeepDeleted(deleted);
                    if (keep == null) return false;
                    if (keep == true) restore = true;
                    else
                    {
                        Session.Shared.LetGo(deleted);
                        app.Ui.Toast("Starting fresh on this phone");
                    }
                }
                catch (Exception e) when (Session.PlayGamesUnreachable(e))
                {
                    GameEvents.SignIn(method, flow, "play_games_unreachable");
                    bool? retry = await AskPlayGamesUnreachable();
                    if (retry == null) return false;
                    if (retry == false) Session.Shared.PlayAsGuest();
                }
                catch (Exception e)
                {
                    GameEvents.SignIn(method, flow, "failed", (e as ApiException)?.Code ?? e.GetType().Name);
                    SignInRefused(app, e);
                    return false;
                }
            }
        }

        /// <summary>
        /// Play Games did not answer a sign-in that might have brought this phone's account back.
        /// True tries again, false plays as a guest of this phone, null (closed) does neither.
        /// </summary>
        static async Awaitable<bool?> AskPlayGamesUnreachable()
        {
            var done = new AwaitableCompletionSource<bool?>();
            var box = PopupPanel.Build("PLAY GAMES", out var content, "blue", 900);
            content.Add(Ui.Title("Couldn't reach Play Games", 56, Ui.Ink));
            var line = Ui.Body("If you've played before, your progress is on your Play Games account. Try again to bring it back.", 32, Ui.Ink);
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.marginTop = 10;
            content.Add(line);
            var why = Ui.Body("Playing as a guest starts a new profile on this phone.", 28, Ui.Muted);
            why.style.whiteSpace = WhiteSpace.Normal;
            why.style.marginTop = 10;
            content.Add(why);
            Action close = null;
            void Pick(bool? choice)
            {
                done.TrySetResult(choice);
                close?.Invoke();
            }
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var guest = Ui.KitButton("Play as guest", () => Pick(false), Ui.Look.Cream, null, 130, 40);
            guest.name = "play-games-guest";
            guest.style.flexGrow = 1;
            guest.style.flexBasis = 0;
            buttons.Add(guest);
            var again = Ui.KitButton("Try again", () => Pick(true), Ui.Look.Primary, "sync", 130, 44);
            again.name = "play-games-retry";
            again.style.flexGrow = 1;
            again.style.flexBasis = 0;
            again.style.marginLeft = 20;
            buttons.Add(again);
            content.Add(buttons);
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(null));
            return await done.Awaitable;
        }

        // The player asked to go online: below the build floor (426), that is the update screen
        // even if a background request's was dismissed, as the socket's 4001 is.
        static void SignInRefused(App app, Exception e)
        {
            if (e is ApiException a && (a.Status == 426 || a.Code == ErrorCodes.UpdateRequired)) UpdateScreen.Show();
            else Say(app, Friendly.Error(e, "online.sign_in"));
        }

        /// <summary>A game sign-in that worked, named by how: a stored session, Play Games, or this phone's guest.</summary>
        static void SignedIn(string method, string flow)
        {
            var session = Session.Shared;
            if (method == "new") method = session.PlayGamesLinked ? "play_games" : "device";
            GameEvents.SignIn(method, flow, "ok");
        }

        internal static async Awaitable<string> AskAgeBracket(App app)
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
                // The player's own answer decides telemetry at once (no analytics under 13), before
                // the server has heard it. The bracket itself never goes to analytics.
                TelemetryHooks.AgeBracketChosen(b);
                Analytics.Event(EventNames.AgeGateDone, ("result", "answered"));
                done.TrySetResult(b);
                close?.Invoke();
            }
            foreach (var (label, value, look) in new[] { ("Under 13", "under_13", Ui.Look.Cream), ("13 to 17", "under_18", Ui.Look.Cream), ("18 or older", "adult", Ui.Look.Primary) })
            {
                var b = Ui.KitButton(label, () => Pick(value), look, null, 130, 44);
                b.style.marginTop = 16;
                content.Add(b);
            }
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () =>
            {
                if (done.TrySetResult(null)) Analytics.Event(EventNames.AgeGateDone, ("result", "dismissed"));
            }, screen: "age_gate");
            Analytics.Event(EventNames.AgeGateView);
            return await done.Awaitable;
        }

        public static async Awaitable Open(App app)
        {
            AppConfigLoader.RefreshIfStale();
            if (!await Connect(app)) return;
            // Still in a tournament after a trip home: its bracket, where a gate may be waiting.
            if (_pump.Lobby.InTournamentRoom) TournamentScreens.Show(app, _pump.Lobby);
            else ShowLobby(app);
        }

        /// <summary>
        /// "Sign in with Play Games" from the account popup or the profile: signs in to Play
        /// Games first, then to the game (age gate and all, through Play Games when this phone
        /// has no account of its own), and links the two or offers the profile that Play Games
        /// player already has.
        /// </summary>
        public static Awaitable SignInWithPlayGames(App app) => PlayGamesAccount.Shared.SignInFromButton();

        /// <summary>The popup for a Play Games player that already has a profile. True switches to it.</summary>
        static Awaitable<bool> AskSwitchToPlayGames() =>
            AskSwitch("PLAY GAMES", "This Play Games account already has a Carrom profile. Switch to it?", "play-games-switch");

        /// <summary>The popup for a sign-in whose player already has another profile. True switches to it.</summary>
        internal static async Awaitable<bool> AskSwitch(string ribbon, string question, string switchName)
        {
            if (App.Instance == null) return false;
            var done = new AwaitableCompletionSource<bool>();
            var box = PopupPanel.Build(ribbon, out var content, "blue", 900);
            content.Add(Ui.Title("Switch profiles?", 56, Ui.Ink));
            var line = Ui.Body(question, 32, Ui.Ink);
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.marginTop = 10;
            content.Add(line);
            var why = Ui.Body("The guest you're playing as now won't come with you.", 28, Ui.Muted);
            why.style.whiteSpace = WhiteSpace.Normal;
            why.style.marginTop = 10;
            content.Add(why);
            Action close = null;
            void Pick(bool yes)
            {
                done.TrySetResult(yes);
                close?.Invoke();
            }
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var keep = Ui.KitButton("Keep this one", () => Pick(false), Ui.Look.Cream, null, 130, 40);
            keep.style.flexGrow = 1;
            keep.style.flexBasis = 0;
            buttons.Add(keep);
            var go = Ui.KitButton("Switch", () => Pick(true), Ui.Look.Primary, "sync", 130, 44);
            go.name = switchName;
            go.style.flexGrow = 1;
            go.style.flexBasis = 0;
            go.style.marginLeft = 20;
            buttons.Add(go);
            content.Add(buttons);
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(false), screen: "play_games_switch");
            bool switched = await done.Awaitable;
            return switched;
        }

        /// <summary>
        /// Joins a room by its code from outside the lobby (an invite in the inbox): signs in
        /// and connects as Online does, then joins as Join room does.
        /// </summary>
        public static async Awaitable JoinByCode(App app, string code)
        {
            if (!await Connect(app)) return;
            _said = null;
            bool joined = await _pump.Lobby.JoinRoom((code ?? "").Trim().ToUpperInvariant());
            Analytics.Event(EventNames.RoomJoin, ("via", "invite"), ("result", joined ? "ok" : "failed"), ("kind", RoomKindName(_pump.Lobby)));
            if (joined) ShowRoom(app, _pump.Lobby);
            else
            {
                // The refusal (a full room, a host on another version) was said over Connecting.
                var said = _said;
                ShowLobby(app);
                SayAgain(app, said);
            }
        }

        /// <summary>Signs in and opens the socket, behind a Connecting screen. False (back home) if either failed.</summary>
        static async Awaitable<bool> Connect(App app)
        {
            app.Ui.Show(ShopScreen.Loading("ONLINE", "Connecting…", app.GoHome));
            _said = null;
            if (!await SignIn(app))
            {
                var why = _said;
                app.GoHome();
                SayAgain(app, why);
                return false;
            }
            if (_pump == null)
            {
                _pump = app.gameObject.AddComponent<LobbyPump>();
                _pump.Lobby = new OnlineLobby();
                var lobby = _pump.Lobby;
                lobby.Error += text => Say(app, text);
                lobby.MatchStarted += session =>
                {
                    // A room's match keeps (or, after a trip home, rejoins) the room's voice.
                    if (lobby.InRoom) RoomVoice.Shared.Enter(lobby.RoomId).Forget("voice.enter");
                    if (session.IsTournament) session.Ended += info => TournamentScreens.Played(lobby, session, info);
                    // The result's main button ("Back to room" / "Online lobby") leads to the next game.
                    app.StartSession(session, rematch: () =>
                    {
                        app.Match.End();
                        if (lobby.InRoom) ShowRoom(app, lobby);
                        else ShowLobby(app);
                    });
                };
                // A room_update comes straight after every game_over (the scoreboard). It must not
                // take the screen while the match is up: the winning shot is still playing and the
                // result has yet to be read. "Back to room" shows the room as it now stands.
                lobby.RoomUpdated += _ =>
                {
                    // A tournament room's page is drawn again in place, and only while it is up: its
                    // members come and go, and a page jumping back over home or a result would not do.
                    // The online lobby is the exception. A member lands there whenever the socket is
                    // new (a launch, or coming back after leaving online play), before the server has
                    // said which room they are in; left there, its buttons would open another room,
                    // which withdraws them from the tournament. So it gives way to the room's page, as
                    // it does for a friendly room's member.
                    if (lobby.InTournamentRoom)
                    {
                        if (LobbyUp(app) && !app.Match.InMatch) TournamentScreens.Show(app, lobby);
                        else TournamentScreens.Refresh(app, lobby);
                    }
                    else if (lobby.InRoom && !app.Match.InMatch) ShowRoom(app, lobby);
                };
                lobby.TournamentUpdated += _ => TournamentScreens.Refresh(app, lobby);
                lobby.SpectateStarted += session => TournamentScreens.Watch(app, lobby, session);
                lobby.SpectateEnded += (matchId, reason) =>
                {
                    // Over: the watched match's result is on the table. Your match: match_found follows.
                    // Otherwise (no longer in the room, or refused) the table is left.
                    if (reason == SpectateEndReason.Over || reason == SpectateEndReason.YourMatch) return;
                    if (app.Match.Session is Play.ISpectatorSession watched && watched.MatchId == matchId) TournamentScreens.BackFromTable(app, lobby);
                };
                lobby.RoomClosed += () =>
                {
                    app.Ui.Toast("The host closed the room");
                    // A watch ends with the room.
                    if (app.Match.Session is Play.ISpectatorSession) app.Match.End();
                    ShowLobby(app);
                };
                lobby.RoomLeft += () => RoomVoice.Shared.Leave();
                VoiceUi.ShowNotices(app.Ui);
                lobby.OfferBotGame += () => OfferComputer(app);
                lobby.UpdateRequired += () => UpdateScreen.Show();
                lobby.RulesUnsupported += refusal => ShowRulesRefusal(app, refusal);
                lobby.RulesMismatch += (refusal, text) =>
                {
                    if (refusal.AppBehind) UpdateScreen.Show(text);
                    else Say(app, text, 5f);
                };
                lobby.Replaced += () => Say(app, "You signed in on another device");
            }
            _said = null;
            if (!await _pump.Lobby.Connect())
            {
                // Home replaces Connecting and every toast on it, so the reason is said after it:
                // what the lobby said (the server behind this app's version, no connection), or
                // nothing more when the update screen, which sits above home, says it.
                var said = _said;
                bool told = _pump.Lobby.StoppedWithReason;
                app.GoHome();
                if (said != null) SayAgain(app, said);
                else if (!told) app.Ui.Toast("Couldn't reach the server");
                return false;
            }
            return true;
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

        /// <summary>The online lobby, for screens of other rooms (a tournament's) to go back to.</summary>
        internal static void ShowLobbyOf(App app) => ShowLobby(app);

        /// <summary>The online lobby page last shown: whether it is still the page up.</summary>
        static VisualElement _lobbyPage;

        static bool LobbyUp(App app) => _lobbyPage != null && _lobbyPage.parent == app.Ui.Overlay;

        static void ShowLobby(App app)
        {
            var lobby = _pump?.Lobby;
            if (lobby == null) return;
            DevServices.Ensure();
            app.Ui.Show(_lobbyPage = Lobby(new LobbyView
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
                QuickMatch = () => ComingSoon.Show("Online quick match", "Rated 1v1 matches against players across India. Friendly rooms are open now.", "bolt"),
                CreateRoom = () => CreateRoom(app).Forget("room.create"),
                JoinRoom = () => AskCode(app),
                // Shown only while the server's tournaments flag is on (absent is off), on both stores.
                CreateTournament = PlatformRules.TournamentEntry(AppConfig.Current.Tournaments) ? () => TournamentScreens.AskCreate(app, lobby) : (Action)null,
                WatchAdForCard = AdOffer.Shown ? () => AdOffer.Watch(app, AdRewards.RoomCard, AdPlacements.Rooms).Forget("ads.watch_rooms") : (Action)null,
                Back = () => Leave(app),
            }), "online_lobby");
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
            /// <summary>The Tournament room entry; null hides it (the tournaments flag is off, or the server is older).</summary>
            public Action CreateTournament;
            /// <summary>A room card for a watched ad, offered while the player has none; null where ads are off.</summary>
            public Action WatchAdForCard;
        }

        /// <summary>The online lobby: ranked standing, game choice, quick match, private rooms and the divisions.</summary>
        public static VisualElement Lobby(LobbyView v)
        {
            var view = Page.Build("ONLINE", v.Back);
            var body = view.Body;
            Mode mode = v.Mode;
            int players = v.Players;

            // Who is playing, as a chip under the header.
            var who = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.35f)).Round(46);
            who.style.alignSelf = Align.Center;
            who.style.marginBottom = 24;
            who.style.paddingLeft = 8;
            who.style.paddingRight = 30;
            who.style.height = 92;
            who.Add(Widgets.Portrait(Portraits.Player, 76, "gold"));
            var playing = Ui.Body($"Playing as {v.PlayerName}", 32, Ui.Ink, semibold: true);
            playing.style.marginLeft = 14;
            who.Add(playing);
            body.Add(who);

            // Ranked standing. It only promises ranked play, which is not open, and the career
            // always has a standing to show (a starting rating), so where teasers are off (iOS)
            // neither it nor the divisions show: the lobby shows what can be played.
            var ranked = v.Ranked;
            bool promises = !PlatformRules.Teasers;
            var hero = new Kit.Surface("panel");
            hero.style.paddingTop = 36;
            hero.style.paddingBottom = 40;
            hero.style.paddingLeft = 34;
            hero.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            row.Add(Widgets.DivisionBadge(ranked?.Division ?? "silver", 210));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 36;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.Add(CareerWidgets.Caps("Ranked", 28, Ui.Gold));
            if (ranked != null)
            {
                var name = Ui.Title(ranked.DivisionName ?? Divisions.Name(ranked.Division), 74, ProfileScreen.DivisionColour(ranked.Division), TextAnchor.MiddleLeft);
                name.style.marginTop = -8;
                text.Add(name);
                var pts = Ui.Row().NoPick();
                pts.style.alignItems = Align.FlexEnd;
                pts.Add(Ui.Title(ranked.Rating.ToString("N0"), 48, Ui.Ink, TextAnchor.LowerLeft));
                var p = Ui.Body("points", 30, Ui.Muted, semibold: true);
                p.style.marginLeft = 10;
                p.style.marginBottom = 9;
                pts.Add(p);
                text.Add(pts);
                if (ranked.NextDivisionAt > 0)
                {
                    int from = Divisions.From(ranked.Division);
                    var bar = Widgets.Bar(ranked.NextDivisionAt > from ? (ranked.Rating - from) / (float)(ranked.NextDivisionAt - from) : 1, "gold", 30, out _);
                    bar.style.marginTop = 8;
                    text.Add(bar);
                    var to = Ui.Body($"{Math.Max(0, ranked.NextDivisionAt - ranked.Rating):N0} to {Divisions.NameAt(ranked.NextDivisionAt)}", 30, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
                    to.style.marginTop = 6;
                    text.Add(to);
                }
            }
            else
            {
                text.Add(Ui.Title("Unranked", 64, Ui.Ink, TextAnchor.MiddleLeft));
                text.Add(Ui.Body("Win quick matches to climb from Bronze to Champion.", 30, Ui.Muted, align: TextAnchor.MiddleLeft));
            }
            row.Add(text);
            hero.Add(row);
            if (!promises) body.Add(hero);

            body.Add(Page.Section("GAME", "sports_esports"));
            // The room's game: mode and seats move together, as offline (3 play Freestyle only).
            var game = GamePicker.Build(mode, players, (m, p) =>
            {
                mode = m;
                players = p;
                v.Changed?.Invoke(mode, players);
            });
            game.Describe.style.minHeight = 90;
            game.Describe.style.marginTop = 14;
            body.Add(game.ModePicker);
            body.Add(game.Describe);
            game.PlayerPicker.style.marginTop = 12;
            body.Add(game.PlayerPicker);
            body.Add(game.Note);

            if (PlatformRules.Teasers)
            {
                var quick = Ui.KitButton("QUICK MATCH", v.QuickMatch, Ui.Look.Primary, "bolt", 176, 64);
                quick.style.marginTop = 44;
                body.Add(quick);
                var note = Ui.Body("Ranked matches open soon. Play your friends in a room meanwhile.", 30, Ui.Muted, semibold: true);
                note.style.marginTop = 10;
                body.Add(note);
            }

            body.Add(Page.Section("PLAY WITH FRIENDS", "groups"));
            var friends = new Kit.Surface("card");
            friends.style.paddingTop = 30;
            friends.style.paddingBottom = 36;
            friends.style.paddingLeft = friends.style.paddingRight = 32;
            var buttons = Ui.Row();
            var create = Ui.KitButton("Create room", v.CreateRoom, Ui.Look.Secondary, "add", 136, 42);
            create.style.flexGrow = 1;
            create.style.flexBasis = 0;
            buttons.Add(create);
            var join = Ui.KitButton("Join room", v.JoinRoom, Ui.Look.Cream, "group", 136, 42);
            join.style.flexGrow = 1;
            join.style.flexBasis = 0;
            join.style.marginLeft = 22;
            buttons.Add(join);
            friends.Add(buttons);
            // Never a "Coming soon": the entry is there when tournaments are open, on Android and iOS alike.
            if (v.CreateTournament != null)
            {
                var tournament = Ui.KitButton(TournamentScreens.EntryLabel, v.CreateTournament, Ui.Look.Cream, "emoji_events", 136, 42);
                tournament.name = "lobby-tournament";
                tournament.style.marginTop = 22;
                friends.Add(tournament);
            }
            var cost = Ui.Row().NoPick();
            cost.style.marginTop = 22;
            cost.style.justifyContent = Justify.Center;
            cost.Add(Kit.ImageWidth("icon_card", 58));
            var cl = Ui.Body(Ui.NoOrphan("Rooms are free to open. A match uses 1 room card when it starts."), 30, Ui.Muted, align: TextAnchor.MiddleLeft);
            cl.style.marginLeft = 12;
            cl.style.flexShrink = 1;
            cost.Add(cl);
            friends.Add(cost);
            // Out of cards: when the free top-up comes, by the server's clock.
            var outOf = CareerWidgets.Ticking(() => RoomCardClock.OutOfCards(Economy.LastWallet, AppConfig.Current.RoomCards, DateTime.UtcNow) ?? "", 30, Ui.Gold);
            outOf.name = "room-cards-out";
            outOf.style.whiteSpace = WhiteSpace.Normal;
            outOf.style.marginTop = 14;
            friends.Add(outOf);
            // Out of cards with ads on: a card for a watched ad, right where the player finds out.
            Button watch = null;
            bool offered = false;
            if (v.WatchAdForCard != null)
            {
                watch = Ui.KitButton("Watch an ad for a room card", v.WatchAdForCard, Ui.Look.Secondary, "videocam", 120, 36);
                watch.name = "room-card-ad";
                watch.style.marginTop = 18;
                friends.Add(watch);
            }
            void ShowOutOf()
            {
                bool none = !string.IsNullOrEmpty(outOf.text);
                outOf.style.display = none ? DisplayStyle.Flex : DisplayStyle.None;
                if (watch == null) return;
                watch.style.display = none ? DisplayStyle.Flex : DisplayStyle.None;
                if (none && !offered)
                {
                    offered = true;
                    AdFunnel.Report(AdFunnel.OfferShown, AdRewards.RoomCard, AdPlacements.Rooms);
                    RewardedAds.Shared.Preload();
                }
            }
            ShowOutOf();
            outOf.schedule.Execute(ShowOutOf).Every(1000);
            body.Add(friends);

            if (!promises)
            {
                body.Add(Page.Section("DIVISIONS", "military_tech"));
                body.Add(DivisionStrip(ranked));
            }
            Page.Enter(view);
            return view.Screen;
        }

        /// <summary>The ladder of divisions, Bronze to Champion: the ones reached in colour, yours lit.</summary>
        static VisualElement DivisionStrip(RankedInfo ranked)
        {
            var strip = new Kit.Surface("card");
            strip.style.paddingTop = 30;
            strip.style.paddingBottom = 30;
            strip.style.paddingLeft = strip.style.paddingRight = 14;
            strip.Content.style.flexDirection = FlexDirection.Row;
            strip.Content.style.justifyContent = Justify.SpaceAround;
            string[] ids = { "bronze", "silver", "gold", "platinum", "diamond", "champion" };
            int mine = ranked != null ? Array.IndexOf(ids, ranked.Division) : -1;
            for (int i = 0; i < ids.Length; i++)
            {
                var cell = Ui.Column().NoPick();
                cell.style.alignItems = Align.Center;
                cell.style.width = 160;
                var art = new VisualElement { pickingMode = PickingMode.Ignore };
                art.Size(130, 150);
                art.style.alignItems = Align.Center;
                art.style.justifyContent = Justify.Center;
                if (i == mine)
                {
                    var g = Widgets.Glow(240, Ui.Hex("#ffd257", 0.6f));
                    g.style.position = Position.Absolute;
                    g.style.left = -55;
                    g.style.top = -45;
                    art.Add(g);
                    Tween.Pulse(g, 0.1f, 1300);
                }
                // Divisions above the player's are struck in grey: the one locked look.
                string sprite = "div_" + ids[i] + (i > mine && Kit.Has("div_" + ids[i] + "_off") ? "_off" : "");
                var badge = Kit.ImageWidth(sprite, i == mine ? 118 : 96);
                art.Add(badge);
                cell.Add(art);
                var name = Ui.Body(Divisions.Name(ids[i]), 28, i == mine ? Ui.Gold : i < mine ? Ui.Ink : Ui.Dim, semibold: true);
                name.style.whiteSpace = WhiteSpace.NoWrap;
                cell.Add(name);
                var from = Ui.Body($"{Divisions.From(ids[i]):N0}+", 28, Ui.Dim, semibold: true);
                from.style.marginTop = -6;
                cell.Add(from);
                strip.Add(cell);
            }
            return strip;
        }

        /// <summary>Who is searching: shown on the left of the versus card.</summary>
        public sealed class SearchMe
        {
            public string Name;
            public int Level;
            public RankedInfo Ranked;
        }

        /// <summary>
        /// Looking for an opponent: you on the left, a face that keeps changing on the right until
        /// someone is found, the time spent looking, a tip, and Cancel at the bottom.
        /// </summary>
        public static VisualElement Searching(Mode mode, int players, Action cancel, SearchMe me = null)
        {
            me ??= new SearchMe { Name = Settings.PlayerName, Level = Progress.Service?.Level?.Level ?? 1, Ranked = CareerMode.Service?.Ranked };
            var view = Page.Build("QUICK MATCH", cancel, null, null, scroll: false);
            var body = view.Body;
            body.style.paddingTop = 30;
            body.style.paddingBottom = 40;
            body.style.alignItems = Align.Stretch;

            var mode2 = Ui.Row().NoPick();
            mode2.style.justifyContent = Justify.Center;
            mode2.Add(Widgets.Tag($"{ModeName(mode)} · {players} players", new Color(0, 0, 0, 0.4f), Ui.Ink, 30));
            var rankedTag = Widgets.Tag("RANKED", Ui.Hex("#c98a2a"), Color.white, 28);
            rankedTag.style.marginLeft = 12;
            mode2.Add(rankedTag);
            body.Add(mode2);

            // You against whoever the server finds, high on the screen; the clock and a tip
            // right under it, and the room left over goes above Cancel.
            var stage = Ui.Row().NoPick();
            stage.style.marginTop = 150;
            stage.style.justifyContent = Justify.SpaceBetween;
            stage.style.alignItems = Align.Center;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", 0.28f));
            rays.Size(900, 900);
            rays.style.position = Position.Absolute;
            rays.style.left = new Length(50, LengthUnit.Percent);
            rays.style.marginLeft = -450;
            rays.style.top = -190;
            stage.Add(rays);
            Tween.Spin(rays, 10);
            stage.Add(PlayerCard(me));
            var vs = Ui.Title("VS", 120, Ui.Gold, shadow: Ui.Hex("#5e2503"));
            vs.style.unityTextOutlineWidth = 3;
            vs.style.unityTextOutlineColor = Ui.Hex("#5e2503");
            Tween.Pulse(vs, 0.06f, 900);
            stage.Add(vs);
            stage.Add(OpponentSlot(me));
            body.Add(stage);

            // The loader: a turning striker and the time spent looking.
            var loader = Ui.Row().NoPick();
            loader.style.marginTop = 70;
            loader.style.justifyContent = Justify.Center;
            var striker = Kit.ImageWidth("striker", 120);
            Tween.Spin(striker, 200);
            loader.Add(striker);
            var timing = Ui.Column().NoPick();
            timing.style.marginLeft = 26;
            long started = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            var clock = CareerWidgets.Ticking(() =>
            {
                long s2 = ((long)(Time.realtimeSinceStartupAsDouble * 1000) - started) / 1000;
                return $"{s2 / 60}:{s2 % 60:D2}";
            }, 64, Ui.Ink, title: true);
            clock.style.unityTextAlign = TextAnchor.MiddleLeft;
            timing.Add(clock);
            var near = me.Ranked != null ? $"Matching players near {me.Ranked.Rating:N0} points" : "Finding a player for you";
            var nearLabel = Ui.Body(near, 32, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
            nearLabel.style.marginTop = -8;
            timing.Add(nearLabel);
            loader.Add(timing);
            body.Add(loader);

            // A tip, changing every few seconds.
            var tip = new Kit.Surface("card_cream");
            tip.style.marginTop = 56;
            tip.style.paddingTop = 28;
            tip.style.paddingBottom = 36;
            tip.style.paddingLeft = tip.style.paddingRight = 34;
            tip.Content.style.flexDirection = FlexDirection.Row;
            tip.Content.style.alignItems = Align.Center;
            var bulb = new VisualElement { pickingMode = PickingMode.Ignore };
            bulb.Size(92, 92);
            bulb.style.alignItems = Align.Center;
            bulb.style.justifyContent = Justify.Center;
            bulb.Skin("disc_primary", 92f / 120f);
            var bi = Ui.Icon("lightbulb", 54, Color.white);
            bi.style.marginBottom = 8;
            bulb.Add(bi);
            tip.Add(bulb);
            var tipText = Ui.Column().NoPick();
            tipText.style.marginLeft = 24;
            tipText.style.flexShrink = 1;
            tipText.Add(CareerWidgets.Caps("Tip", 28, Ui.AccentDark));
            // The tips are Remote Config's (ClientConfig), taken once so a fetch mid-search cannot shorten the list under the index.
            var tips = ClientConfig.Current.MatchmakingTips;
            int tipMs = ClientConfig.Current.MatchmakingTipSeconds * 1000;
            int tipIndex = (int)(started / 1000 % tips.Count);
            var tipLine = Ui.Body(Ui.NoOrphan(tips[tipIndex]), 32, Ui.Brown, align: TextAnchor.UpperLeft);
            tipLine.style.minHeight = 96;
            tipText.Add(tipLine);
            tip.Add(tipText);
            body.Add(tip);
            tipLine.schedule.Execute(() =>
            {
                tipIndex = (tipIndex + 1) % tips.Count;
                Tween.Fade(tipLine, 1, 0, 180, Ease.OutQuad, done: () =>
                {
                    tipLine.text = Ui.NoOrphan(tips[tipIndex]);
                    Tween.Fade(tipLine, 0, 1, 220, Ease.OutQuad);
                });
            }).Every(tipMs).StartingIn(tipMs);

            body.Add(Ui.Space(0).Grow());
            var c = Ui.KitButton("CANCEL", cancel, Ui.Look.Cream, "close", 140, 46);
            body.Add(c);
            Tween.PopIn(stage, 60);
            return view.Screen;
        }

        static VisualElement PlayerCard(SearchMe me)
        {
            var card = new Kit.Surface("panel");
            card.style.width = 400;
            card.style.paddingTop = 34;
            card.style.paddingBottom = 34;
            card.Content.style.alignItems = Align.Center;
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.Size(220, 220);
            face.Add(Widgets.Portrait(Portraits.Player, 220, "gold"));
            var star = Widgets.LevelBadge(Math.Max(1, me.Level), 92);
            star.style.position = Position.Absolute;
            star.style.right = -14;
            star.style.bottom = -10;
            face.Add(star);
            card.Add(face);
            var name = Ui.Title(me.Name ?? "You", 46, Ui.Ink);
            name.style.marginTop = 10;
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.maxWidth = 340;
            card.Add(name);
            var div = Ui.Row().NoPick();
            div.style.marginTop = 4;
            if (me.Ranked != null)
            {
                div.Add(Widgets.DivisionBadge(me.Ranked.Division, 56));
                var r = Ui.Body($"{me.Ranked.Rating:N0}", 32, Ui.Gold, semibold: true);
                r.style.marginLeft = 10;
                div.Add(r);
            }
            else div.Add(Ui.Body("Unranked", 32, Ui.Muted, semibold: true));
            card.Add(div);
            Tween.Move(card, new Vector2(-420, 0), Vector2.zero, 420, Ease.OutBack, 80);
            return card;
        }

        /// <summary>
        /// The opponent's place: a reel of faces spinning in a round window, blurred at its edges,
        /// with a ring pulsing round it, until the server finds someone.
        /// </summary>
        static VisualElement OpponentSlot(SearchMe me)
        {
            var card = new Kit.Surface("card");
            card.style.width = 400;
            card.style.paddingTop = 34;
            card.style.paddingBottom = 34;
            card.Content.style.alignItems = Align.Center;
            const float size = 220;
            var slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.Size(size, size);
            var ring = Widgets.Glow(size * 1.6f, Ui.Hex("#9fd8ff", 0.7f));
            ring.style.position = Position.Absolute;
            ring.style.left = ring.style.top = -size * 0.3f;
            slot.Add(ring);
            Tween.Pulse(ring, 0.12f, 900);
            // A reel: each face drops in from above and on out below, quickly, like a slot machine
            // still spinning (no clipping mask, so it draws the same on every device).
            string[] faces = { "arul", "prakash", "nisha", "gopi", "divya", "imran", "lakshmi", "farhan" };
            var face = Widgets.Portrait(faces[0], size, "silver");
            var image = face.Q("portrait-image");
            slot.Add(face);
            int k = 0;
            long start = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            const int tick = 130;
            image.schedule.Execute(() =>
            {
                long t = (long)(Time.realtimeSinceStartupAsDouble * 1000) - start;
                int step = (int)(t / tick);
                if (step != k)
                {
                    k = step;
                    Widgets.SetPortrait(face, faces[k % faces.Length]);
                }
                float u = (t % tick) / (float)tick;
                image.style.translate = new Translate(0, Mathf.Lerp(-12, 12, u));
                image.style.opacity = 1 - Mathf.Abs(u - 0.5f) * 1.6f;
            }).Every(16);
            card.Add(slot);
            var searching = Ui.Title("Searching", 46, Ui.Ink);
            searching.style.marginTop = 10;
            // A fixed width for the longest form ("Searching..."), so the dots never wrap or shift it.
            searching.style.width = 300;
            searching.style.whiteSpace = WhiteSpace.NoWrap;
            searching.style.unityTextAlign = TextAnchor.MiddleLeft;
            searching.style.paddingLeft = 46;
            card.Add(searching);
            int dots = 0;
            searching.schedule.Execute(() =>
            {
                dots = (dots + 1) % 4;
                searching.text = "Searching" + new string('.', dots);
            }).Every(400);
            var who = Ui.Body(me.Ranked != null ? "A player like you" : "Any level", 30, Ui.Muted, semibold: true);
            who.style.marginTop = 4;
            card.Add(who);
            Tween.Move(card, new Vector2(420, 0), Vector2.zero, 420, Ease.OutBack, 80);
            return card;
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
            var me = new SearchMe
            {
                Name = Session.Shared.User?.Name ?? Settings.PlayerName,
                Level = Progress.Service?.Level?.Level ?? 1,
                Ranked = CareerMode.Service?.Ranked,
            };
            app.Ui.Show(Searching(_mode, _players, () =>
            {
                lobby.Cancel();
                ShowLobby(app);
            }, me), "searching");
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
            close = PopupPanel.Open(box, tapOutsideCloses: false, screen: "offer_computer");
        }

        static async Awaitable CreateRoom(App app)
        {
            var code = await _pump.Lobby.CreateRoom(_players, _mode);
            Analytics.Event(EventNames.RoomCreate, ("players", _players), ("mode", _mode), ("result", code != null ? "ok" : "failed"));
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
                Join(app, code).Forget("room.join");
            }, Ui.Look.Primary, "arrow_forward", 140, 50);
            join.style.marginTop = 34;
            content.Add(join);
            close = PopupPanel.Open(box, screen: "join_room");
        }

        static async Awaitable Join(App app, string code)
        {
            bool joined = await _pump.Lobby.JoinRoom(code);
            Analytics.Event(EventNames.RoomJoin, ("via", "code"), ("result", joined ? "ok" : "failed"), ("kind", RoomKindName(_pump.Lobby)));
            if (joined) ShowRoom(app, _pump.Lobby);
        }

        /// <summary>"friendly" or "tournament": the room just joined, for room_join.</summary>
        static string RoomKindName(OnlineLobby lobby) => lobby.InRoom ? (lobby.InTournamentRoom ? "tournament" : "friendly") : null;

        static void ShowRoom(App app, OnlineLobby lobby)
        {
            // A tournament room has pages of its own: the room, its bracket, its champion.
            if (lobby.InTournamentRoom)
            {
                TournamentScreens.Show(app, lobby);
                return;
            }
            var seats = new List<(string name, bool host)>();
            var seatIds = new List<string>();
            // Real names for the player card's report; the screen shows blocked players' hidden.
            var names = new Dictionary<string, string>();
            var blocks = Blocklist.Shared;
            var room = lobby.Room;
            if (room != null)
                foreach (var seat in room.Seats)
                {
                    var player = seat.Player;
                    seats.Add((player == null ? null : blocks.Shown(player.PublicId, player.Name), seat.Seat == room.Host));
                    seatIds.Add(player?.PublicId);
                    if (player?.PublicId != null) names[player.PublicId] = player.Name;
                }
            // The room's voice, from its lobby through its matches; a second call for the same room does nothing.
            RoomVoice.Shared.Enter(lobby.RoomId).Forget("voice.enter");
            // The host can hand the room to anyone else who has sat down.
            var others = new List<(string name, string publicId)>();
            if (room != null && lobby.IsHost)
                foreach (var seat in room.Seats)
                    if (seat.Player != null && seat.Seat != room.Host) others.Add((blocks.Shown(seat.Player.PublicId, seat.Player.Name), seat.Player.PublicId));
            var scores = room?.Scoreboard?.Select(r => new RoomScore { PublicId = r.PublicId, Name = blocks.Shown(r.PublicId, r.Name), Wins = r.Wins, Games = r.Games }).ToList();
            app.Ui.Show(Room(lobby.RoomCode, seats, lobby.IsHost,
                () =>
                {
                    bool started = lobby.StartRoom();
                    Analytics.Event(EventNames.RoomStart, ("players", seats.Count(s => s.name != null)), ("seats", seats.Count),
                        ("result", started ? "ok" : "not_full"));
                    if (!started) app.Ui.Toast("Waiting for everyone to join");
                },
                () =>
                {
                    Analytics.Event(EventNames.RoomLeave, ("players", seats.Count(s => s.name != null)));
                    lobby.LeaveRoom().Forget("room.leave");
                    ShowLobby(app);
                },
                scores,
                others,
                publicId => lobby.MakeHost(publicId).Forget("room.make_host"),
                () => FriendsScreen.InviteToRoom(app, lobby.RoomId),
                seatIds,
                publicId => MemberCard.Show(publicId, names.TryGetValue(publicId, out var real) ? real : null, lobby.RoomCode,
                    () => { if (lobby.InRoom && !app.Match.InMatch) ShowRoom(app, lobby); })), "room");
        }

        /// <summary>START's label while 3 of a 4-seat room's seats are taken.</summary>
        public const string StartWithThree = "START WITH 3";
        public const string ThreeOfFourNote = "Three are here. Start now and you play Freestyle, each for yourself, with the left side empty. Or wait for a fourth.";

        /// <summary>3 of a 4-seat room's seats taken: the one case a room starts short, as Freestyle.</summary>
        public static bool StartsWithThree(IReadOnlyList<(string name, bool host)> seats) =>
            seats != null && seats.Count == 4 && seats.Count(s => s.name != null) == 3;

        /// <summary>A private room: the code to share, who has sat down, and Start (host) or Leave.</summary>
        public static VisualElement Room(string code, IReadOnlyList<(string name, bool host)> seats, bool isHost, Action start, Action leave) =>
            Room(code, seats, isHost, start, leave, null, null, null);

        /// <param name="memberCard">Opens another member's card (Report, Block) by public id; null draws no card button.</param>
        public static VisualElement Room(string code, IReadOnlyList<(string name, bool host)> seats, bool isHost, Action start, Action leave,
            IReadOnlyList<RoomScore> scoreboard, IReadOnlyList<(string name, string publicId)> handTo, Action<string> makeHost,
            Action inviteFriend = null, IReadOnlyList<string> seatIds = null, Action<string> memberCard = null)
        {
            var view = Page.Build("PRIVATE ROOM", leave);
            var body = view.Body;
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 40;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            card.Add(CareerWidgets.Caps("Room code", 30, Ui.Gold, TextAnchor.MiddleCenter));
            var codeBox = Ui.Row().NoPick();
            codeBox.style.marginTop = 14;
            codeBox.Pad(10, 50);
            codeBox.Skin("well");
            var c = Ui.Title(code ?? "…", 120, Ui.Gold);
            c.style.letterSpacing = 16;
            codeBox.Add(c);
            card.Add(codeBox);
            var share = Ui.Row();
            share.style.marginTop = 28;
            share.style.alignSelf = Align.Stretch;
            // Friends join from WhatsApp more than anywhere: Share opens the phone's share sheet.
            var invite = Ui.KitButton("Share invite", () => ShareInvite(code), Ui.Look.Claim, "share", 130, 42);
            invite.style.flexGrow = 1.3f;
            invite.style.flexBasis = 0;
            share.Add(invite);
            var copy = Ui.KitButton("Copy", () =>
            {
                GUIUtility.systemCopyBuffer = code ?? "";
                App.Instance?.Ui.Toast("Code copied");
            }, Ui.Look.Cream, "content_copy", 130, 40);
            copy.style.flexGrow = 1;
            copy.style.flexBasis = 0;
            copy.style.marginLeft = 20;
            share.Add(copy);
            card.Add(share);
            if (inviteFriend != null)
            {
                // A friend who is online gets the invite in their inbox, no code to type.
                var friend = Ui.KitButton("Invite a friend", inviteFriend, Ui.Look.Secondary, "person_add", 130, 40);
                friend.name = "room-invite-friend";
                friend.style.marginTop = 20;
                friend.style.alignSelf = Align.Stretch;
                card.Add(friend);
            }
            var hint = Ui.Body(Ui.NoOrphan("Friends enter the code under Online, Join room. Each match uses one of the host's room cards. Room matches are friendly: no XP, coins or rating."), 30, Ui.Muted);
            hint.style.marginTop = 18;
            card.Add(hint);
            body.Add(card);

            body.Add(Page.Section("PLAYERS", "groups"));
            body.Add(Table(seats, seatIds, memberCard));
            // Three of four: the host may start now, and the game they start is Freestyle
            // (OnlineLobby.StartMode). Said before START is pressed, so it is never a surprise.
            bool three = StartsWithThree(seats);
            if (isHost && three)
            {
                var note = Ui.Body(Ui.NoOrphan(ThreeOfFourNote), 30, Ui.Gold, semibold: true);
                note.name = "room-three-note";
                note.style.whiteSpace = WhiteSpace.Normal;
                note.style.marginTop = 6;
                body.Add(note);
            }
            if (scoreboard != null && scoreboard.Count > 0)
            {
                body.Add(Page.Section("ROOM SCOREBOARD", "emoji_events"));
                body.Add(Scoreboard(scoreboard));
            }
            if (isHost && handTo != null && handTo.Count > 0 && makeHost != null)
            {
                body.Add(Page.Section("HAND THE ROOM OVER", "crown"));
                foreach (var (name, publicId) in handTo)
                {
                    var row = Ui.Row();
                    row.style.alignItems = Align.Center;
                    row.style.marginTop = 14;
                    row.Add(Ui.Body(name, 36, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow());
                    row.Add(Ui.KitButton("Make host", () => makeHost(publicId), Ui.Look.Cream, "crown", 120, 36));
                    body.Add(row);
                }
            }
            body.Add(Ui.Space(260));

            // Leave and Start stay at the bottom of the screen, over a fade.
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
            // Where the room is heard, then the mic, by Leave and in reach of a thumb. Neither is
            // drawn when this build has no voice; the output only while there is a choice.
            var output = VoiceUi.OutputButton(110);
            output.style.marginRight = 22;
            output.style.alignSelf = Align.FlexEnd;
            dock.Add(output);
            var mic = VoiceUi.MicButton(110);
            mic.style.marginRight = 22;
            mic.style.alignSelf = Align.FlexEnd;
            dock.Add(mic);
            // Leaving is quiet: a cream button with a red door, so Start is the only loud one.
            var leaveButton = Ui.KitButton("Leave", leave, Ui.Look.Cream, "logout", 150, 44);
            leaveButton.Query<Label>().First().style.color = Ui.Hex("#c7261b");
            leaveButton.style.flexGrow = 1;
            leaveButton.style.flexBasis = 0;
            dock.Add(leaveButton);
            if (isHost)
            {
                var go = Ui.KitButton(three ? StartWithThree : "START", start, Ui.Look.Primary, "play_arrow", 150, 54);
                go.style.flexGrow = 1.5f;
                go.style.flexBasis = 0;
                go.style.marginLeft = 22;
                dock.Add(go);
                Tween.Pulse(go, 0.025f, 1300);
            }
            view.Screen.Add(dock);
            Page.Enter(view);
            return view.Screen;
        }

        /// <summary>The room's matches so far: wins and games, best first.</summary>
        static VisualElement Scoreboard(IReadOnlyList<RoomScore> scores)
        {
            var card = new Kit.Surface("card");
            card.style.paddingTop = card.style.paddingBottom = 24;
            card.style.paddingLeft = card.style.paddingRight = 34;
            int rank = 0;
            foreach (var r in scores.OrderByDescending(r => r.Wins).ThenBy(r => r.Games))
            {
                var row = Ui.Row().NoPick();
                row.style.alignItems = Align.Center;
                row.style.height = 92;
                var place = Ui.Title((++rank).ToString(), 44, rank == 1 ? Ui.Gold : Ui.Dim);
                place.style.width = 60;
                row.Add(place);
                var who = Ui.Body(r.Name, 36, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
                who.style.whiteSpace = WhiteSpace.NoWrap;
                who.style.overflow = Overflow.Hidden;
                who.style.textOverflow = TextOverflow.Ellipsis;
                row.Add(who);
                var wins = Ui.Title($"{r.Wins}", 48, Ui.Gold);
                row.Add(wins);
                var of = Ui.Body($" / {r.Games} won", 28, Ui.Dim, semibold: true);
                of.style.whiteSpace = WhiteSpace.NoWrap;
                row.Add(of);
                card.Add(row);
            }
            return card;
        }

        /// <summary>
        /// The room as a table: the board in the middle and a seat on each side it is played
        /// from (you at the bottom, then round the board), each taken by a face or waiting.
        /// </summary>
        static VisualElement Table(IReadOnlyList<(string name, bool host)> seats, IReadOnlyList<string> seatIds = null, Action<string> memberCard = null)
        {
            var table = new VisualElement { name = "room-table", pickingMode = PickingMode.Ignore };
            table.style.height = 900;
            table.style.marginTop = 10;
            var felt = Widgets.Glow(900, Ui.Hex("#ffcf6a", 0.18f));
            felt.style.position = Position.Absolute;
            felt.style.left = new Length(50, LengthUnit.Percent);
            felt.style.marginLeft = -450;
            felt.style.top = 0;
            table.Add(felt);
            var board = Kit.ImageWidth(Items.Thumbnail("board.classic") ?? "board_classic", 380);
            board.style.position = Position.Absolute;
            board.style.left = new Length(50, LengthUnit.Percent);
            board.style.marginLeft = -190;
            board.style.top = 260;
            table.Add(board);
            // Bottom, then round the board as the turns go: right, top, left. Two players face each other.
            var spots = seats.Count <= 2
                ? new[] { new Vector2(0.5f, 0.86f), new Vector2(0.5f, 0.11f) }
                : new[] { new Vector2(0.5f, 0.86f), new Vector2(0.86f, 0.5f), new Vector2(0.5f, 0.11f), new Vector2(0.14f, 0.5f) };
            for (int i = 0; i < seats.Count && i < spots.Length; i++)
            {
                var (name, host) = seats[i];
                var seat = Ui.Column().NoPick();
                seat.name = "room-seat";
                seat.style.position = Position.Absolute;
                seat.style.width = 260;
                seat.style.alignItems = Align.Center;
                seat.style.left = new Length(spots[i].x * 100f, LengthUnit.Percent);
                seat.style.top = new Length(spots[i].y * 100f, LengthUnit.Percent);
                seat.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                if (name != null)
                {
                    string publicId = seatIds != null && i < seatIds.Count ? seatIds[i] : null;
                    string myId = Session.Shared.User?.PublicId;
                    bool me = myId != null && publicId != null ? publicId == myId : name == Settings.PlayerName || name == Session.Shared.User?.Name;
                    var face = new VisualElement { pickingMode = PickingMode.Ignore };
                    face.Size(150, 150);
                    face.Add(Widgets.Portrait(me ? Portraits.Player : Portraits.ForComputer(name), 150, host ? "gold" : "wood"));
                    VoiceUi.SpeakingRing(face, publicId, 150);
                    if (!me && publicId != null)
                    {
                        var mute = VoiceUi.MuteButton(publicId, 64);
                        mute.style.position = Position.Absolute;
                        mute.style.right = -24;
                        mute.style.bottom = -10;
                        face.Add(mute);
                        if (memberCard != null)
                        {
                            // Report and Block live on the member's card (App Store guideline 1.2).
                            var more = Ui.IconButton("more_vert", () => memberCard(publicId), "cream", 64);
                            more.name = "room-member-card";
                            more.style.position = Position.Absolute;
                            more.style.right = -24;
                            more.style.top = -10;
                            face.Add(more);
                        }
                    }
                    if (host)
                    {
                        var crown = Ui.Icon("crown", 56, Ui.Gold);
                        crown.style.position = Position.Absolute;
                        crown.style.top = -44;
                        crown.style.left = 47;
                        crown.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = Ui.Hex("#5e2503") };
                        face.Add(crown);
                    }
                    seat.Add(face);
                    var n = Ui.Title(name, 40, Ui.Ink);
                    n.style.marginTop = 4;
                    n.style.whiteSpace = WhiteSpace.NoWrap;
                    seat.Add(n);
                    seat.Add(CareerWidgets.Caps(host ? "Host" : me ? "You" : "Ready", 28, host ? Ui.Gold : Ui.Good, TextAnchor.MiddleCenter));
                }
                else
                {
                    var empty = new VisualElement { pickingMode = PickingMode.Ignore };
                    empty.Size(150, 150);
                    empty.Skin("ring_track", 150f / 248f);
                    empty.style.alignItems = Align.Center;
                    empty.style.justifyContent = Justify.Center;
                    empty.Add(Ui.Icon("person_add", 70, Ui.Dim));
                    seat.Add(empty);
                    var w = Ui.Body("Waiting…", 32, Ui.Dim, semibold: true);
                    w.style.marginTop = 8;
                    seat.Add(w);
                    Tween.Pulse(empty, 0.06f, 1200);
                }
                table.Add(seat);
            }
            return table;
        }

        /// <summary>The phone's share sheet with the room code (on a computer, the invite is copied instead).</summary>
        static void ShareInvite(string code) => ShareText(ClientConfig.Current.Invite(code), "Invite a friend", "Invite copied");

        /// <summary>The same share, for a tournament room's page.</summary>
        internal static void ShareRoomInvite(string code) => ShareInvite(code);

        /// <summary>The phone's share sheet with <paramref name="text"/>; where there is none, it is copied and <paramref name="copied"/> said.</summary>
        internal static void ShareText(string text, string chooserTitle, string copied)
        {
            if (IosNative.Share(text)) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var intentClass = new AndroidJavaClass("android.content.Intent");
                using var intent = new AndroidJavaObject("android.content.Intent");
                intent.Call<AndroidJavaObject>("setAction", intentClass.GetStatic<string>("ACTION_SEND")).Dispose();
                intent.Call<AndroidJavaObject>("setType", "text/plain").Dispose();
                intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_TEXT"), text).Dispose();
                using var chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, chooserTitle);
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                activity.Call("startActivity", chooser);
                return;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] share sheet failed: " + e.Message);
            }
#endif
            GUIUtility.systemCopyBuffer = text;
            App.Instance?.Ui.Toast(copied);
        }

        public static async Awaitable OpenAccount(App app)
        {
            if (!await SignIn(app)) return;
            var apple = AppleAccount.Shared;
            if (apple.Offer)
            {
                // Whether an Apple ID already reaches this account (from any iPhone) is on /me.
                try
                {
                    await Session.Shared.Me();
                }
                catch (Exception e)
                {
                    Debug.Log("[carrom] account: /me " + e.Message);
                }
            }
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
            var playGames = PlayGamesAccount.Shared;
            var note = Ui.Body(AccountNote(playGames.Available, playGames.Linked, user == null || user.Guest, apple.Offered, apple.Linked), 30, Ui.Muted);
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginTop = 18;
            content.Add(note);
            Action close = null;
            if (playGames.Offer)
            {
                var signIn = Ui.KitButton("Sign in with Play Games", () =>
                {
                    close?.Invoke();
                    // The popup is gone and Google's screens may take a moment to appear: say it has started,
                    // briefly, so the outcome's own toast does not land on top of this one.
                    if (!playGames.Busy) app.Ui.Toast("Signing in with Play Games…", 1f);
                    SignInWithPlayGames(app).Forget("account.play_games");
                }, Ui.Look.Secondary, "sports_esports", 130, 40);
                signIn.name = "account-play-games";
                signIn.style.marginTop = 28;
                content.Add(signIn);
            }
            if (apple.Offer)
            {
                var signIn = AppleButton.Build(() =>
                {
                    close?.Invoke();
                    AccountScreens.SignInWithApple().Forget("account.apple_sign_in");
                }, 130);
                signIn.style.marginTop = 28;
                content.Add(signIn);
            }
            if (AccountLink.Offered)
            {
                var link = Ui.KitButton("Link another device", () =>
                {
                    close?.Invoke();
                    AccountScreens.ShowLinkCode(app);
                }, Ui.Look.Secondary, "swap_horiz", 120, 38);
                link.name = "account-link-device";
                link.style.marginTop = 24;
                content.Add(link);
                var have = Ui.KitButton("I have a link code", () =>
                {
                    close?.Invoke();
                    AccountScreens.EnterLinkCode(app, leaveOnline: true).Forget("account.enter_link_code");
                }, Ui.Look.Cream, "lock_open", 120, 38);
                have.name = "account-have-code";
                have.style.marginTop = 18;
                content.Add(have);
            }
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
            close = PopupPanel.Open(box, screen: "account");
        }

        /// <summary>
        /// What the account popup says about keeping the account. Play Games is named only
        /// where this phone has it, and Apple only where this phone can sign in with it: App
        /// Review refuses text about another platform's service.
        /// </summary>
        public static string AccountNote(bool playGamesHere, bool linked, bool guest) => AccountNote(playGamesHere, linked, guest, false, false);

        public static string AccountNote(bool playGamesHere, bool linked, bool guest, bool appleHere, bool appleLinked) =>
            linked ? "Signed in with Play Games. Your coins and items follow you to a new phone."
            : appleLinked ? "Signed in with Apple. Your coins and items follow you to a new iPhone."
            : !guest ? "Your progress is saved on our server."
            : playGamesHere ? "Guest accounts live on this phone. Sign in with Play Games to keep your coins and items on a new phone."
            : appleHere ? "Guest accounts live on this phone. Sign in with Apple to keep your coins and items on a new iPhone."
            : "Guest accounts live on this phone. Keep the game installed to keep your coins and items.";

        static void ConfirmDelete(App app)
        {
            var box = PopupPanel.Build("DELETE ACCOUNT?", out var content, "red", 900);
            var what = Ui.Body(AccountWords.DeleteWarning, 30, Ui.Ink);
            what.style.whiteSpace = WhiteSpace.Normal;
            content.Add(what);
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
                    app.Ui.Toast(Friendly.Error(e, "account.delete"));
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
