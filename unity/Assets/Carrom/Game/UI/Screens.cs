// The entry points App calls for home, setup and settings. The screens
// themselves live in HomeScreen, SetupSheet and friends; everything here works
// with no account and no network.
using System;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Screens
    {
        static HomeScreen.Actions _home;

        public static VisualElement Home(Action vsComputer, Action passAndPlay, Action online, Action shop, Action settings)
        {
            _home = new HomeScreen.Actions { VsComputer = vsComputer, PassAndPlay = passAndPlay, Online = online, Shop = shop, Settings = settings };
            return HomeScreen.Build(_home);
        }

        /// <summary>A still copy of the lobby to sit behind sheets opened from it.</summary>
        static VisualElement LobbyBehind() => _home == null ? null : HomeScreen.Build(_home);

        public sealed class SetupChoice
        {
            public Mode Mode = Mode.Freestyle;
            public int Players = 2;
            /// <summary>Computer strength, 1–10.</summary>
            public int Level = Settings.LastLevel;
        }

        /// <summary>Mode, player count and (against the computer) strength.</summary>
        public static VisualElement Setup(bool vsComputer, Action<SetupChoice> start, Action back) =>
            SetupSheet.Build(vsComputer, start, back, LobbyBehind());

        public static string Describe(Mode mode) => mode switch
        {
            Mode.Freestyle => "Pocket any coin. White 20, black 10, queen 50 once covered. First to 160.",
            Mode.Classic => "Pocket your own colour. The queen must be covered, and only after your first coin.",
            _ => "Pocket your colour, then cover the queen. Relaxed classic rules.",
        };

        public static SeatInfo[] Seats(SetupChoice c, bool vsComputer)
        {
            var seats = new SeatInfo[c.Players];
            string[] names = { Settings.PlayerName, "Player 2", "Player 3", "Player 4" };
            string[] bots = { "Chotu", "Munna", "Guddu" };
            for (int p = 0; p < c.Players; p++)
            {
                if (!vsComputer)
                {
                    seats[p] = new SeatInfo { Name = names[p], Kind = SeatKind.Local };
                    continue;
                }
                // Against the computer the human is player 0; in 4-player Classic
                // the partner (player 2) is a computer too. The HUD shows the strength.
                seats[p] = p == 0
                    ? new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local }
                    : new SeatInfo { Name = bots[(p - 1) % bots.Length], Kind = SeatKind.Computer, Level = c.Level };
            }
            return seats;
        }

        public static VisualElement SettingsScreen(Action back, Action onQualityChanged, Action account = null)
        {
            var screen = new VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            var behind = LobbyBehind();
            if (behind != null)
            {
                behind.pickingMode = PickingMode.Ignore;
                behind.SetEnabled(false);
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
            var ribbon = Widgets.Ribbon("SETTINGS", "blue", 700, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -76;
            ribbon.style.left = new Length(50, LengthUnit.Percent);
            ribbon.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            sheet.hierarchy.Add(ribbon);

            sheet.Add(Toggle("volume_up", "Sound", Settings.Sound, v => Settings.Sound = v));
            sheet.Add(Toggle("vibration", "Vibration", Settings.Haptics, v => Settings.Haptics = v));
            sheet.Add(Toggle("my_location", "Aim guide", Settings.AimGuide, v => Settings.AimGuide = v));
            sheet.Add(Toggle("swap_horiz", "Left-handed slider", Settings.LeftHanded, v => Settings.LeftHanded = v));

            sheet.Add(Section("GRAPHICS"));
            var levels = (Quality[])Enum.GetValues(typeof(Quality));
            var names = Array.ConvertAll(levels, q => q.ToString());
            sheet.Add(Ui.Segmented(names, Math.Max(0, Array.IndexOf(levels, Settings.Quality)), i =>
            {
                Settings.Quality = levels[i];
                onQualityChanged?.Invoke();
            }, 96, 34));

            sheet.Add(Section("SERVER (DEVELOPERS)"));
            var server = new TextField { value = Settings.ServerOverride };
            server.style.fontSize = 32;
            server.style.color = Ui.Ink;
            server.style.marginLeft = server.style.marginRight = 0;
            var input = server.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.color = Ui.Ink;
                input.style.backgroundColor = Color.clear;
                input.style.height = 92;
                input.Pad(0, 30);
                input.Skin("well", 0.92f);
                input.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            server.RegisterValueChangedCallback(e => Settings.ServerOverride = e.newValue.Trim());
            sheet.Add(server);
            var hint = Ui.Body("e.g. http://10.0.2.2:8080 from the Android emulator. Empty = production.", 24, Ui.Dim);
            hint.style.marginTop = 8;
            sheet.Add(hint);

            var row = Ui.Row();
            row.style.marginTop = 40;
            if (account != null)
            {
                var acc = Ui.KitButton("Account", account, Ui.Look.Cream, "person", 140, 44);
                acc.style.flexGrow = 1;
                acc.style.flexBasis = 0;
                acc.style.marginRight = 20;
                row.Add(acc);
            }
            var done = Ui.KitButton("DONE", back, Ui.Look.Primary, "check", 140, 48);
            done.style.flexGrow = 1;
            done.style.flexBasis = 0;
            row.Add(done);
            sheet.Add(row);
            var version = Ui.Body($"Version {Application.version}", 24, Ui.Dim);
            version.style.marginTop = 20;
            sheet.Add(version);
            screen.Add(sheet);
            Tween.SlideUp(sheet, 1400);
            return screen;
        }

        static VisualElement Toggle(string icon, string label, bool on, Action<bool> set)
        {
            var row = Ui.Row();
            row.style.height = 112;
            row.style.borderBottomWidth = 2;
            row.style.borderBottomColor = new Color(0, 0, 0, 0.25f);
            row.Add(Ui.Icon(icon, 52, Ui.Gold));
            var text = Ui.Body(label, 38, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
            text.style.marginLeft = 26;
            row.Add(text);
            row.Add(Ui.Toggle(on, set));
            return row;
        }

        static Label Section(string text)
        {
            var l = Ui.Body(text, 26, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft);
            l.style.letterSpacing = 4;
            l.style.marginTop = 34;
            l.style.marginBottom = 14;
            return l;
        }
    }
}
