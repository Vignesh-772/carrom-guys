// Three players, on the phone's side: 3 play Freestyle only (Classic and Disc
// Pool are white against black), so every picker keeps the pair playable; a
// 4-seat room starts with 3 only as Freestyle; a resign in a 3- or 4-player
// Freestyle game goes to the best score left; and the standings put the
// winners first.
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.UI;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class ThreePlayerTests
    {
        [Test]
        public void EveryPairThePickersLeaveIsPlayableAndThreeIsFreestyleOnly()
        {
            foreach (var mode in GamePicker.Modes)
            foreach (int players in GamePicker.Counts)
            {
                var afterPlayers = GamePicker.ModeFor(mode, players);
                Assert.That(new GameConfig(afterPlayers, players).IsSupported, Is.True,
                    $"picking {players} players with {mode} must leave a game that can start, not {afterPlayers} with {players}");
                int afterMode = GamePicker.PlayersFor(mode, players);
                Assert.That(new GameConfig(mode, afterMode).IsSupported, Is.True,
                    $"picking {mode} with {players} players must leave a game that can start, not {mode} with {afterMode}");
            }
            Assert.That(GamePicker.ModeFor(Mode.Classic, 3), Is.EqualTo(Mode.Freestyle), "picking 3 under Classic switches to Freestyle");
            Assert.That(GamePicker.ModeFor(Mode.DiscPool, 3), Is.EqualTo(Mode.Freestyle), "and under Disc Pool");
            Assert.That(GamePicker.ModeFor(Mode.Classic, 4), Is.EqualTo(Mode.Classic), "a count the mode takes never changes the mode");
            Assert.That(GamePicker.PlayersFor(Mode.Classic, 3), Is.EqualTo(4), "Classic with 3 chosen moves to 4, so nobody at the table is left out");
            Assert.That(GamePicker.PlayersFor(Mode.Freestyle, 3), Is.EqualTo(3), "Freestyle keeps 3");
            Assert.That(GamePicker.PlayersFor(Mode.DiscPool, 2), Is.EqualTo(2), "a count the mode takes never changes");
        }

        [Test]
        public void AResignInAThreeOrFourPlayerFreestyleGameGoesToTheBestScoreLeft()
        {
            var three = new GameState(new GameConfig(Mode.Freestyle, 3));
            three.Scores[0] = 50;
            three.Scores[1] = 120;
            three.Scores[2] = 70;
            Assert.That(LocalSession.ResignWinners(three, 0), Is.EqualTo(new[] { 1 }),
                "the best of the other two wins, not both of them: crowning the one behind on points is wrong");
            Assert.That(LocalSession.ResignWinners(three, 1), Is.EqualTo(new[] { 2 }),
                "a leader who resigns cannot win; the best of the rest does");
            three.Scores[1] = 70;
            Assert.That(LocalSession.ResignWinners(three, 0), Is.EqualTo(new[] { 1, 2 }), "level scores share the win");

            var four = new GameState(new GameConfig(Mode.Freestyle, 4));
            four.Scores[3] = 40;
            Assert.That(LocalSession.ResignWinners(four, 0), Is.EqualTo(new[] { 3 }), "four in Freestyle play each for themselves too");

            var duel = new GameState(new GameConfig(Mode.Freestyle, 2));
            duel.Scores[0] = 150;
            Assert.That(LocalSession.ResignWinners(duel, 0), Is.EqualTo(new[] { 1 }), "two players: the other one wins, whatever the score");

            var doubles = new GameState(new GameConfig(Mode.Classic, 4));
            Assert.That(LocalSession.ResignWinners(doubles, 1), Is.EqualTo(new[] { 0, 2 }), "in Classic the other side wins, partners together");
        }

        static ServerMsg.RoomUpdate Room(params string[] names) => new ServerMsg.RoomUpdate
        {
            RoomId = "r1", Code = "K7Q2P", Host = 0,
            Seats = names.Select((n, i) => new SeatView { Seat = i, Player = n == null ? null : new PlayerView { Player = i, PublicId = n, Name = n }, Ready = n != null }).ToList(),
        };

        [Test]
        public void AFourSeatRoomWithThreePresentStartsAsFreestyleAndEveryOtherStartPlaysTheRoomsMode()
        {
            Assert.That(OnlineLobby.StartMode(Room("a", "b", "c", null)), Is.EqualTo(Mode.Freestyle),
                "3 of 4 start only as Freestyle, and the server needs to be told (docs/api.md, Starting a game)");
            Assert.That(OnlineLobby.StartMode(Room("a", null, "c", "d")), Is.EqualTo(Mode.Freestyle), "whichever seat is empty");
            Assert.That(OnlineLobby.StartMode(Room("a", "b", "c", "d")), Is.Null, "a full room plays its own mode");
            Assert.That(OnlineLobby.StartMode(Room("a", "b", "c")), Is.Null, "a 3-seat room is Freestyle already");
            Assert.That(OnlineLobby.StartMode(Room("a", "b", null, null)), Is.Null, "2 of 4 cannot start; the server says why");
            Assert.That(OnlineLobby.StartMode(null), Is.Null, "no room seen yet sends no mode");

            var json = Wire.ToJson(new ClientMsg.RoomStart { RoomId = "r1", Mode = OnlineLobby.StartMode(Room("a", "b", "c", null)) });
            Assert.That((string)json["mode"], Is.EqualTo("freestyle"), "the start carries the mode on the wire");
            json = Wire.ToJson(new ClientMsg.RoomStart { RoomId = "r1", Mode = OnlineLobby.StartMode(Room("a", "b", "c", "d")) });
            Assert.That(json["mode"], Is.Null, "and leaves it out otherwise, as a server before modes expects");

            var seats = new List<(string, bool)> { ("a", true), ("b", false), ("c", false), (null, false) };
            Assert.That(OnlineScreens.StartsWithThree(seats), Is.True, "the room screen explains the same case the lobby starts as Freestyle");
            seats[3] = ("d", false);
            Assert.That(OnlineScreens.StartsWithThree(seats), Is.False, "and only that case");
        }

        [Test]
        public void TheStandingsPutTheWinnersFirstThenThePoints()
        {
            var s = new GameState(new GameConfig(Mode.Freestyle, 3));
            s.Scores[0] = 60;
            s.Scores[1] = 160;
            s.Scores[2] = 90;
            Assert.That(ResultScreen.Standings(s, new[] { 1 }, 3), Is.EqualTo(new[] { 1, 2, 0 }), "a 3-player result reads best first");
            Assert.That(ResultScreen.Places(s, new[] { 1 }, 3), Is.EqualTo(new[] { 3, 1, 2 }), "with each seat's place");

            // Seat 1 resigned while leading: it keeps its points but not the win.
            Assert.That(ResultScreen.Standings(s, new[] { 2 }, 3), Is.EqualTo(new[] { 2, 1, 0 }), "the winner leads even on fewer points");
            s.Scores[0] = 90;
            Assert.That(ResultScreen.Places(s, new[] { 1 }, 3), Is.EqualTo(new[] { 2, 1, 2 }), "seats level on points share a place");
        }

        [Test]
        public void ThreeAgainstTheComputerSeatTwoComputersAndPassAndPlaySeatsThreePeople()
        {
            var vsComputer = Screens.Seats(new Screens.SetupChoice { Mode = Mode.Freestyle, Players = 3, Level = 5 }, vsComputer: true);
            Assert.That(vsComputer.Select(s => s.Kind), Is.EqualTo(new[] { SeatKind.Local, SeatKind.Computer, SeatKind.Computer }),
                "against the computer the player has seat 0 and the computer plays the other two");
            var game = new LocalSession(new GameConfig(Mode.Freestyle, 3), vsComputer);
            Assert.That(game.Viewer, Is.EqualTo(0), "the camera stays with the one person playing");
            Assert.That(Enumerable.Range(0, 3).Select(game.State.SeatOf), Is.EqualTo(new[] { 0, 1, 2 }), "three sit bottom, right and top");

            var passAndPlay = Screens.Seats(new Screens.SetupChoice { Mode = Mode.Freestyle, Players = 3 }, vsComputer: false);
            Assert.That(passAndPlay.All(s => s.Kind == SeatKind.Local) && passAndPlay.Length == 3, Is.True, "pass and play seats three people");
            Assert.That(new LocalSession(new GameConfig(Mode.Freestyle, 3), passAndPlay).Viewer, Is.EqualTo(-1),
                "the camera turns to whoever is to move");
        }
    }
}
