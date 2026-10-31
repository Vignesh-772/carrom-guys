// The end of a match: a victory or defeat ribbon (with the career headline
// under it when there is one), both players with the final score, the
// rewards counting up as the progression service grants them, and the main
// button (GameOverInfo.ContinueLabel, else "Rematch") beside Home. A Journey
// stage shows its stars popping in one by one instead of the players. A
// friendly room's match says it was friendly in place of the rewards: it
// earns nothing, so there is no XP bar or level-up to show.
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
        /// <summary>The heading a friendly room's result shows where others show REWARDS.</summary>
        public const string FriendlyTitle = "FRIENDLY MATCH";
        public const string FriendlyLine = "Just for fun: no XP, coins or rating.\nThe room keeps the score.";
        /// <summary>A tournament match's, played or watched: it pays nothing either, and the bracket keeps the score.</summary>
        public const string TournamentTitle = "TOURNAMENT MATCH";
        public const string TournamentLine = "No XP, coins or rating.\nThe bracket keeps the score; the champion takes the trophy.";

        /// <summary>Shows the result; returns a callback that adds grants arriving later.</summary>
        public static Action<Grant> Show(UiRoot ui, GameOverInfo info, IMatchSession session, IReadOnlyList<Grant> earlier, Action rematch, Action home)
        {
            bool stage = !string.IsNullOrEmpty(info.StageId);
            bool tournament = info.Tournament && !stage;
            // A tournament's match settles like a friendly: nothing paid, no XP bar.
            bool friendly = (info.Friendly || tournament) && !stage;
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
                var headline = Ui.Title(info.Headline, info.Headline.Length > 30 ? 38 : 44, Ui.Gold);
                headline.name = "result-headline";
                headline.style.marginBottom = 18;
                headline.style.whiteSpace = WhiteSpace.Normal;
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
            // A knockout shows where this result leaves the run: the rounds behind, the one ahead, the title.
            if (!stage && session is ICareerSession careerSession)
            {
                var road = Road(careerSession, won);
                if (road != null) panel.Add(road);
            }

            var divider = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#000000", 0.28f));
            divider.style.height = 3;
            divider.style.marginTop = 30;
            divider.style.marginBottom = 18;
            panel.Add(divider);

            var rewardsTitle = Ui.Body(tournament ? TournamentTitle : friendly ? FriendlyTitle : "REWARDS", 28, Ui.Gold, semibold: true);
            rewardsTitle.style.letterSpacing = 4;
            panel.Add(rewardsTitle);
            var rewards = Ui.Column();
            rewards.style.alignItems = Align.Center;
            rewards.style.minHeight = 110;
            panel.Add(rewards);
            var none = Ui.Body(tournament ? TournamentLine : friendly ? FriendlyLine : "Practice games pay no coins.\nPlay the career or the Journey to earn.", 30, Ui.Dim);
            none.style.marginTop = 16;
            rewards.Add(none);

            // The XP bar fills toward the next level as the XP comes in. A friendly earns none.
            Action<long, int> refreshXp = (_, __) => { };
            var xp = friendly ? null : XpBar(out refreshXp);
            int delay = 600;
            long xpGained = 0;
            void AddGrant(Grant g)
            {
                // Nothing is paid for a friendly; a server from before that rule may still send
                // grants, and showing them would contradict the line above.
                if (friendly || g == null || g.Reward == null) return;
                none.style.display = DisplayStyle.None;
                if (g.Source == "level_up") rewards.Add(LevelUp(g, delay));
                var rows = RewardPopup.Rows(g.Reward, delay);
                rewards.Add(rows);
                xpGained += g.Reward.Xp;
                if (xp != null && xpGained > 0)
                {
                    xp.style.display = DisplayStyle.Flex;
                    refreshXp(xpGained, delay + 300);
                }
                delay = 200;
            }
            if (xp != null)
            {
                xp.style.display = DisplayStyle.None;
                panel.Add(xp);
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

            close = ui.Push(box, "result");
            if (celebrate) Fx.Confetti(box.parent, 70, 0.16f, 250);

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
                // Three or four at the board: the standings, best first, each with its place.
                var list = Ui.Column();
                list.name = "standings";
                var places = Places(s, info.Winners, seats.Length);
                foreach (int p in Standings(s, info.Winners, seats.Length))
                {
                    bool winner = info.Winners != null && info.Winners.Contains(p);
                    var row = Ui.Row();
                    row.style.height = 96;
                    var place = Ui.Title(places[p].ToString(), 40, places[p] == 1 ? Ui.Gold : Ui.Dim);
                    place.name = "standing-place";
                    place.style.width = 56;
                    row.Add(place);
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

        /// <summary>
        /// The run through a knockout after this match: rounds won ticked, the next one lit, the
        /// final carrying the title and what it pays. Null outside a multi-round event.
        /// </summary>
        static VisualElement Road(ICareerSession session, bool won)
        {
            var career = CareerMode.Service;
            CareerEvent ev = null;
            if (career != null)
                foreach (var tier in career.Tiers)
                {
                    ev = tier.Events.FirstOrDefault(e => e.Id == session.EventId) ?? (tier.Championship?.Id == session.EventId ? tier.Championship : null);
                    if (ev != null) break;
                }
            if (ev == null || ev.Rounds.Count < 2) return null;
            // The round just played: named at the end of the headline ("Tondiarpet Trophy · Semi-final").
            string head = session.Headline ?? "";
            int played = ev.Rounds.FindIndex(r => r.Name != null && head.EndsWith(r.Name, StringComparison.OrdinalIgnoreCase));
            if (played < 0) played = Mathf.Clamp(ev.NextRound, 0, ev.Rounds.Count - 1);
            int next = won ? played + 1 : -1;

            var col = Ui.Column().NoPick();
            col.style.alignItems = Align.Center;
            col.style.marginTop = 26;
            var row = Ui.Row().NoPick();
            row.style.justifyContent = Justify.Center;
            for (int i = 0; i < ev.Rounds.Count; i++)
            {
                if (i > 0)
                {
                    var link = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(i <= played && won ? Ui.Gold : new Color(0, 0, 0, 0.45f)).Round(3);
                    link.Size(28, 6);
                    row.Add(link);
                }
                bool done = won ? i <= played : i < played;
                bool lost = !won && i == played;
                bool isNext = i == next;
                bool final = i == ev.Rounds.Count - 1;
                var step = Ui.Row().NoPick();
                step.style.height = isNext ? 80 : 68;
                step.Pad(0, 22);
                if (isNext) step.Skin("seg_on", 80f / 88f);
                else step.Skin("well", 0.68f);
                string icon = done ? "check_circle" : lost ? "close" : final ? "emoji_events" : "play_arrow";
                var glyph = Ui.Icon(icon, 34, done ? Ui.Good : lost ? Ui.Bad : isNext ? Ui.AccentDark : Ui.Dim);
                glyph.style.marginRight = 8;
                glyph.style.marginBottom = isNext ? 6 : 0;
                step.Add(glyph);
                var name = Ui.Body(ev.Rounds[i].Name, 28, isNext ? Ui.Brown : done ? Ui.Ink : Ui.Dim, semibold: true);
                name.style.whiteSpace = WhiteSpace.NoWrap;
                name.style.marginBottom = isNext ? 6 : 0;
                step.Add(name);
                row.Add(step);
            }
            col.Add(row);
            // What waits at the end of the road.
            if (won && next >= 0 && next < ev.Rounds.Count)
            {
                var prize = Ui.Row().NoPick();
                prize.style.marginTop = 16;
                prize.style.justifyContent = Justify.Center;
                prize.Add(Kit.ImageWidth("trophy_gold", 54));
                var t = CareerWidgets.Caps(next == ev.Rounds.Count - 1 ? "Win the final for the title" : "The title waits in the final", 28, Ui.Gold);
                t.style.marginLeft = 10;
                t.style.marginRight = 10;
                prize.Add(t);
                prize.Add(CareerWidgets.RewardChips(new Reward { Coins = ev.Reward.Coins, Xp = ev.Reward.Xp }, 26));
                col.Add(prize);
            }
            return col;
        }

        /// <summary>
        /// The level bar under the rewards: the star, the bar filling from where the XP started to
        /// where it is now, and the count. <paramref name="refresh"/>(gained, delay) animates it.
        /// </summary>
        static VisualElement XpBar(out Action<long, int> refresh)
        {
            refresh = (_, __) => { };
            var level = Progress.Service?.Level;
            if (level == null) return null;
            var row = Ui.Row().NoPick();
            row.style.marginTop = 22;
            row.style.justifyContent = Justify.Center;
            var star = Widgets.LevelBadge(level.Level, 92);
            row.Add(star);
            var col = Ui.Column().NoPick();
            col.style.marginLeft = 16;
            col.style.width = 560;
            var bar = Widgets.Bar(level.Fraction, "blue", 34, out var fill, "bar_track_soft");
            col.Add(bar);
            var count = Ui.Body($"{level.XpIntoLevel:N0} / {level.XpForNext:N0} XP to level {level.Level + 1}", 28, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
            count.style.marginTop = 4;
            col.Add(count);
            row.Add(col);
            refresh = (gained, delay) =>
            {
                var now = Progress.Service?.Level;
                if (now == null) return;
                float to = now.Fraction;
                float from = now.XpForNext > 0 ? Mathf.Clamp01((now.XpIntoLevel - gained) / (float)now.XpForNext) : to;
                Tween.Run(fill, "xp", 900, f => Widgets.SetBar(fill, Mathf.Lerp(from, to, f)), Ease.OutCubic, delay);
                count.text = $"{now.XpIntoLevel:N0} / {now.XpForNext:N0} XP to level {now.Level + 1}";
            };
            return row;
        }

        static string Score(GameState s, int p) =>
            s.Config.Mode == Mode.Freestyle ? s.Scores[p].ToString() : $"{s.OwnPocketed(s.TeamOf(p))}/9";

        /// <summary>Points for the standings: Freestyle's score, a colour game's own coins off the board.</summary>
        static int Points(GameState s, int p) => s.Config.Mode == Mode.Freestyle ? s.Scores[p] : s.OwnPocketed(s.TeamOf(p));

        /// <summary>
        /// Seats best first: the winners, then by points, then in seat order. Winners lead even
        /// on fewer points, since a seat that resigned or left keeps its points but cannot win.
        /// </summary>
        public static int[] Standings(GameState s, int[] winners, int count) =>
            Enumerable.Range(0, count)
                .OrderBy(p => winners != null && winners.Contains(p) ? 0 : 1)
                .ThenByDescending(p => Points(s, p))
                .ThenBy(p => p)
                .ToArray();

        /// <summary>Each seat's place, 1 for the first; seats level on both counts share one.</summary>
        public static int[] Places(GameState s, int[] winners, int count)
        {
            var order = Standings(s, winners, count);
            var places = new int[count];
            for (int i = 0; i < order.Length; i++)
            {
                int p = order[i], q = i > 0 ? order[i - 1] : -1;
                bool level = q >= 0 && (winners != null && winners.Contains(p)) == (winners != null && winners.Contains(q)) && Points(s, p) == Points(s, q);
                places[p] = level ? places[q] : i + 1;
            }
            return places;
        }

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
