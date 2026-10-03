// Celebrations, one at a time. Every grant the progression service raises
// (IProgression.Granted) and every grant a claim hands back comes here; the
// same grant from both arrives once. They wait while a match is on (the
// result screen counts those up itself) or a story beat is showing, then
// play in order: "Level up!" with its star and rewards, "Badge earned" with
// the medal, and the reward popup for everything else.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Popups
    {
        sealed class Entry
        {
            public Grant Grant;
            public Action Closed;
            public double At;
            public bool Done;
            public VisualElement Box;
        }

        static readonly List<Entry> Waiting = new List<Entry>();
        static readonly List<Entry> Recent = new List<Entry>();
        static Entry _current;
        static IProgression _watched;
        static bool _retryScheduled;

        /// <summary>A popup from the queue is on screen.</summary>
        public static bool Showing => _current != null;

        /// <summary>Follow the progression service's grants (screens call this; harmless to repeat).</summary>
        public static void Watch()
        {
            var p = Progress.Service;
            if (p == _watched) return;
            if (_watched != null) _watched.Granted -= OnGranted;
            _watched = p;
            if (p != null) p.Granted += OnGranted;
        }

        static void OnGranted(Grant g)
        {
            // A match's and a stage's own grants count up on the result screen instead.
            if (g == null || g.Source == "match" || g.Source == "stage") return;
            Celebrate(g);
        }

        static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>Queue a celebration; <paramref name="closed"/> runs when it is dismissed.</summary>
        public static void Celebrate(Grant g, Action closed = null)
        {
            if (g == null || g.Reward == null) return;
            // The same grant from Granted and from a claim's callback arrives within moments;
            // anything later, or after the first was dismissed, is a grant of its own.
            Recent.RemoveAll(e => e.Done || Now - e.At > 1.5);
            var same = Recent.FirstOrDefault(e => Same(e.Grant, g));
            if (same != null)
            {
                if (closed != null) same.Closed += closed;
                return;
            }
            var entry = new Entry { Grant = g, Closed = closed, At = Now };
            Recent.Add(entry);
            Waiting.Add(entry);
            Pump();
        }

        static bool Same(Grant a, Grant b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a.Source != b.Source || a.Title != b.Title) return false;
            var x = a.Reward;
            var y = b.Reward;
            return x.Coins == y.Coins && x.RoomCards == y.RoomCards && x.Xp == y.Xp && x.Items.SequenceEqual(y.Items);
        }

        static bool Ready()
        {
            var app = App.Instance;
            return app != null && app.Ui != null && app.OnHome && !Story.Showing;
        }

        static void Pump()
        {
            // A popup that went with its panel (a scene load) no longer holds the queue.
            if (_current != null && _current.Box != null && _current.Box.panel == null) _current = null;
            if (_current != null || Waiting.Count == 0) return;
            if (!Ready())
            {
                Retry();
                return;
            }
            // Level-ups first, then badges, then the rest, each in arrival order.
            var next = Waiting.FirstOrDefault(e => e.Grant.Source == "level_up")
                       ?? Waiting.FirstOrDefault(e => e.Grant.Source == "badge")
                       ?? Waiting[0];
            Waiting.Remove(next);
            _current = next;
            var ui = App.Instance.Ui;
            Action done = () => Finish(next);
            VisualElement box;
            switch (next.Grant.Source)
            {
                case "level_up":
                    box = LevelUp(ui, next.Grant, done);
                    break;
                case "badge":
                    box = BadgeEarned(ui, next.Grant, done);
                    break;
                default:
                    box = RewardPopup.Show(ui, next.Grant, done);
                    break;
            }
            next.Box = box;
            // A screen change can clear the popup without Collect: move on all the same.
            box?.RegisterCallback<DetachFromPanelEvent>(_ => done());
            if (box == null) done();
        }

        static void Finish(Entry e)
        {
            if (e == null || _current != e) return;
            _current = null;
            e.Done = true;
            var closed = e.Closed;
            e.Closed = null;
            closed?.Invoke();
            Pump();
        }

        static void Retry()
        {
            var app = App.Instance;
            if (_retryScheduled || app == null || app.Ui == null || app.Ui.Overlay == null) return;
            _retryScheduled = true;
            app.Ui.Overlay.schedule.Execute(() =>
            {
                _retryScheduled = false;
                Pump();
            }).StartingIn(400);
        }

        // ---- the popups --------------------------------------------------------------------

        static VisualElement Burst(VisualElement art, Color rays, float height = 400)
        {
            var light = Ui.Column().NoPick();
            light.style.alignItems = Align.Center;
            light.style.justifyContent = Justify.Center;
            light.style.height = height;
            light.style.width = 940;
            var r = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), rays);
            r.Size(860, 860);
            r.style.position = Position.Absolute;
            r.style.left = 40;
            r.style.top = height / 2 - 430;
            light.Add(r);
            Tween.Spin(r, 14);
            var glow = Widgets.Glow(520, new Color(rays.r, rays.g, rays.b, 0.7f));
            glow.style.position = Position.Absolute;
            glow.style.left = 210;
            glow.style.top = height / 2 - 260;
            light.Add(glow);
            light.Add(art);
            return light;
        }

        /// <summary>"Level up!": the star bursting with the new number, the rank, the rewards, any unlock.</summary>
        public static VisualElement LevelUp(UiRoot ui, Grant g, Action collected)
        {
            int level = 0;
            var digits = new string((g.Title ?? "").Where(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out level) || level <= 0) level = Progress.Service?.Level.Level ?? 1;

            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 940;
            box.style.alignItems = Align.Center;
            var star = Widgets.LevelBadge(level, 330);
            star.style.marginBottom = 60;
            box.Add(Burst(star, Ui.Hex("#ffcf5a", 0.6f), 430));

            var panel = new Kit.Surface("panel");
            panel.style.width = 860;
            panel.style.marginTop = -30;
            panel.style.paddingTop = 112;
            panel.style.paddingBottom = 50;
            panel.style.paddingLeft = panel.style.paddingRight = 50;
            var ribbon = Widgets.Ribbon("LEVEL UP!", "gold", 840, 66);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -74;
            ribbon.style.left = 10;
            panel.hierarchy.Add(ribbon);

            string rank = Progress.Service?.Level.Rank;
            var headline = Ui.Title($"You reached level {level}", 50, Ui.Ink);
            panel.Add(headline);
            if (!string.IsNullOrEmpty(rank))
            {
                var r = Ui.Row().NoPick();
                r.style.justifyContent = Justify.Center;
                r.Add(CareerWidgets.Caps("Rank", 28, Ui.Dim));
                var rn = Ui.Title(rank, 40, Ui.Gold);
                rn.style.marginLeft = 10;
                r.Add(rn);
                panel.Add(r);
            }
            panel.Add(CareerWidgets.Divider(24));
            panel.Add(RewardPopup.Rows(new Reward { Coins = g.Reward.Coins, RoomCards = g.Reward.RoomCards, Xp = g.Reward.Xp }, 520));
            foreach (var item in g.Reward.Items) panel.Add(Unlock(item));

            Action close = null;
            VisualElement okRef = null;
            var ok = Ui.KitButton("AWESOME!", () =>
            {
                if (g.Reward.Coins > 0) Fx.FlyCoins(ui, okRef.worldBound.center);
                close?.Invoke();
                collected?.Invoke();
            }, Ui.Look.Claim, "check", 150, 54);
            okRef = ok;
            ok.style.marginTop = 38;
            panel.Add(ok);
            box.Add(panel);
            close = ui.Push(box);

            Fx.Confetti(box.parent, 70, 0.2f, 120);
            Fx.Sparkles(star, new Vector2(165, 165), 210, 7);
            Tween.Burst(star, 80, 520);
            Tween.Rotate(star, -30, 0, 520, Ease.OutBack, 80);
            Tween.PopIn(panel, 220);
            Tween.Scale(ribbon, 0.3f, 1f, 420, Ease.OutBack, 320);
            ok.style.opacity = 0;
            Tween.Fade(ok, 0, 1, 220, Ease.OutQuad, 900);
            return box;
        }

        static VisualElement Unlock(string item)
        {
            var row = new Kit.Surface("card_cream");
            row.style.marginTop = 22;
            row.style.paddingTop = 18;
            row.style.paddingBottom = 28;
            row.style.paddingLeft = row.style.paddingRight = 28;
            row.Content.style.flexDirection = FlexDirection.Row;
            row.Content.style.alignItems = Align.Center;
            row.Add(Items.Art(item, 120));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 20;
            text.Add(CareerWidgets.Caps("Unlocked", 28, Ui.BrownMuted));
            text.Add(Ui.Title(Items.Name(item), 44, Ui.Brown, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.6f)));
            row.Add(text);
            Tween.Burst(row, 900, 360);
            return row;
        }

        /// <summary>"Badge earned": the medal bursting in over rays, its name and what it took.</summary>
        public static VisualElement BadgeEarned(UiRoot ui, Grant g, Action collected)
        {
            var badge = BadgeArt.ForGrant(g) ?? new Badge { Id = "", Name = g.Title, Group = "career", Earned = true };
            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 940;
            box.style.alignItems = Align.Center;
            var medal = BadgeArt.Medal(badge, 300, true);
            medal.style.marginBottom = 110;
            box.Add(Burst(medal, Ui.Hex("#9fd8ff", 0.55f), 470));

            var panel = new Kit.Surface("panel");
            panel.style.width = 860;
            panel.style.marginTop = -40;
            panel.style.paddingTop = 112;
            panel.style.paddingBottom = 50;
            panel.style.paddingLeft = panel.style.paddingRight = 50;
            var ribbon = Widgets.Ribbon("BADGE EARNED", "blue", 840, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -74;
            ribbon.style.left = 10;
            panel.hierarchy.Add(ribbon);
            panel.Add(Ui.Title(badge.Name ?? "", 64, Ui.Gold));
            if (!string.IsNullOrEmpty(badge.Text))
            {
                var t = Ui.Body(badge.Text, 34, Ui.Ink);
                t.style.marginTop = 4;
                panel.Add(t);
            }
            var group = CareerWidgets.Caps((badge.Group ?? "") + " badge", 28, Ui.Dim, TextAnchor.MiddleCenter);
            group.style.marginTop = 14;
            panel.Add(group);
            var extra = new Reward { Coins = g.Reward.Coins, RoomCards = g.Reward.RoomCards, Xp = g.Reward.Xp };
            extra.Items.AddRange(g.Reward.Items.Where(i => !i.StartsWith("badge.")));
            if (!extra.IsEmpty)
            {
                panel.Add(CareerWidgets.Divider(24));
                panel.Add(RewardPopup.Rows(extra, 600));
            }
            Action close = null;
            // Acknowledging a reward is green everywhere; orange is kept for play and progress.
            VisualElement okRef = null;
            var ok = Ui.KitButton("NICE!", () =>
            {
                if (g.Reward.Coins > 0) Fx.FlyCoins(ui, okRef.worldBound.center);
                close?.Invoke();
                collected?.Invoke();
            }, Ui.Look.Claim, "check", 150, 54);
            okRef = ok;
            ok.style.marginTop = 38;
            panel.Add(ok);
            box.Add(panel);
            close = ui.Push(box);

            Fx.Confetti(box.parent, 50, 0.2f, 120, seed: 5);
            Fx.Sparkles(medal, new Vector2(150, 150), 190, 6);
            Tween.Burst(medal, 80, 560);
            Tween.Rotate(medal, 25, 0, 640, Ease.OutBack, 80);
            Tween.PopIn(panel, 240);
            Tween.Scale(ribbon, 0.3f, 1f, 420, Ease.OutBack, 340);
            ok.style.opacity = 0;
            Tween.Fade(ok, 0, 1, 220, Ease.OutQuad, 900);
            return box;
        }
    }
}
