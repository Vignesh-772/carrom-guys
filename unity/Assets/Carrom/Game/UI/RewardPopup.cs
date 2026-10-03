// "You got something": a ribbon, a burst of light, the rewards counting up,
// and Collect. Used for daily claims, chests and anything else the
// progression service grants outside a match.
using System;
using Carrom.Game.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class RewardPopup
    {
        /// <summary>Show the popup; returns its box (Popups watches it leave the screen).</summary>
        public static VisualElement Show(UiRoot ui, Grant grant, Action collected = null)
        {
            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 940;
            box.style.alignItems = Align.Center;

            var light = Ui.Column().NoPick();
            light.style.alignItems = Align.Center;
            light.style.justifyContent = Justify.Center;
            light.style.height = 380;
            light.style.width = 940;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", 0.55f));
            rays.Size(720, 720);
            rays.style.position = Position.Absolute;
            rays.style.left = 110;
            rays.style.top = -208;
            light.Add(rays);
            Tween.Spin(rays, 14);
            var chest = Kit.ImageWidth(Art(grant), 260);
            chest.style.marginBottom = 74; // clear of the ribbon that overlaps the panel's top
            light.Add(chest);
            box.Add(light);

            var panel = new Kit.Surface("panel");
            panel.style.width = 860;
            panel.style.paddingTop = 110;
            panel.style.paddingBottom = 48;
            panel.style.paddingLeft = panel.style.paddingRight = 48;
            panel.style.marginTop = -20;
            var ribbon = Widgets.Ribbon(grant.Title ?? "Reward", "gold", 820, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -70;
            ribbon.style.left = 20;
            panel.hierarchy.Add(ribbon);

            var rows = Rows(grant.Reward, 380);
            panel.Add(rows);
            Action close = null;
            VisualElement collectRef = null;
            var collect = Ui.KitButton("COLLECT", () =>
            {
                // The coins go where they belong: they fly to the counter as the popup leaves.
                if (grant.Reward.Coins > 0) Fx.FlyCoins(ui, collectRef.worldBound.center);
                close?.Invoke();
                collected?.Invoke();
            }, Ui.Look.Claim, "check", 150, 56);
            collectRef = collect;
            collect.style.marginTop = 40;
            panel.Add(collect);
            box.Add(panel);
            close = ui.Push(box);

            Fx.Confetti(box.parent, 50, 0.18f, 100, seed: 9);
            Fx.Sparkles(light, new Vector2(470, 160), 200, 6);
            Tween.Burst(chest, 60, 420);
            Tween.PopIn(panel, 160);
            Tween.Scale(ribbon, 0.4f, 1f, 360, Ease.OutBack, 260);
            return box;
        }

        static string Art(Grant g) => g.Source switch
        {
            "level_up" => "level_star",
            "stage" => "star_on",
            "checkpoint" => "chest_open",
            "mission" => "trophy_gold",
            _ => g.Reward.RoomCards > 0 && g.Reward.Coins == 0 ? "icon_card" : "chest_open",
        };

        /// <summary>One line per reward kind, each counting up from zero after a delay.</summary>
        public static VisualElement Rows(Reward reward, int delayMs)
        {
            var list = Ui.Column();
            list.style.alignItems = Align.Center;
            int i = 0;
            void Line(string sprite, long amount, string suffix)
            {
                if (amount <= 0) return;
                var row = Ui.Row();
                row.style.marginTop = row.style.marginBottom = 6;
                row.Add(Kit.ImageWidth(sprite, 84));
                var n = Ui.Title("+0", 64, Ui.Ink, TextAnchor.MiddleLeft);
                n.style.marginLeft = 20;
                row.Add(n);
                var s = Ui.Body(suffix, 34, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
                s.style.marginLeft = 12;
                s.style.marginTop = 10;
                row.Add(s);
                list.Add(row);
                Tween.Count(n, 0, amount, v => "+" + v.ToString("N0"), Tween.CountMs, delayMs + i * 160);
                row.style.opacity = 0;
                Tween.Fade(row, 0, 1, 160, Ease.OutQuad, delayMs + i * 160);
                i++;
            }
            Line("icon_coin", reward.Coins, "coins");
            Line("icon_card", reward.RoomCards, reward.RoomCards == 1 ? "room card" : "room cards");
            Line("icon_xp", reward.Xp, "XP");
            foreach (var item in reward.Items)
            {
                if (item.StartsWith("badge.")) continue;
                var row = Ui.Row();
                row.style.marginTop = 10;
                row.Add(Items.Art(item, 96));
                var name = Ui.Title(Items.Name(item), 44, Ui.Ink, TextAnchor.MiddleLeft);
                name.style.marginLeft = 16;
                row.Add(name);
                list.Add(row);
                row.style.opacity = 0;
                Tween.Fade(row, 0, 1, 160, Ease.OutQuad, delayMs + i * 160);
                i++;
            }
            return list;
        }
    }
}
