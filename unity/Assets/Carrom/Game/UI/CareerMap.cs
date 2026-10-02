// The career, "From the Harbour" (docs/design/career.md): the ladder of
// tiers (Street at the bottom, National at the top, the current one lit and
// the locked ones shown as goals), each tier's screen (Street's six matches
// as a path up to the boss; elsewhere eight tournament cards and the
// championship, locked until enough titles), and the hand-off to a match:
// the round's story beat, the opponent's card, then ICareer.Play.
//
// Everything shown comes from ICareer. A beat the career has been holding
// (TakePendingBeat) plays before anything else whenever the map opens.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class CareerMap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenCareer = Open;
        }

        /// <summary>Open the ladder, after any story beat the career has been holding.</summary>
        public static void Open(App app)
        {
            DevServices.Ensure();
            var career = CareerMode.Service;
            if (career == null)
            {
                app.Ui.Toast("The career is coming soon");
                return;
            }
            career.Refresh();
            ShowLadder(app);
            Story.ShowPending();
        }

        // ---- tier looks ---------------------------------------------------------------------

        public static string Medal(CareerTier t, IReadOnlyList<CareerTier> all)
        {
            switch (t.Id)
            {
                case "street": return "teal";
                case "district": return "orange";
                case "state": return "red";
                case "national": return "purple";
            }
            string[] cycle = { "teal", "orange", "red", "purple", "blue", "green" };
            int i = 0;
            for (; i < all.Count; i++) if (all[i] == t) break;
            return cycle[i % cycle.Length];
        }

        public static string Icon(CareerTier t) => t.Id switch
        {
            "street" => "anchor",
            "district" => "location_city",
            "state" => "map",
            "national" => "stadium",
            _ => "emoji_events",
        };

        static (int lo, int hi) StrengthRange(CareerTier t)
        {
            int lo = int.MaxValue, hi = 0;
            foreach (var e in t.Events.Concat(t.Championship != null ? new[] { t.Championship } : Array.Empty<CareerEvent>()))
            foreach (var r in e.Rounds)
            {
                lo = Math.Min(lo, r.Strength);
                hi = Math.Max(hi, r.Strength);
            }
            return lo == int.MaxValue ? (0, 0) : (lo, hi);
        }

        static string Previous(CareerTier t, IReadOnlyList<CareerTier> all)
        {
            for (int i = 1; i < all.Count; i++)
                if (all[i] == t)
                {
                    var prev = all[i - 1];
                    return prev.Championship != null ? $"Win the {prev.Championship.Name}" : $"Beat the {prev.Name} boss";
                }
            return "";
        }

        // ---- the ladder ------------------------------------------------------------------------

        public static void ShowLadder(App app)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            var view = Page.Build("CAREER", app.GoHome, BottomNav.Tab.Career);
            var body = view.Body;

            var intro = Ui.Column().NoPick();
            intro.style.alignItems = Align.Center;
            intro.style.marginBottom = 18;
            intro.Add(Ui.Title("From the Harbour", 70, Ui.Ink));
            int titles = career.Trophies.Count(t => !t.Championship), champs = career.Trophies.Count(t => t.Championship);
            var sub = Ui.Row().NoPick();
            sub.style.marginTop = 4;
            sub.Add(Kit.ImageWidth("trophy_gold", 40));
            var subText = Ui.Body($"{titles} {(titles == 1 ? "title" : "titles")}  ·  {champs} {(champs == 1 ? "championship" : "championships")}", 30, Ui.Muted, semibold: true);
            subText.style.marginLeft = 10;
            sub.Add(subText);
            intro.Add(sub);
            body.Add(intro);

            // National at the top: the player climbs.
            var ladder = Ui.Column();
            VisualElement current = null;
            var tiers = career.Tiers;
            for (int i = tiers.Count - 1; i >= 0; i--)
            {
                var t = tiers[i];
                ladder.Add(TierCard(app, t, tiers, t == career.Current, out _));
                if (t == career.Current) current = ladder[ladder.childCount - 1];
                if (i > 0) ladder.Add(Rung(t.Unlocked));
            }
            body.Add(ladder);

            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (current != null) view.Scroll.RevealWhenReady(current, 60);
        }

        /// <summary>The step between two tiers: an arrow up, gold once the tier above is reached.</summary>
        static VisualElement Rung(bool reached)
        {
            var rung = Ui.Row().NoPick();
            rung.style.height = 74;
            rung.style.justifyContent = Justify.Center;
            var bar = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(reached ? Ui.Hex("#c98a2a") : Ui.Hex("#000000", 0.35f));
            bar.style.position = Position.Absolute;
            bar.style.top = -10;
            bar.style.bottom = -10;
            bar.style.width = 14;
            bar.style.left = new Length(50, LengthUnit.Percent);
            bar.style.marginLeft = -7;
            rung.Add(bar);
            var disc = Ui.Row().NoPick().Bg(reached ? Ui.Hex("#2a1206") : Ui.Hex("#1e1410")).Round(34);
            disc.Size(68, 68);
            disc.style.justifyContent = Justify.Center;
            disc.style.borderTopWidth = disc.style.borderBottomWidth = disc.style.borderLeftWidth = disc.style.borderRightWidth = 4;
            var edge = reached ? Ui.Hex("#ffd257") : Ui.Hex("#5f5650");
            disc.style.borderTopColor = disc.style.borderBottomColor = disc.style.borderLeftColor = disc.style.borderRightColor = edge;
            disc.Add(Ui.Icon("keyboard_double_arrow_up", 44, reached ? Ui.Gold : Ui.Hex("#8a8078")));
            rung.Add(disc);
            return rung;
        }

        /// <summary>The centre of an element in an ancestor's own space (layout only, so tweens do not move it).</summary>
        public static Vector2 Centre(VisualElement e, VisualElement ancestor)
        {
            var p = new Vector2(e.layout.width / 2, e.layout.height / 2);
            for (var x = e; x != null && x != ancestor; x = x.hierarchy.parent) p += new Vector2(x.layout.x, x.layout.y);
            return p;
        }

        static VisualElement TierCard(App app, CareerTier t, IReadOnlyList<CareerTier> all, bool current, out VisualElement medalBox)
        {
            bool locked = !t.Unlocked;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast(Previous(t, all) + " to unlock " + t.Name);
                else ShowTier(app, t);
            }) { text = "" };
            ResetButton(card);
            card.style.paddingTop = 40;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = 36;
            card.style.paddingRight = 40;
            card.style.flexDirection = FlexDirection.Row;
            card.style.alignItems = Align.Center;
            card.Skin(current ? "panel" : "card");
            if (current)
            {
                var glow = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("glow"), Ui.Hex("#ffb02e", 0.45f));
                glow.style.position = Position.Absolute;
                glow.style.left = -140;
                glow.style.top = -120;
                glow.Size(520, 520);
                card.hierarchy.Insert(0, glow);
            }
            Tween.Pressable(card, 0.98f);

            medalBox = new VisualElement { pickingMode = PickingMode.Ignore };
            medalBox.Size(176, 176);
            var medal = CareerWidgets.Medal(locked ? "off" : Medal(t, all), Icon(t), 176);
            medalBox.Add(medal);
            if (locked)
            {
                var lockBadge = Kit.ImageWidth("lock_badge", 74);
                lockBadge.style.position = Position.Absolute;
                lockBadge.style.right = -8;
                lockBadge.style.bottom = -4;
                medalBox.Add(lockBadge);
            }
            card.Add(medalBox);

            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 36;
            string count = t.Championship == null ? $"{t.Events.Count} matches" : $"{t.Events.Count} tournaments";
            text.Add(CareerWidgets.Caps($"{t.Place}  ·  {count}", 24, locked ? Ui.Dim : Ui.Gold));
            var name = Ui.Title(t.Name, 66, locked ? Ui.Muted : Ui.Ink, TextAnchor.MiddleLeft);
            name.style.marginTop = -6;
            text.Add(name);

            if (t.Completed)
            {
                var row = Ui.Row().NoPick();
                row.Add(Status("Completed", Ui.Good, "check_circle"));
                if (t.Championship != null && t.Championship.Won)
                {
                    var crown = Status("Champion", Ui.Gold, "crown");
                    crown.style.marginLeft = 12;
                    row.Add(crown);
                }
                text.Add(row);
            }
            else if (locked)
            {
                var (lo, hi) = StrengthRange(t);
                var goal = Ui.Body(Previous(t, all) + " to move up.", 28, Ui.Muted, align: TextAnchor.MiddleLeft);
                goal.style.marginTop = 2;
                text.Add(goal);
                if (hi > 0)
                {
                    var facts = Ui.Row().NoPick();
                    facts.style.marginTop = 12;
                    facts.Add(Widgets.Tag($"Strength {lo}–{hi}", new Color(0, 0, 0, 0.35f), Ui.Muted, 24));
                    if (t.Championship != null && t.Championship.Reward.Coins > 0)
                    {
                        var prize = Widgets.Tag($"Champion: {t.Championship.Reward.Coins:N0} coins", new Color(0, 0, 0, 0.35f), Ui.Gold, 24);
                        prize.style.marginLeft = 10;
                        facts.Add(prize);
                    }
                    text.Add(facts);
                }
            }
            else
            {
                if (t.TitlesNeeded > 0)
                {
                    var row = Ui.Row().NoPick();
                    row.style.marginTop = 6;
                    row.Add(Widgets.TrophyRow(t.TitlesWon, t.TitlesNeeded, 50));
                    var n = Ui.Title($"{Math.Min(t.TitlesWon, t.TitlesNeeded)} / {t.TitlesNeeded}", 44, Ui.Gold);
                    n.style.marginLeft = 8;
                    row.Add(n);
                    text.Add(row);
                }
                else
                {
                    int won = t.Events.Count(e => e.Won);
                    text.Add(Ui.Body($"{won} of {t.Events.Count} matches won", 28, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft));
                }
                if (current)
                {
                    var enter = Ui.KitButton("ENTER", () => ShowTier(app, t), Ui.Look.Primary, "play_arrow", 120, 42);
                    enter.style.alignSelf = Align.FlexStart;
                    enter.style.marginTop = 18;
                    enter.style.minWidth = 300;
                    text.Add(enter);
                    Tween.Pulse(enter, 0.03f, 1300);
                }
            }
            card.Add(text);
            if (locked) card.style.opacity = 0.82f;
            return card;
        }

        static VisualElement Status(string text, Color colour, string icon)
        {
            var row = Ui.Row().NoPick();
            row.style.marginTop = 6;
            row.Add(Ui.Icon(icon, 36, colour));
            var l = Ui.Body(text, 30, colour, semibold: true);
            l.style.marginLeft = 8;
            row.Add(l);
            return row;
        }

        internal static void ResetButton(VisualElement b)
        {
            b.style.backgroundColor = Color.clear;
            b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.overflow = Overflow.Visible;
        }

        // ---- a tier ------------------------------------------------------------------------------

        public static void ShowTier(App app, CareerTier tier)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            if (tier.Championship == null && tier.Events.All(e => e.Kind == CareerEventKind.Match))
            {
                ShowStreet(app, tier);
                return;
            }
            var view = Page.Build(tier.Name.ToUpperInvariant(), () => ShowLadder(app), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(TierHero(tier, career.Tiers));

            body.Add(Page.Section("TOURNAMENTS", "emoji_events"));
            var grid = Ui.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            grid.style.alignItems = Align.Stretch;
            VisualElement focus = null;
            foreach (var e in tier.Events)
            {
                var card = TournamentCard(app, tier, e);
                grid.Add(card);
                if (focus == null && e.Unlocked && e.NextRound > 0) focus = card;
            }
            body.Add(grid);

            if (tier.Championship != null)
            {
                body.Add(Page.Section("CHAMPIONSHIP", "workspace_premium"));
                body.Add(ChampionshipCard(app, tier));
            }

            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (focus != null) view.Scroll.RevealWhenReady(focus, 60);
        }

        static VisualElement TierHero(CareerTier tier, IReadOnlyList<CareerTier> all)
        {
            var hero = new Kit.Surface("panel");
            hero.style.paddingTop = 40;
            hero.style.paddingBottom = 44;
            hero.style.paddingLeft = hero.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            row.Add(CareerWidgets.Medal(Medal(tier, all), Icon(tier), 190));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 36;
            text.style.flexShrink = 1;
            text.style.flexGrow = 1;
            text.Add(CareerWidgets.Caps($"{tier.Name} circuit", 26, Ui.Gold));
            var place = Ui.Title(tier.Place, 84, Ui.Ink, TextAnchor.MiddleLeft);
            place.style.marginTop = -10;
            text.Add(place);
            var (lo, hi) = StrengthRange(tier);
            if (hi > 0) text.Add(Ui.Body($"Opponents of strength {lo} to {hi}", 28, Ui.Muted, align: TextAnchor.MiddleLeft));
            row.Add(text);
            hero.Add(row);

            if (tier.TitlesNeeded > 0)
            {
                hero.Add(CareerWidgets.Divider(30));
                var progress = Ui.Row().NoPick();
                progress.Add(Widgets.TrophyRow(tier.TitlesWon, tier.TitlesNeeded, 70));
                var count = Ui.Column().NoPick();
                count.style.marginLeft = 16;
                count.style.flexShrink = 1;
                count.Add(Ui.Title($"{Math.Min(tier.TitlesWon, tier.TitlesNeeded)} / {tier.TitlesNeeded} titles", 46, Ui.Gold, TextAnchor.MiddleLeft));
                bool qualified = tier.TitlesWon >= tier.TitlesNeeded;
                var hint = Ui.Body(qualified ? "The championship is open!" : $"{tier.TitlesNeeded - tier.TitlesWon} more to reach the championship", 26, Ui.Muted, align: TextAnchor.MiddleLeft);
                hint.style.marginTop = -6;
                count.Add(hint);
                progress.Add(count);
                hero.Add(progress);
            }
            return hero;
        }

        static VisualElement TournamentCard(App app, CareerTier tier, CareerEvent e)
        {
            bool locked = !e.Unlocked;
            bool running = !locked && e.NextRound > 0;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast("Win the tournaments before it first");
                else Bracket.Show(app, tier, e);
            }) { text = "" };
            ResetButton(card);
            card.style.width = new Length(48.6f, LengthUnit.Percent);
            card.style.height = 452;
            card.style.marginBottom = 30;
            card.style.paddingTop = 34;
            card.style.paddingBottom = 34;
            card.style.paddingLeft = card.style.paddingRight = 30;
            card.style.alignItems = Align.Stretch;
            card.Skin(running ? "panel" : "card");
            Tween.Pressable(card, 0.97f);

            var venue = Ui.Row().NoPick();
            venue.Add(Ui.Icon("location_on", 28, locked ? Ui.Dim : Ui.Gold));
            var v = CareerWidgets.Caps(e.Venue ?? "", 22, locked ? Ui.Dim : Ui.Gold);
            v.style.marginLeft = 4;
            v.style.flexShrink = 1;
            v.style.overflow = Overflow.Hidden;
            venue.Add(v);
            card.Add(venue);
            var name = Ui.Title(e.Name, 42, locked ? Ui.Muted : Ui.Ink, TextAnchor.UpperLeft);
            name.style.height = 104;
            name.style.marginTop = 2;
            card.Add(name);

            var trophySpot = Ui.Column().NoPick();
            trophySpot.style.flexGrow = 1;
            trophySpot.style.alignItems = Align.Center;
            trophySpot.style.justifyContent = Justify.FlexEnd;
            if (e.Won)
            {
                var g = Widgets.Glow(260, Ui.Hex("#ffcf5a", 0.5f));
                g.style.position = Position.Absolute;
                g.style.top = -50;
                trophySpot.Add(g);
            }
            var trophy = Kit.ImageWidth(e.Won ? "trophy_gold" : "trophy_empty", 112);
            if (!e.Won) trophy.style.opacity = locked ? 0.45f : 0.8f;
            trophySpot.Add(trophy);
            if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 70);
                l.style.position = Position.Absolute;
                l.style.bottom = 14;
                l.style.left = new Length(50, LengthUnit.Percent);
                l.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                trophySpot.Add(l);
            }
            card.Add(trophySpot);

            var status = Ui.Row().NoPick();
            status.style.height = 52;
            status.style.marginTop = 16;
            status.style.justifyContent = Justify.Center;
            if (running)
            {
                status.Add(CareerWidgets.RoundPips(e.Rounds.Count, e.NextRound, false, 22));
                var next = CareerWidgets.Caps(e.Rounds[Mathf.Clamp(e.NextRound, 0, e.Rounds.Count - 1)].Name + " next", 22, Ui.Accent);
                next.style.marginLeft = 6;
                status.Add(next);
            }
            else if (e.Won)
            {
                status.Add(Ui.Icon("check_circle", 36, Ui.Good));
                var won = CareerWidgets.Caps("Title won", 24, Ui.Good);
                won.style.marginLeft = 8;
                status.Add(won);
            }
            else if (locked)
            {
                status.Add(CareerWidgets.Caps("Locked", 24, Ui.Dim));
            }
            else
            {
                status.Add(CareerWidgets.RewardChips(new Reward { Coins = e.Reward.Coins, Xp = e.Reward.Xp }, 24));
            }
            card.Add(status);
            if (locked) card.style.opacity = 0.75f;
            return card;
        }

        static VisualElement ChampionshipCard(App app, CareerTier tier)
        {
            var ch = tier.Championship;
            bool locked = !ch.Unlocked;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast($"Win {tier.TitlesNeeded} titles to qualify");
                else Bracket.Show(app, tier, ch);
            }) { text = "" };
            ResetButton(card);
            card.style.paddingTop = 40;
            card.style.paddingBottom = 46;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.style.alignItems = Align.Stretch;
            card.Skin(locked ? "card" : "tile_purple");
            Tween.Pressable(card, 0.98f);

            var row = Ui.Row().NoPick();
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.Size(220, 240);
            art.style.alignItems = Align.Center;
            art.style.justifyContent = Justify.FlexEnd;
            var glow = Widgets.Glow(380, Ui.Hex("#ffd257", locked ? 0.15f : 0.55f));
            glow.style.position = Position.Absolute;
            glow.style.left = -80;
            glow.style.top = -80;
            art.Add(glow);
            var trophy = Kit.ImageWidth(ch.Won ? "trophy_gold" : locked ? "trophy_empty" : "trophy_silver", 180);
            art.Add(trophy);
            if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 86);
                l.style.position = Position.Absolute;
                l.style.right = 0;
                l.style.bottom = 0;
                art.Add(l);
            }
            row.Add(art);

            var text = Ui.Column().NoPick();
            text.style.marginLeft = 30;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.Add(CareerWidgets.Caps(ch.Venue ?? tier.Place, 24, locked ? Ui.Dim : Ui.Gold));
            var name = Ui.Title(ch.Name, 50, Ui.Ink, TextAnchor.MiddleLeft);
            name.style.marginTop = -2;
            text.Add(name);
            var final = ch.Rounds.LastOrDefault();
            if (final != null && final.Boards > 1)
                text.Add(Ui.Body($"Final: best of {final.Boards} boards", 28, locked ? Ui.Dim : new Color(1, 1, 1, 0.9f), semibold: true, align: TextAnchor.MiddleLeft));

            var progress = Widgets.Bar(tier.TitlesNeeded > 0 ? tier.TitlesWon / (float)tier.TitlesNeeded : 1, "gold", 36, out _);
            progress.style.marginTop = 18;
            var label = Ui.Body(ch.Won ? "Champion!" : locked ? $"{Math.Min(tier.TitlesWon, tier.TitlesNeeded)} / {tier.TitlesNeeded} titles" : "Qualified!", 22, Color.white, semibold: true);
            label.style.position = Position.Absolute;
            label.style.left = label.style.right = 0;
            label.style.top = 2;
            label.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
            progress.Add(label);
            text.Add(progress);
            row.Add(text);
            card.Add(row);

            var prize = Ui.Row().NoPick();
            prize.style.marginTop = 24;
            prize.Add(CareerWidgets.Caps("Prize", 22, locked ? Ui.Dim : Ui.Gold));
            var chips = CareerWidgets.RewardChips(ch.Reward, 24);
            chips.style.marginLeft = 12;
            chips.style.flexShrink = 1;
            prize.Add(chips);
            card.Add(prize);

            if (!locked && !ch.Won)
            {
                var play = Ui.KitButton(ch.NextRound > 0 ? "CONTINUE" : "PLAY", () => Bracket.Show(app, tier, ch), Ui.Look.Primary, "play_arrow", 140, 50);
                play.style.marginTop = 28;
                card.Add(play);
                Tween.Pulse(play, 0.03f, 1300);
            }
            return card;
        }

        // ---- Street: six matches up to the boss ----------------------------------------------------

        public static void ShowStreet(App app, CareerTier tier)
        {
            var career = CareerMode.Service;
            var view = Page.Build(tier.Name.ToUpperInvariant(), () => ShowLadder(app), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(TierHero(tier, career.Tiers));
            body.Add(Page.Section("THE ROAD TO THE HARBOUR KING", "route"));

            const float rowH = 330;
            var events = tier.Events;
            var path = new VisualElement();
            path.style.height = rowH * events.Count + 40;
            var trail = new Trail { Width = 30 };
            path.Add(trail);
            var nodes = new List<VisualElement>();
            VisualElement current = null;
            int done = 0;
            for (int i = 0; i < events.Count; i++) if (events[i].Won) done = i + 1;
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                // The first match sits at the bottom; the boss waits at the top.
                int fromTop = events.Count - 1 - i;
                bool left = i % 2 == 0;
                bool isCurrent = e.Unlocked && !e.Won && (current == null);
                var node = StreetNode(app, career, e, i, isCurrent);
                node.style.position = Position.Absolute;
                node.style.top = 20 + fromTop * rowH;
                node.style.left = left ? new Length(0, LengthUnit.Percent) : new Length(14, LengthUnit.Percent);
                node.style.right = left ? new Length(14, LengthUnit.Percent) : new Length(0, LengthUnit.Percent);
                node.style.flexDirection = left ? FlexDirection.Row : FlexDirection.RowReverse;
                path.Add(node);
                nodes.Add(node.Q("street-face"));
                if (isCurrent) current = node;
            }
            path.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var points = new List<Vector2>();
                foreach (var n in nodes) points.Add(Centre(n, path));
                trail.SetPoints(points, Math.Max(0, done));
            });
            body.Add(path);
            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (current != null) view.Scroll.ScrollToWhenReady(current, 0.5f);
        }

        static VisualElement StreetNode(App app, ICareer career, CareerEvent e, int index, bool current)
        {
            bool locked = !e.Unlocked;
            var round = e.Rounds.Count > 0 ? e.Rounds[0] : null;
            var opponent = round != null ? career.Character(round.OpponentId) : null;
            var node = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast("Win the match before it first");
                else PlayNext(app, e, () => ShowStreet(app, FindTier(e)));
            }) { text = "" };
            ResetButton(node);
            node.style.alignItems = Align.Center;
            node.style.height = 290;
            node.style.paddingLeft = node.style.paddingRight = 10;

            var faceBox = new VisualElement { name = "street-face", pickingMode = PickingMode.Ignore };
            float size = e.Boss ? 230 : 196;
            faceBox.Size(size, size);
            if (current)
            {
                var ring = Widgets.Glow(size * 1.9f, Ui.Hex("#ffb02e", 0.85f));
                ring.style.position = Position.Absolute;
                ring.style.left = ring.style.top = -size * 0.45f;
                faceBox.Add(ring);
                Tween.Pulse(ring, 0.12f, 1100);
            }
            var face = Widgets.Portrait(round?.OpponentId, size, e.Won ? "gold" : current ? "gold" : "wood");
            if (locked) face.style.opacity = 0.55f;
            faceBox.Add(face);
            if (e.Won)
            {
                var check = Ui.IconButton("check", null, "claim", 70);
                check.pickingMode = PickingMode.Ignore;
                check.style.position = Position.Absolute;
                check.style.right = -10;
                check.style.bottom = -6;
                faceBox.Add(check);
            }
            else if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 74);
                l.style.position = Position.Absolute;
                l.style.right = -10;
                l.style.bottom = -6;
                faceBox.Add(l);
            }
            if (e.Boss)
            {
                var crown = Ui.Icon("crown", 84, Ui.Gold);
                crown.style.position = Position.Absolute;
                crown.style.top = -66;
                crown.style.left = (size - 84) / 2;
                crown.style.textShadow = new TextShadow { offset = new Vector2(0, 4), color = Ui.Hex("#5e2503") };
                faceBox.Add(crown);
            }
            node.Add(faceBox);

            var label = new Kit.Surface(current ? "panel" : "card");
            label.style.flexGrow = 1;
            label.style.flexShrink = 1;
            label.style.marginLeft = label.style.marginRight = 26;
            label.style.paddingTop = 26;
            label.style.paddingBottom = 30;
            label.style.paddingLeft = label.style.paddingRight = 30;
            var head = Ui.Row().NoPick();
            if (e.Boss) head.Add(Widgets.Tag("BOSS", Ui.Hex("#c7261b"), Color.white, 22));
            else head.Add(CareerWidgets.Caps($"Match {index + 1}", 22, Ui.Gold));
            var venue = Ui.Body(e.Venue ?? "", 22, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
            venue.style.marginLeft = 12;
            venue.style.flexShrink = 1;
            venue.style.whiteSpace = WhiteSpace.NoWrap;
            venue.style.overflow = Overflow.Hidden;
            venue.style.textOverflow = TextOverflow.Ellipsis;
            head.Add(venue);
            label.Add(head);
            var name = Ui.Title(e.Name, 42, locked ? Ui.Muted : Ui.Ink, TextAnchor.MiddleLeft);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.marginTop = 2;
            label.Add(name);
            if (opponent != null)
            {
                var vs = Ui.Row().NoPick();
                vs.style.marginTop = 10;
                vs.style.flexWrap = Wrap.Wrap;
                var who = Ui.Body("vs " + opponent.Name, 26, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
                who.style.marginRight = 10;
                vs.Add(who);
                vs.Add(PlayStyles.Chip(opponent.Style, 20));
                label.Add(vs);
            }
            node.Add(label);
            if (current)
            {
                var play = Ui.KitButton("PLAY", () => PlayNext(app, e, () => ShowStreet(app, FindTier(e))), Ui.Look.Primary, "play_arrow", 96, 34);
                play.style.position = Position.Absolute;
                play.style.bottom = -16;
                play.style.left = new Length(50, LengthUnit.Percent);
                play.style.minWidth = 220;
                play.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                label.hierarchy.Add(play);
                Tween.Pulse(play, 0.04f, 1100);
            }
            return node;
        }

        static CareerTier FindTier(CareerEvent e)
        {
            var career = CareerMode.Service;
            if (career == null) return null;
            foreach (var t in career.Tiers)
                if (t.Events.Contains(e) || t.Championship == e) return t;
            return career.Current;
        }

        // ---- into a match ----------------------------------------------------------------------------

        /// <summary>The next round of an event: its story beat, the opponent's card, then the match.</summary>
        public static void PlayNext(App app, CareerEvent e, Action back)
        {
            var career = CareerMode.Service;
            if (career == null || e.Rounds.Count == 0) return;
            var round = e.Rounds[Mathf.Clamp(e.NextRound, 0, e.Rounds.Count - 1)];
            Story.Show(round.BeatBefore, () => OpponentIntro.Show(career, e, round, () => career.Play(e.Id), null));
        }
    }
}
