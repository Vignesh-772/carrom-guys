// The striker's gesture with no screen in it: which finger owns a drag, whether
// the drag slides the striker or pulls a shot, and the shot it arms. AimInput
// feeds it points on the board and finger travel in millimetres of glass, and
// draws what it says. Nothing here may touch the engine: the rules are tested
// without a device (Tests/Progress, also run by dotnet/Carrom.Game.Tests).
//
// Each rule is a way the striker "got stuck" or fired on its own (owner's
// items 5 and 1, October 2026):
//   - one finger owns a drag; another finger is ignored until it lifts (a
//     finger that has not moved yet gives way to it), and a touch the OS takes
//     back (PointerCancel) ends the drag with nothing fired;
//   - a touch is a tap until the finger has really moved (DragMm of glass, so a
//     720p and a 1440p phone feel the same), and a tap never shoots;
//   - slide or pull is decided by the way the finger moved, not by where on the
//     striker it landed, and a slide keeps its grip: the striker moves with the
//     finger instead of jumping under it;
//   - the pull is measured from where the finger landed (PullFromTouchPoint),
//     so a touch far from the striker is not already a hard shot;
//   - no armed shot outlives its own drag.
using System;
using Carrom.Core;

namespace Carrom.Game.Play
{
    public sealed class AimGesture
    {
        // The owner found full power came too easily (20 cm of pull, ~270 px): the pull is
        // now stiffer, 30 cm (~400 px on a phone) for full power on a steeper curve.
        public const float MaxPull = 0.30f;  // metres of pull for full power
        public const double PowerCurve = 1.7;
        /// <summary>A pull shorter than this (metres) arms nothing: back to the start cancels.</summary>
        public const double MinPull = 0.012;
        /// <summary>
        /// How far the aim turns for a turn of the finger, once the pull is long enough to
        /// steer (<see cref="SteerFromPull"/>). The aim followed the finger one for one, and
        /// on a short pull a few pixels swung it by degrees (owner, 6 October 2026: too
        /// sensitive to aim).
        /// </summary>
        public const double AimGain = 0.5;
        /// <summary>
        /// The pull (metres) from which the aim steers at <see cref="AimGain"/>. Shorter, the
        /// aim points straight along the pull: seeded at the first 12 mm, the steering locked
        /// in where the finger happened to land, and a straight pull from 15 mm off the
        /// striker's centre ended 30° off.
        /// </summary>
        public const double SteerFromPull = 0.035;
        /// <summary>
        /// Finger travel on the glass, in millimetres, before a touch is a drag (Android's own
        /// touch slop is 8 dp, 1.27 mm). Less is a tap, and a tap does nothing. It was 14 px:
        /// 15.6 mm of board on a 720p phone, 7.8 mm on a 1440p one.
        /// </summary>
        public const double DragMm = 1.3;
        /// <summary>A drag this many times more sideways than forward or back slides the striker.</summary>
        const double SlideRatio = 1.5;
        /// <summary>
        /// Where a pull is measured from. True: from where the finger landed, a slingshot from
        /// the touch point, so the aim is the way the finger moved and the power is how far.
        /// False: from the striker's centre, as before October 2026, when a touch 25 cm from
        /// the striker was already a 74% shot. The owner's call; flip it here.
        /// </summary>
        public static bool PullFromTouchPoint = true;
        /// <summary>No finger owns the board (UI Toolkit's pointer ids start at 0, the mouse).</summary>
        public const int NoPointer = -1;

        const double MetresPerUnit = 1.0 / (Fixed.UnitsPerMm * 1000.0);
        /// <summary>A touch this close to the striker's centre grabs it; further out it can only pull.</summary>
        static double GrabRadius => Params.StrikerRadius * 2.2;

        public enum Mode
        {
            Idle,
            /// <summary>On the striker, not moved enough yet: a slide or a pull.</summary>
            Undecided,
            /// <summary>Off the striker, not moved enough yet: a pull once it moves, nothing if it lifts.</summary>
            PullPending,
            Placing,
            Aiming,
        }

        public enum Change
        {
            None,
            /// <summary>The striker moved along the baseline.</summary>
            Placed,
            /// <summary>The armed shot changed: draw its guide.</summary>
            Aimed,
            /// <summary>The pull went back under <see cref="MinPull"/>: nothing is armed.</summary>
            AimCleared,
        }

        readonly AimSteering _steer = new AimSteering();
        GameState _state;
        int _seat;
        bool _enabled;
        long _place;
        int _pointer = NoPointer;
        Mode _mode;
        V2 _down;
        double _downMmX, _downMmY;
        long _grab;
        bool _seeded;
        double _pullMetres;
        ShotInput _aim;

        public GameState State => _state;
        public int Seat => _seat;
        public bool Enabled => _enabled;
        public long Place => _place;
        public Mode Current => _mode;
        /// <summary>The finger that owns the drag, or <see cref="NoPointer"/>.</summary>
        public int Pointer => _pointer;
        /// <summary>The shot a lift would play now (Power 0: none).</summary>
        public ShotInput Aim => _aim;
        public bool Armed => _aim.Power > 0;
        /// <summary>The pull's length in metres at the last move.</summary>
        public double PullMetres => _pullMetres;
        /// <summary>The HUD's slider may move the striker: not while a pull is drawn.</summary>
        public bool CanSlide => _enabled && _mode != Mode.Aiming;
        /// <summary>The owning finger has moved past a tap: it is sliding or pulling.</summary>
        public bool Dragging => _mode == Mode.Placing || _mode == Mode.Aiming;

        /// <summary>A local turn: the striker at <paramref name="place"/>, nothing held, nothing armed.</summary>
        public void Begin(GameState state, long place)
        {
            _state = state;
            _seat = state.SeatOf(state.Turn);
            _enabled = true;
            Release();
            SetPlace(place);
        }

        /// <summary>The same turn with a newer copy of the state (a reconnect): the drag and the spot stay.</summary>
        public void Refresh(GameState state)
        {
            _state = state;
            _seat = state.SeatOf(state.Turn);
        }

        public void End()
        {
            _enabled = false;
            Release();
        }

        public void SetPlace(long place) => _place = Math.Max(-Params.BaselineHalf, Math.Min(Params.BaselineHalf, place));

        /// <param name="board">Where the finger is on the board (null: off it).</param>
        /// <param name="mmX">Where the finger is on the glass, millimetres (any origin).</param>
        /// <returns>The touch now owns the drag.</returns>
        public bool Down(int pointer, V2? board, double mmX, double mmY)
        {
            if (!_enabled || board == null) return false;
            // Another finger is dragging: it keeps the drag. One that has only touched down (a
            // thumb resting on the glass, a palm) gives way, or a hand holding the phone would
            // lock the board until it lifted. The same id again means its lift never came: start over.
            if (_pointer != NoPointer && pointer != _pointer && Dragging) return false;
            _pointer = pointer;
            Clear();
            _down = board.Value;
            _downMmX = mmX;
            _downMmY = mmY;
            var striker = Layout.StrikerPosition(_seat, _place);
            double ox = _down.X - striker.X, oy = _down.Y - striker.Y;
            _grab = Layout.WorldToSeat(_seat, _down).X - _place;
            _mode = Math.Sqrt(ox * ox + oy * oy) <= GrabRadius ? Mode.Undecided : Mode.PullPending;
            return true;
        }

        public Change Move(int pointer, V2? board, double mmX, double mmY)
        {
            if (!_enabled || pointer != _pointer || _mode == Mode.Idle || board == null) return Change.None;
            var p = board.Value;
            if (_mode == Mode.Undecided || _mode == Mode.PullPending)
            {
                double dx = mmX - _downMmX, dy = mmY - _downMmY;
                if (dx * dx + dy * dy < DragMm * DragMm) return Change.None;
                _mode = _mode == Mode.PullPending ? Mode.Aiming : Decide(Layout.WorldToSeat(_seat, p.Sub(_down)));
            }
            if (_mode == Mode.Placing)
            {
                SetPlace(Layout.WorldToSeat(_seat, p).X - _grab);
                return Change.Placed;
            }
            return Pull(p);
        }

        /// <summary>What a lift came to, for the match's counters (match_end's ignored_taps and aim_aborts).</summary>
        public enum Lift
        {
            /// <summary>Not this finger's, or a slide of the striker: nothing to count.</summary>
            None,
            Shot,
            /// <summary>A touch that never moved far enough to slide or pull: a tap plays nothing.</summary>
            IgnoredTap,
            /// <summary>A pull let go, or taken back by the OS, with no shot armed.</summary>
            AbortedAim,
        }

        /// <summary>
        /// A lift from <paramref name="before"/> (the mode as the finger lifted) that played
        /// <paramref name="shot"/>, or nothing. Taps and abandoned pulls are how a player
        /// shows the gesture is not doing what they meant.
        /// </summary>
        public static Lift Lifted(Mode before, ShotInput? shot) =>
            shot != null ? Lift.Shot
            : before == Mode.Undecided || before == Mode.PullPending ? Lift.IgnoredTap
            : before == Mode.Aiming ? Lift.AbortedAim
            : Lift.None;

        /// <summary>The finger lifted: the shot to play, if this finger drew one.</summary>
        public ShotInput? Up(int pointer)
        {
            if (_pointer == NoPointer || pointer != _pointer) return null;
            var mode = _mode;
            var aim = _aim;
            Release();
            if (!_enabled || mode != Mode.Aiming || aim.Power <= 0) return null;
            return aim;
        }

        /// <summary>The OS took the touch back: the drag ends and nothing is played.</summary>
        public bool Cancel(int pointer)
        {
            if (_pointer == NoPointer || pointer != _pointer) return false;
            Release();
            return true;
        }

        /// <summary>The app lost focus mid-drag: whichever finger held it, the drag is over.</summary>
        public bool CancelAny() => Cancel(_pointer);

        /// <summary>Slide or pull, from the drag so far in the seat's frame (+y toward the opponent).</summary>
        public static Mode Decide(V2 drag) => Math.Abs((double)drag.X) > Math.Abs((double)drag.Y) * SlideRatio ? Mode.Placing : Mode.Aiming;

        Change Pull(V2 finger)
        {
            var anchor = PullFromTouchPoint ? _down : Layout.StrikerPosition(_seat, _place);
            var pull = anchor.Sub(finger);
            // In doubles: a finger near the horizon meets the board's plane far off, and its square overflows a long.
            double px = pull.X, py = pull.Y;
            double metres = Math.Sqrt(px * px + py * py) * MetresPerUnit;
            _pullMetres = metres;
            if (metres < MinPull)
            {
                Clear();
                return Change.AimCleared;
            }
            var local = Layout.WorldToSeat(_seat, pull);
            // Until the pull is long enough to mean something the aim points straight along it;
            // from there on the steering takes hold.
            if (!_seeded) _steer.Reset();
            double angle = _steer.Next(Math.Atan2(local.Y, local.X));
            if (metres >= SteerFromPull) _seeded = true;
            _aim = new ShotInput
            {
                Place = _place,
                DirX = (long)Math.Round(Math.Cos(angle) * 100_000),
                DirY = Math.Max(0, (long)Math.Round(Math.Sin(angle) * 100_000)),
                Power = PowerFor(metres),
            };
            return Change.Aimed;
        }

        void Release()
        {
            _pointer = NoPointer;
            _mode = Mode.Idle;
            Clear();
        }

        void Clear()
        {
            _aim = default;
            _seeded = false;
            _pullMetres = 0;
            _steer.Reset();
        }

        /// <summary>How far through the full pull a pull of this length is, 0–1.</summary>
        public static float PullFraction(double pullMetres) => (float)Math.Max(0.0, Math.Min(1.0, pullMetres / MaxPull));

        /// <summary>
        /// The shot power (1..MaxPower) for a pull. On the 1.7 curve a typical pot (~21%
        /// power) needs about 40% of the full pull, leaving room for fine control.
        /// </summary>
        public static int PowerFor(double pullMetres) =>
            Math.Max(1, (int)Math.Round(Math.Pow(PullFraction(pullMetres), PowerCurve) * GameState.MaxPower));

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

        /// <summary>
        /// Screen pixels per millimetre of glass. Screen.dpi is 0 where the platform cannot
        /// tell and nonsense on a few Android builds; then the screen's short side is taken
        /// as a phone's, 68 mm.
        /// </summary>
        public static double PixelsPerMm(float dpi, int width, int height)
        {
            if (dpi >= 72f && dpi <= 1000f) return dpi / 25.4;
            int side = Math.Min(width, height);
            return side > 0 ? side / 68.0 : 160 / 25.4;
        }
    }

    /// <summary>
    /// The aim angle for the pull's angle, both in the seat's frame (forward is +π/2): the
    /// first angle sets it, and from then on it turns by <see cref="AimGesture.AimGain"/>
    /// of the pull's turn. It never points backwards.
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
            _aim = Clamp(_aim + delta * AimGesture.AimGain);
            return _aim;
        }

        static double Clamp(double a) => Math.Max(Edge, Math.Min(Math.PI - Edge, a));
    }
}
