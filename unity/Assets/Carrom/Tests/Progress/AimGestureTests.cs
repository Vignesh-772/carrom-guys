// The striker's gesture (AimGesture), after "the striker gets stuck and doesn't
// respond" and "random full-power strikes" (owner, October 2026): which finger
// owns a drag, what a tap does, slide or pull, and where a pull is measured
// from. Engine-free: also run by dotnet/Carrom.Game.Tests in tool/check.sh.
using System;
using Carrom.Core;
using Carrom.Game.Play;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class AimGestureTests
    {
        /// <summary>Board millimetres per millimetre of glass: a 1080-px-wide phone at about 400 dpi.</summary>
        const double BoardPerGlass = 11.0;

        static readonly double StrikerY = -Params.BaselineOffset / (double)Fixed.UnitsPerMm;

        /// <summary>A finger on seat 0's view of the board, at board millimetres (x right, y toward the opponent).</summary>
        sealed class Finger
        {
            readonly AimGesture _g;
            public readonly int Id;

            public Finger(AimGesture g, int id)
            {
                _g = g;
                Id = id;
            }

            static V2 Board(double x, double y) => new V2((long)Math.Round(x * Fixed.UnitsPerMm), (long)Math.Round(y * Fixed.UnitsPerMm));

            public bool Down(double x, double y) => _g.Down(Id, Board(x, y), x / BoardPerGlass, y / BoardPerGlass);
            public AimGesture.Change Move(double x, double y) => _g.Move(Id, Board(x, y), x / BoardPerGlass, y / BoardPerGlass);
            public ShotInput? Up() => _g.Up(Id);

            /// <summary>Moves in even steps of about 5 mm, as a real drag reports.</summary>
            public AimGesture.Change DragTo(double fromX, double fromY, double x, double y)
            {
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((x - fromX) * (x - fromX) + (y - fromY) * (y - fromY)) / 5));
                var last = AimGesture.Change.None;
                for (int k = 1; k <= steps; k++) last = Move(fromX + (x - fromX) * k / steps, fromY + (y - fromY) * k / steps);
                return last;
            }
        }

        static AimGesture Turn(out GameState state)
        {
            state = new GameState(new GameConfig(Mode.Freestyle, 2));
            var g = new AimGesture();
            g.Begin(state, 0);
            return g;
        }

        static double AimDegrees(ShotInput aim) => Math.Atan2(aim.DirY, aim.DirX) * 180 / Math.PI;

        static void BothWays(Action body)
        {
            bool saved = AimGesture.PullFromTouchPoint;
            try
            {
                foreach (var fromTouch in new[] { true, false })
                {
                    AimGesture.PullFromTouchPoint = fromTouch;
                    body();
                }
            }
            finally
            {
                AimGesture.PullFromTouchPoint = saved;
            }
        }

        [Test]
        public void ATapAnywhereOnTheBoardNeverShoots()
        {
            BothWays(() =>
            {
                var spots = new (double x, double y, string where)[]
                {
                    (0, 0, "the board centre"),
                    (0, StrikerY - 60, "60 mm behind the striker"),
                    (100, 300, "the far side"),
                    (-150, StrikerY + 120, "beside the pack"),
                    (8, StrikerY - 5, "the striker itself"),
                };
                foreach (var (x, y, where) in spots)
                {
                    var g = Turn(out _);
                    var f = new Finger(g, 1);
                    Assert.That(f.Down(x, y), Is.True, $"a touch on {where} is taken");
                    // A finger resting on glass shakes by a pixel or two: under half a millimetre.
                    f.Move(x + 4, y - 3);
                    f.Move(x - 3, y + 4);
                    Assert.That(g.Armed, Is.False, $"jitter on {where} arms nothing (pull from touch point: {AimGesture.PullFromTouchPoint})");
                    Assert.That(f.Up(), Is.Null, $"a tap on {where} never shoots (pull from touch point: {AimGesture.PullFromTouchPoint}); a tap on the centre played 743/1000");
                }
            });
        }

        [Test]
        public void AFarTouchArmsOnlyAfterARealDragOfTheGlass()
        {
            var g = Turn(out _);
            var f = new Finger(g, 1);
            f.Down(0, 0);
            Assert.That(f.Move(0, -AimGesture.DragMm * 0.8 * BoardPerGlass), Is.EqualTo(AimGesture.Change.None), "under DragMm of glass the touch is still a tap");
            Assert.That(g.Armed, Is.False, "and nothing is armed");
            Assert.That(f.Move(0, -AimGesture.DragMm * 2 * BoardPerGlass), Is.EqualTo(AimGesture.Change.Aimed), "past it the touch pulls");
        }

        [Test]
        public void AFarTouchPullsFromWhereItLanded()
        {
            bool saved = AimGesture.PullFromTouchPoint;
            try
            {
                AimGesture.PullFromTouchPoint = true;
                var g = Turn(out _);
                var f = new Finger(g, 1);
                f.Down(0, StrikerY + 150);
                f.DragTo(0, StrikerY + 150, 0, StrikerY + 90);
                Assert.That(g.Aim.Power, Is.EqualTo(AimGesture.PowerFor(0.060)).Within(1),
                    "60 mm of pull from where the finger landed is a 60 mm shot, wherever it landed (a touch 150 mm from the striker is not already a hard shot)");
                Assert.That(AimDegrees(g.Aim), Is.EqualTo(90).Within(0.5), "and it goes the way the finger was pulled from");

                AimGesture.PullFromTouchPoint = false;
                g = Turn(out _);
                f = new Finger(g, 1);
                f.Down(0, StrikerY + 150);
                f.DragTo(0, StrikerY + 150, 0, StrikerY + 90);
                Assert.That(g.Aim.Power, Is.EqualTo(AimGesture.PowerFor(0.090)).Within(1),
                    "with the switch off the pull is from the striker's centre, as before");
            }
            finally
            {
                AimGesture.PullFromTouchPoint = saved;
            }
        }

        [Test]
        public void ASecondFingerNeitherTakesOverNorEndsTheDrag()
        {
            BothWays(() =>
            {
                var g = Turn(out _);
                var index = new Finger(g, 1);
                var thumb = new Finger(g, 2);
                index.Down(5, StrikerY + 5);
                Assert.That(index.DragTo(5, StrikerY + 5, 35, StrikerY + 5), Is.EqualTo(AimGesture.Change.Placed), "the index finger slides the striker");
                long place = g.Place;

                Assert.That(thumb.Down(-200, 100), Is.False, "a second finger landing mid-drag is not taken");
                Assert.That(thumb.Move(-200, 20), Is.EqualTo(AimGesture.Change.None), "its moves do nothing");
                Assert.That(g.Current, Is.EqualTo(AimGesture.Mode.Placing), "and the slide is still a slide");
                Assert.That(g.Place, Is.EqualTo(place), "with the striker where the index finger left it");
                Assert.That(thumb.Up(), Is.Null, "its lift plays nothing");
                Assert.That(index.Move(55, StrikerY + 5), Is.EqualTo(AimGesture.Change.Placed), "its lift did not end the index finger's drag");
                Assert.That(g.Place, Is.GreaterThan(place), "which still moves the striker");

                // The same while pulling: the other finger cannot fire or bend the shot.
                g = Turn(out _);
                index = new Finger(g, 1);
                thumb = new Finger(g, 2);
                index.Down(0, StrikerY);
                index.DragTo(0, StrikerY, 0, StrikerY - 120);
                var armed = g.Aim;
                thumb.Down(150, 200);
                thumb.Move(150, 120);
                Assert.That(thumb.Up(), Is.Null, "a second finger's lift never fires the pull");
                Assert.That(g.Aim.Power, Is.EqualTo(armed.Power), "nor changes it");
                var shot = index.Up();
                Assert.That(shot.HasValue && shot.Value.Power == armed.Power, Is.True, "the pulling finger's lift plays its own pull");
            });
        }

        [Test]
        public void MatchEndCountsATapAndAnUnarmedPullButNotAShotOrASlide()
        {
            // match_end's ignored_taps and aim_aborts (telemetry): how often the gesture did not
            // do what the player meant. AimInput reports what Lifted says.
            var g = Turn(out _);
            var f = new Finger(g, 1);
            f.Down(0, 0);
            var before = g.Current;
            Assert.That(AimGesture.Lifted(before, f.Up()), Is.EqualTo(AimGesture.Lift.IgnoredTap), "a tap that played nothing is an ignored tap");

            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 120);
            before = g.Current;
            var shot = f.Up();
            Assert.That(shot, Is.Not.Null, "a long pull plays");
            Assert.That(AimGesture.Lifted(before, shot), Is.EqualTo(AimGesture.Lift.Shot), "a shot is no failure of the gesture");

            g = Turn(out _);
            f = new Finger(g, 1);
            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 60);
            f.DragTo(0, StrikerY - 60, 0, StrikerY);
            before = g.Current;
            Assert.That(before, Is.EqualTo(AimGesture.Mode.Aiming), "a pull taken back to the start is still a pull");
            Assert.That(AimGesture.Lifted(before, f.Up()), Is.EqualTo(AimGesture.Lift.AbortedAim), "let go with nothing armed, it was abandoned");

            g = Turn(out _);
            f = new Finger(g, 1);
            f.Down(5, StrikerY + 5);
            f.DragTo(5, StrikerY + 5, 45, StrikerY + 5);
            before = g.Current;
            Assert.That(AimGesture.Lifted(before, f.Up()), Is.EqualTo(AimGesture.Lift.None), "a slide of the striker is purposeful: nothing to count");
        }

        [Test]
        public void ACancelledTouchArmsNothingAndTheNextTapPlaysNothing()
        {
            BothWays(() =>
            {
                var g = Turn(out _);
                var f = new Finger(g, 1);
                f.Down(0, StrikerY);
                f.DragTo(0, StrikerY, 20, StrikerY - 200);
                Assert.That(g.Armed, Is.True, "a long pull is armed");
                Assert.That(g.Cancel(f.Id), Is.True, "the OS takes the touch back (the notification shade)");
                Assert.That(g.Armed, Is.False, "the pull is disarmed");
                Assert.That(g.Current, Is.EqualTo(AimGesture.Mode.Idle), "nothing is held");
                Assert.That(g.CanSlide, Is.True, "the slider works again");

                var next = new Finger(g, 1);
                next.Down(0, 200);
                Assert.That(next.Up(), Is.Null, "a tap after a cancelled pull does not replay it");
                Assert.That(f.Up(), Is.Null, "nor does a late lift of the cancelled finger");
            });
        }

        [Test]
        public void AnInterruptedDragDoesNotFireOnTheNextTurn()
        {
            var g = Turn(out var state);
            var f = new Finger(g, 1);
            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 250);
            Assert.That(g.Armed, Is.True, "a hard pull is armed when the turn is taken away (out of time)");
            g.End();
            Assert.That(f.Up(), Is.Null, "lifting after the turn ended plays nothing");
            g.Begin(state, AimGesture.DefaultPlace(state));
            Assert.That(g.Armed, Is.False, "the next turn starts with nothing armed");
            var tap = new Finger(g, 3);
            Assert.That(tap.Down(0, 0), Is.True, "a new finger is taken on the next turn");
            Assert.That(tap.Up(), Is.Null, "and a tap plays nothing: no shot outlives its own drag");
        }

        [Test]
        public void ALostLiftDoesNotLockTheBoard()
        {
            var g = Turn(out _);
            var f = new Finger(g, 1);
            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 100);
            // Its lift never arrived. The next touch on that finger's slot has the same id.
            Assert.That(f.Down(0, 150), Is.True, "the same pointer id again starts a fresh drag");
            Assert.That(g.Armed, Is.False, "with the lost pull disarmed");
        }

        [Test]
        public void AFingerRestingOnTheGlassGivesWayToTheOneThatPlays()
        {
            BothWays(() =>
            {
                var g = Turn(out _);
                var thumb = new Finger(g, 1);
                var index = new Finger(g, 2);
                Assert.That(thumb.Down(-250, StrikerY - 40), Is.True, "a thumb holding the phone touches the board first");
                Assert.That(index.Down(0, StrikerY), Is.True,
                    "the index finger landing on the striker is taken: a resting touch that never moved must not lock the board");
                Assert.That(index.DragTo(0, StrikerY, 30, StrikerY), Is.EqualTo(AimGesture.Change.Placed), "and it slides the striker");
                Assert.That(thumb.Move(-250, StrikerY - 120), Is.EqualTo(AimGesture.Change.None), "the thumb moving now does nothing");
                Assert.That(thumb.Up(), Is.Null, "nor does its lift");
                Assert.That(g.Current, Is.EqualTo(AimGesture.Mode.Placing), "the slide goes on");
            });
        }

        [Test]
        public void ASidewaysSlideFromAnywhereOnTheStrikerSlidesIt()
        {
            BothWays(() =>
            {
                foreach (double ox in new[] { -20.0, -10, 0, 10, 20 })
                foreach (double oy in new[] { -20.0, -10, 0, 10, 20 })
                foreach (double slide in new[] { -25.0, 25 })
                {
                    var g = Turn(out _);
                    var f = new Finger(g, 1);
                    double x = ox, y = StrikerY + oy;
                    f.Down(x, y);
                    var change = f.DragTo(x, y, x + slide, y);
                    Assert.That(g.Current, Is.EqualTo(AimGesture.Mode.Placing),
                        $"a sideways slide from ({ox}, {oy}) mm off the striker's centre slides it; read by where the finger sat, 50-60% of these became 'stuck' dud shots");
                    Assert.That(change, Is.EqualTo(AimGesture.Change.Placed), "and moves the striker");
                    Assert.That(f.Up(), Is.Null, "lifting after a slide plays nothing");
                }
            });
        }

        [Test]
        public void TheStrikerDoesNotJumpToTheFingerWhenASlideStarts()
        {
            var g = Turn(out _);
            var f = new Finger(g, 1);
            f.Down(15, StrikerY - 8);
            f.DragTo(15, StrikerY - 8, 40, StrikerY - 8);
            Assert.That(g.Place / (double)Fixed.UnitsPerMm, Is.EqualTo(25).Within(0.01),
                "gripped 15 mm right of its centre and slid 25 mm, the striker moved 25 mm (it used to jump under the finger, to 40)");
        }

        [Test]
        public void APullStraightBackFromAnyGripAims()
        {
            BothWays(() =>
            {
                foreach (double ox in new[] { -20.0, 0, 20 })
                foreach (double oy in new[] { -20.0, 0, 20 })
                {
                    var g = Turn(out _);
                    var f = new Finger(g, 1);
                    double x = ox, y = StrikerY + oy;
                    f.Down(x, y);
                    f.DragTo(x, y, x, y - 40);
                    Assert.That(g.Current, Is.EqualTo(AimGesture.Mode.Aiming), $"pulling straight back from ({ox}, {oy}) mm off centre aims (a pull read as a slide moved the striker instead)");
                    Assert.That(g.Armed, Is.True, "and arms a shot");
                }
            });
        }

        [Test]
        public void APullStraightBackFromOffCentreEndsNearlyStraight()
        {
            bool saved = AimGesture.PullFromTouchPoint;
            try
            {
                foreach (double off in new[] { 5.0, 10, 15 })
                {
                    AimGesture.PullFromTouchPoint = true;
                    var g = Turn(out _);
                    var f = new Finger(g, 1);
                    f.Down(off, StrikerY);
                    f.DragTo(off, StrikerY, off, StrikerY - 150);
                    Assert.That(AimDegrees(g.Aim), Is.EqualTo(90).Within(1),
                        $"landing {off} mm right of centre and pulling 150 mm straight back shoots straight (it ended 103-120° after 80398cd)");

                    AimGesture.PullFromTouchPoint = false;
                    g = Turn(out _);
                    f = new Finger(g, 1);
                    f.Down(off, StrikerY);
                    f.DragTo(off, StrikerY, off, StrikerY - 150);
                    Assert.That(AimDegrees(g.Aim), Is.EqualTo(90).Within(17),
                        $"measured from the centre, the steering waits for {AimGesture.SteerFromPull * 1000} mm of pull before it holds, so {off} mm of landing no longer locks in up to 30°");
                }
            }
            finally
            {
                AimGesture.PullFromTouchPoint = saved;
            }
        }

        [Test]
        public void AShortPullAimsOneForOneThenTheSteeringHolds()
        {
            var g = Turn(out _);
            var f = new Finger(g, 1);
            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 20);
            f.Move(10, StrikerY - 20);
            double shortPull = AimDegrees(g.Aim);
            Assert.That(shortPull, Is.EqualTo(Math.Atan2(20, -10) * 180 / Math.PI).Within(0.5), "under SteerFromPull the aim points straight along the pull");
            f.DragTo(10, StrikerY - 20, 0, StrikerY - 100);
            double seeded = AimDegrees(g.Aim);
            f.Move(20, StrikerY - 100);
            double turned = AimDegrees(g.Aim);
            double fingerTurn = Math.Atan2(100, -20) * 180 / Math.PI - 90;
            Assert.That(turned - seeded, Is.EqualTo(fingerTurn * AimGesture.AimGain).Within(0.5),
                "past it the aim turns at AimGain of the finger's turn (owner, 6 October 2026: too sensitive to aim)");
        }

        [Test]
        public void TheSliderCannotMoveTheStrikerWhileAPullIsDrawn()
        {
            var g = Turn(out _);
            var f = new Finger(g, 1);
            Assert.That(g.CanSlide, Is.True, "the slider works on a fresh turn");
            f.Down(0, StrikerY);
            f.DragTo(0, StrikerY, 0, StrikerY - 80);
            Assert.That(g.CanSlide, Is.False, "not while a pull is drawn: the guide would no longer start at the striker");
            f.Up();
            Assert.That(g.CanSlide, Is.True, "and again once it is played");
        }

        [Test]
        public void PhysicalUnitsComeFromTheScreensDensityOrItsSize()
        {
            Assert.That(AimGesture.PixelsPerMm(400, 1080, 2400), Is.EqualTo(400 / 25.4).Within(1e-9), "a reported density is used");
            Assert.That(AimGesture.PixelsPerMm(0, 1080, 2400), Is.EqualTo(1080 / 68.0).Within(1e-9), "no density: the short side is a phone's 68 mm");
            Assert.That(AimGesture.PixelsPerMm(9000, 720, 1600), Is.EqualTo(720 / 68.0).Within(1e-9), "a nonsense density is not believed");
            Assert.That(AimGesture.PixelsPerMm(0, 0, 0), Is.GreaterThan(0), "and nothing at all still gives a usable scale");
        }
    }
}
