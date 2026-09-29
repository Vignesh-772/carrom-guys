// Every sound is synthesised at start-up, so there is no audio to license
// and nothing binary in the repo. Lessons carried over from ChessMate:
//   * a phone speaker reproduces almost nothing below 500 Hz — the knocks
//     are built around 1.2–2.4 kHz or they read as "no sound at all";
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
    }

    public sealed class SoundBank : MonoBehaviour
    {
        const int Rate = 44100;
        readonly Dictionary<Sfx, AudioClip> _clips = new Dictionary<Sfx, AudioClip>();
        AudioSource[] _voices;
        int _next;

        void Awake()
        {
            try
            {
                _voices = new AudioSource[8];
                for (int i = 0; i < _voices.Length; i++)
                {
                    _voices[i] = gameObject.AddComponent<AudioSource>();
                    _voices[i].playOnAwake = false;
                    _voices[i].spatialBlend = 0;
                }
                var rng = new System.Random(7);
                _clips[Sfx.CoinHit] = Knock("coin_hit", 0.045f, new[] { 1850f, 2650f, 4100f }, 70f, rng, 0.35f);
                _clips[Sfx.StrikerHit] = Knock("striker_hit", 0.06f, new[] { 1350f, 2200f, 3300f }, 55f, rng, 0.3f);
                _clips[Sfx.Cushion] = Knock("cushion", 0.08f, new[] { 900f, 1500f, 2400f }, 40f, rng, 0.5f);
                _clips[Sfx.Pocket] = Pocket(rng);
                _clips[Sfx.Foul] = Tones("foul", new[] { 740f, 520f }, 0.14f);
                _clips[Sfx.Turn] = Tones("turn", new[] { 1320f }, 0.07f);
                _clips[Sfx.Win] = Tones("win", new[] { 1046f, 1318f, 1568f, 2093f }, 0.12f);
                _clips[Sfx.Tap] = Knock("tap", 0.02f, new[] { 2400f }, 120f, rng, 0.2f);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Sounds unavailable: {e.Message}");
            }
        }

        /// <param name="strength">0–1, usually impact speed over full power.</param>
        public void Play(Sfx sfx, float strength = 1f)
        {
            try
            {
                if (!Settings.Sound || _voices == null || !_clips.TryGetValue(sfx, out var clip)) return;
                var v = _voices[_next++ % _voices.Length];
                v.pitch = 0.94f + 0.12f * UnityEngine.Random.value;
                v.PlayOneShot(clip, Mathf.Clamp(0.15f + strength, 0.15f, 1f));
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
