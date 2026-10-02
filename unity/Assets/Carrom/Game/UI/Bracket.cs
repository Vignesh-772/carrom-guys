// A knockout from the player's side: the trophy and what the first title
// pays at the top, then the rounds climbing up to it (final at the top,
// quarter-final at the bottom), each card the player against that round's
// opponent with won, next and upcoming states, and Play for the next one.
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

        public static void Show(App app, CareerTier tier, CareerEvent ev)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            var view = Page.Build(ev.Kind == CareerEventKind.Championship ? "CHAMPIONSHIP" : "TOURNAMENT", () => CareerMap.ShowTier(app, tier), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(Hero(ev));

            body.Add(Page.Section(ev.NextRound > 0 ? "YOUR RUN" : "THE DRAW", "route"));
            var rounds = Ui.Column();
            var trail = new Trail { Width = 24 };
            rounds.Add(trail);
            var anchors = new List<VisualElement>();
            int next = Mathf.Clamp(ev.NextRound, 0, ev.Rounds.Count - 1);
            for (int i = ev.Rounds.Count - 1; i >= 0; i--)
            {
                var state = i < ev.NextRound ? RoundState.Won : i == next ? RoundState.Next : RoundState.Upcoming;
                var card = RoundCard(career, ev, ev.Rounds[i], state, out var anchor);
                card.style.marginBottom = i > 0 ? 40 : 0;
                rounds.Add(card);
                anchors.Add(anchor);
            }
            rounds.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var points = new List<Vector2>();
                for (int k = anchors.Count - 1; k >= 0; k--) points.Add(CareerMap.Centre(anchors[k], rounds));
                trail.SetPoints(points, ev.NextRound);
            });
            body.Add(rounds);
            body.Add(Ui.Space(170));

            // Play stays in reach at the bottom, above the navigation.
            var dock = Ui.Row();
            dock.style.position = Position.Absolute;
            dock.style.left = dock.style.right = 0;
            dock.style.bottom = BottomNav.Height + 6;
            dock.style.paddingLeft = dock.style.paddingRight = 40;
            dock.style.paddingTop = 70;
            var fade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_up"));
            fade.style.position = Position.Absolute;
            fade.style.left = fade.style.right = 0;
            fade.style.top = 0;
            fade.style.bottom = -BottomNav.Height;
            dock.Add(fade);
            dock.pickingMode = PickingMode.Ignore;
            var round = ev.Rounds[next];
            string label = ev.NextRound > 0 ? $"PLAY {round.Name.ToUpperInvariant()}" : ev.Won ? "PLAY AGAIN" : $"PLAY {round.Name.ToUpperInvariant()}";
            var play = Ui.KitButton(label, () => CareerMap.PlayNext(app, ev, null), Ui.Look.Primary, "play_arrow", 160, 54);
            play.style.flexGrow = 1;
            dock.Add(play);
            view.Screen.Add(dock);
            Tween.Pulse(play, 0.025f, 1300);

            app.Ui.Show(view.Screen);
            Page.Enter(view);
            Tween.Move(dock, new Vector2(0, 260), Vector2.zero, 380, Ease.OutCubic, 200);
        }

        static VisualElement Hero(CareerEvent ev)
        {
            var hero = new Kit.Surface(ev.Kind == CareerEventKind.Championship ? "tile_purple" : "panel");
            hero.style.paddingTop = 30;
            hero.style.paddingBottom = 40;
            hero.style.paddingLeft = hero.style.paddingRight = 40;
            hero.style.alignItems = Align.Center;

            var stageLight = new VisualElement { pickingMode = PickingMode.Ignore };
            stageLight.style.height = 300;
            stageLight.style.width = 600;
            stageLight.style.alignItems = Align.Center;
            stageLight.style.justifyContent = Justify.FlexEnd;
            stageLight.style.overflow = Overflow.Visible;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", ev.Won ? 0.45f : 0.22f));
            rays.Size(700, 700);
            rays.style.position = Position.Absolute;
            rays.style.left = -50;
            rays.style.top = -230;
            stageLight.Add(rays);
            Tween.Spin(rays, 8);
            var trophy = Kit.ImageWidth(ev.Won ? "trophy_gold" : "trophy_silver", 210);
            if (!ev.Won) trophy.style.opacity = 0.9f;
            trophy.style.marginBottom = -24;
            stageLight.Add(trophy);
            var plinth = Kit.ImageWidth("plinth", 300);
            stageLight.Add(plinth);
            hero.Add(stageLight);

            var venue = Ui.Row().NoPick();
            venue.style.marginTop = 16;
            venue.Add(Ui.Icon("location_on", 32, Ui.Gold));
            var v = CareerWidgets.Caps(ev.Venue ?? "", 26, Ui.Gold);
            v.style.marginLeft = 6;
            venue.Add(v);
            hero.Add(venue);
            var name = Ui.Title(ev.Name, ev.Name.Length > 22 ? 58 : 70, Ui.Ink);
            name.style.marginTop = -6;
            hero.Add(name);

            var facts = Ui.Row().NoPick();
            facts.style.marginTop = 10;
            facts.Add(Widgets.Tag($"{ev.Rounds.Count} rounds", new Color(0, 0, 0, 0.35f), Ui.Muted, 26));
            var rules = Widgets.Tag(ev.Mode == "freestyle" ? "Freestyle" : "Classic rules", new Color(0, 0, 0, 0.35f), Ui.Muted, 26);
            rules.style.marginLeft = 10;
            facts.Add(rules);
            if (ev.Won)
            {
                var held = Widgets.Tag("Title held", Ui.Hex("#2f9c22"), Color.white, 26);
                held.style.marginLeft = 10;
                facts.Add(held);
            }
            hero.Add(facts);

            hero.Add(CareerWidgets.Divider(26));
            var prize = Ui.Row().NoPick();
            prize.style.justifyContent = Justify.Center;
            prize.Add(CareerWidgets.Caps(ev.Won ? "First title paid" : "First title pays", 22, Ui.Dim));
            var chips = CareerWidgets.RewardChips(ev.Reward, 28);
            chips.style.marginLeft = 14;
            chips.style.flexShrink = 1;
            prize.Add(chips);
            if (ev.Kind != CareerEventKind.Championship)
            {
                var plus = Ui.Row().NoPick();
                plus.style.marginLeft = 4;
                plus.style.marginTop = 6;
                plus.Add(Kit.ImageWidth("trophy_gold", 34));
                prize.Add(plus);
            }
            hero.Add(prize);
            if (ev.Won)
            {
                var note = Ui.Body("Replays are for glory: a title pays once.", 24, Ui.Dim);
                note.style.marginTop = 8;
                hero.Add(note);
            }
            return hero;
        }

        static VisualElement RoundCard(ICareer career, CareerEvent ev, CareerRound round, RoundState state, out VisualElement anchor)
        {
            var opponent = career.Character(round.OpponentId);
            var card = new Kit.Surface(state == RoundState.Next ? "panel" : "card");
            card.style.paddingTop = 30;
            card.style.paddingBottom = 34;
            card.style.paddingLeft = 30;
            card.style.paddingRight = 34;
            if (state == RoundState.Upcoming) card.style.opacity = 0.78f;
            if (state == RoundState.Next)
            {
                var glow = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("glow"), Ui.Hex("#ffb02e", 0.4f));
                glow.style.position = Position.Absolute;
                glow.style.left = glow.style.right = -80;
                glow.style.top = glow.style.bottom = -80;
                card.hierarchy.Insert(0, glow);
            }

            var head = Ui.Row().NoPick();
            var roundName = Ui.Title(round.Name, 46, state == RoundState.Next ? Ui.Gold : Ui.Ink, TextAnchor.MiddleLeft);
            roundName.style.flexGrow = 1;
            head.Add(roundName);
            if (round.Boards > 1) head.Add(Widgets.Tag($"Best of {round.Boards}", Ui.Hex("#6a36d4"), Color.white, 24));
            head.Add(StateBadge(state));
            card.Add(head);

            var duel = Ui.Row().NoPick();
            duel.style.marginTop = 16;
            var you = Ui.Column().NoPick();
            you.style.alignItems = Align.Center;
            you.style.width = 170;
            var youFace = Widgets.Portrait(Portraits.Player, 140, state == RoundState.Won ? "gold" : "blue");
            you.Add(youFace);
            var youName = Ui.Body("You", 26, Ui.Muted, semibold: true);
            youName.style.marginTop = 4;
            you.Add(youName);
            duel.Add(you);
            anchor = youFace;

            var vs = Ui.Title("VS", 50, state == RoundState.Next ? Ui.Accent : Ui.Dim, shadow: Ui.Hex("#000000", 0.5f));
            vs.style.width = 100;
            vs.style.marginBottom = 30;
            duel.Add(vs);

            var them = Ui.Row().NoPick();
            them.style.flexGrow = 1;
            them.style.flexShrink = 1;
            var face = Widgets.Portrait(round.OpponentId, 150, state == RoundState.Won ? "wood" : "silver");
            if (state == RoundState.Won) face.style.opacity = 0.7f;
            them.Add(face);
            var info = Ui.Column().NoPick();
            info.style.marginLeft = 22;
            info.style.flexShrink = 1;
            var oname = Ui.Title(opponent?.Name ?? round.OpponentId, 38, Ui.Ink, TextAnchor.MiddleLeft);
            info.Add(oname);
            if (opponent != null && !string.IsNullOrEmpty(opponent.Title))
            {
                var t = Ui.Body(opponent.Title, 24, Ui.Muted, align: TextAnchor.MiddleLeft);
                t.style.marginTop = -6;
                info.Add(t);
            }
            var chips = Ui.Row().NoPick();
            chips.style.marginTop = 10;
            if (opponent != null) chips.Add(PlayStyles.Chip(opponent.Style, 22));
            info.Add(chips);
            var pips = CareerWidgets.StrengthPips(round.Strength, 15, 4);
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
                _ => ("UPCOMING", "schedule", Ui.Dim),
            };
            var row = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.35f)).Round(30);
            row.style.marginLeft = 10;
            row.Pad(6, 18);
            row.Add(Ui.Icon(icon, 32, colour));
            var l = Ui.Body(text, 24, colour, semibold: true);
            l.style.marginLeft = 6;
            l.style.letterSpacing = 3;
            row.Add(l);
            if (state == RoundState.Next) Tween.Pulse(row, 0.06f, 1000);
            return row;
        }
    }
}
