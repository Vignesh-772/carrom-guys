// "Your next opponent": a big portrait sliding in over light rays, the
// name, title and home town, how they play (a style chip and one line on
// it), their strength as ten pips, the bio, and Play. Shown before every
// career match, after the round's story beat.
using System;
using Carrom.Game.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class OpponentIntro
    {
        /// <summary>
        /// Show the card for <paramref name="round"/> of <paramref name="ev"/>; Play closes it and
        /// calls <paramref name="play"/>, Back closes it and calls <paramref name="back"/>.
        /// </summary>
        public static void Show(ICareer career, CareerEvent ev, CareerRound round, Action play, Action back = null)
        {
            var c = career?.Character(round.OpponentId) ?? new Character { Id = round.OpponentId, Name = round.OpponentId, Strength = round.Strength };
            int strength = round.Strength > 0 ? round.Strength : c.Strength;

            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 1000;
            box.style.alignItems = Align.Center;

            // Event and round above everything.
            string where = ev.Kind == CareerEventKind.Match ? ev.Venue : ev.Name;
            var eventLine = CareerWidgets.Caps(where ?? "", 32, Ui.Gold, TextAnchor.MiddleCenter);
            eventLine.style.marginTop = 24;
            eventLine.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
            box.Add(eventLine);
            var roundRibbon = Widgets.Ribbon(round.Name.ToUpperInvariant(), ev.Kind == CareerEventKind.Championship ? "gold" : "red", 640, 52);
            roundRibbon.style.marginTop = 6;
            box.Add(roundRibbon);

            // The face, over turning rays: the rays sit behind everything, the face in front
            // of the panel it overlaps, and a spacer keeps the room for both.
            const float heroTop = 172, heroHeight = 470;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), WithAlpha(PlayStyles.Colour(c.Style), 0.55f));
            rays.Size(1000, 1000);
            rays.style.position = Position.Absolute;
            rays.style.top = heroTop + heroHeight / 2 - 500;
            rays.style.left = 0;
            box.Insert(0, rays);
            Tween.Spin(rays, 10);
            box.Add(Ui.Space(heroHeight - 70));

            var panel = new Kit.Surface("panel");
            panel.style.width = 940;
            panel.style.paddingTop = 96;
            panel.style.paddingBottom = 50;
            panel.style.paddingLeft = panel.style.paddingRight = 54;
            // The style's colour across the top of the card, under the face.
            var band = new VisualElement { pickingMode = PickingMode.Ignore };
            band.style.position = Position.Absolute;
            band.style.left = band.style.right = band.style.top = 17;
            band.style.height = 268;
            band.Skin("band_light", 1f, PlayStyles.Colour(c.Style));
            panel.hierarchy.Insert(1, band);
            box.Add(panel);

            var portrait = Widgets.Portrait(c.Id, 440, "gold");
            portrait.style.position = Position.Absolute;
            portrait.style.top = heroTop + heroHeight - 440;
            portrait.style.left = (1000 - 440) / 2f;
            box.Add(portrait);

            var name = Ui.Title(c.Name, c.Name.Length > 18 ? 64 : 78, Ui.Ink, shadow: Ui.Hex("#000000", 0.45f));
            panel.Add(name);
            var title = Ui.Body(c.Title ?? "", 36, Color.white, semibold: true);
            title.style.marginTop = -6;
            title.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
            panel.Add(title);
            if (!string.IsNullOrEmpty(c.Home))
            {
                var home = Ui.Row().NoPick();
                home.style.justifyContent = Justify.Center;
                home.style.marginTop = 30;
                home.Add(Ui.Icon("location_on", 36, Ui.Gold));
                var h = Ui.Body(c.Home, 32, Ui.Muted, semibold: true);
                h.style.marginLeft = 6;
                home.Add(h);
                panel.Add(home);
            }

            panel.Add(CareerWidgets.Divider(28));

            var facts = Ui.Row().NoPick();
            facts.style.alignItems = Align.FlexStart;
            var styleCol = Ui.Column().NoPick();
            styleCol.style.flexGrow = 1;
            styleCol.style.flexBasis = 0;
            styleCol.Add(CareerWidgets.Caps("Style", 28, Ui.Dim));
            var chip = PlayStyles.Chip(c.Style, 32);
            chip.style.marginTop = 12;
            styleCol.Add(chip);
            var explain = Ui.Body(PlayStyles.Explain(c.Style), 32, Ui.Muted, align: TextAnchor.UpperLeft);
            explain.style.marginTop = 12;
            styleCol.Add(explain);
            facts.Add(styleCol);
            var strengthCol = Ui.Column().NoPick();
            strengthCol.style.flexGrow = 1;
            strengthCol.style.flexBasis = 0;
            strengthCol.style.marginLeft = 30;
            strengthCol.Add(CareerWidgets.Caps("Strength", 28, Ui.Dim));
            var number = Ui.Row().NoPick();
            number.style.alignItems = Align.FlexEnd;
            number.Add(Ui.Title(strength.ToString(), 76, Ui.Gold, TextAnchor.LowerLeft));
            var of = Ui.Title("/ 10", 38, Ui.Dim, TextAnchor.LowerLeft, new Color(0, 0, 0, 0));
            of.style.marginLeft = 8;
            of.style.marginBottom = 10;
            number.Add(of);
            strengthCol.Add(number);
            var pips = CareerWidgets.StrengthPips(strength, 26, 7);
            pips.style.marginTop = -4;
            strengthCol.Add(pips);
            facts.Add(strengthCol);
            panel.Add(facts);

            // Circuit players have no story of their own: their line says how they play instead.
            string bioText = IsCircuit(c) ? PlayStyles.Bio(c.Style) : c.Bio;
            if (!string.IsNullOrEmpty(bioText))
            {
                var bio = Ui.Row().NoPick();
                bio.style.alignItems = Align.FlexStart;
                bio.style.marginTop = 34;
                bio.Pad(26, 30);
                bio.Skin("well");
                var quote = Ui.Icon("format_quote", 52, Ui.Hex("#ffd257", 0.6f));
                quote.style.marginRight = 14;
                bio.Add(quote);
                var text = Ui.Body(bioText, 34, Ui.Ink, align: TextAnchor.UpperLeft);
                text.style.flexShrink = 1;
                text.style.flexGrow = 1;
                bio.Add(text);
                panel.Add(bio);
            }

            var tags = Ui.Row().NoPick();
            tags.style.justifyContent = Justify.Center;
            tags.style.marginTop = 26;
            tags.Add(Widgets.Tag(round.Boards > 1 ? $"Best of {round.Boards} boards" : "Single board", new Color(0, 0, 0, 0.35f), Ui.Muted, 28));
            var rules = Widgets.Tag(ev.Mode == "freestyle" ? "Freestyle rules" : "Classic rules", new Color(0, 0, 0, 0.35f), Ui.Muted, 28);
            rules.style.marginLeft = 12;
            tags.Add(rules);
            panel.Add(tags);

            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 36;
            var backButton = Ui.KitButton("Back", () =>
            {
                close?.Invoke();
                back?.Invoke();
            }, Ui.Look.Cream, "arrow_back", 150, 44);
            backButton.style.flexGrow = 1;
            backButton.style.flexBasis = 0;
            buttons.Add(backButton);
            var go = Ui.KitButton("PLAY", () =>
            {
                close?.Invoke();
                play?.Invoke();
            }, Ui.Look.Primary, "play_arrow", 150, 56);
            go.style.flexGrow = 1.5f;
            go.style.flexBasis = 0;
            go.style.marginLeft = 22;
            buttons.Add(go);
            panel.Add(buttons);

            close = PopupPanel.Open(box, tapOutsideCloses: false, screen: "opponent_intro");
            // A character's card fills the screen: an opaque backdrop with the style's light
            // behind the face, so nothing on the page beneath doubles the headings.
            if (box.parent != null)
            {
                box.parent.style.backgroundColor = Ui.Hex("#0b0503");
                // Once it has faded in, the table under it is not drawn.
                UiRoot.MarkOpaque(box.parent);
            }
            var light = Widgets.Glow(1500, WithAlpha(PlayStyles.Colour(c.Style), 0.32f));
            light.style.position = Position.Absolute;
            light.style.left = 500 - 750;
            light.style.top = heroTop + heroHeight / 2 - 750;
            box.Insert(0, light);

            // Entrance: the face sweeps in from the right, the card rises, the rest follows.
            portrait.style.opacity = 0;
            Tween.Move(portrait, new Vector2(520, 0), Vector2.zero, 420, Ease.OutBack, 60);
            Tween.Fade(portrait, 0, 1, 200, Ease.OutQuad, 60);
            Tween.PopIn(panel, 120);
            Tween.Scale(roundRibbon, 0.4f, 1f, 360, Ease.OutBack, 0);
            buttons.style.opacity = 0;
            Tween.Fade(buttons, 0, 1, 220, Ease.OutQuad, 520);
            Tween.Pulse(go, 0.03f, 1300);
        }

        /// <summary>A circuit player (a bracket filler named for their town), not one of the cast.</summary>
        static bool IsCircuit(Character c) => c?.Title != null && c.Title.IndexOf("circuit", StringComparison.OrdinalIgnoreCase) >= 0;

        static Color WithAlpha(Color c, float a)
        {
            c.a = a;
            return c;
        }
    }
}
