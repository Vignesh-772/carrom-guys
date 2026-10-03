// The game's sounds: CC0 recordings (wooden discs clashing, a striker's
// crack, a coin knocking the frame, a drop into the pocket — cut and
// normalised by tools/make_sounds.py, credited in Art/CREDITS.md), with the
// old synthesised sounds as the fallback for any clip that is missing.
// Lessons carried over from ChessMate:
//   * a phone speaker reproduces almost nothing below 500 Hz — the clips are
//     high-passed and the synthesised knocks built around 1.2–2.4 kHz, or
//     they read as "no sound at all";
//   * sound is decoration and fails silently: an audio error must never
//     become a shot that did not happen.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Services
{
    public enum Sfx
    {
        CoinHit,
        StrikerHit,
        Cushion,
        Pocket,
        Foul,
        Turn,
        Win,
        Tap,
        /// <summary>The queen dropping: the pocket plus a bright chime.</summary>
        Queen,
    }

    public sealed class SoundBank : MonoBehaviour
    {
        const int Rate = 44100;
        const string Folder = "Carrom/Audio/";

        readonly Dictionary<Sfx, List<AudioClip>> _clips = new Dictionary<Sfx, List<AudioClip>>();
        readonly Dictionary<Sfx, int> _last = new Dictionary<Sfx, int>();
        readonly Dictionary<Sfx, float> _lastAt = new Dictionary<Sfx, float>();
        AudioClip _chime;
        AudioSource[] _voices;
        int _next;
        int _playedThisFrame;
        int _frame = -1;

        /// <summary>How many clips are recordings rather than synthesised (tests and the settings screen read this).</summary>
        public int RecordedClips { get; private set; }

        void Awake()
        {
            try
            {
                _voices = new AudioSource[10];
                for (int i = 0; i < _voices.Length; i++)
                {
                    _voices[i] = gameObject.AddComponent<AudioSource>();
                    _voices[i].playOnAwake = false;
                    _voices[i].spatialBlend = 0;
                }
                var rng = new System.Random(7);
                Use(Sfx.CoinHit, Recorded("coin_hit_1", "coin_hit_2", "coin_hit_3", "coin_hit_4"),
                    () => Knock("coin_hit", 0.045f, new[] { 1850f, 2650f, 4100f }, 70f, rng, 0.35f));
                Use(Sfx.StrikerHit, Recorded("striker_hit_1", "striker_hit_2"),
                    () => Knock("striker_hit", 0.06f, new[] { 1350f, 2200f, 3300f }, 55f, rng, 0.3f));
                Use(Sfx.Cushion, Recorded("cushion_1", "cushion_2"),
                    () => Knock("cushion", 0.08f, new[] { 900f, 1500f, 2400f }, 40f, rng, 0.5f));
                Use(Sfx.Pocket, Recorded("pocket"), () => Pocket(rng));
                Use(Sfx.Queen, Recorded("pocket"), () => Pocket(rng));
                Use(Sfx.Tap, Recorded("tap"), () => Knock("tap", 0.02f, new[] { 2400f }, 120f, rng, 0.2f));
                Use(Sfx.Turn, Recorded("turn"), () => Tones("turn", new[] { 1320f }, 0.07f));
                Use(Sfx.Foul, null, () => Tones("foul", new[] { 740f, 520f }, 0.14f));
                Use(Sfx.Win, null, () => Tones("win", new[] { 1046f, 1318f, 1568f, 2093f }, 0.12f));
                _chime = Chime();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Sounds unavailable: {e.Message}");
            }
        }

        void Use(Sfx sfx, List<AudioClip> recorded, Func<AudioClip> synth)
        {
            if (recorded != null && recorded.Count > 0)
            {
                _clips[sfx] = recorded;
                RecordedClips += recorded.Count;
                return;
            }
            _clips[sfx] = new List<AudioClip> { synth() };
        }

        static List<AudioClip> Recorded(params string[] names)
        {
            var list = new List<AudioClip>();
            foreach (var n in names)
            {
                var clip = Resources.Load<AudioClip>(Folder + n);
                if (clip != null) list.Add(clip);
            }
            return list;
        }

        /// <param name="strength">0–1, usually impact speed over full power.</param>
        public void Play(Sfx sfx, float strength = 1f)
        {
            try
            {
                if (!Settings.Sound || _voices == null || !_clips.TryGetValue(sfx, out var list) || list.Count == 0) return;
                // A break fires dozens of contacts in a few frames: a few voices are a
                // clatter, all of them are noise (and cut each other off).
                if (Time.frameCount != _frame)
                {
                    _frame = Time.frameCount;
                    _playedThisFrame = 0;
                }
                if (_playedThisFrame >= 4) return;
                if (_lastAt.TryGetValue(sfx, out var at) && Time.unscaledTime - at < 0.018f && strength < 0.8f) return;
                _lastAt[sfx] = Time.unscaledTime;
                _playedThisFrame++;

                int pick = 0;
                if (list.Count > 1)
                {
                    // Never the same clip twice running; harder hits favour the fuller clips (listed last).
                    _last.TryGetValue(sfx, out int prev);
                    int lo = strength > 0.55f ? list.Count / 2 : 0;
                    int hi = strength < 0.25f ? Math.Max(1, list.Count / 2) : list.Count;
                    pick = UnityEngine.Random.Range(lo, hi);
                    if (pick == prev) pick = lo + (pick - lo + 1) % Math.Max(1, hi - lo);
                    _last[sfx] = pick;
                }
                var v = _voices[_next++ % _voices.Length];
                float basePitch = sfx == Sfx.StrikerHit ? 0.96f : 1f;
                v.pitch = basePitch * (0.96f + 0.08f * UnityEngine.Random.value);
                float volume = Mathf.Clamp(0.18f + 0.82f * Mathf.Pow(Mathf.Clamp01(strength), 0.7f), 0.15f, 1f);
                v.PlayOneShot(list[pick], volume);
                if (sfx == Sfx.Queen && _chime != null)
                {
                    var c = _voices[_next++ % _voices.Length];
                    c.pitch = 1f;
                    c.PlayOneShot(_chime, 0.55f);
                }
            }
            catch (Exception)
            {
                // Decoration only.
            }
        }

        /// <summary>A wooden knock: a few damped partials plus a burst of filtered noise.</summary>
        static AudioClip Knock(string name, float seconds, float[] partials, float decay, System.Random rng, float noise)
        {
            int n = (int)(Rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float env = Mathf.Exp(-t * decay);
                float s = 0;
                for (int p = 0; p < partials.Length; p++)
                    s += Mathf.Sin(2 * Mathf.PI * partials[p] * t) * (1f / (p + 1));
                float hiss = ((float)rng.NextDouble() * 2 - 1) * noise * Mathf.Exp(-t * decay * 3);
                data[i] = (s * 0.5f + hiss) * env * 0.8f;
            }
            return Clip(name, data);
        }

        static AudioClip Pocket(System.Random rng)
        {
            int n = (int)(Rate * 0.22f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                // A soft drop into the net: a falling knock then a muffled thud.
                float f = 1400f - 2600f * t;
                float knock = Mathf.Sin(2 * Mathf.PI * f * t) * Mathf.Exp(-t * 30f);
                float thud = Mathf.Sin(2 * Mathf.PI * 700f * t) * Mathf.Exp(-(t - 0.06f) * (t - 0.06f) * 900f);
                float hiss = ((float)rng.NextDouble() * 2 - 1) * 0.15f * Mathf.Exp(-t * 25f);
                data[i] = (knock * 0.6f + thud * 0.5f + hiss) * 0.8f;
            }
            return Clip("pocket", data);
        }

        /// <summary>The queen's chime: a quick bright arpeggio with a shimmer, all above 1 kHz.</summary>
        static AudioClip Chime()
        {
            float[] notes = { 1568f, 2093f, 2637f };
            const float step = 0.06f, ring = 0.5f;
            int n = (int)(Rate * (step * notes.Length + ring));
            var data = new float[n];
            for (int k = 0; k < notes.Length; k++)
            {
                int start = (int)(Rate * step * k);
                for (int i = 0; start + i < n; i++)
                {
                    float t = i / (float)Rate;
                    float env = Mathf.Min(1f, t * 400f) * Mathf.Exp(-t * 7f);
                    float s = Mathf.Sin(2 * Mathf.PI * notes[k] * t) + 0.35f * Mathf.Sin(2 * Mathf.PI * notes[k] * 2.01f * t) * Mathf.Exp(-t * 12f);
                    data[start + i] += s * env * 0.22f;
                }
            }
            return Clip("queen_chime", data);
        }

        static AudioClip Tones(string name, float[] notes, float each)
        {
            int per = (int)(Rate * each);
            var data = new float[per * notes.Length];
            for (int k = 0; k < notes.Length; k++)
            {
                for (int i = 0; i < per; i++)
                {
                    float t = i / (float)Rate;
                    float env = Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 18f);
                    data[k * per + i] = (Mathf.Sin(2 * Mathf.PI * notes[k] * t) + 0.3f * Mathf.Sin(4 * Mathf.PI * notes[k] * t)) * env * 0.35f;
                }
            }
            return Clip(name, data);
        }

        static AudioClip Clip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
