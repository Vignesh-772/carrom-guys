// Home, game setup and settings. Online and shop screens live beside the
// networking code; everything here works with no account and no network.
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
        public static VisualElement Home(Action vsComputer, Action passAndPlay, Action online, Action shop, Action settings)
        {
            var screen = Ui.Column().Grow().Pad(64);
            screen.style.justifyContent = Justify.SpaceBetween;
            screen.pickingMode = PickingMode.Ignore;

            var title = Ui.Column(
                Ui.Text("CARROM", 150, Ui.Ink, bold: true),
                Ui.Text("GUYS", 96, Ui.Accent, bold: true),
                Ui.Text("Flick. Pocket. Win.", 38, Ui.Muted));
            title.style.marginTop = 80;
            title.pickingMode = PickingMode.Ignore;
            screen.Add(title);

            var menu = Ui.Card();
            menu.Add(Ui.Button("Play vs Computer", vsComputer));
            menu.Add(Ui.Button("Pass & Play", passAndPlay));
            menu.Add(Ui.Button("Play Online", online, primary: false));
            var row = Ui.Row(Ui.Button("Shop", shop, primary: false).Grow(), Ui.Button("Settings", settings, primary: false).Grow());
            row.Q<Button>().style.marginRight = 16;
            menu.Add(row);
            screen.Add(menu);
            return screen;
        }

        public sealed class SetupChoice
        {
            public Mode Mode = Mode.Freestyle;
            public int Players = 2;
            public int Level = Settings.LastLevel;
        }

        /// <summary>Mode, player count and (against the computer) level.</summary>
        public static VisualElement Setup(bool vsComputer, Action<SetupChoice> start, Action back)
        {
            var choice = new SetupChoice();
            var sheet = Ui.Sheet();
            void Render()
            {
                sheet.Clear();
                sheet.Add(Ui.Text(vsComputer ? "Play vs Computer" : "Pass & Play", 60, bold: true));
                sheet.Add(Ui.Text("Game", 34, Ui.Muted, align: TextAnchor.MiddleLeft).Margin(12));
                sheet.Add(Ui.Row(
                    Ui.Chip("Freestyle", choice.Mode == Mode.Freestyle, () => { choice.Mode = Mode.Freestyle; Render(); }),
                    Ui.Chip("Classic", choice.Mode == Mode.Classic, () => { choice.Mode = Mode.Classic; Render(); }),
                    Ui.Chip("Disc Pool", choice.Mode == Mode.DiscPool, () => { choice.Mode = Mode.DiscPool; Render(); })));
                sheet.Add(Ui.Text(Describe(choice.Mode), 30, Ui.Muted).Margin(8));
                sheet.Add(Ui.Text("Players", 34, Ui.Muted, align: TextAnchor.MiddleLeft).Margin(12));
                sheet.Add(Ui.Row(
                    Ui.Chip("2 players", choice.Players == 2, () => { choice.Players = 2; Render(); }),
                    Ui.Chip("4 players", choice.Players == 4, () => { choice.Players = 4; Render(); })));
                if (vsComputer)
                {
                    sheet.Add(Ui.Text("Computer strength", 34, Ui.Muted, align: TextAnchor.MiddleLeft).Margin(12));
                    var levels = Ui.Row();
                    for (int l = 1; l <= 5; l++)
                    {
                        int level = l;
                        levels.Add(Ui.Chip(l.ToString(), choice.Level == l, () => { choice.Level = level; Render(); }));
                    }
                    sheet.Add(levels);
                }
                sheet.Add(Ui.Button("Start", () =>
                {
                    Settings.LastLevel = choice.Level;
                    start(choice);
                }));
                sheet.Add(Ui.Button("Back", back, primary: false));
            }
            Render();
            return sheet;
        }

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
                // the partner (player 2) is a computer too.
                seats[p] = p == 0
                    ? new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local }
                    : new SeatInfo { Name = bots[(p - 1) % bots.Length] + $" ({c.Level})", Kind = SeatKind.Computer, Level = c.Level };
            }
            return seats;
        }

        public static VisualElement SettingsScreen(Action back, Action onQualityChanged, Action account = null)
        {
            var sheet = Ui.Sheet();
            void Render()
            {
                sheet.Clear();
                sheet.Add(Ui.Text("Settings", 60, bold: true));
                sheet.Add(Toggle("Sound", Settings.Sound, v => { Settings.Sound = v; Render(); }));
                sheet.Add(Toggle("Vibration", Settings.Haptics, v => { Settings.Haptics = v; Render(); }));
                sheet.Add(Toggle("Aim guide", Settings.AimGuide, v => { Settings.AimGuide = v; Render(); }));
                sheet.Add(Toggle("Left-handed slider", Settings.LeftHanded, v => { Settings.LeftHanded = v; Render(); }));
                sheet.Add(Ui.Text("Graphics", 34, Ui.Muted, align: TextAnchor.MiddleLeft).Margin(12));
                var q = Ui.Row();
                foreach (Quality level in Enum.GetValues(typeof(Quality)))
                {
                    var l = level;
                    q.Add(Ui.Chip(level.ToString(), Settings.Quality == level, () => { Settings.Quality = l; onQualityChanged?.Invoke(); Render(); }, 30));
                }
                sheet.Add(q);
                sheet.Add(Ui.Text("Server (developers)", 30, Ui.Muted, align: TextAnchor.MiddleLeft).Margin(12));
                var server = new TextField { value = Settings.ServerOverride };
                server.style.fontSize = 34;
                server.style.color = Ui.Ink;
                var input = server.Q(className: TextField.inputUssClassName);
                if (input != null)
                {
                    input.style.backgroundColor = new Color(0, 0, 0, 0.35f);
                    input.style.color = Ui.Ink;
                    input.Round(18).Pad(16);
                }
                server.RegisterValueChangedCallback(e => Settings.ServerOverride = e.newValue.Trim());
                sheet.Add(server);
                sheet.Add(Ui.Text("e.g. http://10.0.2.2:8080 from the Android emulator. Empty = production.", 26, Ui.Muted));
                if (account != null) sheet.Add(Ui.Button("Account", account, primary: false));
                sheet.Add(Ui.Text($"Version {Application.version}", 28, Ui.Muted).Margin(12));
                sheet.Add(Ui.Button("Done", back));
            }
            Render();
            return sheet;
        }

        static VisualElement Toggle(string label, bool on, Action<bool> set)
        {
            var row = Ui.Row();
            row.Add(Ui.Text(label, 40, align: TextAnchor.MiddleLeft).Grow());
            var b = Ui.Chip(on ? "On" : "Off", on, () => set(!on), 34);
            b.style.flexGrow = 0;
            b.style.width = 200;
            row.Add(b);
            return row;
        }
    }
}
