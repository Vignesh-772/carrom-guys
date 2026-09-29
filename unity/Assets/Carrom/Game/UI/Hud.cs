// The in-game overlay: a card per player (name, score or coins pocketed,
// whose turn), a turn timer for online games, the striker placement slider,
// the pause menu and the result sheet.
using System;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public sealed class Hud : IMatchHud
    {
        readonly UiRoot _ui;
        VisualElement _screen, _cards, _timerBar, _placement;
        Label[] _names = Array.Empty<Label>(), _scores = Array.Empty<Label>();
        VisualElement[] _cardBoxes = Array.Empty<VisualElement>();
        Label _hint;
        Action<float> _setSlider;
        IMatchSession _session;
        long _turnEndsAtMs = -1;
        float _turnSeconds;

        public Action OnQuit;
        public Action OnRematch;
        public MatchController Controller;

        public Hud(UiRoot ui) => _ui = ui;

        public VisualElement Screen => _screen;

        public void Bind(IMatchSession session)
        {
            _session = session;
            _screen = new VisualElement().Grow();
            _screen.pickingMode = PickingMode.Ignore;
            _screen.style.justifyContent = Justify.SpaceBetween;

            // Top: player cards and the menu button.
            var top = Ui.Row().Pad(24);
            top.pickingMode = PickingMode.Ignore;
            _cards = Ui.Row().Grow();
            _cards.pickingMode = PickingMode.Ignore;
            int n = session.Seats.Length;
            _names = new Label[n];
            _scores = new Label[n];
            _cardBoxes = new VisualElement[n];
            for (int p = 0; p < n; p++)
            {
                var card = Ui.Column().Bg(Ui.Panel).Round(28).Pad(18).Grow();
                card.Margin(0, 8);
                card.style.borderBottomWidth = 8;
                card.style.borderBottomColor = Color.clear;
                card.pickingMode = PickingMode.Ignore;
                _names[p] = Ui.Text(session.Seats[p].Name, 30, Ui.Muted);
                _scores[p] = Ui.Text("0", 44, Ui.Ink, bold: true);
                card.Add(_names[p]);
                card.Add(_scores[p]);
                _cards.Add(card);
                _cardBoxes[p] = card;
            }
            top.Add(_cards);
            var menu = Ui.Button("II", ShowPause, primary: false, size: 40);
            menu.style.width = 110;
            menu.style.marginLeft = 12;
            top.Add(menu);

            _timerBar = new VisualElement().Bg(Ui.Accent).Round(6);
            _timerBar.style.height = 12;
            _timerBar.style.marginLeft = _timerBar.style.marginRight = 32;
            _timerBar.style.display = DisplayStyle.None;
            _timerBar.pickingMode = PickingMode.Ignore;

            var header = Ui.Column(top, _timerBar);
            header.pickingMode = PickingMode.Ignore;
            _screen.Add(header);

            // Bottom: hint and striker placement.
            var bottom = Ui.Column().Pad(40);
            bottom.pickingMode = PickingMode.Ignore;
            _hint = Ui.Text("", 34, Ui.Muted);
            _hint.style.marginBottom = 12;
            bottom.Add(_hint);
            _placement = Ui.Slider(0.5f, v => Controller?.Aim.SetPlaceNormalised(v * 2 - 1), out _setSlider);
            _placement.style.display = DisplayStyle.None;
            if (Settings.LeftHanded) _placement.style.scale = new Scale(new Vector3(-1, 1, 1));
            bottom.Add(_placement);
            _screen.Add(bottom);

            _screen.schedule.Execute(TickTimer).Every(100);
        }

        public void ShowTurn(int player, long remainingMs, bool localTurn)
        {
            for (int p = 0; p < _cardBoxes.Length; p++)
            {
                _cardBoxes[p].style.borderBottomColor = p == player ? Ui.Accent : Color.clear;
                _cardBoxes[p].style.backgroundColor = p == player ? Ui.PanelLight : Ui.Panel;
            }
            string who = _session.Seats[player].Name;
            _hint.text = localTurn
                ? "Slide to place · pull back from the striker to shoot"
                : _session.Seats[player].Kind == SeatKind.Computer ? $"{who} is thinking…" : $"{who} is aiming…";
            if (remainingMs >= 0)
            {
                _turnSeconds = Mathf.Max(1, remainingMs / 1000f);
                _turnEndsAtMs = NowMs() + remainingMs;
                _timerBar.style.display = DisplayStyle.Flex;
            }
            else
            {
                _turnEndsAtMs = -1;
                _timerBar.style.display = DisplayStyle.None;
            }
        }

        static long NowMs() => (long)(Time.realtimeSinceStartupAsDouble * 1000);

        void TickTimer()
        {
            if (_turnEndsAtMs < 0) return;
            float left = Mathf.Max(0, (_turnEndsAtMs - NowMs()) / 1000f);
            _timerBar.style.width = new Length(left / _turnSeconds * 100f, LengthUnit.Percent);
            _timerBar.style.backgroundColor = left < 5 ? Ui.Bad : Ui.Accent;
        }

        public void ShowScores(GameState s)
        {
            for (int p = 0; p < _scores.Length; p++)
            {
                if (s.Config.Mode == Mode.Freestyle)
                {
                    _scores[p].text = s.Scores[p].ToString();
                }
                else
                {
                    int team = s.TeamOf(p);
                    _scores[p].text = $"{(team == 0 ? "White" : "Black")} {s.OwnPocketed(team)}/9";
                }
            }
        }

        public void Flash(string text) => _ui.Toast(text, 1.4f);

        public void ShowPlacement(bool visible, float normalised)
        {
            _placement.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _setSlider?.Invoke((normalised + 1) / 2);
        }

        void ShowPause()
        {
            var sheet = Ui.Sheet();
            Action close = null;
            sheet.Add(Ui.Text("Paused", 56, bold: true));
            sheet.Add(Ui.Button("Resume", () => close()));
            sheet.Add(Ui.Button(Controller != null && Controller.TopDown ? "Angled view" : "Top view", () =>
            {
                if (Controller != null) Controller.TopDown = !Controller.TopDown;
                close();
            }, primary: false));
            sheet.Add(Ui.Button("Leave game", () =>
            {
                close();
                _session?.Resign();
                OnQuit?.Invoke();
            }, primary: false));
            close = _ui.Push(sheet);
        }

        public void ShowResult(GameOverInfo info, IMatchSession session)
        {
            var sheet = Ui.Sheet();
            string title;
            if (info.Winners == null || info.Winners.Length == 0) title = "Game over";
            else if (session.Viewer >= 0) title = info.Winners.Contains(session.Viewer) ? "You win!" : "You lost";
            else title = string.Join(" & ", info.Winners.Select(w => session.Seats[w].Name)) + " win" + (info.Winners.Length == 1 ? "s" : "") + "!";
            sheet.Add(Ui.Text(title, 72, bold: true));
            if (info.Reason == "resigned") sheet.Add(Ui.Text("by resignation", 34, Ui.Muted));
            if (info.RewardCoins is long coins && coins > 0) sheet.Add(Ui.Text($"+{coins} coins", 44, Ui.Accent, bold: true));
            var s = session.State;
            if (s.Config.Mode == Mode.Freestyle)
                for (int p = 0; p < session.Seats.Length; p++)
                    sheet.Add(Ui.Text($"{session.Seats[p].Name}: {s.Scores[p]}", 38));
            Action close = null;
            if (OnRematch != null) sheet.Add(Ui.Button("Play again", () => { close(); OnRematch(); }));
            sheet.Add(Ui.Button("Home", () => { close(); OnQuit?.Invoke(); }, primary: false));
            close = _ui.Push(sheet);
        }
    }
}
