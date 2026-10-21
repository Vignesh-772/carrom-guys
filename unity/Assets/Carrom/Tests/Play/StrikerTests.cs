// The striker on the real table, after "the striker gets stuck sometimes and
// doesn't respond to input" (owner, October 2026): a shot the session refuses
// hands the striker back, a turn announced again mid-drag keeps the drag, a
// HUD that throws does not cost the turn, and a tap on the board never shoots.
// The gesture's own rules are EditMode tests (Tests/Progress/AimGestureTests).
using System;
using System.Collections;
using System.Text.RegularExpressions;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Carrom.Play.Tests
{
    public class StrikerTests
    {
        float _countdown;

        [SetUp]
        public void NoCountdown()
        {
            _countdown = MatchController.CountdownSeconds;
            MatchController.CountdownSeconds = 0;
        }

        [TearDown]
        public void RestoreCountdown() => MatchController.CountdownSeconds = _countdown;

        /// <summary>A local board that can refuse shots and announce the turn again, as a reconnect does.</summary>
        sealed class TestBoard : IMatchSession
        {
            readonly LocalSession _inner;
            /// <summary>Shots still to refuse.</summary>
            public int Refuse;
            public int Submitted;

            public TestBoard()
            {
                _inner = new LocalSession(new GameConfig(Mode.Freestyle, 2), new[]
                {
                    new SeatInfo { Name = "You", Kind = SeatKind.Local },
                    new SeatInfo { Name = "Chotu", Kind = SeatKind.Computer, Level = 1 },
                });
                _inner.TurnStarted += (p, ms) => TurnStarted?.Invoke(p, ms);
            }

            public GameState State => _inner.State;
            public SeatInfo[] Seats => _inner.Seats;
            public int Viewer => _inner.Viewer;

            public bool SubmitShot(ShotInput shot)
            {
                Submitted++;
                if (Refuse <= 0) return _inner.SubmitShot(shot);
                Refuse--;
                return false;
            }

            /// <summary>The turn announced again with nothing played (a reconnect's state_resume).</summary>
            public void Reannounce() => TurnStarted?.Invoke(State.Turn, -1);

            public void ReportAim(ShotInput aim) => _inner.ReportAim(aim);
            public void Resign() => _inner.Resign();
            public void Tick(float deltaSeconds) => _inner.Tick(deltaSeconds);
            public void Dispose() => _inner.Dispose();

            public event Action<int, long> TurnStarted;
            public event Action<ResolvedShot> ShotResolved { add => _inner.ShotResolved += value; remove => _inner.ShotResolved -= value; }
            public event Action<int, ShotInput> AimChanged { add => _inner.AimChanged += value; remove => _inner.AimChanged -= value; }
            public event Action<int, GameState> TurnSkipped { add => _inner.TurnSkipped += value; remove => _inner.TurnSkipped -= value; }
            public event Action<GameState> StateReplaced { add => _inner.StateReplaced += value; remove => _inner.StateReplaced -= value; }
            public event Action<string> Notice { add => _inner.Notice += value; remove => _inner.Notice -= value; }
            public event Action<GameOverInfo> Ended { add => _inner.Ended += value; remove => _inner.Ended -= value; }
        }

        /// <summary>A HUD whose first ShowTurn throws.</summary>
        sealed class ThrowingHud : IMatchHud
        {
            public int Throws = 1;
            public void Bind(IMatchSession session) { }

            public void ShowTurn(int player, long remainingMs, bool localTurn)
            {
                if (Throws-- > 0) throw new InvalidOperationException("the HUD fell over");
            }

            public void ShowScores(GameState state) { }
            public void Flash(string text) { }
            public void ShowPlacement(bool visible, float normalised) { }
            public void ShowResult(GameOverInfo info, IMatchSession session) { }
            public void ShowCountdown(string text, float seconds) { }
        }

        static IEnumerator Boot(Action<App> found)
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            found(Object.FindAnyObjectByType<App>());
        }

        static IEnumerator WaitFor(Func<bool> condition, float timeout)
        {
            float t = 0;
            while (!condition() && t < timeout)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        /// <summary>A point on seat 0's side of the board, millimetres from the striker at <paramref name="place"/>, on screen.</summary>
        static Vector2 OnScreen(App app, long place, double dxMm, double dyMm)
        {
            var at = Layout.StrikerPosition(0, place).Add(new V2((long)(dxMm * Fixed.UnitsPerMm), (long)(dyMm * Fixed.UnitsPerMm)));
            return app.Rig.Camera.WorldToScreenPoint(BoardView.ToWorld(at));
        }

        /// <summary>A pull straight back from the striker's centre, in steps, and the lift.</summary>
        static void PullAndRelease(App app, AimInput aim, double backMm)
        {
            long place = aim.Place;
            aim.PointerDown(1, OnScreen(app, place, 0, 0));
            for (int k = 1; k <= 10; k++) aim.PointerMove(1, OnScreen(app, place, 0, -backMm * k / 10));
            aim.PointerUp(1, OnScreen(app, place, 0, -backMm));
        }

        [UnityTest]
        public IEnumerator ARefusedShotHandsTheStrikerBack()
        {
            App app = null;
            yield return Boot(a => app = a);
            var board = new TestBoard { Refuse = 1 };
            app.StartSession(board);
            yield return WaitFor(() => app.Match.Aim.Enabled, 10f);
            Assert.That(app.Match.Aim.Enabled, Is.True, "the player's turn hands over the striker");
            long place = app.Match.Aim.Place;

            PullAndRelease(app, app.Match.Aim, 90);
            Assert.That(board.Submitted, Is.EqualTo(1), "the pull was played");
            Assert.That(board.State.ShotNumber, Is.EqualTo(0), "and refused: nothing moved");
            Assert.That(app.Match.Aim.Enabled, Is.True, "the striker is back with the player at once (it stayed dead until the clock skipped the turn)");
            Assert.That(app.Match.Aim.Place, Is.EqualTo(place), "where they had it");

            PullAndRelease(app, app.Match.Aim, 90);
            Assert.That(board.Submitted, Is.EqualTo(2), "the next pull is played");
            Assert.That(board.State.ShotNumber, Is.EqualTo(1), "and taken");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AReconnectMidDragKeepsTheStrikerWhereItWas()
        {
            App app = null;
            yield return Boot(a => app = a);
            var board = new TestBoard();
            app.StartSession(board);
            yield return WaitFor(() => app.Match.Aim.Enabled, 10f);
            var aim = app.Match.Aim;
            long start = aim.Place;

            aim.PointerDown(1, OnScreen(app, start, 0, 0));
            for (int k = 1; k <= 6; k++) aim.PointerMove(1, OnScreen(app, start, 10 * k, 0));
            long slid = aim.Place;
            Assert.That(slid, Is.GreaterThan(start), "the slide moves the striker");

            board.Reannounce();
            yield return null;
            yield return null;
            Assert.That(aim.Place, Is.EqualTo(slid), "the same turn announced again leaves the striker where the finger has it (it jumped back to the middle)");
            Assert.That(aim.Dragging, Is.True, "and the drag goes on");
            aim.PointerMove(1, OnScreen(app, start, 80, 0));
            Assert.That(aim.Place, Is.GreaterThan(slid), "the finger still moves it");
            aim.PointerUp(1, OnScreen(app, start, 80, 0));
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AFingerThatStartsOverLeavesNoGuideForAShotItWillNotPlay()
        {
            App app = null;
            yield return Boot(a => app = a);
            var board = new TestBoard();
            app.StartSession(board);
            yield return WaitFor(() => app.Match.Aim.Enabled, 10f);
            var aim = app.Match.Aim;
            long place = aim.Place;
            // The shot arrow: drawn for any armed pull, guide setting or not.
            var arrow = app.Board.transform.Find("ShotArrowShadow");
            Assert.That(arrow, Is.Not.Null, "the board has a shot arrow");

            aim.PointerDown(1, OnScreen(app, place, 0, 0));
            for (int k = 1; k <= 8; k++) aim.PointerMove(1, OnScreen(app, place, 0, -10 * k));
            Assert.That(aim.Armed && arrow.gameObject.activeSelf, Is.True, "a pull is armed and drawn");

            // Its lift never came: the same finger lands again and lifts without moving.
            aim.PointerDown(1, OnScreen(app, place, 0, 100));
            Assert.That(aim.Armed, Is.False, "the lost pull is disarmed");
            Assert.That(arrow.gameObject.activeSelf, Is.False,
                "and no longer drawn: its arrow stayed up, showing a shot that the lift would not play");
            aim.PointerUp(1, OnScreen(app, place, 0, 100));
            Assert.That(board.Submitted, Is.EqualTo(0), "the tap plays nothing");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AHudThatThrowsDoesNotCostTheTurn()
        {
            App app = null;
            yield return Boot(a => app = a);
            var host = new GameObject("TestMatch");
            var match = host.AddComponent<MatchController>();
            var hud = new ThrowingHud();
            match.Init(app.Board, app.Rig, app.Sound, hud);
            try
            {
                LogAssert.Expect(LogType.Exception, new Regex("the HUD fell over"));
                match.Begin(new TestBoard());
                yield return WaitFor(() => match.Aim.Enabled, 10f);
                Assert.That(hud.Throws, Is.LessThan(1), "the HUD threw on the turn");
                Assert.That(match.Aim.Enabled, Is.True, "and the player still has the striker: one failing call cannot freeze the table");
            }
            finally
            {
                match.End();
                Object.Destroy(host);
            }
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator ATapOnTheTableNeverShoots()
        {
            App app = null;
            yield return Boot(a => app = a);
            var board = new TestBoard();
            app.StartSession(board);
            yield return WaitFor(() => app.Match.Aim.Enabled, 10f);
            var aim = app.Match.Aim;
            long place = aim.Place;
            var taps = new[]
            {
                OnScreen(app, place, -place / (double)Fixed.UnitsPerMm, Params.BaselineOffset / (double)Fixed.UnitsPerMm),
                OnScreen(app, place, 0, -60),
                OnScreen(app, place, 120, 400),
            };
            int id = 1;
            foreach (var tap in taps)
            {
                aim.PointerDown(id, tap);
                aim.PointerMove(id, tap + new Vector2(1, 0));
                aim.PointerMove(id, tap + new Vector2(1, -1));
                aim.PointerUp(id, tap + new Vector2(1, -1));
                id++;
            }
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(board.Submitted, Is.EqualTo(0), "a tap with a pixel of jitter plays nothing, wherever it lands (one on the centre played 743/1000)");
            Assert.That(aim.Enabled, Is.True, "and the turn is still the player's");

            // A second finger resting on the board while the first one pulls neither plays nor bends the shot.
            aim.PointerDown(7, OnScreen(app, place, 0, 0));
            for (int k = 1; k <= 8; k++) aim.PointerMove(7, OnScreen(app, place, 0, -10 * k));
            aim.PointerDown(8, OnScreen(app, place, 150, 200));
            aim.PointerMove(8, OnScreen(app, place, 150, 100));
            aim.PointerUp(8, OnScreen(app, place, 150, 100));
            Assert.That(board.Submitted, Is.EqualTo(0), "the resting finger's lift plays nothing");
            Assert.That(aim.Armed, Is.True, "and the pull is still drawn");
            aim.PointerUp(7, OnScreen(app, place, 0, -80));
            Assert.That(board.Submitted, Is.EqualTo(1), "the pulling finger's lift plays its shot");
            app.GoHome();
        }
    }
}
