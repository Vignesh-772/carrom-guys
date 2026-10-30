// A friendly room's match is just friendly (owner, 21 October 2026): it earns
// and counts nothing, on the server and on this phone. The result must say so
// rather than show an empty REWARDS box, nothing on the phone may credit a
// room game, and a game_over that carries nothing must leave the player's
// standing exactly as it was.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.UI;
using Carrom.Game.UI.Dev;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class FriendlyRoomTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

        static OnlineSession Found(string roomCode, MatchKind? kind) =>
            OnlineSession.FromMatchFound(new MatchSocket(() => Task.FromResult("ws://127.0.0.1:9/ws"), null), new ServerMsg.MatchFound
            {
                MatchId = "m1", You = 0, State = new GameState(new GameConfig(Mode.Freestyle, 2)), TurnSeconds = 20,
                RoomCode = roomCode, Kind = kind, Rules = Params.RulesVersion,
                Players = new List<PlayerView>
                {
                    new PlayerView { Player = 0, PublicId = "a", Name = "Ann" },
                    new PlayerView { Player = 1, PublicId = "b", Name = "Bob" },
                },
            });

        static GameOverInfo EndWithNothing(OnlineSession session)
        {
            GameOverInfo ended = null;
            session.Ended += i => ended = i;
            session.Handle(new ServerMsg.GameOver { MatchId = "m1", Winners = new List<int> { 0 }, Reason = EndReason.Finished });
            session.Dispose();
            return ended;
        }

        [Test]
        public void ARoomMatchEndsAsAFriendlyAndAQuickMatchDoesNot()
        {
            Assert.That(EndWithNothing(Found("K7Q2P", MatchKind.Friendly)).Friendly, Is.True,
                "a room's result must say friendly, so it shows no rewards");
            Assert.That(EndWithNothing(Found("K7Q2P", null)).Friendly, Is.True,
                "a server from before match kinds sends only the room code, and a room's match is a friendly");
            var resumed = EndWithNothing(Found(null, MatchKind.Friendly));
            Assert.That(resumed.Friendly, Is.True, "the kind decides even without a room code (a resumed room match has none)");
            Assert.That(resumed.ContinueLabel, Is.EqualTo("Back to room"), "and the result leads back to the room it came from");
            Assert.That(EndWithNothing(Found(null, MatchKind.Quick)).Friendly, Is.False, "a quick match pays and shows what it paid");
            Assert.That(EndWithNothing(Found(null, null)).Friendly, Is.False, "no room and no kind is an older server's quick match");
            Assert.That(EndWithNothing(Found(null, MatchKind.Tournament)).Friendly, Is.False,
                "a tournament match settles like a friendly but is not one, and must not be called one");
        }

        [Test]
        public void AFriendlyGameOverWithNoGrantsLeavesXpLevelAndRatingAlone()
        {
            using var dir = new TempDir();
            var server = new FakeServer();
            var p = new ProgressionService(GameData.FromResources(), server.Api, dir.Path, () => Now);
            try
            {
                p.Refresh();
                long xp = p.View.XpTotal;
                int level = p.Level.Level, rating = p.View.Rating;
                var raised = new List<Grant>();
                p.Granted += raised.Add;
                p.OnGameOver(new ServerMsg.GameOver { MatchId = "m1", Winners = new List<int> { 0 }, Reason = EndReason.Finished });
                Assert.That(raised, Is.Empty, "a friendly's game_over carries no grants, and none may be made up for it");
                Assert.That(p.View.XpTotal, Is.EqualTo(xp), "a friendly earns no XP");
                Assert.That(p.Level.Level, Is.EqualTo(level), "nor a level");
                Assert.That(p.View.Rating, Is.EqualTo(rating), "and a room is never rated");
                Assert.That(p.Pending, Is.Empty, "nothing about an online game is queued for the server");
            }
            finally
            {
                p.Dispose();
            }
        }

        [Test]
        public void OnlineGamesAreNeverReportedFromThePhone()
        {
            var room = Found("K7Q2P", MatchKind.Friendly);
            try
            {
                Assert.That(App.ReportedFromThePhone(room), Is.False,
                    "the server settles every online game; a room's earns nothing, so the phone must never report one to /games/report");
            }
            finally
            {
                room.Dispose();
            }
            var computer = new LocalSession(new GameConfig(Mode.Freestyle, 2), new[]
            {
                new SeatInfo { Name = "You", Kind = SeatKind.Local },
                new SeatInfo { Name = "Chotu", Kind = SeatKind.Computer, Level = 3 },
            });
            Assert.That(App.ReportedFromThePhone(computer), Is.True, "a game against the computer is the phone's to report");
        }

        [Test]
        public void TheDevProgressionCreditsOnlyWhatTheServerWould()
        {
            var fake = new FakeProgression();
            long before = fake.Stats.Games;
            var raised = new List<Grant>();
            fake.Granted += raised.Add;
            fake.ReportGame(new GameReport { Kind = "online", Won = true, PiecesPocketed = 9, QueensCovered = 1 });
            fake.ReportGame(new GameReport { Kind = "pass_and_play", Won = true, PiecesPocketed = 9 });
            Assert.That(raised, Is.Empty, "the dev stand-in must not pay XP for a room game (or pass and play) that the server never pays");
            Assert.That(fake.Stats.Games, Is.EqualTo(before), "nor count it as a game played");
            fake.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 2 });
            Assert.That(raised.Select(g => g.Source), Does.Contain("match"), "a computer game is still credited");
        }

        [Test]
        public void HelpSaysRoomGamesEarnNothing()
        {
            var answer = HelpScreen.Faq(AppConfig.Defaults).FirstOrDefault(f => f.q == "Do room games earn XP?").a;
            Assert.That(answer, Is.EqualTo(HelpScreen.FriendlyRoomsAnswer), "Help answers whether rooms pay");
            Assert.That(answer, Does.StartWith("No."), "and the answer is no");
        }
    }
}
