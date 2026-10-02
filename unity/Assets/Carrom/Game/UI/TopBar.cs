// The lobby's top bar: the player's face and level star, name, rank and XP
// bar on the left; coins and room cards (each with a "+" into the shop), the
// rewards gift and settings on the right. It reads the progression service
// and the last known wallet, and counts numbers up when they change.
using System;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class TopBar
    {
        public const float Height = 168;

        public static VisualElement Build(Action settings = null)
        {
            var app = App.Instance;
            var bar = Ui.Row();
            bar.style.height = Height;
            bar.style.flexShrink = 0;
            bar.style.paddingLeft = 20;
            bar.style.paddingRight = 16;
            bar.pickingMode = PickingMode.Ignore;

            // Dark fade so the bar reads over any backdrop.
            var fade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_down"));
            fade.style.position = Position.Absolute;
            fade.style.left = fade.style.right = 0;
            fade.style.top = -200;
            fade.style.height = Height + 260;
            bar.Add(fade);

            var progress = Progress.Service;
            var level = progress?.Level;

            // Face with the level star tucked under it.
            var face = new VisualElement();
            face.Size(116, 116);
            face.Add(Widgets.Portrait(Portraits.Player, 116, "gold"));
            var badge = Widgets.LevelBadge(level?.Level ?? 1, 68);
            badge.style.position = Position.Absolute;
            badge.style.right = -24;
            badge.style.bottom = -16;
            face.Add(badge);
            face.RegisterCallback<ClickEvent>(_ => app?.Open(App.OpenProfile, "Your profile"));
            Tween.Pressable(face);
            bar.Add(face);

            var who = Ui.Column();
            who.style.marginLeft = 30;
            who.style.flexGrow = 1;
            who.style.flexShrink = 1;
            who.style.minWidth = 150;
            who.pickingMode = PickingMode.Ignore;
            var name = Ui.Body(Settings.PlayerName, 36, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            who.Add(name);
            var rank = Ui.Body(level != null ? level.Rank : "", 26, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft);
            rank.style.marginTop = -2;
            who.Add(rank);
            var xpBar = Widgets.Bar(level?.Fraction ?? 0, "blue", 30, out var fill);
            xpBar.style.marginTop = 6;
            xpBar.style.maxWidth = 220;
            var xpText = Ui.Body(level != null ? $"{level.XpIntoLevel:N0} / {level.XpForNext:N0}" : "", 20, Color.white, semibold: true);
            xpText.style.position = Position.Absolute;
            xpText.style.left = xpText.style.right = 0;
            xpText.style.top = 1;
            xpText.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
            xpBar.Add(xpText);
            who.Add(xpBar);
            if (level == null)
            {
                rank.style.display = DisplayStyle.None;
                xpBar.style.display = DisplayStyle.None;
            }
            bar.Add(who);

            void Shop() => app?.Open(App.OpenShop, "The shop");
            var coins = Widgets.CurrencyPill("coin", WalletView.Coins, Shop, out var coinLabel, 210);
            coins.style.marginLeft = 34;
            bar.Add(coins);
            var cards = Widgets.CurrencyPill("card", WalletView.RoomCards, Shop, out var cardLabel, 128);
            cards.style.marginLeft = 50;
            bar.Add(cards);

            var gift = Ui.IconButton("redeem", () => app?.Open(App.OpenRewards, "Rewards"), "wood", 78);
            gift.style.marginLeft = 22;
            if (progress != null && (progress.Daily.ClaimableNow || progress.Chest.Banked > 0)) gift.Add(Dot());
            bar.Add(gift);
            if (settings != null)
            {
                var gear = Ui.IconButton("settings", settings, "wood", 78);
                gear.style.marginLeft = 8;
                bar.Add(gear);
            }

            long shownCoins = WalletView.Coins, shownCards = WalletView.RoomCards;
            void RefreshWallet()
            {
                long c = WalletView.Coins, r = WalletView.RoomCards;
                if (c != shownCoins && c >= 0 && shownCoins >= 0) Tween.Count(coinLabel, shownCoins, c);
                else coinLabel.text = c < 0 ? "–" : c.ToString("N0");
                if (r != shownCards && r >= 0 && shownCards >= 0) Tween.Count(cardLabel, shownCards, r);
                else cardLabel.text = r < 0 ? "–" : r.ToString("N0");
                shownCoins = c;
                shownCards = r;
            }
            WalletView.Bind(bar, RefreshWallet);

            if (progress != null)
            {
                Action changed = () =>
                {
                    var l = progress.Level;
                    rank.text = l.Rank;
                    xpText.text = $"{l.XpIntoLevel:N0} / {l.XpForNext:N0}";
                    Widgets.SetBar(fill, l.Fraction);
                    var number = badge.Q<Label>("level-number");
                    if (number != null && number.text != l.Level.ToString())
                    {
                        number.text = l.Level.ToString();
                        Tween.Scale(badge, 1.35f, 1f, 420, Ease.OutBack);
                    }
                    RefreshWallet();
                };
                bar.RegisterCallback<AttachToPanelEvent>(_ => progress.Changed += changed);
                bar.RegisterCallback<DetachFromPanelEvent>(_ => progress.Changed -= changed);
            }
            return bar;
        }

        /// <summary>A small red "something to claim" dot for an icon button.</summary>
        public static VisualElement Dot()
        {
            var dot = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#ff3b30")).Round(14);
            dot.Size(28, 28);
            dot.style.position = Position.Absolute;
            dot.style.top = -2;
            dot.style.right = -2;
            dot.style.borderTopWidth = dot.style.borderBottomWidth = dot.style.borderLeftWidth = dot.style.borderRightWidth = 4;
            dot.style.borderTopColor = dot.style.borderBottomColor = dot.style.borderLeftColor = dot.style.borderRightColor = Ui.Hex("#3a1a08");
            Tween.Pulse(dot, 0.15f, 900);
            return dot;
        }
    }
}
