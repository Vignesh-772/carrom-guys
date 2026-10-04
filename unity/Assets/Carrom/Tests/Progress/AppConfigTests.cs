// The numbers the server serves (GET /app-config), and what the app says with
// them. The rules are the server's: Help, the store and the countdown may only
// repeat what it served, or its defaults when nothing has been served yet, so a
// rule changed in Remote Config never leaves the app describing the old one.
using System;
using Carrom.Game.Net;
using Carrom.Game.UI;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class AppConfigTests
    {
        static AppConfig Parse(string json) => AppConfig.From(JToken.Parse(json));

        static string RoomCardAnswer(AppConfig config) => Array.Find(HelpScreen.Faq(config), f => f.q == "How do I get room cards?").a;

        [Test]
        public void AConfigWithNoRoomCardsSectionReadsAsTheServersDefaults()
        {
            // What the old server serves today: no room_cards, and only some economy fields.
            var config = Parse("{\"config_version\":3,\"turn_seconds\":20,\"economy\":{\"win_coins\":50},\"flags\":{\"online\":true}}");
            var cards = config.RoomCards;
            Assert.That((cards.RefillWhenBelow, cards.RefillTo, cards.RefillStep, cards.RefillMinutes, cards.PriceCoins, cards.MaxPerPurchase, cards.Welcome),
                Is.EqualTo((1L, 10L, 10L, 30L, 100L, 50L, 10L)), "every room_cards field missing from the document reads as the contract's default");
            Assert.That(config.Economy.AdCoins, Is.EqualTo(50), "an economy field the server left out keeps its default");
            Assert.That(RoomCardAnswer(AppConfig.Defaults), Is.EqualTo(RoomCardAnswer(config)), "with nothing served, Help says what the defaults say");
            Assert.That(RoomCardAnswer(config),
                Is.EqualTo("Every new player gets 10 room cards. When you run out, you're topped up to 10 free cards after 30 minutes."),
                "the default rule: a top-up to 10, 30 minutes after the last card is spent");
        }

        [Test]
        public void HelpDescribesTheServedRefillRuleNotACompiledOne()
        {
            var config = Parse("{\"room_cards\":{\"refill_to\":6,\"refill_step\":6,\"refill_minutes\":45,\"welcome\":5}}");
            Assert.That(RoomCardAnswer(config), Is.EqualTo("Every new player gets 5 room cards. When you run out, you're topped up to 6 free cards after 45 minutes."),
                "Help repeats the numbers the server served");
            var old = Parse("{\"room_cards\":{\"refill_when_below\":4,\"refill_to\":4,\"refill_step\":1}}");
            Assert.That(old.RoomCards.RefillSentence(), Is.EqualTo("While you hold fewer than 4, a free card comes back every 30 minutes."),
                "below 4, to 4, step 1 is the old rule, and reads as it");
            var hourly = Parse("{\"room_cards\":{\"refill_minutes\":120,\"refill_to\":1,\"refill_step\":1}}");
            Assert.That(hourly.RoomCards.RefillSentence(), Is.EqualTo("When you run out, you get a free card after 2 hours."), "whole hours read as hours");
            var instant = Parse("{\"room_cards\":{\"refill_minutes\":0}}");
            Assert.That(instant.RoomCards.RefillSentence(), Is.EqualTo("When you run out, you're topped up to 10 free cards straight away."), "0 minutes means at once");
            var off = Parse("{\"room_cards\":{\"refill_to\":0}}");
            Assert.That(off.RoomCards.RefillSentence(), Is.EqualTo("Room cards don't refill on their own at the moment."), "a refill switched off is said to be off");
        }

        [Test]
        public void AFieldOfTheWrongShapeCostsOnlyThatField()
        {
            var config = Parse("{\"room_cards\":{\"refill_to\":\"ten\",\"refill_minutes\":60,\"price_coins\":null},\"turn_seconds\":\"x\",\"flags\":{\"rooms\":false,\"shop\":\"no\"}}");
            Assert.That(config.RoomCards.RefillTo, Is.EqualTo(10), "a string where a number belongs reads as the default");
            Assert.That(config.RoomCards.PriceCoins, Is.EqualTo(100), "a null reads as the default");
            Assert.That(config.RoomCards.RefillMinutes, Is.EqualTo(60), "the well-formed field beside it is still read");
            Assert.That(config.TurnSeconds, Is.EqualTo(20), "a bad turn_seconds keeps the default");
            Assert.That(config.Flag("rooms"), Is.False, "a served flag is read");
            Assert.That(config.Flag("shop"), Is.True, "a flag of the wrong type is unknown, and unknown flags are on");
            Assert.That(config.Flag("iap") || config.Flag("stake_tables"), Is.False, "iap and stake_tables default to off, as the server's compiled defaults do");
            Assert.That(AppConfig.From(null).RoomCards.TopUpTo, Is.EqualTo(10), "no document at all is the defaults");
        }

        [Test]
        public void TheTopUpIsWorkedOutNotCountedOneCardAtATime()
        {
            var huge = Parse("{\"room_cards\":{\"refill_when_below\":1000000000000,\"refill_to\":1000000000000,\"refill_step\":1}}");
            Assert.That(huge.RoomCards.TopUpTo, Is.EqualTo(1000000000000L), "a typo of a trillion must answer at once, not loop a trillion times");
            var capped = Parse("{\"room_cards\":{\"refill_when_below\":10,\"refill_to\":4,\"refill_step\":3}}");
            Assert.That(capped.RoomCards.TopUpTo, Is.EqualTo(4), "the refill never lifts a wallet past refill_to");
            var stops = Parse("{\"room_cards\":{\"refill_when_below\":1,\"refill_to\":10,\"refill_step\":2}}");
            Assert.That(stops.RoomCards.TopUpTo, Is.EqualTo(2), "the clock stops once the player holds refill_when_below, so one step of 2 is all");
        }

        [Test]
        public void TheRoomCardCountdownShowsOnlyWhenOutOfCardsWithTheClockRunning()
        {
            var rules = AppConfig.Defaults.RoomCards;
            var now = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
            var due = now.AddMinutes(12).AddSeconds(5);
            Assert.That(RoomCardClock.Badge(null, rules, now), Is.Null, "no wallet yet: nothing to count");
            Assert.That(RoomCardClock.Badge(new Wallet { RoomCards = 2, NextCardAt = due }, rules, now), Is.Null, "cards in hand: no countdown, whatever the clock says");
            Assert.That(RoomCardClock.Badge(new Wallet { RoomCards = 0 }, rules, now), Is.Null, "no next_card_at: the server is not refilling, so nothing is promised");
            Assert.That(RoomCardClock.Badge(new Wallet { RoomCards = 0, NextCardAt = due }, rules, now), Is.EqualTo("+10 in 12m 05s"), "out of cards with the clock running");
            Assert.That(RoomCardClock.Badge(new Wallet { RoomCards = 0, NextCardAt = now.AddSeconds(-1) }, rules, now), Is.EqualTo("+10 now"), "a clock that has run out");
            Assert.That(RoomCardClock.OutOfCards(new Wallet { RoomCards = 0, NextCardAt = due }, rules, now),
                Is.EqualTo("You're out of room cards. 10 free cards arrive in 12m 05s."), "the lobby's line says when");
            Assert.That(RoomCardClock.OutOfCards(new Wallet { RoomCards = 3 }, rules, now), Is.Null, "the lobby says nothing to a player with cards");
        }

        [Test]
        public void AWalletReadsNextCardAtAndLeavesItUnsetWhenAbsent()
        {
            var at = new DateTime(2026, 10, 3, 12, 30, 0, DateTimeKind.Utc);
            Assert.That(Wallet.From(JToken.Parse("{\"coins\":5,\"room_cards\":0,\"next_card_at\":\"2026-10-03T12:30:00Z\"}")).NextCardAt, Is.EqualTo(at), "/me and /wallet carry next_card_at while a refill runs");
            Assert.That(Wallet.From(JToken.Parse("{\"coins\":5,\"room_cards\":3}")).NextCardAt, Is.Null, "absent means no refill is running");
            Assert.That(Wallet.From(JToken.Parse("{\"coins\":5,\"room_cards\":0,\"next_card_at\":{}}")).NextCardAt, Is.Null, "a field of another shape reads as absent, never throws");
            var answer = ProgressAnswer.From(JToken.Parse("{\"grants\":[],\"wallet\":{\"coins\":1,\"room_cards\":0,\"next_card_at\":\"2026-10-03T12:30:00Z\"}}"));
            Assert.That(answer.Wallet.NextCardAt, Is.EqualTo(at), "progression answers' wallets carry it too");
        }

        [Test]
        public void TheSocketsWalletUpdateKeepsARunningRefillClockUntilCardsArrive()
        {
            var before = Economy.LastWallet;
            var due = new DateTime(2026, 10, 3, 12, 30, 0, DateTimeKind.Utc);
            try
            {
                Economy.Publish(new Wallet { Coins = 10, RoomCards = 0, NextCardAt = due });
                Economy.PublishCounts(15, 0);
                Assert.That(Economy.LastWallet.NextCardAt, Is.EqualTo(due), "wallet_update has no next_card_at: a clock the REST wallet reported keeps running while the player holds none");
                Assert.That(Economy.LastWallet.Coins, Is.EqualTo(15), "the socket's counts are taken");
                Economy.PublishCounts(15, 10);
                Assert.That(Economy.LastWallet.NextCardAt, Is.Null, "cards in hand: no clock");
            }
            finally
            {
                if (before != null) Economy.Publish(before);
            }
        }

        [Test]
        public void TheBuildNumberIsTheApksVersionCodeAndFallsBackToTheConstant()
        {
            Assert.That(ServerConfig.BuildFromVersionCode(3), Is.EqualTo(3), "Play's version code is the build the server gates");
            Assert.That(ServerConfig.BuildFromVersionCode((1L << 32) | 7), Is.EqualTo(7), "getLongVersionCode's high half is versionCodeMajor; the low half is the versionCode");
            Assert.That(ServerConfig.BuildFromVersionCode(0), Is.EqualTo(ServerConfig.BuildNumber), "no version code: the constant");
            Assert.That(ServerConfig.BuildFromVersionCode(-4), Is.EqualTo(ServerConfig.BuildNumber), "a negative one is nonsense: the constant");
            Assert.That(ServerConfig.BuildFromVersionCode(0x80000000L), Is.EqualTo(ServerConfig.BuildNumber), "past int range cannot be a versionCode: the constant");
            Assert.That(ServerConfig.Build, Is.EqualTo(ServerConfig.BuildNumber), "the editor has no package to read, and says the constant");
        }
    }
}
