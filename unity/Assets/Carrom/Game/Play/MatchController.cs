// Drives one match on screen: listens to an IMatchSession, animates every
// resolved shot, hands the touch input to whoever is local and to move, and
// keeps the HUD current. Session events that arrive mid-animation are queued
// and replayed in order afterwards, so the board never jumps ahead of itself.
using System;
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

        public AimInput Aim => _aim;

        public bool TopDown
        {
            get => _rig.TopDown;
            set => _rig.TopDown = value;
        }
        public IMatchSession Session => _session;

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
        }

        public void Begin(IMatchSession session)
        {
            End();
            _session = session;
            _session.ShotResolved += r => Enqueue(() => Animate(r));
            _session.TurnStarted += (p, ms) => Enqueue(() => OnTurn(p, ms));
            _session.AimChanged += (p, a) => { if (!_animating) ShowRemoteAim(p, a); };
            _session.TurnSkipped += (p, s) => Enqueue(() => { _board.ShowState(s); _hud.ShowScores(s); _hud.Flash("Turn skipped"); });
            _session.StateReplaced += s => Enqueue(() => { _board.ShowState(s); _hud.ShowScores(s); });
            _session.Notice += text => _hud.Flash(text);
            _session.Ended += info => Enqueue(() => OnEnded(info));
            _board.ShowState(session.State);
            _hud.Bind(session);
            _hud.ShowScores(session.State);
            FaceFor(session.State.Turn, instant: true);
        }

        public void End()
        {
            _aim?.End();
            _pending.Clear();
            _animating = false;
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
            while (!_animating && _pending.Count > 0) _pending.Dequeue()();
            // The session only moves on once the table has caught up: the computer's
            // visible line-up (and any queued network message) waits for the last
            // shot to finish animating, instead of happening behind it.
            if (!_animating && _pending.Count == 0) _session.Tick(Time.deltaTime);
        }

        void FaceFor(int player, bool instant = false)
        {
            int viewer = _session.Viewer >= 0 ? _session.Viewer : player;
            _rig.FaceSeat(_session.State.SeatOf(viewer), instant);
        }

        void OnTurn(int player, long remainingMs)
        {
            var state = _session.State;
            bool local = _session.Seats[player].Kind == SeatKind.Local;
            Debug.Log($"[carrom] turn at shot {state.ShotNumber}: player {player} ({_session.Seats[player].Kind})");
            if (_session.Viewer < 0) FaceFor(player);
            _hud.ShowTurn(player, remainingMs, local);
            if (local)
            {
                _sound.Play(Sfx.Turn, 0.5f);
                _aim.Begin(state, AimInput.DefaultPlace(state));
                _hud.ShowPlacement(true, _aim.PlaceNormalised);
            }
            else
            {
                _aim.End();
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
            _aim.End();
            _hud.ShowPlacement(false, 0);
            _session.SubmitShot(shot);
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
                _board.ShowState(r.After);
                _hud.ShowScores(r.After);
                return;
            }
            _animating = true;
            bool agrees = r.RulesFree || StateHash.Of(rec.After) == StateHash.Of(r.After);
            if (!agrees) Debug.LogWarning($"Replay of shot {r.Before.ShotNumber} disagreed with the authority; showing the authority's result.");
            StartCoroutine(_player.Play(rec, 1f, this, isBreak: r.Before.ShotNumber == 0, onDone: () =>
            {
                _board.ShowState(r.After);
                _hud.ShowScores(r.After);
                AnnounceOutcome(r);
                _animating = false;
            }));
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
            MatchEnded?.Invoke(info, _session);
            _hud.ShowResult(info, _session);
        }
    }
}
