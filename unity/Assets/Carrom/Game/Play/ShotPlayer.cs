// Turns a decided shot into motion. The shot is re-simulated from the state
// it was played from — the same deterministic core the server ran — while
// recording every piece's position every few milliseconds, and the recording
// is then played back in real time with sounds and haptics on the contacts.
using System;
using System.Collections;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Effects;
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

        // Presentation-only weight on a hard first contact: a moment of slow
        // motion and, on the break, a small shake. Neither touches the
        // simulation; the recording plays on exactly as simulated. It was a
        // full freeze (hit-stop), which the owner found awkward (6 October
        // 2026): on a phone a freeze reads as a stutter, slowing does not.
        const float HitSlowSeconds = 0.09f;
        const float HitSlowRate = 0.35f;
        const float HitSlowStrength = 0.7f;
        /// <summary>Contacts harder than this kick up a puff of powder.</summary>
        const float PuffStrength = 0.65f;
        /// <summary>
        /// The most playback one rendered frame may advance, in seconds. A hitch (100–300 ms on
        /// an older phone) used to jump that much motion at once, so coins vanished into
        /// pockets between two frames; now a hitch slows the shot down instead. A 30 fps phone's
        /// frames (up to ~37 ms) still play in real time.
        /// </summary>
        public const float MaxFrameSeconds = 0.04f;
        /// <summary>Coins faster than this (m/s) leave a streak: at 60 fps a hard-hit coin moves several of its widths a frame.</summary>
        const float StreakSpeed = 2f;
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

            /// <summary>The first frame from which the striker lies still on the board to the end (-1: it went in or never stopped).</summary>
            public int StrikerRestFrame = -1;
        }

        /// <summary>
        /// How long the striker lies still before it is lifted off the board, in
        /// seconds: the player picks it up, and a striker left in the middle of
        /// the pack while the others think read as a piece in play.
        /// </summary>
        public const float LiftAfter = 0.3f;

        /// <summary>How long a recording plays at full speed, seconds, with the striker's lift at the end.</summary>
        public static float Seconds(Recording rec) => rec.Frames.Count * StepsPerFrame / 1000f + LiftAfter + 0.5f;

        /// <summary>Milliseconds of the recording one rendered frame of <paramref name="deltaSeconds"/> plays.</summary>
        public static float PlaybackMs(float deltaSeconds, float speed, float rate) =>
            Mathf.Min(Mathf.Max(0f, deltaSeconds), MaxFrameSeconds) * 1000f * speed * rate;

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
            int last = rec.Frames.Count - 1;
            if (rec.OnBoard[last][Layout.Striker])
            {
                int rest = last;
                while (rest > 0 && rec.OnBoard[rest - 1][Layout.Striker] && rec.Frames[rest - 1][Layout.Striker] == rec.Frames[last][Layout.Striker]) rest--;
                rec.StrikerRestFrame = rest;
            }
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
                if (rec.OnBoard[0][id])
                {
                    _board.PlaceWorld(id, rec.Frames[0][id]);
                    _board.ShowPiece(id);
                }

            if (_board.Fx != null && rec.OnBoard[0][Layout.Striker])
                _board.Fx.LaunchFrom(_board.transform.TransformPoint(rec.Frames[0][Layout.Striker]));
            _frameA = rec.Frames[0];
            _frameB = rec.Frames[0];
            _frac = 0;
            while (true)
            {
                float rate = 1f;
                float dt = Mathf.Min(Time.deltaTime, MaxFrameSeconds);
                if (_hold > 0)
                {
                    _hold -= dt;
                    rate = HitSlowRate;
                }
                t += PlaybackMs(Time.deltaTime, speed, rate);
                float exact = t / frameMs;
                int i = Mathf.Min(total - 1, (int)exact);
                float frac = i >= total - 1 ? 0 : exact - i;
                int stepNow = (int)(exact * StepsPerFrame);

                var a = rec.Frames[i];
                var b = rec.Frames[Mathf.Min(total - 1, i + 1)];
                _frameA = a;
                _frameB = b;
                _frac = frac;

                while (nextEvent < events.Count && events[nextEvent].Step <= stepNow)
                {
                    Fire(events[nextEvent], host, dropping);
                    nextEvent++;
                }

                // The striker has lain still a moment while others still roll: lift it off.
                if (rec.StrikerRestFrame >= 0 && !dropping.Contains(Layout.Striker) && i < total - 1 &&
                    (i - rec.StrikerRestFrame) * frameMs >= LiftAfter * 1000f)
                {
                    dropping.Add(Layout.Striker);
                    host.StartCoroutine(_board.Lift(Layout.Striker));
                }

                var on = rec.OnBoard[i];
                var fx = _board.Fx;
                for (int id = 0; id < Layout.BodyCount; id++)
                {
                    if (dropping.Contains(id)) continue;
                    if (!on[id]) continue;
                    var at = Vector3.Lerp(a[id], b[id], frac);
                    _board.PlaceWorld(id, at);
                    // The striker has its own ribbon (Fx); a fast coin gets a streak back along its path.
                    if (fx == null || id == Layout.Striker) continue;
                    var velocity = (b[id] - a[id]) / (frameMs / 1000f);
                    if (velocity.sqrMagnitude > StreakSpeed * StreakSpeed) fx.Streak(id, _board.transform.TransformPoint(at), _board.transform.TransformVector(velocity));
                }
                if (i >= total - 1) break;
                yield return null;
            }
            while (nextEvent < events.Count) Fire(events[nextEvent++], host, dropping);
            // Still on the board at the end (it stopped with the coins): lift it off now.
            if (rec.OnBoard[total - 1][Layout.Striker] && !dropping.Contains(Layout.Striker))
            {
                dropping.Add(Layout.Striker);
                yield return host.StartCoroutine(_board.Lift(Layout.Striker));
            }
            else yield return new WaitForSeconds(0.1f);
            onDone?.Invoke();
        }

        // The frames on screen when an event fires, for placing its effect.
        Vector3[] _frameA, _frameB;
        float _frac;

        Vector3 Where(int id) => _frameA == null ? Vector3.zero : Vector3.Lerp(_frameA[id], _frameB[id], _frac);

        void Fire(SimEvent e, MonoBehaviour host, HashSet<int> dropping)
        {
            float strength = Mathf.Clamp01(e.Speed / (float)Params.MaxSpeed * 1.6f);
            var fx = _board.Fx;
            switch (e.Kind)
            {
                case EventKind.Hit:
                    _sound?.Play(e.A == Layout.Striker ? Sfx.StrikerHit : Sfx.CoinHit, strength);
                    Haptics.Pulse(strength * (e.A == Layout.Striker ? 1f : 0.5f));
                    if (fx != null && strength > PuffStrength && e.B >= 0 && e.B < Layout.BodyCount)
                    {
                        // Where they touch: along the line of centres, at the first piece's edge.
                        var pa = Where(e.A);
                        var pb = Where(e.B);
                        float ra = (float)(Layout.Radius(e.A) * BoardView.MetresPerUnit);
                        var contact = pa + (pb - pa).normalized * ra;
                        fx.Puff(contact, strength);
                    }
                    if (e.A == Layout.Striker && !_strikerHit)
                    {
                        _strikerHit = true;
                        if (strength > HitSlowStrength)
                        {
                            _hold = HitSlowSeconds;
                            if (_isBreak) _rig?.Shake(0.0025f, 0.2f);
                        }
                    }
                    break;
                case EventKind.Cushion:
                    _sound?.Play(Sfx.Cushion, strength * 0.8f);
                    break;
                case EventKind.Pocketed:
                    _sound?.Play(e.A == Layout.Striker ? Sfx.Foul : e.A == Layout.Queen ? Sfx.Queen : Sfx.Pocket, 0.8f);
                    Haptics.Pulse(0.6f);
                    dropping.Add(e.A);
                    // It sinks, and the pocket bursts as the lip swallows it.
                    if (e.B >= 0 && e.B < 4)
                        host.StartCoroutine(_board.Pocket(e.A, e.B,
                            e.A == Layout.Striker ? BurstKind.Foul : e.A == Layout.Queen ? BurstKind.Queen : BurstKind.Coin));
                    break;
            }
        }
    }
}
