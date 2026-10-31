// Tournament rooms on screen (docs/api.md, Tournament rooms): the lobby shows
// the entry only when it is given one (the flag decides) and never as a
// teaser, on either store; the room lists its players and lets the host
// start once 3 are in; the bracket asks a player at their gate and offers the
// live match to watch; a finished one names its champion and places; a
// restart says the card came back; a watched match plays with no striker for
// anyone, says whose it is, how many watch, and leads back; and a tournament
// result says where it leaves the player and that it paid nothing.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class TournamentScreensTests
    {
        // Seeds in the samples: 1 Ravi, 2 Guest 4821, 3 Vicky, 4 Meena, 5 Anu, 6 Karthik (left).
        const string Vicky = "p0x8n4", Meena = "p4x8n4";

        static IEnumerator Boot(System.Action<App> got)
        {
            yield return TestBoot.Main();
            var app = App.Instance;
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static ServerMsg Golden(string name)
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "conformance", "wire", name))) dir = dir.Parent;
            Assert.That(dir, Is.Not.Null, $"conformance/wire/{name} is found above the project");
            return Wire.ParseServer(File.ReadAllText(Path.Combine(dir.FullName, "conformance", "wire", name)));
        }

        static TournamentView Running() => ((ServerMsg.TournamentUpdate)Golden("server_tournament_update.json")).Tournament;
        static TournamentView Finished() => ((ServerMsg.TournamentUpdate)Golden("server_tournament_update_finished.json")).Tournament;

        static List<string> Labels(VisualElement root) => root.Query<Label>().ToList().Select(l => l.text).ToList();

        static Button Labelled(VisualElement root, string text) =>
            root.Query<Button>().ToList().FirstOrDefault(b => b.Query<Label>().ToList().Any(l => string.Equals(l.text, text, System.StringComparison.OrdinalIgnoreCase)));

        static void Press(Button b)
        {
            Assert.That(b, Is.Not.Null, "the button is on screen");
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        static OnlineScreens.LobbyView LobbyView(System.Action tournament) => new OnlineScreens.LobbyView
        {
            PlayerName = "Vicky", Mode = Mode.Freestyle, Players = 2, Changed = (_, __) => { },
            QuickMatch = () => { }, CreateRoom = () => { }, JoinRoom = () => { }, Back = () => { },
            CreateTournament = tournament,
        };

        [UnityTest]
        public IEnumerator TheLobbyShowsTheTournamentEntryOnlyWhenOpenAndNeverAsATeaserOnEitherStore()
        {
            App app = null;
            yield return Boot(a => app = a);
            bool ios = PlatformRules.Ios;
            try
            {
                foreach (bool onIos in new[] { false, true })
                {
                    PlatformRules.Ios = onIos;
                    app.Ui.Show(OnlineScreens.Lobby(LobbyView(null)));
                    yield return null;
                    Assert.That(Labelled(app.Ui.Overlay, TournamentScreens.EntryLabel), Is.Null,
                        $"with tournaments off (ios={onIos}) there is no entry at all, not a Coming soon");

                    bool opened = false;
                    app.Ui.Show(OnlineScreens.Lobby(LobbyView(() => opened = true)));
                    yield return null;
                    Press(Labelled(app.Ui.Overlay, TournamentScreens.EntryLabel));
                    yield return null;
                    Assert.That(opened, Is.True, $"with tournaments on (ios={onIos}) the entry opens tournament rooms");
                    Assert.That(Labels(app.Ui.Overlay).Any(l => l != null && l.Contains("Coming soon")), Is.False, "and never says Coming soon");
                }
            }
            finally
            {
                PlatformRules.Ios = ios;
                app.GoHome();
            }
        }

        static TournamentScreens.Member M(string name, bool host = false, bool me = false) =>
            new TournamentScreens.Member { Name = name, PublicId = "id_" + name, Host = host, Me = me };

        [UnityTest]
        public IEnumerator TheRoomListsItsPlayersAndTheHostStartsOnceThreeAreIn()
        {
            App app = null;
            yield return Boot(a => app = a);
            int starts = 0;
            app.Ui.Show(TournamentScreens.Room(new TournamentScreens.RoomView
            {
                Code = "T4RN8", Seats = 6, IsHost = true, Members = new[] { M("Vicky", host: true, me: true), M("Ravi") },
                Start = () => starts++, Leave = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(app.Ui.Overlay.Query<VisualElement>(TournamentScreens.MemberRowName).ToList().Count, Is.EqualTo(2), "each member has a row");
            Assert.That(Labels(app.Ui.Overlay), Does.Contain("PLAYERS · 2 / 6"), "with how many are in of how many it takes");
            Assert.That(Labels(app.Ui.Overlay), Does.Contain(Ui.NoOrphan(TournamentScreens.NeedThree)), "two are told a tournament needs three");
            Assert.That(Labels(app.Ui.Overlay), Does.Contain("T4RN8"), "the code to share is up");

            app.Ui.Show(TournamentScreens.Room(new TournamentScreens.RoomView
            {
                Code = "T4RN8", Seats = 6, IsHost = true, Members = new[] { M("Vicky", host: true, me: true), M("Ravi"), M("Meena") },
                Start = () => starts++, Leave = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(Labels(app.Ui.Overlay), Does.Contain(Ui.NoOrphan(TournamentScreens.CostLine)), "with three, the host is told what starting costs");
            Press(Labelled(app.Ui.Overlay, TournamentScreens.StartLabel));
            yield return null;
            Assert.That(starts, Is.EqualTo(1), "and START TOURNAMENT starts it");

            app.Ui.Show(TournamentScreens.Room(new TournamentScreens.RoomView
            {
                Code = "T4RN8", Seats = 6, IsHost = false, Members = new[] { M("Vicky", host: true), M("Ravi", me: true), M("Meena") },
                Start = () => starts++, Leave = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(Labelled(app.Ui.Overlay, TournamentScreens.StartLabel), Is.Null, "only the host can start");
            Assert.That(Labels(app.Ui.Overlay), Does.Contain(Ui.NoOrphan(TournamentScreens.WaitingForHost)), "everyone else waits for them");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheBracketAsksAPlayerAtTheirGateAndOffersTheLiveMatchToWatch()
        {
            App app = null;
            yield return Boot(a => app = a);
            string readied = null, watched = null;
            app.Ui.Show(TournamentScreens.Bracket(new TournamentScreens.BracketView
            {
                Tournament = Running(), MyPublicId = Meena, Elapsed = () => 0,
                Ready = id => readied = id, Watch = id => watched = id, Leave = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            var me = app.Ui.Overlay.Q<VisualElement>(TournamentScreens.MyCardName);
            Assert.That(me, Is.Not.Null, "the player's own place leads the bracket");
            Assert.That(Labels(me), Does.Contain("vs Ravi"), "their semi-final is against seed 1");
            Assert.That(Labels(me).Any(l => l.Contains("41s")), Is.True, "with the gate's time left");
            Press(Labelled(me, TournamentScreens.ReadyLabel));
            Assert.That(readied, Is.EqualTo("m_01HZX"), "I'M READY answers their own gate");

            var live = app.Ui.Overlay.Query<VisualElement>(TournamentScreens.LiveRowName).ToList();
            Assert.That(live.Count, Is.EqualTo(1), "the one live match is offered");
            Assert.That(Labels(live[0]), Does.Contain("Guest 4821 vs Vicky"));
            Assert.That(Labels(live[0]).Any(l => l.Contains("3 watching")), Is.True, "with how many watch it");
            Press(Labelled(live[0], TournamentScreens.WatchLabel));
            Assert.That(watched, Is.EqualTo("m_01HZY"), "Watch asks for that match");

            Assert.That(app.Ui.Overlay.Query<VisualElement>(TournamentScreens.MatchCardName).ToList().Count, Is.EqualTo(7),
                "every match of every round is drawn: 4 quarter-finals, 2 semi-finals and the final");
            var labels = Labels(app.Ui.Overlay);
            Assert.That(labels, Does.Contain("QUARTER-FINALS").And.Contain("SEMI-FINALS").And.Contain("FINAL"), "round by round");
            Assert.That(labels, Does.Contain("160").And.Contain("70"), "a played match shows the score as the board did");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AFinishedTournamentShowsItsChampionStandingsAndTheTrophyCount()
        {
            App app = null;
            yield return Boot(a => app = a);
            app.Ui.Show(TournamentScreens.Bracket(new TournamentScreens.BracketView
            {
                Tournament = Finished(), MyPublicId = Meena, Leave = () => { }, Room = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            var places = app.Ui.Overlay.Query<VisualElement>(TournamentScreens.StandingRowName).ToList();
            Assert.That(places.Count, Is.EqualTo(6), "every entrant has a final place");
            Assert.That(places.Select(p => p.Q<Label>("standing-place").text), Is.EqualTo(new[] { "1st", "2nd", "3rd", "3rd", "5th", "5th" }), "best first");
            Assert.That(Labelled(app.Ui.Overlay, TournamentScreens.BackToRoomLabel), Is.Not.Null, "and the room is a tap away for the next one");

            bool back = false;
            app.Ui.Show(TournamentScreens.Champion(new TournamentScreens.ChampionView
            {
                Tournament = Finished(), MyPublicId = Vicky, MyTrophies = 3, Bracket = () => { }, Room = () => back = true,
            }));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(app.Ui.Overlay.Q<Label>("tournament-champion").text, Is.EqualTo("Vicky"), "the champion is named");
            Assert.That(Labels(app.Ui.Overlay), Does.Contain(TournamentBracket.ChampionLine), "and told it is them");
            Assert.That(app.Ui.Overlay.Q<Label>("tournament-trophy-count").text, Is.EqualTo("Tournament trophies: 3"), "with their trophy count");
            Press(Labelled(app.Ui.Overlay, TournamentScreens.BackToRoomLabel));
            Assert.That(back, Is.True);

            Assert.That(ProfileScreen.TrophyCount(3, false).Q<Label>().text, Is.EqualTo("3 tournament trophies"), "the profile counts them too");
            Assert.That(ProfileScreen.TrophyCount(0, false), Is.Null, "none while tournaments are shut says nothing");
            Assert.That(ProfileScreen.TrophyCount(null, true), Is.Null, "nor before the server has said");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator ATournamentStoppedByARestartSaysTheCardCameBack()
        {
            App app = null;
            yield return Boot(a => app = a);
            var t = Running();
            t.Status = TournamentStatus.Abandoned;
            t.Ended = TournamentEnded.ServerRestart;
            bool shown = false;
            app.Ui.Show(TournamentScreens.Room(new TournamentScreens.RoomView
            {
                Code = "T4RN8", Seats = 6, IsHost = true, Members = new[] { M("Vicky", host: true, me: true), M("Ravi"), M("Meena") },
                Last = t, ShowLast = () => shown = true, Start = () => { }, Leave = () => { },
            }));
            for (int i = 0; i < 3; i++) yield return null;
            var ended = app.Ui.Overlay.Q<VisualElement>(TournamentScreens.EndedName);
            Assert.That(ended, Is.Not.Null, "the room says what happened to the last tournament");
            Assert.That(Labels(ended), Does.Contain(Ui.NoOrphan(TournamentBracket.ServerRestartLine)), "a restart: results kept, the card back");
            Press(Labelled(ended, TournamentScreens.SeeBracketLabel));
            Assert.That(shown, Is.True, "and its bracket can still be seen");
            Assert.That(Labelled(app.Ui.Overlay, TournamentScreens.StartLabel), Is.Not.Null, "the host can start a new one");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AWatchedMatchHasNoStrikerForAnyoneSaysWhoseItIsAndLeadsBack()
        {
            App app = null;
            yield return Boot(a => app = a);
            var savedCountdown = MatchController.CountdownSeconds;
            MatchController.CountdownSeconds = 0;
            try
            {
                var watch = new SpectatorSession((ServerMsg.SpectateSnapshot)Golden("server_spectate_snapshot.json"), -1);
                watch.SetWatchers(3);
                bool back = false, switched = false;
                app.Ui.Hud.SpectatorBack = () => back = true;
                app.Ui.Hud.SpectatorSwitch = () => switched = true;
                app.StartSession(watch);
                for (int i = 0; i < 10; i++) yield return null;
                var hud = app.Ui.Hud.Screen;
                Assert.That(hud.Q<VisualElement>(Hud.PlateName).Query<Label>().ToList().Any(l => l.text == "Watching Vicky vs Guest 4821"), Is.True,
                    "the plate says whose match it is");
                Assert.That(hud.Q<VisualElement>(Hud.WatchersName), Is.Not.Null, "a watch shows its watcher count");
                Assert.That(Labels(hud).Any(l => l == "3 watching"), Is.True, "and how many watch it");
                Assert.That(app.Match.Aim.Enabled, Is.False, "nobody is handed the striker: a watcher has no input at all");
                Assert.That(app.Rig.Seat, Is.EqualTo(watch.State.SeatOf(0)), "the camera keeps the first player's side");

                watch.SetWatchers(4);
                yield return null;
                Assert.That(Labels(hud).Any(l => l == "4 watching"), Is.True, "the count follows the bracket");

                var bar = hud.Q<VisualElement>(Hud.SpectatorBarName);
                Assert.That(bar, Is.Not.Null, "under the board, the way back and the other matches");
                Press(Labelled(bar, Hud.SwitchLabel));
                Assert.That(switched, Is.True, "Switch match lists the others");
                Press(Labelled(bar, Hud.BracketLabel));
                Assert.That(back, Is.True, "and Bracket goes back");
            }
            finally
            {
                MatchController.CountdownSeconds = savedCountdown;
                app.Ui.Hud.SpectatorBack = app.Ui.Hud.SpectatorSwitch = null;
                app.GoHome();
            }
        }

        [UnityTest]
        public IEnumerator ATournamentResultSaysWhereItLeavesThePlayerAndPaysNothing()
        {
            App app = null;
            yield return Boot(a => app = a);
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), new[]
            {
                new SeatInfo { Name = "Meena", Kind = SeatKind.Local },
                new SeatInfo { Name = "Ravi", Kind = SeatKind.Remote },
            });
            bool back = false;
            ResultScreen.Show(app.Ui, new GameOverInfo
            {
                Winners = new[] { 0 }, Reason = "finished", Tournament = true,
                Headline = "You go through to the final", ContinueLabel = OnlineSession.BackToBracket,
            }, session, new List<Grant> { new Grant { Source = "match", Title = "Victory", Reward = new Reward { Xp = 140 } } }, () => back = true, () => { });
            for (int i = 0; i < 3; i++) yield return null;
            var labels = Labels(app.Ui.Overlay);
            Assert.That(labels, Does.Contain("You go through to the final"), "the result says where it leaves the player");
            Assert.That(labels, Does.Contain(ResultScreen.TournamentTitle), "that it was a tournament match");
            Assert.That(labels, Does.Contain(ResultScreen.TournamentLine), "which pays nothing");
            Assert.That(labels, Has.None.EqualTo("REWARDS"), "so there are no rewards to head");
            Assert.That(labels.Any(l => l != null && l.Contains("XP to level")), Is.False, "and no XP bar, whatever an older server sent");
            Press(Labelled(app.Ui.Overlay, OnlineSession.BackToBracket));
            Assert.That(back, Is.True, "its main button goes back to the bracket");
            app.GoHome();
        }
    }
}
