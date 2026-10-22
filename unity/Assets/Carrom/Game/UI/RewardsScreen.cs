// The rewards hub: the seven-day calendar (claimed days ticked, today's
// lit and pulsing, the rest waiting; it only moves on when claimed and never
// resets), the free chest with what it holds, how many are banked and a live
// countdown to the next, and the day's missions with progress bars and
// Claim. Every amount is what the progression service says.
using System;
using Carrom.Game.Progression;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class RewardsScreen
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenRewards = Show;
        }

        public static void Show(App app)
        {
            DevServices.Ensure();
            Popups.Watch();
            Progress.Service?.Refresh();
            Build(app, -1);
        }

        static bool _building;
        static VisualElement _shown;

        static void Build(App app, float keepOffset)
        {
            if (_building) return;
            _building = true;
            try
            {
                Draw(app, keepOffset);
            }
            finally
            {
                _building = false;
            }
        }

        static void Draw(App app, float keepOffset)
        {
            var progress = Progress.Service;
            var view = Page.Build("REWARDS", app.GoHome);
            var body = view.Body;
            if (progress == null)
            {
                body.Add(Ui.Body("Rewards need the progression service.", 32, Ui.Muted));
                app.Ui.Show(view.Screen, "rewards");
                return;
            }
            body.Add(Calendar(app, progress));
            body.Add(Page.Section("FREE CHEST", "redeem"));
            body.Add(ChestCard(app, progress));
            body.Add(Page.Section("DAILY MISSIONS", "task_alt"));
            body.Add(Missions(app, progress));

            Action changed = () =>
            {
                if (view.Screen.panel != null) Build(app, view.Scroll.Offset);
            };
            view.Screen.RegisterCallback<AttachToPanelEvent>(_ => progress.Changed += changed);
            view.Screen.RegisterCallback<DetachFromPanelEvent>(_ => progress.Changed -= changed);
            if (keepOffset >= 0 && _shown != null) app.Ui.Replace(_shown, view.Screen);
            else app.Ui.Show(view.Screen, "rewards");
            _shown = view.Screen;
            if (keepOffset >= 0) view.Scroll.JumpWhenReady(keepOffset);
            else Page.Enter(view);
        }

        /// <summary>
        /// The one claim that gets the green button: today's reward, else a ready chest, else the
        /// first finished mission. Every other claim waits on a smaller gold button.
        /// </summary>
        public static string TopClaim(IProgression progress)
        {
            if (progress == null) return null;
            if (progress.Daily.ClaimableNow) return "daily";
            if (progress.Chest.Banked > 0) return "chest";
            foreach (var m in progress.Missions)
                if (m.Complete && !m.Claimed) return "mission:" + m.Id;
            return null;
        }

        // ---- the calendar ----------------------------------------------------------------------------

        static VisualElement Calendar(App app, IProgression progress)
        {
            var daily = progress.Daily;
            var card = new Kit.Surface("panel");
            card.style.marginTop = 70;
            card.style.paddingTop = 100;
            card.style.paddingBottom = 46;
            card.style.paddingLeft = card.style.paddingRight = 34;
            var ribbon = Widgets.Ribbon("DAILY REWARDS", "red", 800, 54);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -76;
            ribbon.style.left = new Length(50, LengthUnit.Percent);
            ribbon.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            card.hierarchy.Add(ribbon);
            var sub = Ui.Body(Ui.NoOrphan("Come back each day. Miss one and it simply waits for you."), 30, Ui.Muted);
            sub.style.marginBottom = 26;
            card.Add(sub);

            int today = Mathf.Clamp(daily.NextDay, 0, Math.Max(0, daily.Days.Count - 1));
            var row1 = Ui.Row();
            row1.style.alignItems = Align.Stretch;
            var row2 = Ui.Row();
            row2.style.alignItems = Align.Stretch;
            row2.style.marginTop = 18;
            for (int i = 0; i < daily.Days.Count; i++)
            {
                var state = i < today ? 0 : i == today ? 1 : 2;
                bool big = i == daily.Days.Count - 1;
                var cell = Day(i, daily.Days[i], state, daily.ClaimableNow, big);
                (i < 4 ? row1 : row2).Add(cell);
            }
            card.Add(row1);
            card.Add(row2);

            if (daily.ClaimableNow)
            {
                var claim = Ui.KitButton($"CLAIM DAY {today + 1}", () => progress.ClaimDaily(g => Popups.Celebrate(g), e => app.Ui.Toast(e)), Ui.Look.Claim, "redeem", 150, 54);
                claim.style.marginTop = 34;
                card.Add(claim);
                Tween.Pulse(claim, 0.03f, 1200);
            }
            else
            {
                var wait = Ui.Row().NoPick();
                wait.style.marginTop = 30;
                wait.style.justifyContent = Justify.Center;
                wait.Skin("well");
                wait.Pad(20, 40);
                wait.Add(Ui.Icon("schedule", 40, Ui.Gold));
                var t = CareerWidgets.Ticking(() => "Next reward in " + CareerWidgets.Countdown(daily.NextAtUtc - DateTime.UtcNow), 34, Ui.Ink);
                t.style.marginLeft = 12;
                wait.Add(t);
                card.Add(wait);
            }
            var streak = Ui.Body($"{daily.TotalClaimed} days collected so far", 30, Ui.Dim, semibold: true);
            streak.style.marginTop = 16;
            card.Add(streak);
            return card;
        }

        /// <summary>One day: 0 claimed, 1 today, 2 later. Day 7, the big one, is framed in gold.</summary>
        static VisualElement Day(int index, Reward r, int state, bool claimable, bool big)
        {
            bool now = state == 1 && claimable;
            var cell = big && !now ? new Kit.Surface("panel_gold", 0.5f)
                : new Kit.Surface(now ? "tile_orange" : state == 0 ? "card" : state == 1 ? "card_cream" : "card");
            cell.style.flexGrow = big ? 2.08f : 1;
            cell.style.flexBasis = 0;
            cell.style.height = 260;
            cell.style.marginLeft = cell.style.marginRight = 7;
            cell.style.paddingTop = 14;
            cell.style.paddingBottom = 24;
            cell.Content.style.alignItems = Align.Center;
            cell.Content.style.justifyContent = Justify.SpaceBetween;
            var ink = now ? Color.white : state == 1 ? Ui.Brown : state == 0 ? Ui.Dim : big ? Ui.Gold : Ui.Muted;
            var label = Ui.Title($"DAY {index + 1}", 30, ink, shadow: now ? Ui.Hex("#8a3a00", 0.8f) : new Color(0, 0, 0, 0));
            cell.Add(label);
            // The main prize, with a room card tucked against it when the day has one.
            var pic = new VisualElement { pickingMode = PickingMode.Ignore };
            pic.Size(big ? 230 : 120, big ? 116 : 96);
            pic.style.alignItems = Align.Center;
            pic.style.justifyContent = Justify.Center;
            if (big && state != 0)
            {
                var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffd257", 0.45f));
                rays.Size(300, 300);
                rays.style.position = Position.Absolute;
                rays.style.left = -35;
                rays.style.top = -85;
                pic.Add(rays);
                Tween.Spin(rays, 10);
            }
            bool cardOnly = r.RoomCards > 0 && r.Coins == 0;
            pic.Add(Kit.ImageWidth(big ? "chest_ready" : cardOnly ? "icon_card" : "icon_coin", big ? 136 : 84));
            if (r.RoomCards > 0 && !cardOnly)
            {
                var card = Kit.ImageWidth("icon_card", big ? 60 : 52);
                card.style.position = Position.Absolute;
                card.style.right = big ? 16 : -4;
                card.style.bottom = -6;
                card.style.rotate = new Rotate(new Angle(12));
                pic.Add(card);
            }
            if (state == 0) pic.style.opacity = 0.4f;
            cell.Add(pic);
            string amount = r.Coins > 0 ? r.Coins.ToString("N0") : r.RoomCards > 0 ? $"×{r.RoomCards}" : "";
            if (r.Coins > 0 && r.RoomCards > 0) amount += $" +{r.RoomCards}";
            var amountLabel = Ui.Title(amount, big ? 38 : 34, ink, shadow: now ? Ui.Hex("#8a3a00", 0.8f) : new Color(0, 0, 0, 0));
            amountLabel.style.whiteSpace = WhiteSpace.NoWrap;
            cell.Add(amountLabel);
            if (state == 0)
            {
                var tick = Ui.IconButton("check", null, "claim", 76);
                tick.pickingMode = PickingMode.Ignore;
                tick.style.position = Position.Absolute;
                tick.style.left = new Length(50, LengthUnit.Percent);
                tick.style.top = 76;
                tick.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                cell.hierarchy.Add(tick);
            }
            if (now) Tween.Pulse(cell, 0.035f, 1100);
            return cell;
        }

        // ---- the free chest ---------------------------------------------------------------------------

        static VisualElement ChestCard(App app, IProgression progress)
        {
            var chest = progress.Chest;
            bool ready = chest.Banked > 0;
            // One green button on screen at a time: while today's reward waits, the chest's is gold.
            bool dailyFirst = TopClaim(progress) != "chest";
            var card = new Kit.Surface("card");
            card.style.paddingTop = 30;
            card.style.paddingBottom = 38;
            card.style.paddingLeft = 30;
            card.style.paddingRight = 36;
            var row = Ui.Row().NoPick();
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.Size(250, 230);
            art.style.alignItems = Align.Center;
            art.style.justifyContent = Justify.Center;
            // Ready: no padlock, light at the lid, and a little shake every couple of seconds.
            var pic = Kit.ImageWidth(ready ? "chest_ready" : "chest", ready ? 250 : 220);
            art.Add(pic);
            if (ready) Shake(pic);
            row.Add(art);

            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 24;
            text.Add(Ui.Title("Free chest", 54, Ui.Ink, TextAnchor.MiddleLeft));
            var inside = Ui.Row().NoPick();
            inside.style.flexWrap = Wrap.Wrap;
            inside.Add(CareerWidgets.Caps("Inside", 28, Ui.Dim));
            var chips = CareerWidgets.RewardChips(chest.Contents, 28);
            chips.style.marginLeft = 10;
            chips.style.flexShrink = 1;
            inside.Add(chips);
            text.Add(inside);

            var banked = Ui.Row().NoPick();
            banked.style.marginTop = 12;
            for (int i = 0; i < Math.Max(1, chest.MaxBanked); i++)
            {
                var slot = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(i < chest.Banked ? Ui.Accent : new Color(0, 0, 0, 0.45f)).Round(11);
                slot.Size(52, 22);
                slot.style.marginRight = 8;
                banked.Add(slot);
            }
            var bl = Ui.Body($"{chest.Banked} of {chest.MaxBanked} ready", 32, ready ? Ui.Gold : Ui.Muted, semibold: true);
            bl.style.marginLeft = 4;
            banked.Add(bl);
            text.Add(banked);
            if (chest.Banked < chest.MaxBanked)
            {
                var t = CareerWidgets.Ticking(() => "Next chest in " + CareerWidgets.Countdown(chest.NextAtUtc - DateTime.UtcNow), 30, Ui.Muted);
                t.style.unityTextAlign = TextAnchor.MiddleLeft;
                t.style.marginTop = 8;
                text.Add(t);
            }
            row.Add(text);
            card.Add(row);
            var look = !ready ? Ui.Look.Disabled : dailyFirst ? Ui.Look.Primary : Ui.Look.Claim;
            var open = Ui.KitButton(ready ? "OPEN" : "NOT YET", () =>
            {
                if (ready) progress.OpenFreeChest(g => Popups.Celebrate(g), e => app.Ui.Toast(e));
            }, look, ready ? "redeem" : "hourglass_top", dailyFirst ? 130 : 140, 50);
            open.style.marginTop = 24;
            card.Add(open);
            if (ready) Tween.Pulse(open, dailyFirst ? 0.02f : 0.03f, 1200);
            return card;
        }

        /// <summary>A chest that wants opening: a quick wiggle, then a rest.</summary>
        static void Shake(VisualElement e)
        {
            Tween.Loops(e);
            long start = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            e.style.transformOrigin = new TransformOrigin(new Length(50, LengthUnit.Percent), new Length(85, LengthUnit.Percent));
            e.schedule.Execute(() =>
            {
                float t = (((long)(Time.realtimeSinceStartupAsDouble * 1000) - start) % 2400) / 1000f;
                float a = t < 0.5f ? Mathf.Sin(t * Mathf.PI * 8) * 6f * (1 - t * 2) : 0;
                e.style.rotate = new Rotate(new Angle(a));
            }).Every(16);
        }

        // ---- missions --------------------------------------------------------------------------------

        static VisualElement Missions(App app, IProgression progress)
        {
            var list = Ui.Column();
            if (progress.Missions.Count == 0)
            {
                list.Add(Ui.Body("New missions arrive at midnight UTC.", 32, Ui.Muted));
                return list;
            }
            foreach (var m in progress.Missions) list.Add(MissionRow(app, progress, m));
            var reset = CareerWidgets.Ticking(() => "New missions in " + CareerWidgets.Countdown(DateTime.UtcNow.Date.AddDays(1) - DateTime.UtcNow), 30, Ui.Dim);
            reset.style.marginTop = 6;
            list.Add(reset);
            return list;
        }

        static VisualElement MissionRow(App app, IProgression progress, Mission m)
        {
            bool ready = m.Complete && !m.Claimed;
            var card = new Kit.Surface(ready ? "panel" : "card");
            card.style.marginBottom = 22;
            card.style.paddingTop = 28;
            card.style.paddingBottom = 36;
            card.style.paddingLeft = 28;
            card.style.paddingRight = 30;
            card.Content.style.flexDirection = FlexDirection.Row;
            card.Content.style.alignItems = Align.Center;
            var icon = CareerWidgets.Medal(m.Claimed ? "green" : ready ? "gold" : "blue", m.Claimed ? "check" : MissionIcon(m.Id), 112);
            card.Add(icon);
            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 24;
            text.style.marginRight = 18;
            var t = Ui.Body(m.Text, 34, m.Claimed ? Ui.Dim : Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            text.Add(t);
            var barRow = Ui.Row().NoPick();
            barRow.style.marginTop = 10;
            var bar = Widgets.Bar(m.Target > 0 ? m.Progress / (float)m.Target : 1, m.Complete ? "green" : "gold", 30, out _, "bar_track_soft");
            bar.style.flexGrow = 1;
            barRow.Add(bar);
            var count = Ui.Body($"{Math.Min(m.Progress, m.Target)} / {m.Target}", 28, m.Complete ? Ui.Good : Ui.Muted, semibold: true);
            count.style.marginLeft = 12;
            count.style.minWidth = 70;
            barRow.Add(count);
            text.Add(barRow);
            var chips = CareerWidgets.RewardChips(m.Reward, 28);
            chips.style.marginTop = 6;
            text.Add(chips);
            card.Add(text);
            if (ready)
            {
                bool top = TopClaim(progress) == "mission:" + m.Id;
                var claim = Ui.KitButton("CLAIM", () => progress.ClaimMission(m.Id, g => Popups.Celebrate(g), e => app.Ui.Toast(e)),
                    top ? Ui.Look.Claim : Ui.Look.Primary, null, 120, top ? 40 : 34);
                claim.name = "mission-claim";
                claim.style.minWidth = top ? 190 : 170;
                card.Add(claim);
                if (top) Tween.Pulse(claim, 0.04f, 1100);
            }
            else if (m.Claimed)
            {
                card.Add(CareerWidgets.Caps("Done", 28, Ui.Good));
            }
            else
            {
                var go = Ui.KitButton("GO", () => Go(app, m.Id), Ui.Look.Cream, "arrow_forward", 120, 40);
                go.style.minWidth = 150;
                card.Add(go);
            }
            return card;
        }

        /// <summary>Where a mission is played: stars on the Journey, online wins online, the rest against the computer.</summary>
        static void Go(App app, string id)
        {
            id ??= "";
            if (id.Contains("star")) app.Open(App.OpenJourney, "Training");
            else if (id.Contains("online")) app.Open(App.OpenOnline, "Online play");
            else app.ShowSetup(vsComputer: true);
        }

        static string MissionIcon(string id)
        {
            id ??= "";
            if (id.Contains("queen")) return "crown";
            if (id.Contains("online")) return "public";
            if (id.Contains("star")) return "star";
            if (id.Contains("pocket")) return "adjust";
            if (id.Contains("win")) return "emoji_events";
            if (id.Contains("play")) return "sports_esports";
            return "task_alt";
        }
    }
}
