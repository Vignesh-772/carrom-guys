// Turns a decided shot into motion. The shot is re-simulated from the state
// it was played from — the same deterministic core the server ran — while
// recording every piece's position every few milliseconds, and the recording
// is then played back in real time with sounds and haptics on the contacts.
using System;
using System.Collections;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Play
{
    public sealed class ShotPlayer
    {
        const int StepsPerFrame = 4; // record every 4 ms of simulated time

        readonly BoardView _board;
        readonly SoundBank _sound;
        readonly CameraRig _rig;

        // Presentation-only snap: a brief freeze on a hard first contact
        // (hit-stop) and a small shake on the break. Neither touches the
        // simulation; the recording plays on exactly as simulated.
        const float HitStopSeconds = 0.05f;
        const float HitStopStrength = 0.6f;
        float _hold;
        bool _strikerHit;
        bool _isBreak;

        public ShotPlayer(BoardView board, SoundBank sound, CameraRig rig = null)
        {
            _board = board;
            _sound = sound;
            _rig = rig;
        }

        public sealed class Recording
        {
            public readonly List<Vector3[]> Frames = new List<Vector3[]>();
            public readonly List<bool[]> OnBoard = new List<bool[]>();
            public SimResult Sim;
            public GameState After;
            public ShotOutcome Outcome;
        }

        /// <summary>Simulate <paramref name="shot"/> from <paramref name="before"/> (not modified) and record it.</summary>
        public static Recording Record(GameState before, ShotInput shot)
        {
            var rec = new Recording();
            var state = before.Clone();
            void Capture(Body[] bodies)
            {
                var f = new Vector3[Layout.BodyCount];
                var on = new bool[Layout.BodyCount];
                for (int i = 0; i < Layout.BodyCount; i++)
                {
                    f[i] = BoardView.ToWorld(bodies[i].Pos);
                    on[i] = bodies[i].OnBoard;
                }
                rec.Frames.Add(f);
                rec.OnBoard.Add(on);
            }
            var start = state.Launch(shot);
            Capture(start);
            rec.Outcome = Rules.ApplyShot(state, shot, out var sim, (step, bodies) =>
            {
                if (step % StepsPerFrame == 0) Capture(bodies);
            });
            rec.Sim = sim;
            rec.After = state;
            return rec;
        }

        /// <param name="speed">Playback rate; 1 is real time.</param>
        /// <param name="isBreak">The first shot of a game: a hard contact also shakes the camera.</param>
        public IEnumerator Play(Recording rec, float speed, MonoBehaviour host, Action onDone, bool isBreak = false)
        {
            _hold = 0;
            _strikerHit = false;
            _isBreak = isBreak;
            var events = rec.Sim.Events;
            int nextEvent = 0;
            var dropping = new HashSet<int>();
            float t = 0;
            int total = rec.Frames.Count;
            float frameMs = StepsPerFrame;

            for (int id = 0; id < Layout.BodyCount; id++)
                if (rec.OnBoard[0][id]) _board.PlaceWorld(id, rec.Frames[0][id]);

            while (true)
            {
                if (_hold > 0)
                {
                    _hold -= Time.deltaTime;
                    yield return null;
                    continue;
                }
                t += Time.deltaTime * 1000f * speed;
                float exact = t / frameMs;
                int i = Mathf.Min(total - 1, (int)exact);
                float frac = i >= total - 1 ? 0 : exact - i;
                int stepNow = (int)(exact * StepsPerFrame);

                while (nextEvent < events.Count && events[nextEvent].Step <= stepNow)
                {
                    Fire(events[nextEvent], host, dropping);
                    nextEvent++;
                }

                var a = rec.Frames[i];
                var b = rec.Frames[Mathf.Min(total - 1, i + 1)];
                var on = rec.OnBoard[i];
                for (int id = 0; id < Layout.BodyCount; id++)
                {
                    if (dropping.Contains(id)) continue;
                    if (!on[id]) continue;
                    _board.PlaceWorld(id, Vector3.Lerp(a[id], b[id], frac));
                }
                if (i >= total - 1) break;
                yield return null;
            }
            while (nextEvent < events.Count) Fire(events[nextEvent++], host, dropping);
            yield return new WaitForSeconds(0.1f);
            onDone?.Invoke();
        }

        void Fire(SimEvent e, MonoBehaviour host, HashSet<int> dropping)
        {
            float strength = Mathf.Clamp01(e.Speed / (float)Params.MaxSpeed * 1.6f);
            switch (e.Kind)
            {
                case EventKind.Hit:
                    _sound?.Play(e.A == Layout.Striker ? Sfx.StrikerHit : Sfx.CoinHit, strength);
                    Haptics.Pulse(strength * (e.A == Layout.Striker ? 1f : 0.5f));
                    if (e.A == Layout.Striker && !_strikerHit)
                    {
                        _strikerHit = true;
                        if (strength > HitStopStrength)
                        {
                            _hold = HitStopSeconds;
                            if (_isBreak) _rig?.Shake(0.004f, 0.25f);
                        }
                    }
                    break;
                case EventKind.Cushion:
                    _sound?.Play(Sfx.Cushion, strength * 0.8f);
                    break;
                case EventKind.Pocketed:
                    _sound?.Play(e.A == Layout.Striker ? Sfx.Foul : Sfx.Pocket, 0.8f);
                    Haptics.Pulse(0.6f);
                    dropping.Add(e.A);
                    host.StartCoroutine(_board.Drop(e.A, e.B));
                    break;
            }
        }
    }
}
