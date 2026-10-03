// The free room-card top-up, counted down wherever the card count is shown.
// It shows only while the player holds no cards and the server's refill clock
// is running (the wallet's next_card_at): the server alone decides when cards
// arrive, and this only says when it said. At zero it asks for the wallet again.
using System;
using Carrom.Game.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class RoomCardClock
    {
        /// <summary>
        /// "+10 in 12m 05s" for a badge under the card count, or null when there is
        /// nothing to count down: cards in hand, no clock running, or no wallet yet.
        /// </summary>
        public static string Badge(Wallet wallet, RoomCardRules rules, DateTime now)
        {
            if (wallet == null || wallet.RoomCards > 0 || wallet.NextCardAt == null) return null;
            string what = NextCredit(rules) > 0 ? "+" + NextCredit(rules) : "Free";
            var left = wallet.NextCardAt.Value - now;
            return left.TotalSeconds <= 0 ? $"{what} now" : $"{what} in {CareerWidgets.Countdown(left)}";
        }

        /// <summary>
        /// A line for the friends card in the lobby when the player is out of cards: when
        /// the top-up arrives if the clock is running, else the rule itself. Null with cards in
        /// hand, or before any wallet is known.
        /// </summary>
        public static string OutOfCards(Wallet wallet, RoomCardRules rules, DateTime now)
        {
            if (wallet == null || wallet.RoomCards > 0) return null;
            if (wallet.NextCardAt == null) return "You're out of room cards. " + rules.RefillSentence();
            long n = NextCredit(rules);
            string what = n == 1 ? "A free card arrives" : n > 1 ? $"{n} free cards arrive" : "Free cards arrive";
            var left = wallet.NextCardAt.Value - now;
            return left.TotalSeconds <= 0 ? $"You're out of room cards. {what} any moment." : $"You're out of room cards. {what} in {CareerWidgets.Countdown(left)}.";
        }

        /// <summary>What the next tick credits a player holding none.</summary>
        static long NextCredit(RoomCardRules rules) => rules.OneTick ? rules.TopUpTo : Math.Min(rules.RefillStep, rules.TopUpTo);

        /// <summary>A small tag to hang under a card count, rewriting itself every second; hidden while there is nothing to count.</summary>
        public static VisualElement Tag(float fontSize = 22)
        {
            var tag = Ui.Row().NoPick().Bg(Ui.Hex("#2a1508", 0.94f)).Round(fontSize);
            tag.name = "room-card-clock";
            tag.style.paddingLeft = tag.style.paddingRight = 12;
            tag.style.paddingTop = tag.style.paddingBottom = 2;
            tag.style.borderTopWidth = tag.style.borderBottomWidth = tag.style.borderLeftWidth = tag.style.borderRightWidth = 2;
            tag.style.borderTopColor = tag.style.borderBottomColor = tag.style.borderLeftColor = tag.style.borderRightColor = Ui.Hex("#ffd257", 0.55f);
            var label = Ui.Body("", fontSize, Ui.Gold, semibold: true);
            label.style.whiteSpace = WhiteSpace.NoWrap;
            tag.Add(label);
            void Update()
            {
                var wallet = Economy.LastWallet;
                string text = Badge(wallet, AppConfig.Current.RoomCards, DateTime.UtcNow);
                tag.style.display = text == null ? DisplayStyle.None : DisplayStyle.Flex;
                if (text != null) label.text = text;
                if (wallet?.NextCardAt != null && wallet.RoomCards <= 0 && DateTime.UtcNow >= wallet.NextCardAt.Value)
                    Economy.Shared.RefreshWalletQuietly();
            }
            Update();
            tag.schedule.Execute(Update).Every(1000);
            return tag;
        }

        /// <summary>Hangs a <see cref="Tag"/> centred under a currency pill.</summary>
        public static void HangUnder(VisualElement pill, float pillHeight = 84)
        {
            var tag = Tag();
            tag.style.position = Position.Absolute;
            tag.style.top = pillHeight - 10;
            tag.style.left = new Length(50, LengthUnit.Percent);
            tag.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(0));
            pill.Add(tag);
        }
    }
}
