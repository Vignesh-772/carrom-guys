// A knockout from the player's side: the trophy and what the first title
// pays at the top, then the rounds climbing up to it (final at the top,
// quarter-final at the bottom) along a spine of round markers, each card the
// player against that round's opponent with won, next and upcoming states,
// and Play for the next one docked above the navigation.
//
// One trophy language everywhere: gold for a title won or the one being
// played for, dark for one not yet in play.
using System;
using System.Collections.Generic;
using Carrom.Game.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Bracket
    {
        enum RoundState
        {
            Won,
            Next,
            Upcoming,
        }

        const float DockHeight = 220;

        public static void Show(App app, CareerTier tier, CareerEvent ev)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            var view = Page.Build(ev.Kind == CareerEventKind.Championship ? "CHAMPIONSHIP" : "TOURNAMENT", () => CareerMap.ShowTier(app, tier), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(Hero(ev));

            body.Add(Page.Section(ev.NextRound > 0 ? "YOUR RUN" : "THE DRAW", "route"));
            var rounds = Ui.Column();
            rounds.style.paddingLeft = 70;
            var spine = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#000000", 0.45f)).Round(6);
            spine.style.position = Position.Absolute;
            spine.style.left = 26;
            spine.style.width = 12;
            rounds.Add(spine);
            var gold = new VisualElement { pickingMode = PickingMode.Ignore }.Round(6);
            gold.style.position = Position.Absolute;
            gold.style.left = 26;
            gold.style.width = 12;
            gold.Skin("fill_gold", 12f / 40f);
            rounds.Add(gold);

            var cards = new List<VisualElement>();
            var nodes = new List<VisualElement>();
            int next = Mathf.Clamp(ev.NextRound, 0, ev.Rounds.Count - 1);
            for (int i = ev.Rounds.Count - 1; i >= 0; i--)
            {
                var state = i < ev.NextRound ? RoundState.Won : i == next ? RoundState.Next : RoundState.Upcoming;
                var card = RoundCard(career, ev, ev.Rounds[i], state);
                card.style.marginBottom = i > 0 ? 36 : 0;
                rounds.Add(card);
                cards.Add(card);
                var node = Node(state, i == ev.Rounds.Count - 1);
                rounds.Add(node);
                nodes.Add(node);
            }
            rounds.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (cards.Count == 0) return;
                float Mid(VisualElement c) => c.layout.y + c.layout.height / 2;
                float top = Mid(cards[0]), bottom = Mid(cards[cards.Count - 1]);
                spine.style.top = top;
                spine.style.height = Mathf.Max(0, bottom - top);
                // Gold climbs from the first round to the one being played.
                int reached = Mathf.Clamp(ev.Rounds.Count - 1 - next, 0, cards.Count - 1);
                float goldTop = ev.NextRound > 0 || ev.Won ? Mid(cards[ev.Won ? 0 : reached]) : bottom;
                gold.style.top = goldTop;
                gold.style.height = Mathf.Max(0, bottom - goldTop);
                gold.style.display = bottom - goldTop > 1 ? DisplayStyle.Flex : DisplayStyle.None;
                for (int k = 0; k < nodes.Count; k++)
                {
                    nodes[k].style.top = Mid(cards[k]) - 36;
                    nodes[k].style.left = 32 - 36;
                }
            });
            body.Add(rounds);
            // Room for the docked Play button and its fade, so the last card is never under it.
            body.Add(Ui.Space(DockHeight + 40));

            // Play stays in reach above the navigation, over a fade that ends where the nav begins.
            var dock = Ui.Row();
            dock.AddToClassList(UiRoot.ChromeClass);
            dock.style.position = Position.Absolute;
            dock.style.left = dock.style.right = 0;
            dock.style.bottom = BottomNav.Height;
            dock.style.height = DockHeight;
            dock.style.alignItems = Align.FlexEnd;
            dock.style.paddingLeft = dock.style.paddingRight = 40;
            dock.style.paddingBottom = 26;
            var fade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_up"));
            fade.style.position = Position.Absolute;
            fade.style.left = fade.style.right = fade.style.top = fade.style.bottom = 0;
            dock.Add(fade);
            dock.pickingMode = PickingMode.Ignore;
            var round = ev.Rounds[next];
            string label = ev.Won && ev.NextRound == 0 ? "PLAY AGAIN" : $"PLAY {round.Name.ToUpperInvariant()}";
            var play = Ui.KitButton(label, () => CareerMap.PlayNext(app, ev, null), Ui.Look.Primary, "play_arrow", 160, 54);
            play.style.flexGrow = 1;
            dock.Add(play);
            // Under the navigation in drawing order, so the nav's top edge sits over the fade.
            int navIndex = view.Nav != null ? view.Screen.IndexOf(view.Nav) : view.Screen.childCount;
            view.Screen.Insert(navIndex, dock);
            Tween.Pulse(play, 0.025f, 1300);

            app.Ui.Show(view.Screen, "bracket");
            Page.Enter(view);
            Tween.Move(dock, new Vector2(0, 260), Vector2.zero, 380, Ease.OutCubic, 200);
        }

        /// <summary>A round marker on the spine: a tick once won, a pulsing play for the next, a dot to come; the final wears the cup.</summary>
        static VisualElement Node(RoundState state, bool final)
        {
            var node = new VisualElement { pickingMode = PickingMode.Ignore };
            node.style.position = Position.Absolute;
            node.Size(72, 72);
            node.style.alignItems = Align.Center;
            node.style.justifyContent = Justify.Center;
            string disc = state == RoundState.Won ? "disc_claim" : state == RoundState.Next ? "disc_primary" : "disc_wood";
            node.Skin(disc, 72f / 120f);
            string icon = state == RoundState.Won ? "check" : state == RoundState.Next ? "play_arrow" : final ? "emoji_events" : "lock";
            var g = Ui.Icon(icon, 40, state == RoundState.Upcoming ? Ui.Hex("#e8cfa8") : Color.white);
            g.style.marginBottom = 6;
            g.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
            node.Add(g);
            if (state == RoundState.Next) Tween.Pulse(node, 0.08f, 1000);
            return node;
        }

        static VisualElement Hero(CareerEvent ev)
        {
            bool champ = ev.Kind == CareerEventKind.Championship;
            var hero = new Kit.Surface(champ ? "panel_gold" : "panel");
            hero.style.paddingTop = 30;
            hero.style.paddingBottom = 40;
            hero.style.paddingLeft = hero.style.paddingRight = 40;
            hero.Content.style.alignItems = Align.Center;

            hero.Add(TrophyStage(ev.Won));

            var venue = Ui.Row().NoPick();
            venue.style.marginTop = 16;
            venue.Add(Ui.Icon(CareerMap.VenueIcon(ev.Venue), 36, Ui.Gold));
            var v = CareerWidgets.Caps(ev.Venue ?? "", 30, Ui.Gold);
            v.style.marginLeft = 8;
            venue.Add(v);
            hero.Add(venue);
            var name = Ui.TitleLines(ev.Name, ev.Name.Length > 22 ? 62 : 72, Ui.Ink, 20, TextAnchor.MiddleCenter);
            name.style.marginTop = -4;
            hero.Add(name);

            var facts = Ui.Row().NoPick();
            facts.style.marginTop = 12;
            facts.Add(Widgets.Tag($"{ev.Rounds.Count} rounds", new Color(0, 0, 0, 0.35f), Ui.Muted, 28));
            var rules = Widgets.Tag(ev.Mode == "freestyle" ? "Freestyle" : "Classic rules", new Color(0, 0, 0, 0.35f), Ui.Muted, 28);
            rules.style.marginLeft = 10;
            facts.Add(rules);
            if (ev.Won)
            {
                var held = Widgets.Tag("Title held", Ui.Hex("#2f9c22"), Color.white, 28);
                held.style.marginLeft = 10;
                facts.Add(held);
            }
            hero.Add(facts);

            hero.Add(CareerWidgets.Divider(26));
            var prize = Ui.Row().NoPick();
            prize.style.justifyContent = Justify.Center;
            prize.style.flexWrap = Wrap.Wrap;
            prize.Add(CareerWidgets.Caps(ev.Won ? "First title paid" : "First title pays", 28, Ui.Dim));
            var chips = CareerWidgets.RewardChips(ev.Reward, 30);
            chips.style.marginLeft = 14;
            chips.style.flexShrink = 1;
            prize.Add(chips);
            if (!champ)
            {
                var plus = Kit.ImageWidth("trophy_gold", 40);
                plus.style.marginLeft = 4;
                plus.style.marginTop = 6;
                prize.Add(plus);
            }
            hero.Add(prize);
            if (ev.Won)
            {
                var note = Ui.Body("Replays are for glory: a title pays once.", 30, Ui.Dim);
                note.style.marginTop = 8;
                hero.Add(note);
            }
            return hero;
        }

        /// <summary>
        /// The cup on its plinth under turning rays: what a knockout is played for. Lit brighter
        /// once it is held. The career's events and tournament rooms share it.
        /// </summary>
        internal static VisualElement TrophyStage(bool held)
        {
            var stageLight = new VisualElement { pickingMode = PickingMode.Ignore };
            stageLight.style.height = 300;
            stageLight.style.width = 600;
            stageLight.style.alignItems = Align.Center;
            stageLight.style.justifyContent = Justify.FlexEnd;
            stageLight.style.overflow = Overflow.Visible;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", held ? 0.5f : 0.32f));
            rays.Size(700, 700);
            rays.style.position = Position.Absolute;
            rays.style.left = -50;
            rays.style.top = -230;
            stageLight.Add(rays);
            Tween.Spin(rays, 8);
            var glow = Widgets.Glow(420, Ui.Hex("#ffd257", 0.45f));
            glow.style.position = Position.Absolute;
            glow.style.left = 90;
            glow.style.top = -40;
            stageLight.Add(glow);
            // The title being played for is gold, held or not.
            var trophy = Kit.ImageWidth("trophy_gold", 210);
            trophy.style.marginBottom = -24;
            stageLight.Add(trophy);
            stageLight.Add(Kit.ImageWidth("plinth", 300));
            return stageLight;
        }

        static VisualElement RoundCard(ICareer career, CareerEvent ev, CareerRound round, RoundState state)
        {
            var opponent = career.Character(round.OpponentId);
            var card = new Kit.Surface(state == RoundState.Next ? "panel" : "card");
            card.style.paddingTop = 28;
            card.style.paddingBottom = 34;
            card.style.paddingLeft = 30;
            card.style.paddingRight = 30;
            if (state == RoundState.Upcoming) card.style.opacity = 0.82f;
            if (state == RoundState.Next)
            {
                var glow = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("glow"), Ui.Hex("#ffb02e", 0.4f));
                glow.style.position = Position.Absolute;
                glow.style.left = glow.style.right = -80;
                glow.style.top = glow.style.bottom = -80;
                card.hierarchy.Insert(0, glow);
            }

            var head = Ui.Row().NoPick();
            // The round's name from the data, set in the heading style's capitals (as ribbons and buttons are).
            var roundName = Ui.Title((round.Name ?? "").ToUpperInvariant(), 42, state == RoundState.Next ? Ui.Gold : Ui.Ink, TextAnchor.MiddleLeft);
            roundName.style.letterSpacing = 1;
            roundName.style.flexGrow = 1;
            head.Add(roundName);
            if (round.Boards > 1) head.Add(Widgets.Tag($"Best of {round.Boards}", Ui.Hex("#6a36d4"), Color.white, 28));
            head.Add(StateBadge(state));
            card.Add(head);

            var duel = Ui.Row().NoPick();
            duel.style.marginTop = 16;
            var you = Ui.Column().NoPick();
            you.style.alignItems = Align.Center;
            you.style.width = 150;
            you.Add(Widgets.Portrait(Portraits.Player, 130, state == RoundState.Won ? "gold" : "blue"));
            var youName = Ui.Body("You", 30, Ui.Muted, semibold: true);
            youName.style.marginTop = 2;
            you.Add(youName);
            duel.Add(you);

            var vs = Ui.Title("VS", 48, state == RoundState.Next ? Ui.Accent : Ui.Dim, shadow: Ui.Hex("#000000", 0.5f));
            vs.style.width = 84;
            vs.style.marginBottom = 30;
            duel.Add(vs);

            var them = Ui.Row().NoPick();
            them.style.flexGrow = 1;
            them.style.flexShrink = 1;
            var face = Widgets.Portrait(round.OpponentId, 140, state == RoundState.Won ? "wood" : "silver");
            if (state == RoundState.Won) face.style.opacity = 0.75f;
            them.Add(face);
            var info = Ui.Column().NoPick();
            info.style.marginLeft = 20;
            info.style.flexShrink = 1;
            info.Add(Ui.Title(opponent?.Name ?? round.OpponentId, 40, Ui.Ink, TextAnchor.MiddleLeft));
            if (opponent != null && !string.IsNullOrEmpty(opponent.Title))
            {
                var t = Ui.Body(opponent.Title, 30, Ui.Muted, align: TextAnchor.MiddleLeft);
                t.style.marginTop = -6;
                t.style.whiteSpace = WhiteSpace.NoWrap;
                t.style.overflow = Overflow.Hidden;
                t.style.textOverflow = TextOverflow.Ellipsis;
                info.Add(t);
            }
            var chips = Ui.Row().NoPick();
            chips.style.marginTop = 10;
            if (opponent != null) chips.Add(PlayStyles.Chip(opponent.Style, 28));
            info.Add(chips);
            var pips = CareerWidgets.StrengthPips(round.Strength, 16, 4);
            pips.style.marginTop = 12;
            info.Add(pips);
            them.Add(info);
            duel.Add(them);
            card.Add(duel);
            return card;
        }

        static VisualElement StateBadge(RoundState state)
        {
            var (text, icon, colour) = state switch
            {
                RoundState.Won => ("WON", "check_circle", Ui.Good),
                RoundState.Next => ("NEXT", "play_circle", Ui.Accent),
                _ => ("TO COME", "schedule", Ui.Dim),
            };
            var row = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.35f)).Round(32);
            row.style.marginLeft = 10;
            row.Pad(6, 18);
            row.Add(Ui.Icon(icon, 34, colour));
            var l = CareerWidgets.Caps(text, 28, colour);
            l.style.marginLeft = 8;
            row.Add(l);
            if (state == RoundState.Next) Tween.Pulse(row, 0.06f, 1000);
            return row;
        }
    }
}
