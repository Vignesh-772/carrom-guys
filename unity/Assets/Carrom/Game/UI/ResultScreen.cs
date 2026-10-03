// The end of a match: a victory or defeat ribbon (with the career headline
// under it when there is one), both players with the final score, the
// rewards counting up as the progression service grants them, and the main
// button (GameOverInfo.ContinueLabel, else "Rematch") beside Home. A Journey
// stage shows its stars popping in one by one instead of the players.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ResultScreen
    {
        /// <summary>Shows the result; returns a callback that adds grants arriving later.</summary>
        public static Action<Grant> Show(UiRoot ui, GameOverInfo info, IMatchSession session, IReadOnlyList<Grant> earlier, Action rematch, Action home)
        {
            bool stage = !string.IsNullOrEmpty(info.StageId);
            bool hasWinners = info.Winners != null && info.Winners.Length > 0;
            bool won = session.Viewer >= 0 && hasWinners && info.Winners.Contains(session.Viewer);
            string title, colour;
            if (stage)
            {
                title = info.Stars > 0 ? "STAGE CLEAR" : "STAGE FAILED";
                colour = info.Stars > 0 ? "gold" : "grey";
            }
            else if (session.Viewer >= 0)
            {
                title = won ? "VICTORY" : hasWinners ? "DEFEAT" : "GAME OVER";
                colour = won ? "gold" : "grey";
            }
            else
            {
                title = hasWinners ? string.Join(" & ", info.Winners.Select(w => session.Seats[w].Name)).ToUpperInvariant() + (info.Winners.Length == 1 ? " WINS" : " WIN") : "GAME OVER";
                colour = "blue";
            }
            bool celebrate = won || (stage && info.Stars > 0) || (session.Viewer < 0 && hasWinners);

            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 1000;
            box.style.alignItems = Align.Center;

            // Light behind the ribbon.
            var stageLight = Ui.Column().NoPick();
            stageLight.style.height = 150;
            stageLight.style.width = 1000;
            if (celebrate)
            {
                var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", 0.5f));
                rays.Size(1000, 1000);
                rays.style.position = Position.Absolute;
                rays.style.left = 0;
                rays.style.top = -360;
                rays.style.opacity = 0;
                stageLight.Add(rays);
                Tween.Fade(rays, 0, 1, 500, Ease.OutQuad, 100);
                Tween.Spin(rays, 12);
            }
            box.Add(stageLight);

            var panel = new Kit.Surface("panel");
            panel.style.width = 940;
            panel.style.paddingTop = 120;
            panel.style.paddingBottom = 50;
            panel.style.paddingLeft = panel.style.paddingRight = 50;
            panel.style.alignItems = Align.Stretch;

            var ribbon = Widgets.Ribbon(title, colour, 960, title.Length > 12 ? 58 : 76);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -112;
            ribbon.style.left = -10;
            panel.hierarchy.Add(ribbon);

            if (!string.IsNullOrEmpty(info.Headline))
            {
                var headline = Ui.Title(info.Headline, 44, Ui.Gold);
                headline.style.marginBottom = 18;
                panel.Add(headline);
            }
            else if (info.Reason == "resigned")
            {
                var why = Ui.Body("by resignation", 30, Ui.Muted, semibold: true);
                why.style.marginBottom = 12;
                panel.Add(why);
            }

            if (stage) panel.Add(StageStars(info));
            else panel.Add(Players(info, session));

            var divider = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#000000", 0.28f));
            divider.style.height = 3;
            divider.style.marginTop = 30;
            divider.style.marginBottom = 18;
            panel.Add(divider);

            var rewardsTitle = Ui.Body("REWARDS", 28, Ui.Gold, semibold: true);
            rewardsTitle.style.letterSpacing = 4;
            panel.Add(rewardsTitle);
            var rewards = Ui.Column();
            rewards.style.alignItems = Align.Center;
            rewards.style.minHeight = 110;
            panel.Add(rewards);
            var none = Ui.Body("Practice games pay no coins.\nPlay online or on the Journey to earn.", 30, Ui.Dim);
            none.style.marginTop = 16;
            rewards.Add(none);

            int delay = 600;
            void AddGrant(Grant g)
            {
                if (g == null || g.Reward == null) return;
                none.style.display = DisplayStyle.None;
                if (g.Source == "level_up") rewards.Add(LevelUp(g, delay));
                var rows = RewardPopup.Rows(g.Reward, delay);
                rewards.Add(rows);
                delay = 200;
            }
            if (info.RewardCoins is long coins && coins > 0)
                AddGrant(new Grant { Source = "match", Title = "Winnings", Reward = new Reward { Coins = coins } });
            foreach (var g in earlier) AddGrant(g);

            Action close = null;
            void Close() => close?.Invoke();
            var buttons = Ui.Row();
            buttons.style.marginTop = 40;
            if (stage) StageButtons(buttons, info, celebrate, rematch, home, Close);
            else
            {
                var homeButton = Ui.KitButton("Home", () =>
                {
                    Close();
                    home?.Invoke();
                }, Ui.Look.Cream, "home", 150, 46);
                homeButton.style.flexGrow = 1;
                homeButton.style.flexBasis = 0;
                buttons.Add(homeButton);
                if (rematch != null)
                {
                    var main = Ui.KitButton((info.ContinueLabel ?? "Rematch").ToUpperInvariant(), () =>
                    {
                        Close();
                        rematch();
                    }, Ui.Look.Primary, info.ContinueLabel == null ? "replay" : "play_arrow", 150, 50);
                    main.style.flexGrow = 1.4f;
                    main.style.flexBasis = 0;
                    main.style.marginLeft = 22;
                    buttons.Add(main);
                    if (celebrate) Tween.Pulse(main, 0.03f, 1300);
                }
            }
            panel.Add(buttons);
            box.Add(panel);

            close = ui.Push(box);

            ribbon.style.scale = new Scale(Vector3.zero);
            Tween.Scale(ribbon, 0.3f, 1f, 420, Ease.OutBack, 90);
            Tween.PopIn(panel, 160);
            buttons.style.opacity = 0;
            Tween.Fade(buttons, 0, 1, 240, Ease.OutQuad, 900);
            Tween.Move(buttons, new Vector2(0, 30), Vector2.zero, 320, Ease.OutCubic, 900);
            return AddGrant;
        }

        /// <summary>
        /// A Journey stage ends with Map, Retry and (when cleared) Next. Retry and Next start
        /// stages through App.StartStage; without it, the session's own rematch stands in.
        /// </summary>
        static void StageButtons(VisualElement buttons, GameOverInfo info, bool cleared, Action rematch, Action home, Action close)
        {
            var app = App.Instance;
            var next = cleared ? JourneyScreen.After(info.StageId) : null;
            bool canStart = App.StartStage != null && app != null;
            Action retry = canStart ? () => App.StartStage(app, info.StageId) : rematch;
            Action forward = canStart && next != null ? () => App.StartStage(app, next.Id) : null;

            // Labelled: the folded-map glyph alone reads as a book at this size.
            var map = Ui.KitButton("MAP", () =>
            {
                close();
                if (app != null && App.OpenJourney != null)
                {
                    home?.Invoke();
                    App.OpenJourney(app);
                }
                else home?.Invoke();
            }, Ui.Look.Cream, "route", 150, 42);
            map.style.flexGrow = 0.9f;
            map.style.flexBasis = 0;
            buttons.Add(map);
            if (retry != null)
            {
                bool primary = forward == null;
                var again = Ui.KitButton((primary ? info.ContinueLabel ?? "Retry" : "Retry").ToUpperInvariant(), () =>
                {
                    close();
                    retry();
                }, primary ? Ui.Look.Primary : Ui.Look.Cream, "replay", 150, primary ? 50 : 44);
                again.style.flexGrow = 1;
                again.style.flexBasis = 0;
                again.style.marginLeft = 20;
                buttons.Add(again);
                if (primary && cleared) Tween.Pulse(again, 0.03f, 1300);
            }
            if (forward != null)
            {
                var go = Ui.KitButton("NEXT", () =>
                {
                    close();
                    forward();
                }, Ui.Look.Primary, "play_arrow", 150, 50);
                go.style.flexGrow = 1.2f;
                go.style.flexBasis = 0;
                go.style.marginLeft = 20;
                buttons.Add(go);
                Tween.Pulse(go, 0.03f, 1300);
            }
        }

        static VisualElement StageStars(GameOverInfo info)
        {
            var col = Ui.Column();
            col.style.alignItems = Align.Center;
            var stars = Ui.Row().NoPick();
            for (int i = 0; i < 3; i++)
            {
                bool on = i < info.Stars;
                var star = Kit.ImageWidth(on ? "star_on" : "star_off", i == 1 ? 190 : 150);
                star.style.marginLeft = star.style.marginRight = 6;
                if (i != 1) star.style.marginTop = 40;
                stars.Add(star);
                if (on) Tween.Burst(star, 380 + i * Tween.StarGapMs, 360);
            }
            col.Add(stars);
            string name = info.StageId;
            var progress = Progress.Service;
            if (progress != null)
                foreach (var c in progress.Chapters)
                foreach (var s in c.Stages)
                    if (s.Id == info.StageId) name = $"Stage {s.Id} · {s.Name}";
            var label = Ui.Body(name, 32, Ui.Muted, semibold: true);
            label.style.marginTop = 12;
            col.Add(label);
            return col;
        }

        static VisualElement Players(GameOverInfo info, IMatchSession session)
        {
            var s = session.State;
            var seats = session.Seats;
            if (seats.Length > 2)
            {
                var list = Ui.Column();
                for (int p = 0; p < seats.Length; p++)
                {
                    bool winner = info.Winners != null && info.Winners.Contains(p);
                    var row = Ui.Row();
                    row.style.height = 96;
                    row.Add(Widgets.Portrait(PortraitOf(seats[p]), 84, winner ? "gold" : "wood"));
                    var name = Ui.Body(seats[p].Name, 32, winner ? Ui.Ink : Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft).Grow();
                    name.style.marginLeft = 20;
                    row.Add(name);
                    if (winner) row.Add(Ui.Icon("crown", 44, Ui.Gold));
                    row.Add(Ui.Title(Score(s, p), 48, Ui.Gold));
                    list.Add(row);
                }
                return list;
            }
            var duel = Ui.Row();
            duel.style.justifyContent = Justify.Center;
            // Bottoms line up, so the names and scores sit on one line under faces of two sizes.
            duel.style.alignItems = Align.FlexEnd;
            for (int p = 0; p < seats.Length; p++)
            {
                if (p == 1)
                {
                    var vs = Ui.Title("VS", 48, Ui.Dim, shadow: Ui.Hex("#000000", 0.5f));
                    vs.style.alignSelf = Align.Center;
                    vs.style.marginLeft = vs.style.marginRight = 8;
                    duel.Add(vs);
                }
                bool winner = info.Winners != null && info.Winners.Contains(p);
                var col = Ui.Column();
                col.style.alignItems = Align.Center;
                col.style.width = 330;
                var crown = Ui.Icon("crown", 64, Ui.Gold);
                crown.style.opacity = winner ? 1 : 0;
                crown.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = Ui.Hex("#5e2503") };
                col.Add(crown);
                var face = Widgets.Portrait(PortraitOf(seats[p]), winner ? 200 : 170, winner ? "gold" : "wood");
                if (!winner) face.style.opacity = 0.8f;
                col.Add(face);
                var name = Ui.Body(seats[p].Name, 32, Ui.Ink, semibold: true);
                name.style.marginTop = 10;
                name.style.whiteSpace = WhiteSpace.NoWrap;
                name.style.overflow = Overflow.Hidden;
                name.style.textOverflow = TextOverflow.Ellipsis;
                name.style.maxWidth = 320;
                col.Add(name);
                var score = Ui.Title(Score(s, p), 72, winner ? Ui.Gold : Ui.Muted);
                score.style.marginTop = -6;
                col.Add(score);
                duel.Add(col);
                if (winner) Tween.Burst(crown, 520, 380);
                Tween.Move(col, new Vector2(p == 0 ? -120 : 120, 0), Vector2.zero, 420, Ease.OutCubic, 200);
            }
            return duel;
        }

        static string PortraitOf(SeatInfo seat) => Portraits.ForSeat(seat);

        static string Score(GameState s, int p) =>
            s.Config.Mode == Mode.Freestyle ? s.Scores[p].ToString() : $"{s.OwnPocketed(s.TeamOf(p))}/9";

        static VisualElement LevelUp(Grant g, int delay)
        {
            var row = Ui.Row();
            row.style.marginTop = 12;
            row.style.marginBottom = 6;
            int level = 0;
            if (g.Title != null)
            {
                var digits = new string(g.Title.Where(char.IsDigit).ToArray());
                int.TryParse(digits, out level);
            }
            var badge = Widgets.LevelBadge(Math.Max(1, level), 100);
            row.Add(badge);
            var text = Ui.Title("LEVEL UP!", 56, Ui.Gold);
            text.style.marginLeft = 18;
            row.Add(text);
            Tween.Burst(badge, delay, 420);
            return row;
        }
    }
}
