// Table effects, pure presentation (none of it touches the simulation):
//   - a pocket burst, a crisp event: a bright ring that swells out of the
//     pocket and fades, a short star flash, and a dozen sparks thrown out
//     with streaks that arc down the screen; more and gold for the queen,
//     red for a foul;
//   - a ring of carrom powder on hard hits;
//   - a soft tapered ribbon behind a fast striker, in its skin's colour,
//     longer the faster it goes, fading once it slows;
//   - a short streak behind a fast coin, so a hard contact or a pot stays
//     readable when a coin crosses several of its widths in one frame;
//   - a thin tapering trail and a pop for a coin flying to the scorer's panel;
//   - confetti for a win, falling over the whole screen from above its top.
// All of it is pooled flat quads and a few line ribbons with generated
// sprites, so it costs next to nothing on a phone.
//
// The burst's sprites are alpha-blended "hot" sprites (ProceduralTextures:
// a white-hot core and an edge in the tint's colour), so they read on pale
// maple as on the dark rail; nothing soft or creamy is laid over the
// corner. They are drawn above the rails and caps, so the ring drapes over
// the frame's corner instead of being cut to a quarter by it. Powder and the
// striker's ribbon lie on the board, under the pieces. Nothing but the
// confetti outlives about half a second.
//
// The hot sprites are the only things on the table bright enough to pass the
// bloom threshold, so the rendering setup runs bloom only while one is alive
// (AnyHot): its passes cost about a third of a frame's bandwidth, and for
// the rest of the game they would add nothing.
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
        /// <summary>Height the burst is drawn at: over the caps (about 10 mm), well under the camera's near plane.</summary>
        public const float BurstHeight = 0.034f;
        /// <summary>Height of what lies on the board (powder, the striker's ribbon): just above the surface, under the pieces.</summary>
        const float Surface = 0.0006f;
        const float TrailSpeed = 0.9f; // m/s before the striker leaves a ribbon
        /// <summary>Where the burst ring's line sits in its sprite, as a fraction of the half-size.</summary>
        const float RingAt = 0.86f;
        /// <summary>The ribbon fades over this long once the striker slows.</summary>
        const float TrailFade = 0.15f;
        /// <summary>Screen-down pull on sparks, m/s²: they arc as they fly, as in every 2D burst.</summary>
        const float SparkGravity = 1.6f;

        sealed class Sprite
        {
            public Transform T;
            public Material M;
            public bool Additive;
            public bool Active;
            public float Age, Life;
            public Vector3 Pos, Vel, Accel;
            public float Drag;
            public float Size0, Size1;
            /// <summary>Length over width; over 1 the sprite lies along its velocity, longer the faster it goes.</summary>
            public float Stretch;
            public float Spin, Angle;
            public Color Colour, Colour1;
            public float Fade; // exponent on the fade-out
            /// <summary>A hot sprite (ring, star, spark): bright enough for bloom.</summary>
            public bool Hot;
        }

        sealed class Flake
        {
            public Transform T;
            public Material M;
            public float Age, Life;
            public Vector3 Pos, Vel;
            public Quaternion Rot;
            public Vector3 Spin; // axis × degrees per second
            public Color Front, Back;
            public bool Metal;
            public float Sway, SwayRate, Phase;
            public LineRenderer Ribbon;
            public float Length;
        }

        readonly List<Sprite> _sprites = new List<Sprite>();
        readonly List<Flake> _flakes = new List<Flake>();
        Mesh _quad;
        Texture2D _ring, _star, _spark, _dust, _sparkle, _flake, _ribbon, _ribbonCore, _thread;
        readonly List<(Vector3 at, float time)> _recentBursts = new List<(Vector3, float)>();
        Transform _striker;
        LineRenderer _trailGlow, _trailCore;
        readonly List<(Vector3 pos, float time, float speed)> _history = new List<(Vector3, float, float)>();
        Vector3 _lastStriker, _lastStrikerBefore;
        bool _hadStriker;
        float _slowSince = -1f;
        Color _trailColour = new Color(0.25f, 0.5f, 1f);
        float _sinceGhost;
        /// <summary>The arena's glow: confetti leaves out colours of its hue, which vanished against it.</summary>
        Color _arena = new Color(0.65f, 0.23f, 0.18f);

        sealed class Follow
        {
            public Transform Target;
            public LineRenderer Line;
            public readonly List<(Vector3 pos, float time)> Points = new List<(Vector3, float)>();
            public float Gone = -1f;
        }

        readonly List<Follow> _follows = new List<Follow>();

        sealed class CoinStreak
        {
            public LineRenderer Line;
            public int Frame = -1;
        }

        readonly Dictionary<int, CoinStreak> _streaks = new Dictionary<int, CoinStreak>();
        /// <summary>A coin's streak covers this much of its travel (seconds), up to StreakMaxLength (metres).</summary>
        const float StreakSeconds = 0.025f, StreakMaxLength = 0.12f;

        static readonly List<Fx> Live = new List<Fx>();
        int _hot;

        /// <summary>A hot sprite is alive on some table: bloom has something to do.</summary>
        public static bool AnyHot
        {
            get
            {
                foreach (var fx in Live)
                    if (fx._hot > 0) return true;
                return false;
            }
        }

        void OnEnable()
        {
            if (!Live.Contains(this)) Live.Add(this);
        }

        void OnDisable() => Live.Remove(this);

        /// <summary>Raised for every pocket burst (tests time their captures on it).</summary>
        public event Action<Vector3, BurstKind> Burst;

        /// <summary>
        /// Paint the effects' sprites into <paramref name="sheet"/>: pure managed code, run on
        /// the painter's thread at launch (BoardView) and here only when none were handed over.
        /// </summary>
        public static void PaintSprites(SpriteSheet sheet)
        {
            sheet.Add("FxRing", ProceduralTextures.HotRing(256, RingAt));
            sheet.Add("FxStar", ProceduralTextures.HotStar(128));
            sheet.Add("FxSpark", ProceduralTextures.HotStreak(64));
            sheet.Add("FxDust", ProceduralTextures.Dust(128, 5));
            sheet.Add("FxSparkle", ProceduralTextures.Sparkle(128));
            sheet.Add("FxFlake", ProceduralTextures.SoftSquare(32, 0.12f, 255, 255));
            // Even across its middle with a short soft edge: a gaussian's long thin edge,
            // the colour laid thinly over maple, read as a grey fringe.
            // Even across its middle with a short soft edge: a long soft edge laid the
            // colour thinly over maple, and blue thinly over yellow is grey.
            // Even along their length (the line's own gradient and taper end them).
            sheet.Add("FxRibbon", ProceduralTextures.Ribbon(64, 1.6f, along: false, flat: 5f));
            sheet.Add("FxRibbonCore", ProceduralTextures.Ribbon(64, 7f, along: false, flat: 2.6f));
            sheet.Add("FxThread", ProceduralTextures.Ribbon(64, 5f));
            sheet.Add("FxGhostRing", ProceduralTextures.CrispRing(128, 0.9f, 0.1f));
        }

        /// <summary>Set up for the striker <paramref name="striker"/>, with sprites painted ahead (<see cref="PaintSprites"/>) or, without them, painted now.</summary>
        public void Init(Transform striker, SpriteSheet sprites = null)
        {
            _striker = striker;
            _quad = ProceduralMeshes.FlatQuad(1f);
            if (sprites == null || !sprites.Has("FxRing"))
            {
                sprites = new SpriteSheet();
                PaintSprites(sprites);
            }
            _ring = Texture("FxRing", sprites);
            _star = Texture("FxStar", sprites);
            _spark = Texture("FxSpark", sprites);
            _dust = Texture("FxDust", sprites);
            _sparkle = Texture("FxSparkle", sprites);
            _flake = Texture("FxFlake", sprites);
            _ribbon = Texture("FxRibbon", sprites);
            _ribbonCore = Texture("FxRibbonCore", sprites);
            _thread = Texture("FxThread", sprites);
            _ghostRing = Texture("FxGhostRing", sprites);

            // The skin's colour at the rim, nearly solid to a short clean edge (laid on
            // thinly, blue over yellow maple is grey, and added, it went lavender), with a
            // near-white core of light added down its middle, and crisp outline ghosts of
            // the striker left behind it. Neither ribbon has round caps: a cap reached past
            // the striker's head as a dark crescent.
            _trailGlow = Ribbon("StrikerTrail", _ribbon, 0, additive: false);
            _trailCore = Ribbon("StrikerTrailCore", _ribbonCore, 1, additive: true);
            // About as wide as the striker at its head (which covers it), narrowing to
            // nothing: the taper, not a fade, carries it out, so its colour stays clear
            // to the tip instead of thinning to grey over the maple. Set once: both used to be
            // made afresh every frame the striker flew.
            var taper = new AnimationCurve(new Keyframe(0f, 0f, 0f, 1.6f), new Keyframe(0.5f, 0.74f), new Keyframe(1f, 1f, 0.4f, 0f));
            _trailGlow.widthCurve = taper;
            _trailCore.widthCurve = taper;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.3f), new GradientAlphaKey(1f, 1f) });
            _trailGlow.colorGradient = g;
            _trailCore.colorGradient = g;
        }

        readonly List<Vector3> _trailPoints = new List<Vector3>();

        Texture2D _ghostRing;

        /// <summary>The arena's glow colour (the theme's), so the confetti never matches it.</summary>
        public void SetArena(Color glow) => _arena = glow;

        LineRenderer Ribbon(string name, Texture2D tex, int order, bool additive = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = additive ? Materials.Additive(tex, Color.white) : Materials.Overlay(tex, Color.white);
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.TransformZ;
            lr.numCapVertices = 0;
            lr.numCornerVertices = 2;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sortingOrder = order;
            lr.positionCount = 0;
            lr.enabled = false;
            return lr;
        }

        static Texture2D Texture(string name, SpriteSheet sprites)
        {
            var t = sprites.Texture(name);
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        /// <summary>
        /// The colour of the striker's ribbon: Skins.TrailColour (the skin's
        /// colour that stands out on the board), made luminous. Laid over pale
        /// maple, a navy print read as a dark wedge, a shadow, not a trail.
        /// </summary>
        public void SetTrailColour(Color c) => _trailColour = Luminous(c);

        /// <summary>The same hue, bright and clear: a trail is light, never a stain.</summary>
        public static Color Luminous(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            // Pale skins (ivory, silver, pearl) keep a whisper of their tint; the rest are
            // vivid, so the colour holds over maple instead of greying.
            s = s < 0.15f ? s : Mathf.Clamp(s, 0.7f, 0.9f);
            v = Mathf.Max(v, 0.97f);
            return Color.HSVToRGB(h, s, v);
        }

        Vector3? _launch;

        /// <summary>
        /// The striker is shot from <paramref name="world"/>: its ribbon starts
        /// there. On a slow frame the striker is already well on its way before
        /// the ribbon first sees it, and the ribbon came out a stub.
        /// </summary>
        public void LaunchFrom(Vector3 world)
        {
            _launch = world;
            _history.Clear();
        }

        // ------------------------------------------------------------------
        // Pocket burst.

        /// <summary>
        /// A coin, the queen or the striker dropping into the pocket at
        /// <paramref name="at"/>: a ring swells out of the mouth and fades, a
        /// star flashes for a sixth of a second, and sparks fly out with
        /// streaks. Display colours: each sprite's edge shows as the colour,
        /// its core white-hot.
        /// </summary>
        public void PocketBurst(Vector3 at, BurstKind kind)
        {
            Color edge, deep, flash;
            int sparks;
            float scale;
            switch (kind)
            {
                case BurstKind.Queen:
                    edge = Grade.Hex(0xFFD23C);
                    deep = Grade.Hex(0xF28C00);
                    flash = Grade.Hex(0xFFE680);
                    sparks = 16;
                    scale = 1.25f;
                    break;
                case BurstKind.Foul:
                    edge = Grade.Hex(0xFF7A5C);
                    deep = Grade.Hex(0xD8261A);
                    flash = Grade.Hex(0xFFB09A);
                    sparks = 10;
                    scale = 0.95f;
                    break;
                default:
                    // A saturated gold edge: a pale one vanished over maple.
                    edge = Grade.Hex(0xFFC845);
                    deep = Grade.Hex(0xFF9420);
                    flash = Grade.Hex(0xFFF4D6);
                    sparks = 12;
                    scale = 1f;
                    break;
            }
            float now = Time.time;
            _recentBursts.RemoveAll(b => now - b.time > 0.2f);
            bool again = false;
            foreach (var b in _recentBursts)
                if ((b.at - at).sqrMagnitude < 0.0004f) again = true;
            _recentBursts.Add((at, now));

            float boost = ProceduralTextures.HotBoost;
            float mouth = 2f * (float)(Carrom.Core.Params.PocketCapture * Play.BoardView.MetresPerUnit);
            var over = new Vector3(at.x, BurstHeight, at.z);
            if (!again)
            {
                // The ring: out of the mouth to about two and a half times its size, thinning as it fades.
                var ring = Spawn(false, _ring, over, Vector3.zero, 0f, mouth * 0.7f / RingAt, mouth * 2.5f * scale / RingAt, 0.34f, Hot(edge, boost), 1.6f);
                ring.Colour1 = Hot(deep, boost);
                if (kind == BurstKind.Queen)
                {
                    var late = Spawn(false, _ring, over + Vector3.up * 0.0004f, Vector3.zero, 0f, mouth * 0.6f / RingAt, mouth * 3.1f / RingAt, 0.36f, Hot(flash, boost), 1.7f);
                    late.Colour1 = Hot(deep, boost);
                    late.Age = -0.07f;
                }
                // The star: a short, sharp flash over the mouth.
                var star = Spawn(false, _star, over + Vector3.up * 0.0008f, Vector3.zero, 0f, mouth * 1.7f * scale, mouth * 2.5f * scale, 0.2f, Hot(flash, boost), 1.6f);
                star.Colour1 = Hot(edge, boost);
                star.Angle = kind == BurstKind.Queen ? 0f : 22.5f;
                star.Spin = kind == BurstKind.Queen ? 60f : -40f;
            }
            else sparks = sparks / 2;

            // Sparks, all round the mouth (over the frame and the arena as over the board),
            // stretched along their flight, slowing and pulled down the screen as they go.
            var down = -Lighting.ScreenUp * SparkGravity;
            float turn = UnityEngine.Random.Range(0f, 360f);
            for (int i = 0; i < sparks; i++)
            {
                float a = turn + 360f * i / sparks + UnityEngine.Random.Range(-10f, 10f);
                var dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                float speed = UnityEngine.Random.Range(0.65f, 1.2f) * Mathf.Sqrt(scale);
                var s = Spawn(false, _spark, over + Vector3.up * 0.0012f + dir * mouth * 0.3f, dir * speed, 3f,
                    UnityEngine.Random.Range(0.0068f, 0.0086f) * Mathf.Sqrt(scale), 0.0038f, UnityEngine.Random.Range(0.32f, 0.45f), Hot(i % 3 == 0 ? flash : edge, boost), 1.1f);
                s.Accel = down;
                s.Stretch = UnityEngine.Random.Range(5f, 7f);
                s.Colour1 = Hot(deep, boost);
            }
            Burst?.Invoke(at, kind);
        }

        /// <summary>The material tint for a hot sprite whose edge shows as <paramref name="display"/>.</summary>
        static Color Hot(Color display, float boost) => Grade.Paint(display, boost);

        /// <summary>A small glint: a sparkle that turns and fades in a quarter second.</summary>
        public void Glint(Vector3 at)
        {
            var s = Spawn(true, _sparkle, at + new Vector3(UnityEngine.Random.Range(-0.004f, 0.004f), 0f, UnityEngine.Random.Range(-0.004f, 0.004f)), Vector3.zero, 0f,
                0.022f, 0.005f, 0.28f, new Color(2f, 1.7f, 1.1f, 1f), 1.2f);
            s.Spin = UnityEngine.Random.Range(-300f, 300f);
            s.Angle = UnityEngine.Random.Range(0f, 90f);
        }

        /// <summary>
        /// A pop where a flying coin lands on the scorer's panel: a crisp ring,
        /// a small star and a few short sparks, about a third of a second.
        /// <paramref name="size"/> is the coin's apparent diameter there, metres.
        /// </summary>
        public void Pop(Vector3 at, float size)
        {
            float boost = ProceduralTextures.HotBoost;
            var edge = Grade.Hex(0xFFD23C);
            var deep = Grade.Hex(0xF28C00);
            var ring = Spawn(false, _ring, at, Vector3.zero, 0f, size * 0.8f / RingAt, size * 2.2f / RingAt, 0.28f, Hot(edge, boost), 1.5f);
            ring.Colour1 = Hot(deep, boost);
            var star = Spawn(false, _star, at + Vector3.up * 0.0005f, Vector3.zero, 0f, size * 1.1f, size * 1.6f, 0.16f, Hot(Grade.Hex(0xFFF0B0), boost), 1.8f);
            star.Angle = 22.5f;
            for (int i = 0; i < 8; i++)
            {
                var dir = Quaternion.Euler(0, i * 45f + UnityEngine.Random.Range(-12f, 12f), 0) * Vector3.forward;
                var s = Spawn(false, _spark, at + dir * size * 0.45f, dir * size * 9f, 4f, size * 0.13f, size * 0.07f, 0.26f, Hot(edge, boost), 1.2f);
                s.Stretch = 5f;
                s.Colour1 = Hot(deep, boost);
            }
        }

        /// <summary>
        /// A thin trail of light behind <paramref name="target"/> while it lives
        /// (a coin flying to the panel), tapering to a point, fading out after it
        /// is gone. <paramref name="width"/> in metres at the head; the coin
        /// covers the head, so what shows is a fine thread, not a blade.
        /// </summary>
        public void Trail(Transform target, Color colour, float width)
        {
            var f = new Follow { Target = target, Line = Ribbon("FlightTrail", _thread, 2) };
            f.Line.widthMultiplier = width;
            f.Line.widthCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0.6f), new Keyframe(0.7f, 0.45f), new Keyframe(1f, 1f));
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.6f), new GradientAlphaKey(0.95f, 1f) });
            f.Line.colorGradient = g;
            Materials.SetTint(f.Line.sharedMaterial, colour);
            _follows.Add(f);
        }

        /// <summary>
        /// A fast coin's streak this frame: a tapered ribbon on the board back along its path
        /// from <paramref name="head"/> (world), about 25 ms of its travel long. Called each
        /// frame it should show; a frame without a call and it is gone.
        /// </summary>
        public void Streak(int id, Vector3 head, Vector3 velocity)
        {
            float speed = velocity.magnitude;
            if (speed < 1e-4f) return;
            // A streak lives one frame: at the idle rate every other one would never be drawn.
            Play.FramePace.Poke();
            if (!_streaks.TryGetValue(id, out var s))
            {
                s = new CoinStreak { Line = Ribbon("CoinStreak", _thread, 0, additive: false) };
                s.Line.widthMultiplier = Play.BoardView.CoinRadius * 1.6f;
                s.Line.widthCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 1.2f), new Keyframe(1f, 1f));
                var g = new Gradient();
                g.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 1f) });
                s.Line.colorGradient = g;
                // The coin's own colour, laid thinly: a white streak behind a black coin read as a scratch.
                var kind = Carrom.Core.Layout.KindOf(id);
                var tint = kind == Carrom.Core.Kind.Black ? new Color(0.12f, 0.1f, 0.09f, 0.4f)
                    : kind == Carrom.Core.Kind.Queen ? new Color(0.86f, 0.14f, 0.1f, 0.5f)
                    : new Color(1f, 0.97f, 0.9f, 0.55f);
                Materials.SetTint(s.Line.sharedMaterial, Grade.Paint(tint));
                _streaks[id] = s;
            }
            float length = Mathf.Min(StreakMaxLength, speed * StreakSeconds);
            var back = -velocity / speed;
            var tip = new Vector3(head.x, Surface + 0.0002f, head.z);
            var tail = tip + new Vector3(back.x, 0f, back.z) * length;
            s.Line.positionCount = 2;
            s.Line.SetPosition(0, tail);
            s.Line.SetPosition(1, tip);
            s.Line.enabled = true;
            s.Frame = Time.frameCount;
        }

        void UpdateStreaks()
        {
            foreach (var s in _streaks.Values)
                if (s.Frame != Time.frameCount && s.Line.enabled) s.Line.enabled = false;
        }

        // ------------------------------------------------------------------
        // Powder.

        /// <summary>Powder knocked off the board where two pieces met hard (<paramref name="strength"/> 0–1): a quick ring of grains, under the pieces.</summary>
        public void Puff(Vector3 at, float strength)
        {
            // Quick and faint: a ring of grains still there a moment later read as a stain.
            var s = Spawn(false, _dust, new Vector3(at.x, Surface + 0.0001f, at.z), Vector3.zero, 0f,
                0.012f, 0.026f + 0.014f * strength, 0.2f, new Color(1f, 0.99f, 0.95f, 0.18f + 0.2f * strength), 2.6f);
            s.Angle = UnityEngine.Random.Range(0f, 360f);
        }

        // ------------------------------------------------------------------
        // Confetti.

        /// <summary>Gold leaf, cream and white always; one more colour, the one furthest in hue from the arena's glow.</summary>
        static readonly Color[] Accents =
        {
            new Color(0.84f, 0.07f, 0.16f), // crimson
            new Color(1f, 0.55f, 0.1f),     // saffron
            new Color(0.08f, 0.68f, 0.62f), // teal
            new Color(0.2f, 0.42f, 0.9f),   // royal blue
            new Color(0.9f, 0.25f, 0.6f),   // rani pink
            new Color(0.3f, 0.72f, 0.3f),   // leaf green
        };

        (Color c, bool metal, float weight)[] Palette()
        {
            Color.RGBToHSV(_arena, out float ah, out _, out _);
            Color accent = Accents[0];
            float apart = -1f;
            foreach (var c in Accents)
            {
                Color.RGBToHSV(c, out float h, out _, out _);
                float d = Mathf.Min(Mathf.Abs(h - ah), 1f - Mathf.Abs(h - ah));
                if (d > apart)
                {
                    apart = d;
                    accent = c;
                }
            }
            return new[]
            {
                (new Color(1f, 0.8f, 0.3f), true, 0.38f),    // gold leaf
                (new Color(1f, 0.93f, 0.78f), false, 0.2f),  // cream
                (new Color(1f, 0.99f, 0.97f), false, 0.16f), // white
                (accent, false, 0.26f),
            };
        }

        /// <summary>
        /// The far side of a flake, as it shows when turned from the light: gold leaf
        /// deepens toward amber (scaled down, it went olive), paper to a warm shade
        /// (scaled down, cream went grey).
        /// </summary>
        static Color BackOf(Color c, bool metal)
        {
            if (metal) return new Color(0.82f, 0.5f, 0.12f);
            Color.RGBToHSV(c, out float h, out float sat, out float v);
            return sat < 0.25f ? new Color(c.r * 0.88f, c.g * 0.82f, c.b * 0.74f) : Color.HSVToRGB(h, Mathf.Min(1f, sat * 1.05f), v * 0.72f);
        }

        static (Color c, bool metal) Pick((Color c, bool metal, float weight)[] palette)
        {
            float r = UnityEngine.Random.value;
            foreach (var p in palette)
            {
                if (r < p.weight) return (p.c, p.metal);
                r -= p.weight;
            }
            return (palette[0].c, palette[0].metal);
        }

        /// <summary>
        /// Confetti for a win: paper and gold-leaf flakes, and a few streamers,
        /// falling over the whole screen from above its top edge, tumbling (each
        /// flake shades as it turns, gold glints), swaying and slowing in the air,
        /// gone in about four seconds. For the match to call when the local
        /// player wins; <paramref name="centre"/> is kept for callers and unused.
        /// </summary>
        public void Confetti(Vector3 centre, int count = -1)
        {
            // Each flake is an object of its own; an old phone's tier asks for fewer.
            if (count < 0) count = Services.QualityTier.Look.Confetti;
            var cam = ViewCamera();
            var up = Lighting.ScreenUp;
            var right = Lighting.ScreenRight;
            var palette = Palette();
            // A few broad streamers: many thin ones read as sticks.
            const int streamers = 6;
            for (int i = 0; i < count + streamers; i++)
            {
                bool streamer = i >= count;
                float height = UnityEngine.Random.Range(0.05f, 0.28f);
                // Just above the screen's top edge, anywhere across it; some already on
                // their way in, the rest a moment behind.
                var at = AboveTheTop(cam, height, UnityEngine.Random.Range(-0.06f, 1.06f), UnityEngine.Random.Range(1.02f, 1.3f));
                var (c, metal) = Pick(palette);
                // Streamers are gold or the accent: a cream one read as a white thread.
                if (streamer) (c, metal) = (palette[i % 2 == 0 ? 0 : 3].c, i % 2 == 0);
                var f = new Flake
                {
                    Age = -UnityEngine.Random.Range(0f, 0.7f),
                    Life = UnityEngine.Random.Range(3.4f, 4.2f),
                    Pos = at,
                    Vel = -up * UnityEngine.Random.Range(0.75f, 1.5f) + right * UnityEngine.Random.Range(-0.18f, 0.18f),
                    Rot = UnityEngine.Random.rotation,
                    Spin = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(220f, 520f),
                    Front = c,
                    Back = BackOf(c, metal),
                    Metal = metal,
                    Sway = UnityEngine.Random.Range(0.05f, 0.16f),
                    SwayRate = UnityEngine.Random.Range(2.2f, 4.4f),
                    Phase = UnityEngine.Random.Range(0f, 6.28f),
                };
                if (streamer)
                {
                    f.Length = UnityEngine.Random.Range(0.1f, 0.16f);
                    f.Ribbon = StreamerLine(f, UnityEngine.Random.Range(0.013f, 0.017f));
                }
                else
                {
                    var go = new GameObject("Confetti");
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = _quad;
                    var r = go.AddComponent<MeshRenderer>();
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    f.M = Materials.Overlay(_flake, c);
                    r.sharedMaterial = f.M;
                    f.T = go.transform;
                    f.T.localPosition = at;
                    f.T.localRotation = f.Rot;
                    float w = UnityEngine.Random.Range(0.011f, 0.019f);
                    float aspect = UnityEngine.Random.value < 0.3f ? UnityEngine.Random.Range(2.2f, 3.2f) : UnityEngine.Random.Range(1.1f, 1.7f);
                    f.T.localScale = new Vector3(w, 1f, w * aspect);
                }
                Show(f, false);
                _flakes.Add(f);
            }
        }

        LineRenderer StreamerLine(Flake f, float width)
        {
            var go = new GameObject("Streamer");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = Materials.Overlay(null, f.Front * 1.2f);
            lr.useWorldSpace = false;
            lr.alignment = LineAlignment.View;
            lr.positionCount = 16;
            lr.widthMultiplier = width;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            // The ribbon twists: it narrows where it turns edge-on, every few centimetres.
            var twist = new AnimationCurve();
            for (int k = 0; k <= 6; k++) twist.AddKey(k / 6f, k % 2 == 0 ? 1f : 0.45f);
            lr.widthCurve = twist;
            return lr;
        }

        /// <summary>The camera the table is seen through (null in a bare test scene).</summary>
        Camera ViewCamera()
        {
            var rig = FindAnyObjectByType<Play.CameraRig>();
            if (rig != null && rig.Camera != null) return rig.Camera;
            return Camera.main;
        }

        /// <summary>The point at <paramref name="height"/> over the board seen at viewport (x, y), in this object's space.</summary>
        Vector3 AboveTheTop(Camera cam, float height, float x, float y)
        {
            if (cam == null)
                return transform.InverseTransformPoint(new Vector3((x - 0.5f) * 1f, height, 1.05f + (y - 1f) * 0.5f));
            var ray = cam.ViewportPointToRay(new Vector3(x, y, 0f));
            float along = (transform.TransformPoint(new Vector3(0, height, 0)).y - ray.origin.y) / Mathf.Min(-1e-4f, ray.direction.y);
            return transform.InverseTransformPoint(ray.origin + ray.direction * along);
        }

        static void Release(Flake f)
        {
            if (f.T != null) Destroy(f.T.gameObject);
            if (f.M != null) Destroy(f.M);
            if (f.Ribbon != null)
            {
                Destroy(f.Ribbon.sharedMaterial);
                Destroy(f.Ribbon.gameObject);
            }
        }

        void Show(Flake f, bool on)
        {
            if (f.T != null) f.T.gameObject.SetActive(on);
            if (f.Ribbon != null) f.Ribbon.enabled = on;
        }

        /// <summary>How many effect sprites (and confetti) are on the table now.</summary>
        public int ActiveEffects
        {
            get
            {
                int n = _flakes.Count;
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
            _hot = 0;
            foreach (var f in _flakes) Release(f);
            _flakes.Clear();
            _recentBursts.Clear();
            _history.Clear();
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
            s.Hot = tex == _ring || tex == _star || tex == _spark;
            if (s.Hot) _hot++;
            s.Active = true;
            s.T.gameObject.SetActive(true);
            s.Age = 0;
            s.Life = life;
            s.Pos = pos;
            s.Vel = vel;
            s.Accel = Vector3.zero;
            s.Drag = drag;
            s.Size0 = size0;
            s.Size1 = size1;
            s.Stretch = 1;
            s.Spin = 0;
            s.Angle = 0;
            s.Colour = colour;
            s.Colour1 = colour;
            s.Fade = fade;
            Animate(s, 0);
            return s;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            bool moving = _flakes.Count > 0 || _follows.Count > 0;
            foreach (var s in _sprites)
            {
                if (!s.Active) continue;
                moving = true;
                s.Age += dt;
                if (s.Age >= s.Life)
                {
                    s.Active = false;
                    s.T.gameObject.SetActive(false);
                    if (s.Hot) _hot--;
                    continue;
                }
                Animate(s, dt);
            }
            UpdateConfetti(dt);
            // An effect on the table is motion: every frame is drawn while one lives.
            if (moving) Play.FramePace.Poke();
        }

        // After the coroutines have moved the striker this frame, so the ribbon ends at it.
        void LateUpdate()
        {
            UpdateTrail();
            UpdateFollows();
            UpdateStreaks();
        }

        static void Animate(Sprite s, float dt)
        {
            if (s.Age < 0)
            {
                // Not started yet (a delayed ring): drawn at nothing.
                s.T.localScale = Vector3.zero;
                return;
            }
            s.Vel += s.Accel * dt;
            s.Pos += s.Vel * dt;
            s.Vel *= Mathf.Exp(-s.Drag * dt);
            s.Angle += s.Spin * dt;
            float t = Mathf.Clamp01(s.Age / s.Life);
            float ease = 1 - (1 - t) * (1 - t);
            float size = Mathf.Lerp(s.Size0, s.Size1, ease);
            s.T.localPosition = s.Pos;
            float speed = s.Vel.magnitude;
            float heading = speed > 1e-4f ? Mathf.Atan2(s.Vel.x, s.Vel.z) * Mathf.Rad2Deg : s.Angle;
            s.T.localRotation = Quaternion.Euler(0, s.Stretch > 1 ? heading : s.Angle, 0);
            // A streak is as long as it is fast: it shortens as it slows.
            float length = s.Stretch > 1 ? Mathf.Lerp(2f, s.Stretch, Mathf.Clamp01(speed / 0.6f)) : 1f;
            s.T.localScale = new Vector3(size, 1, size * length);
            float alpha = s.Colour.a * Mathf.Pow(1 - t, s.Fade);
            var c = Color.Lerp(s.Colour, s.Colour1, Mathf.SmoothStep(0f, 1f, t * 1.4f));
            Materials.SetTint(s.M, new Color(c.r, c.g, c.b, alpha));
        }

        void UpdateConfetti(float dt)
        {
            if (_flakes.Count == 0) return;
            var up = Lighting.ScreenUp;
            var right = Lighting.ScreenRight;
            var key = transform.InverseTransformDirection(Lighting.KeyDirection);
            var view = Vector3.up;
            var half = (key + view).normalized;
            for (int i = _flakes.Count - 1; i >= 0; i--)
            {
                var f = _flakes[i];
                f.Age += dt;
                if (f.Age < 0) continue;
                if (f.Age >= f.Life)
                {
                    Release(f);
                    _flakes.RemoveAt(i);
                    continue;
                }
                if (f.Age - dt < 0) Show(f, true);
                // Falls down the screen, air drag holding it to a slow drift, swaying side to side.
                f.Vel += -up * (1.1f * dt);
                f.Vel *= Mathf.Exp(-1.5f * dt);
                var sway = right * (Mathf.Sin(f.Phase + f.Age * f.SwayRate) * f.Sway);
                f.Pos += (f.Vel + sway) * dt;
                f.Rot = Quaternion.AngleAxis(f.Spin.magnitude * dt, f.Spin.normalized) * f.Rot;
                float fade = Mathf.Clamp01((f.Life - f.Age) / 0.5f);
                if (f.Ribbon != null)
                {
                    // The streamer: its head leads, the rest follows behind it, rippling.
                    var back = (-f.Vel).normalized;
                    var side = Vector3.Cross(Vector3.up, back).normalized;
                    for (int k = 0; k < f.Ribbon.positionCount; k++)
                    {
                        float along = k / (f.Ribbon.positionCount - 1f);
                        var p = f.Pos + back * (along * f.Length) + side * (Mathf.Sin(f.Phase + along * 3.6f - f.Age * 6f) * 0.011f * along);
                        f.Ribbon.SetPosition(k, p);
                    }
                    // Its two sides show in turn as it twists: one lit, one in shade.
                    float side2 = Mathf.Sin(f.Phase + f.Age * 5f);
                    var tone = (side2 >= 0 ? f.Front : f.Back) * (0.86f + 0.14f * Mathf.Abs(side2));
                    Materials.SetTint(f.Ribbon.sharedMaterial, Grade.Paint(new Color(Mathf.Min(1f, tone.r), Mathf.Min(1f, tone.g), Mathf.Min(1f, tone.b), fade)));
                    continue;
                }
                f.T.localPosition = f.Pos;
                f.T.localRotation = f.Rot;
                // Lit as it turns: the face toward the light is bright, the far face
                // dimmer, edge-on darker still; gold leaf flashes when it mirrors the light.
                var n = f.Rot * Vector3.up;
                bool front = Vector3.Dot(n, view) >= 0;
                if (!front) n = -n;
                float lambert = Mathf.Max(0f, Vector3.Dot(n, key));
                var baseColour = front ? f.Front : f.Back;
                // Display colours, put through the grade so they show as chosen.
                float light = 0.8f + 0.2f * lambert;
                var c = baseColour * light;
                if (f.Metal)
                {
                    float glint = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(n, half)), 48f);
                    c = Color.Lerp(c, new Color(1f, 0.96f, 0.82f), glint);
                }
                Materials.SetTint(f.M, Grade.Paint(new Color(Mathf.Min(1f, c.r), Mathf.Min(1f, c.g), Mathf.Min(1f, c.b), fade)));
            }
        }

        // ------------------------------------------------------------------
        // Ribbons.

        void UpdateTrail()
        {
            if (_striker == null || _trailGlow == null) return;
            float now = Time.time;
            bool on = _striker.gameObject.activeInHierarchy;
            var pos = _striker.position;
            float dt = Mathf.Max(1e-4f, Time.deltaTime);
            float speed = on && _hadStriker ? Vector3.Distance(pos, _lastStriker) / dt : 0f;
            _lastStrikerBefore = _lastStriker;
            _lastStriker = pos;
            _hadStriker = on;
            if (!on)
            {
                _history.Clear();
                _trailGlow.enabled = _trailCore.enabled = false;
                _slowSince = -1f;
                return;
            }
            var head = new Vector3(pos.x, Surface + 0.0003f, pos.z);
            if (speed > TrailSpeed)
            {
                // Where it was last frame starts the ribbon: with long frames the first
                // fast frame alone already covers a good stretch.
                if (_history.Count == 0)
                {
                    var from = _launch ?? _lastStrikerBefore;
                    _history.Add((new Vector3(from.x, head.y, from.z), now - dt, speed));
                }
                _launch = null;
                _history.Add((head, now, speed));
                _slowSince = -1f;
            }
            else if (_history.Count > 0 && _slowSince < 0) _slowSince = now;
            while (_history.Count > 0 && now - _history[0].time > 0.4f) _history.RemoveAt(0);
            float fade = 1f;
            if (_slowSince >= 0)
            {
                fade = 1f - (now - _slowSince) / TrailFade;
                if (fade <= 0f) _history.Clear();
            }
            if (_history.Count < 1)
            {
                _trailGlow.enabled = _trailCore.enabled = false;
                return;
            }
            // As long as the striker is fast: about a tenth of a second of its travel at
            // its top speed lately (a hard shot leaves a ribbon several strikers long),
            // measured along its path back from where it is now.
            float peak = 0;
            foreach (var h in _history)
                if (now - h.time < 0.12f) peak = Mathf.Max(peak, h.speed);
            float reach = Mathf.Clamp(peak * 0.1f, 0.05f, 0.26f);
            // Ghosts of the striker's outline left behind it as it flies, fading at once.
            if (speed > TrailSpeed * 1.4f && fade >= 1f)
            {
                _sinceGhost += speed * dt;
                float every = Play.BoardView.StrikerRadius * 1.6f;
                if (_sinceGhost >= every)
                {
                    _sinceGhost %= every;
                    float d = Play.BoardView.StrikerRadius * 2f / 0.9f;
                    var ghost = Spawn(false, _ghostRing, new Vector3(pos.x, Surface + 0.0002f, pos.z), Vector3.zero, 0f, d, d * 0.94f, 0.1f,
                        Grade.Paint(new Color(_trailColour.r, _trailColour.g, _trailColour.b, 0.9f)), 1.2f);
                    ghost.Angle = 0f;
                }
            }
            var points = _trailPoints;
            points.Clear();
            points.Add(head);
            float run = 0;
            for (int i = _history.Count - 1; i >= 0 && run < reach; i--)
            {
                var p = _history[i].pos;
                float d = Vector3.Distance(points[points.Count - 1], p);
                if (d < 1e-5f) continue;
                if (run + d > reach)
                {
                    points.Add(Vector3.Lerp(points[points.Count - 1], p, (reach - run) / d));
                    run = reach;
                    break;
                }
                points.Add(p);
                run += d;
            }
            if (points.Count < 2 || run < 0.01f)
            {
                _trailGlow.enabled = _trailCore.enabled = false;
                return;
            }
            points.Reverse();
            // Speed sets how long and wide it is, not how see-through: a half-transparent
            // blue over yellow maple was lavender.
            float strength = Mathf.Clamp01((peak - TrailSpeed) / 2f);
            float alpha = Mathf.Clamp01((peak - TrailSpeed) / 0.4f) * Mathf.Clamp01(fade);
            _trailGlow.positionCount = _trailCore.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++)
            {
                _trailGlow.SetPosition(i, points[i]);
                _trailCore.SetPosition(i, points[i]);
            }
            // The taper and the gradient are set once (Init); the width follows the speed.
            float r = Play.BoardView.StrikerRadius;
            _trailGlow.widthMultiplier = r * 1.9f * (0.7f + 0.3f * strength);
            _trailCore.widthMultiplier = r * 1.1f * (0.7f + 0.3f * strength);
            var c = _trailColour;
            var core = Color.Lerp(c, Color.white, 0.75f);
            Materials.SetTint(_trailGlow.sharedMaterial, Grade.Paint(new Color(c.r, c.g, c.b, 0.95f * alpha)));
            Materials.SetTint(_trailCore.sharedMaterial, Grade.Paint(new Color(core.r, core.g, core.b, 0.72f * alpha)));
            _trailGlow.enabled = _trailCore.enabled = true;
        }

        void UpdateFollows()
        {
            float now = Time.time;
            for (int i = _follows.Count - 1; i >= 0; i--)
            {
                var f = _follows[i];
                if (f.Target != null) f.Points.Add((f.Target.position, now));
                else if (f.Gone < 0) f.Gone = now;
                while (f.Points.Count > 0 && now - f.Points[0].time > 0.085f) f.Points.RemoveAt(0);
                if (f.Gone >= 0 && (now - f.Gone > 0.15f || f.Points.Count < 2))
                {
                    Destroy(f.Line.gameObject);
                    _follows.RemoveAt(i);
                    continue;
                }
                f.Line.positionCount = f.Points.Count;
                for (int k = 0; k < f.Points.Count; k++) f.Line.SetPosition(k, f.Points[k].pos);
                f.Line.enabled = f.Points.Count >= 2;
            }
        }
    }
}
