// The game setup sheet, over a dimmed lobby: game type, players and, against
// the computer, a step of the ladder. The computer plays at 1–10; the ladder
// (by default Easy 1, Medium 3, Hard 5, Expert 7, Master 10) is Remote
// Config's, through ClientConfig.
using System;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class SetupSheet
    {
        /// <summary>
        /// The step nearest a remembered strength; ties go to the stronger step, so the
        /// old default of 2 (from the 1–5 picker) opens on Medium rather than Easy.
        /// </summary>
        public static int NearestChoice(IReadOnlyList<ComputerLevel> levels, int level)
        {
            int best = 0;
            for (int i = 1; i < levels.Count; i++)
                if (Math.Abs(levels[i].Strength - level) <= Math.Abs(levels[best].Strength - level)) best = i;
            return best;
        }

        public static VisualElement Build(bool vsComputer, Action<Screens.SetupChoice> start, Action back, VisualElement behind)
        {
            var choice = new Screens.SetupChoice();
            // Taken once: a fetch while the sheet is open must not change the cards under a finger.
            var levels = ClientConfig.Current.ComputerLevels;
            choice.Level = levels[NearestChoice(levels, choice.Level)].Strength;

            var screen = new VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            if (behind != null)
            {
                behind.pickingMode = PickingMode.Ignore;
                behind.SetEnabled(false);
                UiRoot.HideChromeIn(behind);
                screen.Add(behind);
            }
            else screen.Add(HomeScreen.Backdrop());
            var scrim = new VisualElement().Fill().Bg(Ui.Scrim);
            scrim.RegisterCallback<ClickEvent>(e =>
            {
                if (e.target == scrim) back();
            });
            screen.Add(scrim);
            Tween.Fade(scrim, 0, 1, 200);

            var sheet = Ui.Sheet();
            sheet.style.paddingTop = 110;
            screen.Add(sheet);

            var ribbon = Widgets.Ribbon(vsComputer ? "VS COMPUTER" : "PASS & PLAY", vsComputer ? "red" : "blue", 760, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -76;
            ribbon.style.left = new Length(50, LengthUnit.Percent);
            ribbon.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            sheet.hierarchy.Add(ribbon);
            var close = Ui.IconButton("close", back, "danger", 96);
            close.style.position = Position.Absolute;
            close.style.right = 36;
            close.style.top = 34;
            sheet.hierarchy.Add(close);

            sheet.Add(Section("GAME"));
            var describe = Ui.Body(Ui.NoOrphan(Screens.Describe(choice.Mode)), 30, Ui.Muted);
            describe.style.minHeight = 92;
            describe.style.marginTop = 16;
            sheet.Add(Ui.Segmented(new[] { "Freestyle", "Classic", "Disc Pool" }, (int)ModeIndex(choice.Mode), i =>
            {
                choice.Mode = i == 0 ? Mode.Freestyle : i == 1 ? Mode.Classic : Mode.DiscPool;
                describe.text = Ui.NoOrphan(Screens.Describe(choice.Mode));
            }));
            sheet.Add(describe);

            sheet.Add(Section("PLAYERS"));
            sheet.Add(Ui.Segmented(new[] { "2 Players", "4 Players" }, choice.Players == 4 ? 1 : 0, i => choice.Players = i == 0 ? 2 : 4));

            if (vsComputer)
            {
                sheet.Add(Section("COMPUTER"));
                var row = Ui.Row();
                row.style.alignItems = Align.Stretch;
                row.style.marginLeft = row.style.marginRight = -6;
                var cards = new VisualElement[levels.Count];
                void Mark(int index)
                {
                    for (int i = 0; i < cards.Length; i++)
                    {
                        bool on = i == index;
                        // Chosen is cream in gold, like a selected segment: orange is PLAY's alone.
                        cards[i].Skin(on ? "seg_on" : "card", on ? 1.0f : 1f);
                        cards[i].Q<Label>("strength-name").style.color = on ? Ui.Brown : Ui.Muted;
                        cards[i].Q<Label>("strength-number").style.color = on ? Ui.Brown : Color.white;
                        if (on) Tween.Scale(cards[i], 0.94f, 1f, 220, Ease.OutBack);
                    }
                }
                for (int i = 0; i < levels.Count; i++)
                {
                    int index = i;
                    var c = new Button(() =>
                    {
                        Feedback.Tap();
                        choice.Level = levels[index].Strength;
                        Mark(index);
                    }) { text = "" };
                    c.style.backgroundColor = Color.clear;
                    c.style.borderLeftWidth = c.style.borderRightWidth = c.style.borderTopWidth = c.style.borderBottomWidth = 0;
                    c.style.flexGrow = 1;
                    c.style.flexBasis = 0;
                    c.style.height = 210;
                    c.style.marginLeft = c.style.marginRight = 6;
                    c.style.paddingTop = 18;
                    c.style.paddingBottom = 30;
                    c.style.alignItems = Align.Center;
                    c.style.justifyContent = Justify.SpaceBetween;
                    var n = Ui.Title(levels[i].Strength.ToString(), 76, Color.white);
                    n.name = "strength-number";
                    c.Add(n);
                    c.Add(Pips(i + 1));
                    var name = Ui.Body(levels[i].Name, 28, Ui.Muted, semibold: true);
                    name.name = "strength-name";
                    c.Add(name);
                    Tween.Pressable(c);
                    cards[i] = c;
                    row.Add(c);
                }
                Mark(NearestChoice(levels, choice.Level));
                sheet.Add(row);
            }

            var play = Ui.KitButton("PLAY", () =>
            {
                Settings.LastLevel = choice.Level;
                start(choice);
            }, Ui.Look.Primary, "play_arrow", 170, 66);
            play.style.marginTop = 52;
            sheet.Add(play);

            Tween.SlideUp(sheet, 1300);
            return screen;
        }

        static long ModeIndex(Mode mode) => mode == Mode.Freestyle ? 0 : mode == Mode.Classic ? 1 : 2;

        static VisualElement Pips(int lit)
        {
            var row = Ui.Row().NoPick();
            for (int i = 0; i < 5; i++)
            {
                var pip = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(i < lit ? Ui.Gold : new Color(0, 0, 0, 0.35f)).Round(7);
                pip.Size(14, 14);
                pip.style.marginLeft = pip.style.marginRight = 3;
                row.Add(pip);
            }
            return row;
        }

        static Label Section(string text)
        {
            var l = Ui.Body(text, 28, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft);
            l.style.letterSpacing = 4;
            l.style.marginTop = 30;
            l.style.marginBottom = 14;
            l.style.marginLeft = 8;
            return l;
        }
    }
}
