// The game choice the offline setup sheet and online room creation share: the
// mode, a line about it, and 2, 3 or 4 players, kept playable together.
// Classic and Disc Pool are white against black with partners opposite, so 3
// players is Freestyle only (GameConfig.IsSupported, the one count rule both
// cores and the server ask). Picking 3 switches the mode to Freestyle; under
// Classic or Disc Pool the 3 is dimmed with a short note, and picking one of
// them with 3 chosen moves the count to 4, so nobody at the table is left out.
using System;
using Carrom.Core;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class GamePicker
    {
        public static readonly Mode[] Modes = { Mode.Freestyle, Mode.Classic, Mode.DiscPool };
        public static readonly string[] ModeNames = { "Freestyle", "Classic", "Disc Pool" };
        public static readonly int[] Counts = { 2, 3, 4 };

        /// <summary>Under the players while 3 is ruled out.</summary>
        public const string ThreeIsFreestyleOnly = "3 players play Freestyle only.";

        /// <summary>The mode once <paramref name="players"/> are picked: kept when that many can play it, else Freestyle.</summary>
        public static Mode ModeFor(Mode mode, int players) => new GameConfig(mode, players).IsSupported ? mode : Mode.Freestyle;

        /// <summary>The count once <paramref name="mode"/> is picked: kept when it can be played by that many, else 4.</summary>
        public static int PlayersFor(Mode mode, int players) => new GameConfig(mode, players).IsSupported ? players : 4;

        /// <summary>The pickers and their lines, for a screen to lay out as it likes.</summary>
        public sealed class Parts
        {
            public VisualElement ModePicker;
            public Label Describe;
            public VisualElement PlayerPicker;
            /// <summary>Shown only while 3 is dimmed.</summary>
            public Label Note;
        }

        /// <summary>
        /// Builds the coupled pickers from a starting choice (made playable first);
        /// <paramref name="changed"/> hears every new pair, always one that can be played.
        /// </summary>
        public static Parts Build(Mode mode, int players, Action<Mode, int> changed)
        {
            if (Array.IndexOf(Counts, players) < 0) players = 2;
            players = PlayersFor(mode, players);
            var parts = new Parts();
            parts.Describe = Ui.Body(Ui.NoOrphan(Screens.Describe(mode)), 30, Ui.Muted);
            parts.Note = Ui.Body(ThreeIsFreestyleOnly, 28, Ui.Dim, semibold: true);
            parts.Note.name = "three-players-note";
            parts.Note.style.marginTop = 10;

            Action<int> selectMode = null, selectPlayers = null;
            Action<int, bool> dimPlayers = null;
            void Show()
            {
                bool threeOut = !new GameConfig(mode, 3).IsSupported;
                dimPlayers?.Invoke(Array.IndexOf(Counts, 3), threeOut);
                parts.Note.style.display = threeOut ? DisplayStyle.Flex : DisplayStyle.None;
                parts.Describe.text = Ui.NoOrphan(Screens.Describe(mode));
            }

            parts.ModePicker = Ui.Segmented(ModeNames, Math.Max(0, Array.IndexOf(Modes, mode)), i =>
            {
                mode = Modes[i];
                int fitted = PlayersFor(mode, players);
                if (fitted != players)
                {
                    players = fitted;
                    selectPlayers?.Invoke(Array.IndexOf(Counts, players));
                }
                Show();
                changed?.Invoke(mode, players);
            }, out selectMode, out _);
            parts.PlayerPicker = Ui.Segmented(Array.ConvertAll(Counts, n => $"{n} Players"), Array.IndexOf(Counts, players), i =>
            {
                players = Counts[i];
                var fitted = ModeFor(mode, players);
                if (fitted != mode)
                {
                    mode = fitted;
                    selectMode?.Invoke(Array.IndexOf(Modes, mode));
                }
                Show();
                changed?.Invoke(mode, players);
            }, out selectPlayers, out dimPlayers);
            Show();
            return parts;
        }
    }
}
