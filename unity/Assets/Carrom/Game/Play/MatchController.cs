// Drives one match on screen: listens to an IMatchSession, animates every
// resolved shot, hands the touch input to whoever is local and to move, and
// keeps the HUD current. Session events that arrive mid-animation are queued
// and replayed in order afterwards, so the board never jumps ahead of itself.
//
// Nothing that goes wrong in one queued step or animation may freeze the
// table: each step runs guarded, an animation always finishes (on an
// exception, or by the watchdog if it overstays), and the striker goes back to
// a local player whose turn it still is.
using System;
using System.Collections;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Play
{
    public interface IMatchHud
    {
        void Bind(IMatchSession session);
        void ShowTurn(int player, long remainingMs, bool localTurn);
        void ShowScores(GameState state);
        void Flash(string text);
        void ShowPlacement(bool visible, float normalised);
        void ShowResult(GameOverInfo info, IMatchSession session);
        /// <summary>One beat of the start countdown, gone by the end of <paramref name="seconds"/>.</summary>
        void ShowCountdown(string text, float seconds);
    }

    /// <summary>What the player on this device did in the current match, for the progression report.</summary>
    public sealed class MatchTally
    {
        public bool Fouled;
        public int MultiPots;
        public int CushionPots;
        public bool OpponentScored;
    }

    public sealed class MatchController : MonoBehaviour
    {
        BoardView _board;
        CameraRig _rig;
        SoundBank _sound;
        IMatchHud _hud;
        ShotPlayer _player;
        AimInput _aim;
        IMatchSession _session;
        readonly Queue<Action> _pending = new Queue<Action>();
        bool _animating;
        /// <summary>Ends the animation playing now (idempotent); null when none is.</summary>
        Action _finish;
        Coroutine _running;
        /// <summary>When the animation playing now is overdue (realtimeSinceStartup).</summary>
        float _watchdog;
        /// <summary>The shot number the local striker was handed over for (-1: none).</summary>
        long _aimTurn = -1;
        /// <summary>The spot the player last shot from, and on which turn: a shot given back starts there.</summary>
        long _keptTurn = -1, _keptPlace;
        /// <summary>The turn whose shot the session last took from this table (-1: none).</summary>
        long _submittedTurn = -1;

        /// <summary>An animation overdue by this long past its own length is ended by force.</summary>
        const float WatchdogSlack = 5f;

        public AimInput Aim => _aim;

        public bool TopDown
        {
            get => _rig.TopDown;
            set => _rig.TopDown = value;
        }
        public IMatchSession Session => _session;
        public MatchTally Tally { get; private set; } = new MatchTally();

        public void Init(BoardView board, CameraRig rig, SoundBank sound, IMatchHud hud)
        {
            _board = board;
            _rig = rig;
            _sound = sound;
            _hud = hud;
            _player = new ShotPlayer(board, sound, rig);
            _aim = new AimInput(board, () => _rig.Camera);
            _aim.Shoot += OnLocalShoot;
            _aim.AimChanged += a => _session?.ReportAim(a);
            _aim.Rejected += text => _hud.Flash(text);
            _board.Dropped += OnDropped;
        }

        /// <summary>A match is on the table, its result included, until the player leaves it.</summary>
        public bool InMatch => _session != null;

        /// <summary>
        /// The 3-2-1 before a match's first turn (owner, 6 October 2026). An online match's
        /// first clock has the same 3 s added by the server (Timing::start_countdown_ms), so a
        /// change here is a change there. Settable so play tests need not sit through it.
        /// </summary>
        public static float CountdownSeconds = 3f;

        public void Begin(IMatchSession session)
        {
            End();
            _session = session;
            Tally = new MatchTally();
            _session.ShotResolved += r => Enqueue(() => Animate(r));
            _session.TurnStarted += (p, ms) =>
            {
                // A turn waits in the queue while a shot or the countdown plays (and the
                // session is not ticked meanwhile, so a turn announced during the countdown
                // is read after it): its clock ran all that time, the server's too. The
                // server added the countdown and the animation to it for exactly that.
                float at = Time.realtimeSinceStartup;
                Enqueue(() => OnTurn(p, TurnRules.ClockLeft(ms, MillisecondsSince(at))));
            };
            _session.AimChanged += (p, a) => { if (!_animating) ShowRemoteAim(p, a); };
            _session.TurnSkipped += (p, s) => Enqueue(() => { _board.ShowState(s); _hud.ShowScores(s); _hud.Flash("Turn skipped"); });
            _session.StateReplaced += s => Enqueue(() => OnStateReplaced(s));
            _session.Notice += text => _hud.Flash(text);
            _session.Ended += info => Enqueue(() => OnEnded(info));
            _board.Fx?.Clear();
            // A board comes with its own coins; an equipped set other than the classic one
            // replaces them, except on a Journey stage, whose look is its chapter's. Passed in,
            // so the board's own set is never painted only to be swapped out.
            _board.ApplyTheme(ThemeFor(session), session is IChallengeSession ? null : Cosmetics.Coins);
            _board.ShowState(session.State);
            _hud.Bind(session);
            _hud.ShowScores(session.State);
            FaceFor(session.State.Turn, instant: true);
            // A Journey stage is a puzzle with no one to race: it starts at once. A watcher joins a
            // match already under way (its players had the countdown), so neither waits.
            if (!(session is IChallengeSession) && !(session is ISpectatorSession) && session.State.ShotNumber == 0 && CountdownSeconds > 0)
                Enqueue(StartCountdown);
        }

        void StartCountdown() => Run(Countdown(), CountdownSeconds, null);

        IEnumerator Countdown()
        {
            int steps = Mathf.Max(1, Mathf.RoundToInt(CountdownSeconds));
            float each = CountdownSeconds / steps;
            for (int n = steps; n >= 1; n--)
            {
                _hud.ShowCountdown(n.ToString(), each);
                _sound.Play(Sfx.Tap, 0.7f);
                yield return new WaitForSecondsRealtime(each);
            }
            _hud.ShowCountdown("GO!", 0.7f);
            _sound.Play(Sfx.Turn, 0.8f);
        }

        static long MillisecondsSince(float realtime) => (long)((Time.realtimeSinceStartup - realtime) * 1000f);

        public void End()
        {
            _aim?.End();
            _pending.Clear();
            _animating = false;
            _finish = null;
            _running = null;
            _aimTurn = _keptTurn = _submittedTurn = -1;
            StopAllCoroutines();
            _session?.Dispose();
            _session = null;
        }

        void Enqueue(Action a)
        {
            _pending.Enqueue(a);
        }

        void Update()
        {
            if (_session == null) return;
            if (_animating && _finish != null && Time.realtimeSinceStartup > _watchdog)
            {
                Debug.LogWarning("[carrom] an animation overstayed its length; moving the table on");
                Crash.Failure("AnimationOverstayed", "an animation overstayed its length; the table moved on", "match.watchdog",
                    ("kind", GameEvents.KindOf(_session)));
                if (_running != null) StopCoroutine(_running);
                _finish();
            }
            // The countdown and a shot's playback are motion from first frame to last.
            if (_animating) FramePace.Poke();
            while (!_animating && _pending.Count > 0 && _session != null)
            {
                var next = _pending.Dequeue();
                try
                {
                    next();
                }
                catch (Exception e)
                {
                    Failed(e, "match.step");
                    Recover();
                }
            }
            // The session only moves on once the table has caught up: the computer's
            // visible line-up (and any queued network message) waits for the last
            // shot to finish animating, instead of happening behind it.
            if (_session != null && !_animating && _pending.Count == 0) _session.Tick(Time.deltaTime);
        }

        /// <summary>
        /// Plays <paramref name="body"/> as the table's animation: nothing queued runs until it
        /// is over, and <paramref name="finish"/> runs once whatever happens — at its end, on an
        /// exception inside it, or when it overstays <paramref name="seconds"/> by WatchdogSlack.
        /// </summary>
        void Run(IEnumerator body, float seconds, Action finish)
        {
            bool done = false;
            void Finish()
            {
                if (done) return;
                done = true;
                _finish = null;
                _running = null;
                _animating = false;
                try
                {
                    finish?.Invoke();
                }
                catch (Exception e)
                {
                    Failed(e, "match.animation_end");
                }
            }
            _animating = true;
            _finish = Finish;
            _watchdog = Time.realtimeSinceStartup + seconds + WatchdogSlack;
            var routine = StartCoroutine(Guarded(body, Finish));
            if (!done) _running = routine;
        }

        /// <summary>Steps <paramref name="body"/>; an exception inside it ends it, and <paramref name="finish"/> always runs.</summary>
        static IEnumerator Guarded(IEnumerator body, Action finish)
        {
            while (true)
            {
                object step;
                try
                {
                    if (!body.MoveNext()) break;
                    step = body.Current;
                }
                catch (Exception e)
                {
                    Failed(e, "match.animation");
                    break;
                }
                yield return step;
            }
            finish();
        }

        /// <summary>
        /// After a queued step threw: the table must not stay frozen. An animation that never
        /// started is not waited for, and a local player whose turn it still is (and whose shot
        /// was not taken) gets the striker.
        /// </summary>
        void Recover()
        {
            if (_finish == null) _animating = false;
            if (_session == null || _animating || _pending.Count > 0) return;
            var state = _session.State;
            if (_aim.Enabled || _submittedTurn == state.ShotNumber || !TurnRules.LocalToMove(state, _session.Seats)) return;
            Guard(() => HandOver(state), "giving the striker back");
        }

        /// <summary>Runs a step that is decoration around the turn (HUD, sound, camera): it may fail, the turn goes on.</summary>
        static void Guard(Action step, string what)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[carrom] {what} failed; carrying on");
                Failed(e, "match.decoration", ("step", what));
            }
        }

        /// <summary>
        /// A failure the table survived: to Crashlytics with where it happened, then to the log
        /// (which the crash hook is told to skip, so it is one report, not two).
        /// </summary>
        static void Failed(Exception e, string where, params (string key, object value)[] keys)
        {
            Crash.Report(e, where, keys);
            Crash.Quietly(() => Debug.LogException(e));
        }

        void FaceFor(int player, bool instant = false)
        {
            // A watcher keeps one side, the first player's: turning to each shooter, as pass and
            // play does, would swing the board round on every turn of someone else's match.
            int viewer = _session.Viewer >= 0 ? _session.Viewer : _session is ISpectatorSession ? 0 : player;
            _rig.FaceSeat(_session.State.SeatOf(viewer), instant);
        }

        void OnTurn(int player, long remainingMs)
        {
            var state = _session.State;
            bool local = _session.Seats[player].Kind == SeatKind.Local;
            Debug.Log($"[carrom] turn at shot {state.ShotNumber}: player {player} ({_session.Seats[player].Kind}), {remainingMs} ms");
            Guard(() =>
            {
                if (_session.Viewer < 0 && !(_session is ISpectatorSession)) FaceFor(player);
                _board.SetStrikerSkin(Cosmetics.StrikerFor(_session.Seats[player], player, _session.Viewer, Cosmetics.Striker));
                _hud.ShowTurn(player, remainingMs, local);
            }, "showing the turn");
            if (local)
            {
                // The same turn announced again (a reconnect's state_resume) while the player is
                // on it: the drag and the striker's spot carry on.
                if (_aim.Enabled && _aimTurn == state.ShotNumber)
                {
                    _aim.Refresh(state);
                    Guard(() => _hud.ShowPlacement(true, _aim.PlaceNormalised), "showing the slider");
                }
                else
                {
                    HandOver(state);
                    Guard(() => _sound.Play(Sfx.Turn, 0.5f), "the turn sound");
                }
            }
            else
            {
                _aim.End();
                _aimTurn = -1;
                Guard(() => _hud.ShowPlacement(false, 0), "hiding the slider");
            }
        }

        /// <summary>The striker to the local player to move, where they last shot from on this turn if that was given back.</summary>
        void HandOver(GameState state)
        {
            _aim.Begin(state, TurnRules.StartPlace(state, _keptTurn, _keptPlace));
            _aimTurn = state.ShotNumber;
            if (_submittedTurn == state.ShotNumber) _submittedTurn = -1;
            _hud.ShowPlacement(true, _aim.PlaceNormalised);
        }

        void OnStateReplaced(GameState s)
        {
            _board.ShowState(s);
            _hud.ShowScores(s);
            if (!_aim.Enabled) return;
            // A newer copy of the same turn: aim against it. Anything else ends the turn here,
            // and the session announces whose it is next.
            if (_aimTurn == s.ShotNumber && TurnRules.LocalToMove(s, _session.Seats)) _aim.Refresh(s);
            else
            {
                _aim.End();
                _aimTurn = -1;
                _hud.ShowPlacement(false, 0);
            }
        }

        void ShowRemoteAim(int player, ShotInput aim)
        {
            var state = _session.State;
            if (state.Turn != player || _session.Seats[player].Kind == SeatKind.Local) return;
            var at = Layout.StrikerPosition(state.SeatOf(player), aim.Place);
            _board.ShowStriker(at, true);
            if (aim.Power > 0 && (aim.DirX != 0 || aim.DirY != 0))
                _aim.ShowGuide(state, aim, aim.Power / (float)GameState.MaxPower, Settings.AimGuide);
            else
                _board.HideAim();
        }

        void OnLocalShoot(ShotInput shot)
        {
            var state = _session.State;
            long turn = state.ShotNumber;
            _aim.End();
            _aimTurn = -1;
            _keptTurn = turn;
            _keptPlace = shot.Place;
            Guard(() => _hud.ShowPlacement(false, 0), "hiding the slider");
            bool taken;
            try
            {
                taken = _session.SubmitShot(shot);
            }
            catch (Exception e)
            {
                Failed(e, "match.submit", ("kind", GameEvents.KindOf(_session)));
                taken = false;
            }
            if (taken) _submittedTurn = turn;
            // Refused (the rules here, or not sent): before, the striker stayed dead until the
            // clock skipped the turn. It goes back, where the player had it.
            else if (TurnRules.GiveStrikerBack(taken, _session.State, _session.Seats)) HandOver(_session.State);
        }

        void Animate(ResolvedShot r)
        {
            Debug.Log($"[carrom] shot {r.Before.ShotNumber} by player {r.Player}: pocketed [{string.Join(",", r.Outcome.Pocketed)}]" +
                      $" foul={r.Outcome.Foul} continues={r.Outcome.Continues} steps={r.Outcome.Steps}");
            _aim.End();
            _hud.ShowPlacement(false, 0);
            _board.HideAim();
            _board.HideStrikerHalo();
            ShotPlayer.Recording rec;
            long simStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                rec = ShotPlayer.Record(r.Before, r.Shot);
            }
            catch (Exception e)
            {
                // Our copy of the table disagrees so much that the shot is not even
                // legal here (online, after a missed message). Show the authority's
                // result without the animation rather than freezing the table.
                Debug.LogWarning($"Could not replay shot {r.Before.ShotNumber}: {e.Message}");
                Crash.Report(e, "match.replay", ("shot", r.Before.ShotNumber), ("kind", GameEvents.KindOf(_session)));
                _board.ShowState(r.After);
                _hud.ShowScores(r.After);
                return;
            }
            // Re-simulating the shot runs on the main thread, in the frame the striker should move.
            GameEvents.ShotSimulated((System.Diagnostics.Stopwatch.GetTimestamp() - simStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            Guard(() => Count(r, rec), "counting the shot");
            bool agrees = r.RulesFree || StateHash.Of(rec.After) == StateHash.Of(r.After);
            if (!agrees)
            {
                Debug.LogWarning($"Replay of shot {r.Before.ShotNumber} disagreed with the authority; showing the authority's result.");
                Crash.Failure("ReplayDisagreed", $"the table's replay of shot {r.Before.ShotNumber} ended elsewhere than the authority's", "match.replay",
                    ("shot", r.Before.ShotNumber), ("kind", GameEvents.KindOf(_session)), ("players", _session.Seats.Length), ("mode", r.Before.Config.Mode));
            }
            // Ends with the authority's state, however the playback ends (it may be cut short).
            Run(_player.Play(rec, 1f, this, isBreak: r.Before.ShotNumber == 0, onDone: null), ShotPlayer.Seconds(rec) * 4f, () =>
            {
                _board.ShowState(r.After);
                _hud.ShowScores(r.After);
                AnnounceOutcome(r);
            });
        }

        /// <summary>
        /// Badges and missions need more than the final state: fouls, multi-pots, cushion
        /// pots and whether the opponent ever scored. Only the viewer's own match counts
        /// (pass-and-play has no viewer and reports nothing of this).
        /// </summary>
        void Count(ResolvedShot r, ShotPlayer.Recording rec)
        {
            int me = _session.Viewer;
            if (me < 0 || r.RulesFree) return;
            var before = r.Before;
            var o = r.Outcome;
            if (before.TeamOf(r.Player) != before.TeamOf(me) || before.Config.Mode == Mode.Freestyle && r.Player != me)
            {
                if (!o.Foul && o.Pocketed.Exists(id => id != Layout.Striker)) Tally.OpponentScored = true;
                return;
            }
            if (r.Player != me) return;
            if (o.Foul) Tally.Fouled = true;
            int own = 0;
            foreach (var id in o.Pocketed)
            {
                if (id == Layout.Striker || id == Layout.Queen) continue;
                var kind = Layout.KindOf(id);
                bool mine = before.Config.Mode == Mode.Freestyle || (before.TeamOf(me) == 0 ? kind == Kind.White : kind == Kind.Black);
                if (mine) own++;
            }
            if (o.Foul) return;
            if (own >= 2) Tally.MultiPots++;
            if (own >= 1 && StrikerMetCushionFirst(rec.Sim)) Tally.CushionPots++;
        }

        static bool StrikerMetCushionFirst(SimResult sim)
        {
            foreach (var e in sim.Events)
            {
                if (e.Kind == EventKind.Cushion && e.A == Layout.Striker) return true;
                if (e.Kind == EventKind.Hit && (e.A == Layout.Striker || e.B == Layout.Striker)) return false;
            }
            return false;
        }

        /// <summary>
        /// The table the match is played on: a Journey stage uses its chapter's board;
        /// everything else the player's equipped board (drawn on this phone only).
        /// </summary>
        static string ThemeFor(IMatchSession session)
        {
            if (session is IChallengeSession c && Progression.Progress.Service != null)
                foreach (var chapter in Progression.Progress.Service.Chapters)
                    foreach (var stage in chapter.Stages)
                        if (stage.Id == c.StageId) return chapter.Board;
            return Cosmetics.Board;
        }

        /// <summary>
        /// A pocketed coin flies up to the scorer's panel: the left half of the top band
        /// for the viewer's side, the right half for the opponents.
        /// </summary>
        void OnDropped(int id, int pocket)
        {
            if (_session == null || id == Layout.Striker || _rig.Camera == null) return;
            var state = _session.State;
            int me = _session.Viewer >= 0 ? _session.Viewer : state.Turn;
            int owner = state.CreditedTo[id];
            bool mine = owner < 0 ? state.Turn == me : state.Config.Mode == Mode.Freestyle ? owner == me : owner == state.TeamOf(me);
            var target = new Vector2(Screen.width * (mine ? 0.25f : 0.75f), Screen.height * 0.9f);
            _board.FlyCoin(id, pocket, target, _rig.Camera);
        }

        void AnnounceOutcome(ResolvedShot r)
        {
            var o = r.Outcome;
            if (o.Foul) _hud.Flash("Foul! Striker pocketed");
            else if (r.After.Queen.State == QueenState.Covered && r.Before.Queen.State != QueenState.Covered) _hud.Flash("Queen covered!");
            else if (r.After.Queen.State == QueenState.Pending && r.Before.Queen.State != QueenState.Pending) _hud.Flash("Queen! Cover it now");
            else if (o.Returned.Count > 0) _hud.Flash("Coin returned to the centre");
            else if (o.Continues) _hud.Flash("Nice! Shoot again");
        }

        /// <summary>Raised when a match ends, before the result is shown (progression reports from here).</summary>
        public event Action<GameOverInfo, IMatchSession> MatchEnded;

        void OnEnded(GameOverInfo info)
        {
            _aim.End();
            _hud.ShowPlacement(false, 0);
            _sound.Play(Sfx.Win, 1f);
            int me = _session.Viewer;
            bool celebrate = info.Winners != null && info.Winners.Length > 0 && (me < 0 || Array.IndexOf(info.Winners, me) >= 0);
            if (celebrate && (info.StageId == null || info.Stars > 0)) _board.Fx?.Confetti(Vector3.zero);
            MatchEnded?.Invoke(info, _session);
            _hud.ShowResult(info, _session);
        }
    }
}
