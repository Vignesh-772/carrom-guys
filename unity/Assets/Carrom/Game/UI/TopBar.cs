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
            bar.AddToClassList(UiRoot.ChromeClass);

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
            who.style.minWidth = 130;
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
            var coins = Widgets.CurrencyPill("coin", WalletView.Coins, Shop, out var coinLabel, 256);
            coins.name = Fx.CoinTarget;
            coins.style.marginLeft = 24;
            bar.Add(coins);
            var cards = Widgets.CurrencyPill("card", WalletView.RoomCards, Shop, out var cardLabel, 150);
            cards.style.marginLeft = 40;
            // Out of cards: when the free top-up arrives.
            RoomCardClock.HangUnder(cards);
            bar.Add(cards);

            // Rewards has no tab of its own: its gift says how many things are waiting.
            var gift = Ui.IconButton("redeem", () => app?.Open(App.OpenRewards, "Rewards"), "primary", 84);
            gift.style.marginLeft = 12;
            int waiting = Waiting(progress);
            if (waiting > 0) gift.Add(Count(waiting));
            bar.Add(gift);
            bar.Add(Bell(app));
            if (settings != null)
            {
                var gear = Ui.IconButton("settings", settings, "wood", 84);
                gear.style.marginLeft = 12;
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

        public const string BellName = "inbox-bell";

        /// <summary>
        /// The inbox bell, with the unread count from the last ask. Showing home asks again
        /// when a minute has passed, and so does every minute home stays up.
        /// </summary>
        static VisualElement Bell(App app)
        {
            var bell = Ui.IconButton("notifications", () => { if (app != null) InboxScreen.Show(app); }, "wood", 84);
            bell.name = BellName;
            bell.style.marginLeft = 12;
            VisualElement count = null;
            void Show(int unread)
            {
                count?.RemoveFromHierarchy();
                count = unread > 0 ? Count(unread) : null;
                if (count != null) bell.Add(count);
            }
            Show(Net.SocialApi.LastUnread);
            Action<int> changed = Show;
            bell.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                Net.SocialApi.UnreadChanged += changed;
                Show(Net.SocialApi.LastUnread);
                InboxScreen.PollIfDue();
            });
            bell.RegisterCallback<DetachFromPanelEvent>(_ => Net.SocialApi.UnreadChanged -= changed);
            bell.schedule.Execute(InboxScreen.PollIfDue).Every((long)(Net.SocialApi.PollSeconds * 1000)).StartingIn((long)(Net.SocialApi.PollSeconds * 1000));
            return bell;
        }

        /// <summary>Things on the Rewards screen ready to collect: today's reward, banked chests, finished missions.</summary>
        public static int Waiting(IProgression progress)
        {
            if (progress == null) return 0;
            int n = (progress.Daily.ClaimableNow ? 1 : 0) + Math.Max(0, progress.Chest.Banked);
            foreach (var m in progress.Missions) if (m.Complete && !m.Claimed) n++;
            return n;
        }

        /// <summary>A red count badge for an icon button.</summary>
        public static VisualElement Count(int n)
        {
            var badge = Ui.Row().NoPick().Bg(Ui.Hex("#ff3b30")).Round(22);
            badge.style.position = Position.Absolute;
            badge.style.top = -10;
            badge.style.right = -10;
            badge.style.minWidth = 44;
            badge.style.height = 44;
            badge.style.justifyContent = Justify.Center;
            badge.style.paddingLeft = badge.style.paddingRight = 8;
            badge.style.borderTopWidth = badge.style.borderBottomWidth = badge.style.borderLeftWidth = badge.style.borderRightWidth = 4;
            badge.style.borderTopColor = badge.style.borderBottomColor = badge.style.borderLeftColor = badge.style.borderRightColor = Ui.Hex("#3a1a08");
            var t = Ui.Title(n > 9 ? "9+" : n.ToString(), 28, Color.white, shadow: new Color(0, 0, 0, 0));
            t.style.marginTop = -2;
            badge.Add(t);
            Tween.Pulse(badge, 0.1f, 900);
            return badge;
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
