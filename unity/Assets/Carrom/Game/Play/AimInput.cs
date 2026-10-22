// Touch to shot. A finger that starts on the striker and moves sideways slides
// it along the baseline; any other drag is a slingshot pull-back — the shot
// goes the opposite way from the finger, harder the further it is pulled.
// The rules (which finger, slide or pull, what a tap does, where the pull is
// measured from: AimGesture.PullFromTouchPoint) are AimGesture's; this turns
// screen pixels into board points and millimetres of glass, and draws.
//
// Everything is converted to the integers the simulation takes before it is
// shown or sent, so the guide the player sees is the shot that is played.
using System;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Play
{
    public sealed class AimInput
    {
        public const float MaxPull = AimGesture.MaxPull;
        public const double AimGain = AimGesture.AimGain;
        /// <summary>The pointer the overloads without one stand for: UI Toolkit's mouse.</summary>
        public const int MousePointer = 0;

        readonly BoardView _board;
        readonly Func<Camera> _camera;
        readonly AimGesture _gesture = new AimGesture();

        public event Action<ShotInput> Shoot;
        public event Action<ShotInput> AimChanged;
        public event Action<string> Rejected;

        public AimInput(BoardView board, Func<Camera> camera)
        {
            _board = board;
            _camera = camera;
        }

        public bool Enabled => _gesture.Enabled;
        public long Place => _gesture.Place;
        /// <summary>A finger on the board is sliding the striker or pulling a shot.</summary>
        public bool Dragging => _gesture.Dragging;
        /// <summary>A lift now would play a shot.</summary>
        public bool Armed => _gesture.Armed;

        public void Begin(GameState state, long place)
        {
            _gesture.Begin(state, place);
            _board.HideAim();
            ShowStriker();
        }

        /// <summary>The same turn again with a newer state (a reconnect): the drag and the striker's spot stay.</summary>
        public void Refresh(GameState state)
        {
            if (!_gesture.Enabled) return;
            _gesture.Refresh(state);
            ShowStriker();
        }

        public void End()
        {
            _gesture.End();
            _board.HideAim();
            _board.HideStrikerHalo();
        }

        /// <summary>The legal spot closest to the middle of the baseline.</summary>
        public static long DefaultPlace(GameState s) => AimGesture.DefaultPlace(s);

        /// <summary>Slider input: -1..1 along the baseline.</summary>
        public void SetPlaceNormalised(float t)
        {
            if (!_gesture.CanSlide) return;
            _gesture.SetPlace((long)(Mathf.Clamp(t, -1f, 1f) * Params.BaselineHalf));
            ShowStriker();
        }

        public float PlaceNormalised => _gesture.Place / (float)Params.BaselineHalf;

        void ShowStriker()
        {
            var state = _gesture.State;
            if (state == null) return;
            var at = Layout.StrikerPosition(_gesture.Seat, _gesture.Place);
            _board.ShowStriker(at, !state.CheckPlacement(_gesture.Place).HasValue);
        }

        public void PointerDown(Vector2 screen) => PointerDown(MousePointer, screen);
        public void PointerMove(Vector2 screen) => PointerMove(MousePointer, screen);
        public void PointerUp(Vector2 screen) => PointerUp(MousePointer, screen);

        public void PointerDown(int pointer, Vector2 screen)
        {
            var mm = Millimetres(screen);
            // A touch that is taken starts with nothing armed. If it took over a drawn pull (the
            // same finger again after a lift that never came), that pull's guide goes too: left
            // up, it showed a shot that a lift would not play.
            if (_gesture.Down(pointer, BoardPoint(screen), mm.x, mm.y)) _board.HideAim();
        }

        public void PointerMove(int pointer, Vector2 screen)
        {
            if (pointer != _gesture.Pointer) return;
            var mm = Millimetres(screen);
            switch (_gesture.Move(pointer, BoardPoint(screen), mm.x, mm.y))
            {
                case AimGesture.Change.Placed:
                    ShowStriker();
                    break;
                case AimGesture.Change.Aimed:
                    var aim = _gesture.Aim;
                    ShowGuide(_gesture.State, aim, AimGesture.PullFraction(_gesture.PullMetres), Services.Settings.AimGuide);
                    AimChanged?.Invoke(aim);
                    break;
                case AimGesture.Change.AimCleared:
                    _board.HideAim();
                    break;
            }
        }

        public void PointerUp(int pointer, Vector2 screen)
        {
            if (pointer != _gesture.Pointer) return;
            var before = _gesture.Current;
            bool drawn = before == AimGesture.Mode.Aiming;
            var shot = _gesture.Up(pointer);
            if (drawn) _board.HideAim();
            Counted(AimGesture.Lifted(before, shot));
            if (shot == null) return;
            var error = _gesture.State.Validate(shot.Value);
            if (error.HasValue)
            {
                Rejected?.Invoke(error.Value switch
                {
                    ShotError.Overlap => "Move the striker off the coin",
                    ShotError.BadDirection => "Aim forward",
                    _ => "That shot isn't allowed",
                });
                return;
            }
            Shoot?.Invoke(shot.Value);
        }

        /// <summary>The OS took the touch back (a notification, the shade, a call): the drag ends, nothing is played.</summary>
        public void PointerCancel(int pointer)
        {
            var before = _gesture.Current;
            if (!_gesture.Cancel(pointer)) return;
            if (before == AimGesture.Mode.Aiming) Counted(AimGesture.Lift.AbortedAim);
            Disarmed();
        }

        /// <summary>The app lost focus: whatever drag was on ends with nothing played.</summary>
        public void CancelDrag()
        {
            var before = _gesture.Current;
            if (!_gesture.CancelAny()) return;
            if (before == AimGesture.Mode.Aiming) Counted(AimGesture.Lift.AbortedAim);
            Disarmed();
        }

        // Into the match's match_end (telemetry; nothing where none runs).
        static void Counted(AimGesture.Lift lift)
        {
            if (lift == AimGesture.Lift.IgnoredTap) GameEvents.Count("ignored_taps");
            else if (lift == AimGesture.Lift.AbortedAim) GameEvents.Count("aim_aborts");
        }

        void Disarmed()
        {
            _board.HideAim();
            if (_gesture.Enabled) ShowStriker();
        }

        /// <summary>How far through the full pull a pull of this length is, 0–1.</summary>
        public static float PullFraction(double pullMetres) => AimGesture.PullFraction(pullMetres);

        /// <summary>
        /// The shot power (1..MaxPower) for a pull. On the 1.7 curve a typical pot (~21%
        /// power) needs about 40% of the full pull, leaving room for fine control.
        /// </summary>
        public static int PowerFor(double pullMetres) => AimGesture.PowerFor(pullMetres);

        /// <summary>Draw the guide for any shot — ours while aiming, or someone else's aim relayed to us.</summary>
        public void ShowGuide(GameState state, ShotInput aim, float power01, bool guide = true)
        {
            var line = AimGuide.Predict(state, aim);
            if (line == null) return;
            var l = line.Value;
            Vector3? deflect = l.DeflectTo.HasValue ? BoardView.ToWorld(l.DeflectTo.Value) : (Vector3?)null;
            _board.ShowAim(BoardView.ToWorld(l.Start), BoardView.ToWorld(l.Contact), deflect, power01, guide, unsure: l.Unsure);
        }

        /// <summary>Screen pixels to millimetres of glass, from the screen's own density.</summary>
        static Vector2 Millimetres(Vector2 screen)
        {
            float perMm = (float)AimGesture.PixelsPerMm(Screen.dpi, Screen.width, Screen.height);
            return screen / perMm;
        }

        V2? BoardPoint(Vector2 screen)
        {
            var cam = _camera();
            if (cam == null) return null;
            var ray = cam.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (!plane.Raycast(ray, out float enter)) return null;
            return BoardView.ToBoard(ray.GetPoint(enter));
        }
    }
}
