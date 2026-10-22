// Rooms, three players and the forced update on screen: a friendly room's
// result says it was a friendly and shows nothing it did not pay; the update
// screen says why, offers the store and survives a screen change; the pickers
// keep 3 players to Freestyle; a 3-player game fits the HUD round the board
// and turns the camera to each side; a room seats 3 where the game does and
// tells the host a 4-seat room of 3 starts as Freestyle; and a 3-player
// result reads as standings.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.UI;
using Carrom.Game.UI.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class RoomsAndThreePlayersTests
    {
        static IEnumerator Boot(System.Action<App> got)
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static List<string> Labels(App app) => app.Ui.Overlay.Query<Label>().ToList().Select(l => l.text).ToList();

        static SeatInfo[] Duel() => new[]
        {
            new SeatInfo { Name = "Arjun", Kind = SeatKind.Local },
            new SeatInfo { Name = "Divya", Kind = SeatKind.Remote },
        };

        [UnityTest]
        public IEnumerator AFriendlyResultSaysSoAndShowsNoRewardsXpBarOrLevelUp()
        {
            App app = null;
            yield return Boot(a => app = a);
            var savedProgress = Progress.Service;
            try
            {
                // A progression with a level, so a paying game's result would draw the XP bar.
                Progress.Service = new FakeProgression();
                var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), Duel());
                var paid = new List<Grant>
                {
                    new Grant { Source = "match", Title = "Victory", Reward = new Reward { Xp = 140, Coins = 50 } },
                    new Grant { Source = "level_up", Title = "Level 13!", Reward = new Reward { Coins = 180 } },
                };
                var later = ResultScreen.Show(app.Ui, new GameOverInfo { Winners = new[] { 0 }, Reason = "finished", Friendly = true, RewardCoins = 50 },
                    session, paid, () => { }, () => { });
                later(new Grant { Source = "badge", Title = "Online debut", Reward = new Reward { Coins = 20 } });
                for (int i = 0; i < 3; i++) yield return null;
                var labels = Labels(app);
                Assert.That(labels, Does.Contain(ResultScreen.FriendlyTitle), "a room's result says it was a friendly match");
                Assert.That(labels, Does.Contain(ResultScreen.FriendlyLine), "and that it paid nothing, so the empty space reads right");
                Assert.That(labels, Has.None.EqualTo("REWARDS"), "a friendly has no rewards to head");
                Assert.That(labels, Has.None.EqualTo("LEVEL UP!"), "an older server's level-up must not contradict 'no XP'");
                Assert.That(labels.Any(l => l != null && l.Contains("XP to level")), Is.False, "a friendly draws no XP bar");

                // The same grants on a game that pays are shown.
                app.GoHome();
                yield return null;
                ResultScreen.Show(app.Ui, new GameOverInfo { Winners = new[] { 0 }, Reason = "finished" }, session, paid, () => { }, () => { });
                for (int i = 0; i < 3; i++) yield return null;
                labels = Labels(app);
                Assert.That(labels, Does.Contain("REWARDS"), "a paying game heads its rewards");
                Assert.That(labels, Does.Contain("LEVEL UP!"), "and celebrates its level-up");
                Assert.That(labels, Has.None.EqualTo(ResultScreen.FriendlyTitle), "and is not called friendly");
            }
            finally
            {
                Progress.Service = savedProgress;
                app.GoHome();
            }
        }

        // Kit buttons draw their labels in capitals.
        static Button Labelled(VisualElement root, string text) =>
            root.Query<Button>().ToList().FirstOrDefault(b => b.Query<Label>().ToList().Any(l => string.Equals(l.text, text, System.StringComparison.OrdinalIgnoreCase)));

        static void Press(Button b)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        [UnityTest]
        public IEnumerator PickingThreePlayersSwitchesToFreestyleAndClassicDimsThreeWithANote()
        {
            App app = null;
            yield return Boot(a => app = a);
            var picked = new List<(Mode, int)>();
            var game = GamePicker.Build(Mode.Classic, 2, (m, p) => picked.Add((m, p)));
            var page = new VisualElement();
            page.Add(game.ModePicker);
            page.Add(game.Describe);
            page.Add(game.PlayerPicker);
            page.Add(game.Note);
            app.Ui.Show(page);
            yield return null;
            Assert.That(game.Note.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "under Classic, the dimmed 3 says why");
            Assert.That(game.Note.text, Is.EqualTo(GamePicker.ThreeIsFreestyleOnly));

            Press(Labelled(game.PlayerPicker, "3 Players"));
            yield return null;
            Assert.That(picked.Last(), Is.EqualTo((Mode.Freestyle, 3)), "picking 3 under Classic switches the game to Freestyle");
            Assert.That(game.Note.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "and the note goes, since 3 is now allowed");
            // NoOrphan joins the last two words with a no-break space ("First to 160." ends the line).
            Assert.That(game.Describe.text, Is.EqualTo(Ui.NoOrphan(Screens.Describe(Mode.Freestyle))), "the line under the mode follows the switch");

            Press(Labelled(game.ModePicker, "Disc Pool"));
            yield return null;
            Assert.That(picked.Last(), Is.EqualTo((Mode.DiscPool, 4)), "Disc Pool with 3 chosen moves the count to 4");
            Assert.That(game.Note.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "and 3 is dimmed again, with its note");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheSetupSheetOffersTwoThreeAndFourPlayers()
        {
            App app = null;
            yield return Boot(a => app = a);
            app.ShowSetup(vsComputer: true);
            yield return null;
            var labels = Labels(app);
            Assert.That(labels, Does.Contain("2 Players").And.Contain("3 Players").And.Contain("4 Players"), "the setup sheet offers 2, 3 and 4 players");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AThreePlayerGameKeepsTheHudOffTheBoardAndTurnsTheCameraToEachSide()
        {
            App app = null;
            yield return Boot(a => app = a);
            var rt = new RenderTexture(1080, 2400, 0, RenderTextureFormat.ARGB32);
            app.Ui.Panel.targetTexture = rt;
            try
            {
                var seats = Screens.Seats(new Screens.SetupChoice { Mode = Mode.Freestyle, Players = 3 }, vsComputer: false);
                var session = new LocalSession(new GameConfig(Mode.Freestyle, 3), seats);
                app.StartSession(session);
                for (int i = 0; i < 20; i++) yield return null;
                var hud = app.Ui.Hud;
                var board = hud.BoardSquare;
                Assert.That(hud.TopContentBottom, Is.LessThanOrEqualTo(board.yMin + 0.5f), "three player panels sit above the board, as four do");
                Assert.That(hud.BottomBand.yMin, Is.GreaterThanOrEqualTo(board.yMax - 0.5f), "and the slider below it");
                Assert.That(app.Rig.Seat, Is.EqualTo(0), "pass and play opens on the first player's side");

                // A gentle shot along the baseline, clear of the coins: it pockets nothing, so the turn passes.
                session.SubmitShot(new ShotInput { Place = 0, DirX = 1000, DirY = 1, Power = 150 });
                float waited = 0;
                while (app.Rig.Seat != 1 && waited < 15f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                Assert.That(session.State.Turn, Is.EqualTo(1), "a shot that pockets nothing passes the turn to the second player");
                Assert.That(app.Rig.Seat, Is.EqualTo(1), "and the camera turns to them: the second of three sits on the right");
            }
            finally
            {
                app.Ui.Panel.targetTexture = null;
                app.GoHome();
                rt.Release();
            }
        }

        [UnityTest]
        public IEnumerator AThreeSeatRoomSitsBottomRightAndTopAndAFourSeatRoomOfThreeSaysItStartsAsFreestyle()
        {
            App app = null;
            yield return Boot(a => app = a);
            app.Ui.Show(OnlineScreens.Room("K7Q2P", new List<(string, bool)> { ("Arjun", true), ("Divya", false), ("Kabir", false) }, true, () => { }, app.GoHome));
            for (int i = 0; i < 3; i++) yield return null;
            var spots = app.Ui.Overlay.Query<VisualElement>("room-seat").ToList();
            Assert.That(spots.Count, Is.EqualTo(3), "a 3-seat room draws three seats");
            Assert.That(spots.Select(s => s.style.left.value.value), Is.EqualTo(new[] { 50f, 86f, 50f }).Within(0.01f),
                "they sit bottom, right and top, where the game seats them (across)");
            Assert.That(spots.Select(s => s.style.top.value.value), Is.EqualTo(new[] { 86f, 50f, 11f }).Within(0.01f),
                "they sit bottom, right and top, where the game seats them (down)");
            Assert.That(Labels(app), Has.None.EqualTo(OnlineScreens.StartWithThree), "a full 3-seat room starts as any full room does");

            bool started = false;
            app.Ui.Show(OnlineScreens.Room("K7Q2P", new List<(string, bool)> { ("Arjun", true), ("Divya", false), ("Kabir", false), (null, false) }, true,
                () => started = true, app.GoHome));
            for (int i = 0; i < 3; i++) yield return null;
            var labels = Labels(app);
            Assert.That(labels, Does.Contain(OnlineScreens.StartWithThree), "the host's START says it starts with 3");
            Assert.That(labels.Any(l => l.Contains("Freestyle")), Is.True, "and that 3 play Freestyle, before it is pressed");
            Press(Labelled(app.Ui.Overlay, OnlineScreens.StartWithThree));
            yield return null;
            Assert.That(started, Is.True, "the button starts the room");

            app.Ui.Show(OnlineScreens.Room("K7Q2P", new List<(string, bool)> { ("Arjun", false), ("Divya", true), ("Kabir", false), (null, false) }, false,
                () => { }, app.GoHome));
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(Labels(app).Any(l => l.Contains("Start now")), Is.False, "only the host, who can start, is told how");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheUpdateScreenSaysWhyOffersTheStoreAndOutlivesAScreenChange()
        {
            App app = null;
            yield return Boot(a => app = a);
            try
            {
                UpdateScreen.Show("Online play is on version 3 of the game rules, and this app plays version 2.");
                yield return null;
                var layer = app.Ui.Root.Q<VisualElement>("update-screen");
                Assert.That(layer, Is.Not.Null, "a refused version brings up the update screen");
                Assert.That(layer.Q<Label>("update-line").text, Does.Contain("version 3"), "saying why");
                Assert.That(Labelled(layer, UpdateScreen.UpdateButton), Is.Not.Null, "with a button to the store (the editor goes to Play)");

                app.GoHome();
                yield return null;
                Assert.That(UpdateScreen.Showing, Is.True, "a failed connect goes home next, and the reason must still be on screen");

                Press(Labelled(layer, UpdateScreen.LaterButton));
                yield return null;
                Assert.That(UpdateScreen.Showing, Is.False, "Not now leaves the rest of the game to play");
                UpdateScreen.Show(unlessDismissed: true);
                yield return null;
                Assert.That(UpdateScreen.Showing, Is.False, "a background request's 426 does not bring it back once dismissed");
                UpdateScreen.Show();
                yield return null;
                Assert.That(UpdateScreen.Showing, Is.True, "trying online again does");
                Assert.That(app.Ui.Root.Query<VisualElement>("update-screen").ToList().Count, Is.EqualTo(1), "one at a time");
            }
            finally
            {
                var layer = app.Ui.Root.Q<VisualElement>("update-screen");
                if (layer != null) Press(Labelled(layer, UpdateScreen.LaterButton));
                app.GoHome();
            }
        }

        [UnityTest]
        public IEnumerator AThreePlayerResultListsTheStandingsBestFirst()
        {
            App app = null;
            yield return Boot(a => app = a);
            var seats = new[]
            {
                new SeatInfo { Name = "Arjun", Kind = SeatKind.Local },
                new SeatInfo { Name = "Chotu", Kind = SeatKind.Computer, Level = 3 },
                new SeatInfo { Name = "Munna", Kind = SeatKind.Computer, Level = 3 },
            };
            var session = new LocalSession(new GameConfig(Mode.Freestyle, 3), seats);
            session.State.Scores[0] = 70;
            session.State.Scores[1] = 40;
            session.State.Scores[2] = 160;
            ResultScreen.Show(app.Ui, new GameOverInfo { Winners = new[] { 2 }, Reason = "finished" }, session, new List<Grant>(), () => { }, () => { });
            for (int i = 0; i < 3; i++) yield return null;
            var list = app.Ui.Overlay.Q<VisualElement>("standings");
            Assert.That(list, Is.Not.Null, "three at the board get a standings list, not a duel");
            var names = list.Query<Label>().ToList().Select(l => l.text).Where(t => t == "Arjun" || t == "Chotu" || t == "Munna").ToList();
            Assert.That(names, Is.EqualTo(new[] { "Munna", "Arjun", "Chotu" }), "best first: the winner, then by points");
            Assert.That(list.Query<Label>("standing-place").ToList().Select(l => l.text), Is.EqualTo(new[] { "1", "2", "3" }), "each with its place");
            app.GoHome();
        }
    }
}
