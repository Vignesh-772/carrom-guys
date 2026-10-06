// What the player has equipped, in every mode (Cosmetics). What they protect:
// the server's word on a striker online wins; offline the phone's owner plays
// their own striker and nobody else does; the server's answer is kept on the
// phone for offline play, a slot it leaves out keeps what was there, and a new
// account starts from the classic set.
using Carrom.Game.Art;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Services;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class CosmeticsTests
    {
        string _striker, _board, _coins;

        [SetUp]
        public void Save()
        {
            (_striker, _board, _coins) = (Cosmetics.Striker, Cosmetics.Board, Cosmetics.Coins);
            Cosmetics.Reset();
        }

        [TearDown]
        public void Restore()
        {
            Cosmetics.Reset();
            Cosmetics.Adopt(new Equipped { Striker = _striker, Board = _board, Coins = _coins });
        }

        static SeatInfo Seat(SeatKind kind, string skin = null) => new SeatInfo { Name = "x", Kind = kind, StrikerSkin = skin };

        [Test]
        public void OnlineTheServersStrikerForEachPlayerWins()
        {
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Remote, "striker.frost"), 1, 0, "striker.ember"), Is.EqualTo("striker.frost"),
                "an opponent plays the striker the server says they equipped");
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Local, "striker.royal"), 0, 0, "striker.ember"), Is.EqualTo("striker.royal"),
                "and so does this player: the server is the record");
        }

        [Test]
        public void OfflineOnlyThePhonesOwnerPlaysTheirEquippedStriker()
        {
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Local), 0, 0, "striker.ember"), Is.EqualTo("striker.ember"),
                "against the computer the player strikes with what they equipped");
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Computer), 1, 0, "striker.ember"), Is.EqualTo(Skins.DefaultStriker),
                "the computer does not borrow it");
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Local), 0, -1, "striker.ember"), Is.EqualTo("striker.ember"),
                "in pass-and-play the first seat is the phone's owner");
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Local), 1, -1, "striker.ember"), Is.EqualTo(Skins.DefaultStriker),
                "the friends passed the phone play the classic striker");
            Assert.That(Cosmetics.StrikerFor(Seat(SeatKind.Local), 0, 0, null), Is.EqualTo(Skins.DefaultStriker), "nothing equipped: classic");
        }

        [Test]
        public void TheServersAnswerIsKeptOnThePhoneAndANewAccountStartsClassic()
        {
            Assert.That((Cosmetics.Striker, Cosmetics.Board, Cosmetics.Coins), Is.EqualTo((Skins.DefaultStriker, BoardThemes.Default, Skins.DefaultCoins)),
                "a phone that has heard nothing plays the classic set");
            int changes = 0;
            void Count() => changes++;
            Cosmetics.Changed += Count;
            try
            {
                Cosmetics.Adopt(new Equipped { Striker = "striker.ember", Board = "board.midnight", Coins = "coins.neon" });
                Cosmetics.Adopt(new Equipped { Striker = "striker.frost" });
                Assert.That((Cosmetics.Striker, Cosmetics.Board, Cosmetics.Coins), Is.EqualTo(("striker.frost", "board.midnight", "coins.neon")),
                    "a slot the answer leaves out keeps what the phone had");
                Cosmetics.Adopt(new Equipped { Striker = "striker.frost" });
                Assert.That(changes, Is.EqualTo(2), "an answer that changes nothing tells nobody");
                Assert.That(PlayerPrefs.GetString("cosmetics.board", ""), Is.EqualTo("board.midnight"), "kept for the next launch, offline included");
                Cosmetics.Reset();
                Assert.That(Cosmetics.Striker, Is.EqualTo(Skins.DefaultStriker), "another account starts from the classic set");
            }
            finally
            {
                Cosmetics.Changed -= Count;
            }
        }
    }
}
