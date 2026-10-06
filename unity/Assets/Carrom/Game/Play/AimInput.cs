// Touch to shot. A finger that starts on the striker and moves sideways slides
// it along the baseline; any other drag is a slingshot pull-back — the shot
// goes the opposite way from the finger, harder the further it is pulled.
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
        // The owner found full power came too easily (20 cm of pull, ~270 px): the pull is
        // now stiffer, 30 cm (~400 px on a phone) for full power on a steeper curve.
        public const float MaxPull = 0.30f;  // metres of pull for full power
        public const double PowerCurve = 1.7;
        const float MinPull = 0.012f;    // shorter than this cancels
        const float DecidePixels = 14f;  // movement before a drag commits to place-or-aim
        /// <summary>
        /// How far the aim turns for a turn of the finger round the striker, after the drag
        /// first points it. The aim followed the finger one for one, and on a short pull a
        /// few pixels swung it by degrees (owner, 6 October 2026: too sensitive to aim).
        /// </summary>
        public const double AimGain = 0.5;

        enum Mode { Idle, Undecided, Placing, Aiming }

        readonly BoardView _board;
        readonly Func<Camera> _camera;
        GameState _state;
        int _seat;
        Mode _mode;
        Vector2 _downScreen;
        long _place;
        readonly AimSteering _steer = new AimSteering();
        ShotInput _aim;
        bool _enabled;

        public event Action<ShotInput> Shoot;
        public event Action<ShotInput> AimChanged;
        public event Action<string> Rejected;

        public AimInput(BoardView board, Func<Camera> camera)
        {
            _board = board;
            _camera = camera;
        }

        public bool Enabled => _enabled;
        public long Place => _place;

        public void Begin(GameState state, long place)
        {
            _state = state;
            _seat = state.SeatOf(state.Turn);
            _enabled = true;
            _mode = Mode.Idle;
            SetPlace(place);
        }

        public void End()
        {
            _enabled = false;
            _mode = Mode.Idle;
            _board.HideAim();
            _board.HideStrikerHalo();
        }

        /// <summary>The legal spot closest to the middle of the baseline.</summary>
        public static long DefaultPlace(GameState s)
        {
            long step = Params.Pitch / 8;
            for (long k = 0; k * step <= Params.BaselineHalf; k++)
            {
                if (!s.CheckPlacement(k * step).HasValue) return k * step;
                if (!s.CheckPlacement(-k * step).HasValue) return -k * step;
            }
            return 0;
        }

        /// <summary>Slider input: -1..1 along the baseline.</summary>
        public void SetPlaceNormalised(float t)
        {
            if (!_enabled || _mode == Mode.Aiming) return;
            SetPlace((long)(Mathf.Clamp(t, -1f, 1f) * Params.BaselineHalf));
        }

        public float PlaceNormalised => _place / (float)Params.BaselineHalf;

        void SetPlace(long place)
        {
            _place = Math.Max(-Params.BaselineHalf, Math.Min(Params.BaselineHalf, place));
            var at = Layout.StrikerPosition(_seat, _place);
            _board.ShowStriker(at, !_state.CheckPlacement(_place).HasValue);
        }

        public void PointerDown(Vector2 screen)
        {
            if (!_enabled) return;
            _downScreen = screen;
            _mode = Mode.Undecided;
            _steer.Reset();
            var p = BoardPoint(screen);
            if (p == null) return;
            var striker = Layout.StrikerPosition(_seat, _place);
            double dist = Math.Sqrt(p.Value.Sub(striker).Len2) * BoardView.MetresPerUnit;
            if (dist > BoardView.StrikerRadius * 2.2f) _mode = Mode.Aiming;
        }

        public void PointerMove(Vector2 screen)
        {
            if (!_enabled || _mode == Mode.Idle) return;
            var p = BoardPoint(screen);
            if (p == null) return;
            if (_mode == Mode.Undecided)
            {
                if ((screen - _downScreen).magnitude < DecidePixels) return;
                var localMove = Layout.WorldToSeat(_seat, p.Value.Sub(Layout.StrikerPosition(_seat, _place)));
                _mode = Math.Abs(localMove.X) > Math.Abs(localMove.Y) * 1.5 ? Mode.Placing : Mode.Aiming;
            }
            if (_mode == Mode.Placing)
            {
                var local = Layout.WorldToSeat(_seat, p.Value);
                SetPlace(local.X);
                return;
            }
            UpdateAim(p.Value);
        }

        public void PointerUp(Vector2 screen)
        {
            if (!_enabled) return;
            var mode = _mode;
            _mode = Mode.Idle;
            if (mode != Mode.Aiming) return;
            _board.HideAim();
            if (_aim.Power <= 0) return;
            var error = _state.Validate(_aim);
            if (error.HasValue)
            {
                Rejected?.Invoke(error.Value switch
                {
                    ShotError.Overlap => "Move the striker off the coin",
                    ShotError.BadDirection => "Aim forward",
                    _ => "That shot isn't allowed",
                });
                _aim.Power = 0;
                return;
            }
            var shot = _aim;
            _aim.Power = 0;
            Shoot?.Invoke(shot);
        }

        void UpdateAim(V2 finger)
        {
            var striker = Layout.StrikerPosition(_seat, _place);
            var pull = striker.Sub(finger);
            double pullMetres = Math.Sqrt(pull.Len2) * BoardView.MetresPerUnit;
            if (pullMetres < MinPull)
            {
                _aim.Power = 0;
                _board.HideAim();
                return;
            }
            var local = Layout.WorldToSeat(_seat, pull);
            double angle = _steer.Next(Math.Atan2(local.Y, local.X));
            float power01 = PullFraction(pullMetres);
            _aim = new ShotInput
            {
                Place = _place,
                DirX = (long)Math.Round(Math.Cos(angle) * 100_000),
                DirY = Math.Max(0, (long)Math.Round(Math.Sin(angle) * 100_000)),
                Power = PowerFor(pullMetres),
            };
            ShowGuide(_state, _aim, power01, Services.Settings.AimGuide);
            AimChanged?.Invoke(_aim);
        }

        /// <summary>How far through the full pull a pull of this length is, 0–1.</summary>
        public static float PullFraction(double pullMetres) => Mathf.Clamp01((float)(pullMetres / MaxPull));

        /// <summary>
        /// The shot power (1..MaxPower) for a pull. On the 1.7 curve a typical pot (~21%
        /// power) needs about 40% of the full pull, leaving room for fine control.
        /// </summary>
        public static int PowerFor(double pullMetres) =>
            Math.Max(1, (int)Math.Round(Math.Pow(PullFraction(pullMetres), PowerCurve) * GameState.MaxPower));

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

    /// <summary>
    /// The aim angle for the finger's angle round the striker, both in the seat's frame
    /// (forward is +π/2): a drag's first point sets it, and from then on it turns by
    /// <see cref="AimInput.AimGain"/> of the finger's turn. It never points backwards.
    /// </summary>
    public sealed class AimSteering
    {
        const double Edge = 0.0001;
        double _aim = double.NaN, _last;

        /// <summary>A new drag: its first angle points the aim again.</summary>
        public void Reset() => _aim = double.NaN;

        public double Next(double raw)
        {
            if (double.IsNaN(_aim))
            {
                // Pulling toward the opponent would shoot backwards: start sideways instead.
                _aim = Clamp(raw < -Math.PI / 2 ? Math.PI : raw < 0 ? 0 : raw);
                _last = raw;
                return _aim;
            }
            double delta = raw - _last;
            if (delta > Math.PI) delta -= 2 * Math.PI;
            else if (delta < -Math.PI) delta += 2 * Math.PI;
            _last = raw;
            _aim = Clamp(_aim + delta * AimInput.AimGain);
            return _aim;
        }

        static double Clamp(double a) => Math.Max(Edge, Math.Min(Math.PI - Edge, a));
    }
}
