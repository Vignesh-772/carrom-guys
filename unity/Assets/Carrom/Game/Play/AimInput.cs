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
            _gesture.Down(pointer, BoardPoint(screen), mm.x, mm.y);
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
            bool drawn = _gesture.Current == AimGesture.Mode.Aiming;
            var shot = _gesture.Up(pointer);
            if (drawn) _board.HideAim();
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
            if (_gesture.Cancel(pointer)) Disarmed();
        }

        /// <summary>The app lost focus: whatever drag was on ends with nothing played.</summary>
        public void CancelDrag()
        {
            if (_gesture.CancelAny()) Disarmed();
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
            int seat = state.SeatOf(state.Turn);
            var start = Layout.StrikerPosition(seat, aim.Place);
            var dirWorld = Layout.SeatToWorld(seat, new V2(aim.DirX, aim.DirY));
            double dl = Math.Sqrt((double)dirWorld.X * dirWorld.X + (double)dirWorld.Y * dirWorld.Y);
            if (dl <= 0) return;
            double dx = dirWorld.X / dl, dy = dirWorld.Y / dl;

            // First coin the striker's circle would touch along the ray.
            double best = double.MaxValue;
            int hit = -1;
            double reach = Params.StrikerRadius + Params.CoinRadius;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                if (!state.Pieces[id].OnBoard) continue;
                double px = state.Pieces[id].X - start.X, py = state.Pieces[id].Y - start.Y;
                double along = px * dx + py * dy;
                if (along <= 0) continue;
                double perp2 = px * px + py * py - along * along;
                if (perp2 > reach * reach) continue;
                double t = along - Math.Sqrt(reach * reach - perp2);
                if (t < best)
                {
                    best = t;
                    hit = id;
                }
            }
            // Otherwise, where it meets the cushion.
            double wall = WallDistance(start, dx, dy, Params.StrikerRadius);
            double travel = Math.Min(best, wall);
            var contact = new V2(start.X + (long)(dx * travel), start.Y + (long)(dy * travel));
            Vector3? deflect = null;
            if (hit >= 0 && best <= wall)
            {
                var coin = state.Pieces[hit].Pos;
                double cx = coin.X - contact.X, cy = coin.Y - contact.Y;
                double cl = Math.Sqrt(cx * cx + cy * cy);
                if (cl > 0)
                {
                    double length = Fixed.Mm(140);
                    deflect = BoardView.ToWorld(new V2(coin.X + (long)(cx / cl * length), coin.Y + (long)(cy / cl * length)));
                }
            }
            _board.ShowAim(BoardView.ToWorld(start), BoardView.ToWorld(contact), deflect, power01, guide);
        }

        static double WallDistance(V2 from, double dx, double dy, long radius)
        {
            double h = Params.BoardHalf - radius;
            double t = double.MaxValue;
            if (dx > 0) t = Math.Min(t, (h - from.X) / dx);
            if (dx < 0) t = Math.Min(t, (-h - from.X) / dx);
            if (dy > 0) t = Math.Min(t, (h - from.Y) / dy);
            if (dy < 0) t = Math.Min(t, (-h - from.Y) / dy);
            return Math.Max(0, t);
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
