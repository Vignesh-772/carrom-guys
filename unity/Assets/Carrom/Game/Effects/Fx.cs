// Table effects: a pocket burst (a ring flash and sparks, gold for the
// queen), a puff of carrom powder on hard hits, and a faint trail behind a
// fast striker. Pure presentation, driven by ShotPlayer; none of it touches
// the simulation, and all of it is a handful of pooled flat quads with
// generated sprites, so it costs nearly nothing on a phone.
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
        /// <summary>Height effects are drawn at: above the pieces (7.5 mm), below the camera's near plane.</summary>
        const float Layer = 0.0095f;
        const float TrailSpeed = 1.1f; // m/s before the striker leaves a trail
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
        }

        readonly List<Sprite> _sprites = new List<Sprite>();
        Mesh _quad;
        Texture2D _glow, _ring, _puff;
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
            _ring = Texture("FxRing", ProceduralTextures.RingGlow(256, 0.78f, 0.08f));
            _puff = Texture("FxPuff", ProceduralTextures.Puff(128, 5));

            var go = new GameObject("StrikerTrail");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            _trail = go.AddComponent<LineRenderer>();
            _trail.material = Materials.Additive(_glow, new Color(1f, 0.96f, 0.86f, 0.55f));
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
            Color flash, spark;
            int sparks;
            float scale;
            switch (kind)
            {
                case BurstKind.Queen:
                    flash = new Color(1f, 0.78f, 0.28f);
                    spark = new Color(1f, 0.82f, 0.36f);
                    sparks = 16;
                    scale = 1.35f;
                    break;
                case BurstKind.Foul:
                    flash = new Color(1f, 0.3f, 0.24f);
                    spark = new Color(1f, 0.45f, 0.35f);
                    sparks = 6;
                    scale = 0.9f;
                    break;
                default:
                    flash = new Color(1f, 0.93f, 0.78f);
                    spark = new Color(1f, 0.88f, 0.62f);
                    sparks = 9;
                    scale = 1f;
                    break;
            }
            var p = new Vector3(at.x, Layer, at.z);
            Spawn(true, _ring, p, Vector3.zero, 0f, 0.035f * scale, 0.13f * scale, 0.42f, flash * 1.3f, 1.6f);
            Spawn(true, _glow, p, Vector3.zero, 0f, 0.06f * scale, 0.09f * scale, 0.28f, flash, 1.2f);
            // Sparks fly out of the pocket toward the board (and a little everywhere).
            var toCentre = new Vector3(-at.x, 0, -at.z).normalized;
            for (int i = 0; i < sparks; i++)
            {
                float a = UnityEngine.Random.Range(-1.6f, 1.6f);
                var dir = Quaternion.Euler(0, a * Mathf.Rad2Deg, 0) * toCentre;
                float speed = UnityEngine.Random.Range(0.22f, 0.55f) * scale;
                var s = Spawn(true, _glow, p, dir * speed, 4.5f, 0.012f * scale, 0.004f, UnityEngine.Random.Range(0.3f, 0.55f), spark * 1.4f, 1f);
                s.Stretch = 3.2f;
            }
            Burst?.Invoke(at, kind);
        }

        /// <summary>Powder kicked up where two pieces met hard (<paramref name="strength"/> 0–1).</summary>
        public void Puff(Vector3 at, float strength)
        {
            int n = strength > 0.75f ? 4 : 3;
            for (int i = 0; i < n; i++)
            {
                var dir = Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * Vector3.forward;
                var s = Spawn(false, _puff, new Vector3(at.x, Layer, at.z) + dir * 0.004f, dir * UnityEngine.Random.Range(0.02f, 0.06f), 3f,
                    0.016f, 0.05f + 0.03f * strength, UnityEngine.Random.Range(0.55f, 0.8f), new Color(1f, 0.99f, 0.95f, 0.22f + 0.22f * strength), 1.3f);
                s.Spin = UnityEngine.Random.Range(-90f, 90f);
                s.Angle = UnityEngine.Random.Range(0f, 360f);
            }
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
            UpdateTrail();
        }

        static void Animate(Sprite s, float dt)
        {
            s.Pos += s.Vel * dt;
            s.Vel *= Mathf.Exp(-s.Drag * dt);
            s.Angle += s.Spin * dt;
            float t = Mathf.Clamp01(s.Age / s.Life);
            float ease = 1 - (1 - t) * (1 - t);
            float size = Mathf.Lerp(s.Size0, s.Size1, ease);
            s.T.localPosition = s.Pos;
            float heading = s.Vel.sqrMagnitude > 1e-8f ? Mathf.Atan2(s.Vel.x, s.Vel.z) * Mathf.Rad2Deg : s.Angle;
            s.T.localRotation = Quaternion.Euler(0, s.Stretch > 1 ? heading : s.Angle, 0);
            s.T.localScale = s.Stretch > 1 ? new Vector3(size, 1, size * s.Stretch) : new Vector3(size, 1, size);
            float alpha = s.Colour.a * Mathf.Pow(1 - t, s.Fade);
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
