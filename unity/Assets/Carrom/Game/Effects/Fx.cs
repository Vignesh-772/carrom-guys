// Table effects: a pocket burst (a thin ring of light swelling out of the
// hole and a few sparks, gold for the queen), a ring of carrom powder on hard
// hits, a faint trail behind a fast striker, and confetti for a win. Pure
// presentation, driven by ShotPlayer (and the match, for the win); none of it
// touches the simulation, and all of it is a handful of pooled flat quads
// with generated sprites, so it costs nearly nothing on a phone.
//
// The flash and the powder lie on the board, under the pieces: a coin going
// over a flash hides it, instead of the flash washing the coin out to white.
// Nothing outlives about half a second except the confetti.
using System;
using System.Collections.Generic;
using Carrom.Game.Art;
using UnityEngine;

namespace Carrom.Game.Effects
{
    public enum BurstKind
    {
        Coin,
        Queen,
        /// <summary>The striker went in: a foul.</summary>
        Foul,
    }

    public sealed class Fx : MonoBehaviour
    {
        /// <summary>Height sparks are drawn at: above the pieces (7.5 mm), below the camera's near plane.</summary>
        const float Layer = 0.0095f;
        /// <summary>Height of what lies on the board (flash rings, powder): just above the surface, under the pieces.</summary>
        const float Surface = 0.0006f;
        /// <summary>Confetti flutters above everything.</summary>
        const float Air = 0.03f;
        const float TrailSpeed = 1.1f; // m/s before the striker leaves a trail
        /// <summary>Where the flash ring's line sits in its sprite, as a fraction of the half-size.</summary>
        const float RingAt = 0.84f;
        const float TrailSeconds = 0.085f;

        sealed class Sprite
        {
            public Transform T;
            public Material M;
            public bool Additive;
            public bool Active;
            public float Age, Life;
            public Vector3 Pos, Vel;
            public float Drag;
            public float Size0, Size1;
            public float Stretch;
            public float Spin, Angle;
            public Color Colour;
            public float Fade; // exponent on the fade-out
            /// <summary>Confetti: how fast the flake turns over (rad/s; 0 for none) and where it starts.</summary>
            public float Flutter, Phase;
        }

        readonly List<Sprite> _sprites = new List<Sprite>();
        Mesh _quad;
        Texture2D _glow, _ring, _dust, _sparkle, _flake;
        readonly List<(Vector3 at, float time)> _recentBursts = new List<(Vector3, float)>();
        Transform _striker;
        LineRenderer _trail;
        readonly List<(Vector3 pos, float time)> _history = new List<(Vector3, float)>();
        Vector3 _lastStriker;
        bool _hadStriker;

        /// <summary>Raised for every pocket burst (tests time their captures on it).</summary>
        public event Action<Vector3, BurstKind> Burst;

        public void Init(Transform striker)
        {
            _striker = striker;
            _quad = ProceduralMeshes.FlatQuad(1f);
            _glow = Texture("FxGlow", ProceduralTextures.Glow(128));
            _ring = Texture("FxRing", ProceduralTextures.FlashRing(256, RingAt));
            _dust = Texture("FxDust", ProceduralTextures.Dust(128, 5));
            _sparkle = Texture("FxSparkle", ProceduralTextures.Sparkle(128));
            _flake = Texture("FxFlake", ProceduralTextures.SoftSquare(32, 0.2f, 255, 255));

            var go = new GameObject("StrikerTrail");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            _trail = go.AddComponent<LineRenderer>();
            // HDR, so the streak glows over pale maple instead of vanishing into it.
            _trail.material = Materials.Additive(_glow, new Color(1.7f, 1.55f, 1.25f, 0.6f));
            _trail.useWorldSpace = true;
            _trail.alignment = LineAlignment.TransformZ;
            _trail.numCapVertices = 6;
            _trail.textureMode = LineTextureMode.Stretch;
            _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _trail.receiveShadows = false;
            _trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(1f, 1f));
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 1f) });
            _trail.colorGradient = g;
            _trail.positionCount = 0;
            _trail.enabled = false;
        }

        static Texture2D Texture(string name, Pixels px)
        {
            var t = px.ToTexture(name);
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        /// <summary>A coin, the queen or the striker dropping into the pocket at <paramref name="at"/>.</summary>
        public void PocketBurst(Vector3 at, BurstKind kind)
        {
            // HDR colours, so the bloom makes the ring glow even over pale maple. The
            // ring lies on the board under the pieces, so a coin over it hides it
            // instead of being washed out: drawn above them, two coins going in
            // together once bloomed into one white blob.
            Color flash, spark;
            int sparks;
            float scale;
            switch (kind)
            {
                case BurstKind.Queen:
                    flash = new Color(1.9f, 1.15f, 0.25f, 1f);
                    spark = new Color(2.4f, 1.6f, 0.4f, 1f);
                    sparks = 10;
                    scale = 1.2f;
                    break;
                case BurstKind.Foul:
                    flash = new Color(1.8f, 0.4f, 0.25f, 1f);
                    spark = new Color(2.2f, 0.6f, 0.35f, 1f);
                    sparks = 6;
                    scale = 0.9f;
                    break;
                default:
                    flash = new Color(1.5f, 1.2f, 0.75f, 1f);
                    spark = new Color(2.1f, 1.75f, 1.15f, 1f);
                    sparks = 8;
                    scale = 1f;
                    break;
            }
            float now = Time.time;
            _recentBursts.RemoveAll(b => now - b.time > 0.2f);
            bool again = false;
            foreach (var b in _recentBursts)
                if ((b.at - at).sqrMagnitude < 0.0004f) again = true;
            _recentBursts.Add((at, now));

            var flat = new Vector3(at.x, Surface, at.z);
            // A thin ring swelling out of the hole, from the mouth's edge; for the
            // queen a second, later one. A second coin in the same pocket at once
            // adds sparks, not another ring.
            float mouth = 2f * (float)(Carrom.Core.Params.PocketCapture * Play.BoardView.MetresPerUnit) / RingAt;
            if (!again)
            {
                Spawn(true, _ring, flat, Vector3.zero, 0f, mouth, mouth * 2.7f * scale, 0.3f, flash, 1.1f);
                if (kind == BurstKind.Queen)
                {
                    var late = Spawn(true, _ring, flat, Vector3.zero, 0f, mouth, mouth * 3.4f, 0.36f, new Color(flash.r, flash.g, flash.b, 0.6f), 1.3f);
                    late.Age = -0.09f;
                }
            }
            else sparks = 4;
            // Sparks thrown from the mouth toward the board: crisp four-point glints
            // and short streaks, all gone within half a second.
            var toCentre = new Vector3(-at.x, 0, -at.z).normalized;
            var p = new Vector3(at.x, Layer, at.z);
            for (int i = 0; i < sparks; i++)
            {
                float a = Mathf.Lerp(-1.25f, 1.25f, (i + UnityEngine.Random.Range(0.1f, 0.9f)) / sparks);
                var dir = Quaternion.Euler(0, a * Mathf.Rad2Deg, 0) * toCentre;
                float speed = UnityEngine.Random.Range(0.3f, 0.62f) * scale;
                bool star = i % 2 == 0;
                var s = Spawn(true, star ? _sparkle : _glow, p + dir * 0.02f, dir * speed, 5f,
                    star ? 0.022f * scale : 0.007f * scale, star ? 0.006f : 0.003f, UnityEngine.Random.Range(0.32f, 0.46f), spark, 1.2f);
                if (star)
                {
                    s.Spin = UnityEngine.Random.Range(-260f, 260f);
                    s.Angle = UnityEngine.Random.Range(0f, 90f);
                }
                else s.Stretch = 3.6f;
            }
            Burst?.Invoke(at, kind);
        }

        /// <summary>A small glint left behind a flying coin: a sparkle that turns and fades in a quarter second.</summary>
        public void Glint(Vector3 at)
        {
            var s = Spawn(true, _sparkle, at + new Vector3(UnityEngine.Random.Range(-0.004f, 0.004f), 0f, UnityEngine.Random.Range(-0.004f, 0.004f)), Vector3.zero, 0f,
                0.022f, 0.005f, 0.28f, new Color(2f, 1.7f, 1.1f, 1f), 1.2f);
            s.Spin = UnityEngine.Random.Range(-300f, 300f);
            s.Angle = UnityEngine.Random.Range(0f, 90f);
        }

        /// <summary>Powder knocked off the board where two pieces met hard (<paramref name="strength"/> 0–1): a quick ring of grains, under the pieces.</summary>
        public void Puff(Vector3 at, float strength)
        {
            var s = Spawn(false, _dust, new Vector3(at.x, Surface + 0.0001f, at.z), Vector3.zero, 0f,
                0.012f, 0.026f + 0.014f * strength, 0.3f, new Color(1f, 0.99f, 0.95f, 0.3f + 0.25f * strength), 1.6f);
            s.Angle = UnityEngine.Random.Range(0f, 360f);
        }

        /// <summary>
        /// Confetti over the board for a win: bright paper flakes thrown out from
        /// <paramref name="centre"/>, turning over as they drift, gone in about
        /// two seconds. For the match to call when the local player wins.
        /// </summary>
        public void Confetti(Vector3 centre, int count = 70)
        {
            var palette = new[]
            {
                new Color(1f, 0.78f, 0.18f), new Color(0.95f, 0.26f, 0.3f), new Color(0.2f, 0.62f, 0.95f),
                new Color(0.3f, 0.82f, 0.45f), new Color(1f, 0.5f, 0.15f), new Color(0.78f, 0.36f, 0.92f), Color.white,
            };
            for (int i = 0; i < count; i++)
            {
                var dir = Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * Vector3.forward;
                float speed = UnityEngine.Random.Range(0.25f, 0.95f);
                var c = palette[i % palette.Length];
                var s = Spawn(false, _flake, new Vector3(centre.x, Air + UnityEngine.Random.Range(0f, 0.02f), centre.z) + dir * 0.03f,
                    dir * speed, 1.9f, UnityEngine.Random.Range(0.011f, 0.016f), UnityEngine.Random.Range(0.01f, 0.014f),
                    UnityEngine.Random.Range(1.6f, 2.4f), new Color(c.r, c.g, c.b, 1f), 3f);
                s.Spin = UnityEngine.Random.Range(-220f, 220f);
                s.Angle = UnityEngine.Random.Range(0f, 360f);
                s.Flutter = UnityEngine.Random.Range(5f, 11f);
                s.Phase = UnityEngine.Random.Range(0f, 6.28f);
                s.Stretch = 1f;
            }
        }

        /// <summary>How many effect sprites are on the table now.</summary>
        public int ActiveEffects
        {
            get
            {
                int n = 0;
                foreach (var s in _sprites)
                    if (s.Active) n++;
                return n;
            }
        }

        /// <summary>Clear every effect at once (a new game, the result screen).</summary>
        public void Clear()
        {
            foreach (var s in _sprites)
            {
                s.Active = false;
                s.T.gameObject.SetActive(false);
            }
            _recentBursts.Clear();
        }

        Sprite Spawn(bool additive, Texture2D tex, Vector3 pos, Vector3 vel, float drag, float size0, float size1, float life, Color colour, float fade)
        {
            Sprite s = null;
            foreach (var x in _sprites)
                if (!x.Active && x.Additive == additive)
                {
                    s = x;
                    break;
                }
            if (s == null)
            {
                var go = new GameObject("Fx");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _quad;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                var m = additive ? Materials.Additive(tex, Color.white) : Materials.Overlay(tex, Color.white);
                r.sharedMaterial = m;
                s = new Sprite { T = go.transform, M = m, Additive = additive };
                _sprites.Add(s);
            }
            s.M.SetTexture("_BaseMap", tex);
            s.Active = true;
            s.T.gameObject.SetActive(true);
            s.Age = 0;
            s.Life = life;
            s.Pos = pos;
            s.Vel = vel;
            s.Drag = drag;
            s.Size0 = size0;
            s.Size1 = size1;
            s.Stretch = 1;
            s.Spin = 0;
            s.Angle = 0;
            s.Colour = colour;
            s.Fade = fade;
            s.Flutter = 0;
            s.Phase = 0;
            Animate(s, 0);
            return s;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            foreach (var s in _sprites)
            {
                if (!s.Active) continue;
                s.Age += dt;
                if (s.Age >= s.Life)
                {
                    s.Active = false;
                    s.T.gameObject.SetActive(false);
                    continue;
                }
                Animate(s, dt);
            }
        }

        // After the coroutines have moved the striker this frame, so the trail ends at it.
        void LateUpdate() => UpdateTrail();

        static void Animate(Sprite s, float dt)
        {
            if (s.Age < 0)
            {
                // Not started yet (a delayed ring): drawn at nothing.
                s.T.localScale = Vector3.zero;
                return;
            }
            s.Pos += s.Vel * dt;
            s.Vel *= Mathf.Exp(-s.Drag * dt);
            s.Angle += s.Spin * dt;
            float t = Mathf.Clamp01(s.Age / s.Life);
            float ease = 1 - (1 - t) * (1 - t);
            float size = Mathf.Lerp(s.Size0, s.Size1, ease);
            s.T.localPosition = s.Pos;
            float heading = s.Vel.sqrMagnitude > 1e-8f ? Mathf.Atan2(s.Vel.x, s.Vel.z) * Mathf.Rad2Deg : s.Angle;
            s.T.localRotation = Quaternion.Euler(0, s.Stretch > 1 ? heading : s.Angle, 0);
            if (s.Flutter > 0)
            {
                // A paper flake turning over: its width swings through zero; a little
                // longer than wide.
                float turn = Mathf.Abs(Mathf.Sin(s.Phase + s.Age * s.Flutter));
                s.T.localScale = new Vector3(size * (0.15f + 0.85f * turn), 1, size * 1.6f);
            }
            else s.T.localScale = s.Stretch > 1 ? new Vector3(size, 1, size * s.Stretch) : new Vector3(size, 1, size);
            // Confetti holds its colour and fades only at the end; the rest fade from the start.
            float alpha = s.Flutter > 0 ? s.Colour.a * (1 - t * t * t * t) : s.Colour.a * Mathf.Pow(1 - t, s.Fade);
            Materials.SetTint(s.M, new Color(s.Colour.r, s.Colour.g, s.Colour.b, alpha));
        }

        void UpdateTrail()
        {
            if (_striker == null || _trail == null) return;
            float now = Time.time;
            bool on = _striker.gameObject.activeInHierarchy;
            var pos = _striker.position;
            float dt = Mathf.Max(1e-4f, Time.deltaTime);
            float speed = on && _hadStriker ? Vector3.Distance(pos, _lastStriker) / dt : 0f;
            _lastStriker = pos;
            _hadStriker = on;
            if (on && speed > TrailSpeed) _history.Add((new Vector3(pos.x, 0.0078f, pos.z), now));
            while (_history.Count > 0 && now - _history[0].time > TrailSeconds) _history.RemoveAt(0);
            if (!on || _history.Count < 2)
            {
                _trail.enabled = false;
                if (!on) _history.Clear();
                return;
            }
            _trail.enabled = true;
            _trail.positionCount = _history.Count;
            for (int i = 0; i < _history.Count; i++) _trail.SetPosition(i, _history[i].pos);
            _trail.widthMultiplier = Play.BoardView.StrikerRadius * 1.5f;
        }
    }
}
