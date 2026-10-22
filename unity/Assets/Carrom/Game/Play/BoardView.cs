// The table as seen: the arena the board floats in, the board and its thin
// rail with gold corner caps, pockets, pieces, contact shadows and the
// aiming overlays. It draws positions it is given and decides nothing.
// World units are metres; board +y is world +z; the surface is at y = 0.
//
// Looks are data (Art/BoardThemes, Art/Skins): ApplyTheme and SetStrikerSkin
// swap them at any time. Painted maps arrive from the painter thread a moment
// later; until then the previous ones (or flat colours in the theme's own
// tones: never white, which lit up a slow phone's screen) stay on screen.
// Even the arena and the small sprites are painted there: at launch the main
// thread only builds meshes and uploads finished pixels, a step a frame
// behind the loading view (BuildSteps).
//
// The surface, pockets and pieces are lit. The arena, the rail, the caps, the
// pocket rims and every overlay are painted and drawn unlit, in display
// colours put through Art/Grade, so they show on screen exactly as designed
// on every tier; they are painted again when the tier (and so the grade)
// changes. Painted maps are sized for the tier and the screen: a board
// texture larger than the board on screen is memory and painting time the
// player never sees (with this camera its top mip is never sampled). What is
// painted "from the upper left" follows the screen, not the board: when the
// view turns to another seat, each rail and cap takes the paint for the
// side of the screen it is now on.
using System;
using System.Collections;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Art;
using Carrom.Game.Effects;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Play
{
    public sealed class BoardView : MonoBehaviour
    {
        /// <summary>Metres per fixed-point unit.</summary>
        public const double MetresPerUnit = 1.0 / (Fixed.UnitsPerMm * 1000.0);

        public static float Half => (float)(Params.BoardHalf * MetresPerUnit);
        public static float CoinRadius => (float)(Params.CoinRadius * MetresPerUnit);
        public static float StrikerRadius => (float)(Params.StrikerRadius * MetresPerUnit);
        public const float CoinHeight = 0.0075f;
        public const float StrikerHeight = 0.007f;
        /// <summary>Width of the frame from the playing surface's edge to its outside: the thin rail (Art/FrameShape).</summary>
        public const float FrameWidth = FrameShape.RailWidth;
        /// <summary>The frame's highest point above the surface (the caps): what the camera frames.</summary>
        public const float FrameTop = FrameShape.Top;
        /// <summary>The arena, a little under the board, so the board floats over it.</summary>
        public const float TableLevel = -0.06f;
        /// <summary>The floor of a pocket: shallow, so from above the hole is a smooth dark gradient, not a drain with walls.</summary>
        public const float PocketDepth = 0.018f;
        /// <summary>The lip at a pocket's mouth: about 3 px on a 1080-wide phone (a 7 px turned ring read as a target).</summary>
        const float RimWidth = 0.0022f;

        public static Vector3 ToWorld(long x, long y, float height = 0) =>
            new Vector3((float)(x * MetresPerUnit), height, (float)(y * MetresPerUnit));

        public static Vector3 ToWorld(V2 p, float height = 0) => ToWorld(p.X, p.Y, height);

        /// <summary>World point on the board plane to fixed-point board coordinates (rounded).</summary>
        public static V2 ToBoard(Vector3 w) =>
            new V2((long)System.Math.Round(w.x / MetresPerUnit), (long)System.Math.Round(w.z / MetresPerUnit));

        readonly Transform[] _pieces = new Transform[Layout.BodyCount];
        /// <summary>Bumped whenever a piece is placed: a drop still animating gives up, instead of hiding a piece put back on the board.</summary>
        readonly int[] _placed = new int[Layout.BodyCount];
        readonly Transform[] _shadows = new Transform[Layout.BodyCount];
        Material _surface, _rail, _rim, _well, _net, _contact, _white, _black, _queen, _striker;
        MeshFilter _rails;
        readonly List<Transform> _rims = new List<Transform>();
        readonly Transform[] _caps = new Transform[4];
        readonly Material[] _capMats = new Material[4];
        Transform _arena;
        Material _arenaMat;
        Texture2D _arenaTex;
        /// <summary>The theme and grade the arena was last asked for: painted again only when they change.</summary>
        string _arenaFor;
        bool? _arenaHalf;
        /// <summary>The lacquer's normal and gloss maps, shared by every theme: loaded once, in the background.</summary>
        Texture2D _mapleNormal, _mapleGloss;
        bool _mapsLoading;
        MaterialPropertyBlock _dim;
        Texture2D _contactTexture;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        float _shadowReach;
        /// <summary>What the tier in force draws (QualityTier).</summary>
        TierLook _look = TierLook.For(Quality.High);
        bool _built;
        int _painting;
        int _boardSize;
        /// <summary>A board size asked for outright (store art), over the screen's; 0 for none.</summary>
        int _boardSizeAsked;
        float _viewYaw = float.NaN;

        public Transform Piece(int id) => _pieces[id];

        /// <summary>The effects drawn on the table (bursts, puffs, the striker's trail).</summary>
        public Fx Fx { get; private set; }

        public string ThemeId { get; private set; } = BoardThemes.Default;
        public string StrikerSkinId { get; private set; } = Skins.DefaultStriker;
        public string CoinSetId { get; private set; } = Skins.DefaultCoins;

        /// <summary>Every requested painted map (board, frame, coins, striker, arena) is on screen.</summary>
        public bool TexturesReady => _built && _painting == 0;

        /// <summary>Built (every step of <see cref="BuildSteps"/> done), whatever is still being painted.</summary>
        public bool Built => _built;

        /// <summary>The arena under the board has its painted gradient (until then it is one flat colour of its theme).</summary>
        public bool ArenaPainted { get; private set; }

        /// <summary>How long the build waits for the painter's sprites before painting them itself (seconds).</summary>
        public const float SpriteWait = 3f;

        /// <summary>
        /// Build the table, painting the player's own look first: the equipped board
        /// <paramref name="theme"/>, coin set <paramref name="coins"/> and striker
        /// <paramref name="striker"/> (null: the classic ones). The painter works one job at
        /// a time, and on an old phone a set nobody sees cost many seconds of flat colours.
        /// All at once, on this thread: the launch uses <see cref="BuildSteps"/>.
        /// </summary>
        public void Build(string theme = null, string coins = null, string striker = null)
        {
            var steps = BuildSteps(theme, coins, striker, spriteWait: 0f);
            while (steps.MoveNext()) { }
        }

        /// <summary>
        /// <see cref="Build"/> a step at a time, for a coroutine that runs one step a frame
        /// (each yield is a good place for a frame): the meshes and stand-in materials, then
        /// the sprites (painted meanwhile on the painter's thread, waited for up to
        /// <paramref name="spriteWait"/> seconds, then painted here; 0 paints them here at
        /// once), the effects, and the player's look.
        /// </summary>
        public IEnumerator BuildSteps(string theme = null, string coins = null, string striker = null, float spriteWait = SpriteWait)
        {
            var root = transform;
            _look = QualityTier.Look;
            _boardSize = BoardSizeForScreen();
            // The grade follows the tier (the rendering setup keeps it so); settled before the
            // first paint, or Low would paint every unlit part graded and then again without.
            Grade.SetActive(_look.Post);
            bool graded = Grade.Active;
            // First in the painter's queue: this build waits for them.
            string spritesKey = "sprites:" + (graded ? "graded" : "raw");
            if (spriteWait > 0f) ArtCache.RequestWork(spritesKey, () => TableSprites.Paint(graded), urgent: true);

            // Flat stand-ins until the painter delivers; close to the final colours so the swap is quiet.
            _surface = Materials.Pbr(null, null, null, new Color(0.87f, 0.72f, 0.5f), 0.75f);
            // Painted and unlit (ProceduralTextures.PocketBead): no light of its own to pay for.
            _rim = Materials.Unlit(null, new Color(0.08f, 0.05f, 0.04f), opaque: true);
            // The hole is painted, not lit: a smooth gradient from a dark grey in the
            // middle to near black at the rim, as the leading games draw it. Lit walls
            // seen down the hole read as the streaks of a drain.
            _well = Materials.Unlit(null, Color.black, opaque: true);
            // Black until its sprite is in (ApplySprites).
            _net = Materials.Unlit(null, Color.black, opaque: true);
            _white = Materials.Pbr(null, null, null, new Color(0.9f, 0.85f, 0.76f), 0.75f);
            _black = Materials.Pbr(null, null, null, new Color(0.11f, 0.09f, 0.08f), 0.75f);
            _queen = Materials.Pbr(null, null, null, new Color(0.62f, 0.02f, 0.05f), 0.75f);
            _striker = Materials.Pbr(null, null, null, new Color(0.95f, 0.94f, 0.91f), 0.9f);

            float half = Half;
            float inset = (float)(Params.PocketInset * MetresPerUnit);
            float pocketR = (float)(Params.PocketCapture * MetresPerUnit);

            // The mouth is the capture circle, as on a real board (where it touches both
            // cushions); its polished round-over and the well sit inside it.
            Spawn("Surface", ProceduralMeshes.Surface(half, inset, pocketR), _surface, root, Vector3.zero, shadows: false);

            // The rail: painted lacquer, unlit, drawn with the opaque things (it writes depth,
            // so the pieces' soft shadows never lie over it). Its theme's lacquer, flat, until
            // painted (PaintFrame).
            _rail = Materials.Unlit(null, Grade.Paint((Color)BoardThemes.Get(theme ?? BoardThemes.Default).Rail), opaque: true);
            var rails = Spawn("Frame", ProceduralMeshes.Rails(new[] { 0, 1, 2, 3 }, ProceduralTextures.RailTile), _rail, root, Vector3.zero, shadows: false);
            _rails = rails.GetComponent<MeshFilter>();
            // The caps: one quad per screen corner, over the rails' ends, under every effect.
            float capSpan = ProceduralTextures.CapHigh - ProceduralTextures.CapLow;
            var capQuad = ProceduralMeshes.FlatQuad(capSpan);
            for (int i = 0; i < 4; i++)
            {
                _capMats[i] = Materials.Unlit(null, Color.white, opaque: false);
                _capMats[i].renderQueue = CapQueue;
                _capMats[i].SetTextureScale("_BaseMap", new Vector2(0.5f, 0.5f));
                _capMats[i].SetTextureOffset("_BaseMap", new Vector2((i & 1) * 0.5f, (i >> 1) * 0.5f));
                _caps[i] = Spawn("CornerCap", capQuad, _capMats[i], root, Vector3.zero, shadows: false);
                // Shown once painted: unpainted, a cap is a square of flat colour.
                _caps[i].gameObject.SetActive(false);
            }

            var rimMesh = ProceduralMeshes.PocketRim(pocketR - RimWidth, RimWidth);
            var wellMesh = ProceduralMeshes.PocketWell(pocketR - RimWidth, -RimWidth, PocketDepth);
            foreach (var p in Layout.Pockets())
            {
                _rims.Add(Spawn("PocketRim", rimMesh, _rim, root, ToWorld(p), shadows: false));
                var well = Spawn("Pocket", wellMesh, _well, root, ToWorld(p), shadows: false);
                well.GetComponent<MeshRenderer>().sharedMaterials = new[] { _well, _net };
            }

            // The arena: a quad the size of every screen's view, turned with the view. Flat in
            // its theme's darkest colour until painted (PaintArena).
            _arenaMat = Materials.Unlit(null, Arena.Clear(BoardThemes.Get(theme ?? BoardThemes.Default)), opaque: true);
            _arena = Spawn("Arena", ProceduralMeshes.FlatQuad(1f), _arenaMat, root, Vector3.zero, shadows: false);
            _arena.localScale = new Vector3(Arena.Right - Arena.Left, 1f, Arena.Top - Arena.Bottom);
            _arena.GetComponent<MeshRenderer>().receiveShadows = false;

            // Clear until its sprite is in (ApplySprites): untextured, a blob is a white square.
            _contact = Materials.Overlay(null, new Color(1f, 1f, 1f, 0f));
            var contact = _contact;
            // Fewer segments on Low (the tier as the table is built; a later change keeps them).
            int segments = _look.CoinSegments;
            var coinMesh = ProceduralMeshes.Disc(CoinRadius, CoinHeight, CoinRadius * (1f - ProceduralMeshes.CoinTop), segments, 24f);
            var strikerMesh = ProceduralMeshes.Disc(StrikerRadius, StrikerHeight, StrikerRadius * 0.12f, segments * 4 / 3, 18f);
            var shadowMesh = ProceduralMeshes.FlatQuad(1f);
            // With real-time shadows the blob is the contact darkening just under and
            // behind the piece (a 7 mm coin's own shadow is only a few shadow-map
            // texels wide); on Low (no shadows) it is offset to stand in for the cast shadow.
            for (int id = 0; id < Layout.BodyCount; id++)
            {
                var kind = Layout.KindOf(id);
                var mat = kind switch
                {
                    Kind.White => _white,
                    Kind.Black => _black,
                    Kind.Queen => _queen,
                    _ => _striker,
                };
                _pieces[id] = Spawn(kind + "_" + id, id == Layout.Striker ? strikerMesh : coinMesh, mat, root, Vector3.zero, shadows: true);
                _pieces[id].GetComponent<MeshRenderer>().renderingLayerMask = Lighting.PieceLayer;
                _shadows[id] = Spawn("Shadow_" + id, shadowMesh, contact, root, Vector3.zero, shadows: false);
            }
            ApplyShadowQuality();
            ApplyLowLook();
            yield return null;

            // The sprites: the painter's, unless it is slow to answer (a board from an earlier
            // table still on it), when they are painted here after all.
            SpriteSheet sprites = null;
            if (spriteWait > 0f)
            {
                float waited = 0f;
                object painted;
                while (!ArtCache.TryTakeWork(spritesKey, out painted) && waited < spriteWait)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                sprites = painted as SpriteSheet;
            }
            if (sprites == null) sprites = TableSprites.Paint(graded);
            ApplySprites(sprites);
            BuildAim(root, sprites);
            _dim = new MaterialPropertyBlock();
            HideAim();
            yield return null;

            Fx = gameObject.AddComponent<Fx>();
            Fx.Init(_pieces[Layout.Striker], sprites);

            _built = true;
            Grade.Changed += Repaint;
            QualityTier.Changed += OnTier;
            FaceView(Lighting.ViewYaw);
            yield return null;
            ApplyTheme(theme ?? BoardThemes.Default, coins);
            SetStrikerSkin(striker ?? Skins.DefaultStriker);
        }

        /// <summary>The pocket floors and the pieces' contact shadows, from <paramref name="sprites"/>.</summary>
        void ApplySprites(SpriteSheet sprites)
        {
            Materials.SetMaps(_net, sprites.Texture("PocketFloor"), null, null);
            Materials.SetTint(_net, Color.white);
            _contactTexture = sprites.Texture("ContactShadow");
            Materials.SetMaps(_contact, _contactTexture, null, null);
            Materials.SetTint(_contact, Color.white);
        }

        void OnDestroy()
        {
            Grade.Changed -= Repaint;
            QualityTier.Changed -= OnTier;
            foreach (var m in _gauge)
                if (m != null) Destroy(m);
        }

        /// <summary>
        /// The tier changed (Settings, or a step-down): the blobs, the Low tint and every
        /// painted map follow, at the new tier's sizes. The grade, if it changed, repaints
        /// the unlit parts by itself (Repaint).
        /// </summary>
        void OnTier(Quality tier)
        {
            if (!_built) return;
            _look = TierLook.For(tier);
            _boardSize = BoardSizeForScreen();
            ApplyShadowQuality();
            ApplyLowLook();
            var theme = BoardThemes.Get(ThemeId);
            PaintFrame(theme);
            PaintBoardFor(theme);
            SetCoinSet(CoinSetId);
            SetStrikerSkin(StrikerSkinId);
        }

        /// <summary>The caps draw after the rail and the pieces' shadows, before every overlay and effect.</summary>
        const int CapQueue = 2990;

        // Low has no tonemapper or grading, so the lit surface is pre-tinted toward
        // what the graded tiers show. (The painted parts need no help: Grade paints
        // them for the tier in force.)
        static readonly Color LowSurface = new Color(1.06f, 1.16f, 1.09f);

        Color SurfaceTint => _look.Post ? Color.white : LowSurface;

        /// <summary>Tint the surface for the tier in force (see <see cref="LowSurface"/>).</summary>
        void ApplyLowLook()
        {
            if (_surface != null && _surface.GetTexture("_BaseMap") != null) Materials.SetTint(_surface, SurfaceTint);
        }

        /// <summary>
        /// The board surface's texture for a screen of <paramref name="width"/>×<paramref name="height"/>
        /// render pixels: the power of two at or above the surface's size on that screen (about
        /// one texel a pixel), at most the tier's <see cref="TierLook.MaxBoardTexture"/> and at
        /// least 512. A 1080-wide phone shows the surface about 996 px across: 1024. The camera
        /// never moves or zooms, so a larger texture's top mips are never sampled.
        /// </summary>
        public static int BoardTextureSize(TierLook look, float width, float height)
        {
            var fit = CameraRig.Fit(width, height, CameraRig.FieldOfView, CameraRig.BoardSpan);
            float surface = fit.BoardPixels * (2f * Half) / CameraRig.BoardSpan;
            int size = 512;
            while (size < surface && size < look.MaxBoardTexture) size *= 2;
            return Mathf.Min(size, Mathf.Max(512, look.MaxBoardTexture));
        }

        int BoardSizeForScreen()
        {
            if (_boardSizeAsked > 0) return _boardSizeAsked;
            var (w, h) = QualityTier.RenderSize;
            return BoardTextureSize(_look, w, h);
        }

        /// <summary>
        /// Paint the board at <paramref name="size"/> regardless of the screen (0: back to the
        /// screen's size). For store art rendered far larger than any phone; never for play.
        /// </summary>
        public void PaintBoardAt(int size)
        {
            _boardSizeAsked = size;
            _boardSize = BoardSizeForScreen();
            if (_built) PaintBoardFor(BoardThemes.Get(ThemeId));
        }

        static Transform Spawn(string name, Mesh mesh, Material mat, Transform parent, Vector3 pos, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        // ------------------------------------------------------------------
        // The view.

        /// <summary>
        /// The view turned to <paramref name="yaw"/> (CameraRig's): the arena
        /// turns with it, and each rail and cap takes the paint for the side
        /// or corner of the screen it is now on, so the paint's light still
        /// comes from the upper left.
        /// </summary>
        void FaceView(float yaw)
        {
            _viewYaw = yaw;
            var up = Lighting.ScreenUp;
            var right = Lighting.ScreenRight;
            var turn = Quaternion.Euler(0f, yaw, 0f);
            float cx = (Arena.Left + Arena.Right) / 2f, cy = (Arena.Bottom + Arena.Top) / 2f;
            _arena.localPosition = right * cx + up * cy + Vector3.up * TableLevel;
            _arena.localRotation = turn;
            // World sides bottom (−z), right (+x), top (+z), left (−x) → screen side.
            var outwards = new[] { Vector3.back, Vector3.right, Vector3.forward, Vector3.left };
            var bands = new int[4];
            for (int side = 0; side < 4; side++)
            {
                float u = Vector3.Dot(outwards[side], up), r = Vector3.Dot(outwards[side], right);
                bands[side] = u < -0.5f ? 0 : r > 0.5f ? 1 : u > 0.5f ? 2 : 3;
            }
            // The pieces' painted light (a brighter upper half) follows the screen too.
            foreach (var piece in _pieces)
                if (piece != null && piece.localScale == Vector3.one) piece.localRotation = turn;
            var old = _rails.sharedMesh;
            _rails.sharedMesh = ProceduralMeshes.Rails(bands, ProceduralTextures.RailTile);
            if (old != null) Destroy(old);
            // The rims' paint is lit from the screen's upper left: a ring turned about its own
            // centre is the same ring, with its light where the screen has it.
            foreach (var rim in _rims) rim.localRotation = turn;
            float c = (ProceduralTextures.CapLow + ProceduralTextures.CapHigh) / 2f;
            for (int i = 0; i < 4; i++)
            {
                // Cap i is the screen's corner i: bit 0 right, bit 1 top.
                float sx = (i & 1) == 1 ? 1f : -1f, sy = (i >> 1) == 1 ? 1f : -1f;
                _caps[i].localPosition = right * (sx * c) + up * (sy * c) + Vector3.up * FrameShape.CapHeight;
                _caps[i].localRotation = turn;
            }
        }

        // ------------------------------------------------------------------
        // Looks.

        /// <summary>
        /// Show the board theme <paramref name="id"/> (an unknown id is the
        /// classic board): the arena and the rims' and rail's colours at once,
        /// the painted surface, rail, caps, rims and coins as soon as they are
        /// painted. A board comes with its own coin set; <paramref name="coins"/>
        /// replaces it unless it is null or the classic set.
        /// </summary>
        public void ApplyTheme(string id, string coins = null)
        {
            var theme = BoardThemes.Get(id);
            ThemeId = theme.Id;
            if (!_built) return;

            PaintArena(theme);
            PaintFrame(theme);
            if (Fx != null) Fx.SetArena(theme.Glow);
            PaintBoardFor(theme);
            SetCoinSet(string.IsNullOrEmpty(coins) || coins == Skins.DefaultCoins ? theme.CoinSet : coins);
        }

        const string MapleNormal = "Carrom/Art/Wood/white_maple_veneer_nor_gl_2k", MapleGloss = "Carrom/Art/Wood/white_maple_veneer_rough_2k";

        void PaintBoardFor(BoardTheme theme)
        {
            // Two 2K maps: loaded without stopping the main thread. Until they are in, the
            // surface is flat lacquer at the theme's gloss.
            if (_mapleNormal == null && !_mapsLoading) StartCoroutine(LoadMaps());
            ApplyGloss(theme);
            PaintBoard(theme, _boardSize);
        }

        void ApplyGloss(BoardTheme theme)
        {
            Materials.SetMaps(_surface, null, _mapleNormal, _mapleGloss);
            // The maple's gloss map is made at 0.75 (ArtImportRules); the theme scales it.
            Materials.SetSmoothness(_surface, _mapleGloss != null ? theme.Gloss / 0.75f : theme.Gloss);
        }

        IEnumerator LoadMaps()
        {
            _mapsLoading = true;
            _painting++;
            try
            {
                var normal = Resources.LoadAsync<Texture2D>(MapleNormal);
                var gloss = Resources.LoadAsync<Texture2D>(MapleGloss);
                yield return normal;
                yield return gloss;
                _mapleNormal = normal.asset as Texture2D;
                _mapleGloss = gloss.asset as Texture2D;
                ApplyGloss(BoardThemes.Get(ThemeId));
            }
            finally
            {
                _mapsLoading = false;
                _painting--;
            }
        }

        /// <summary>The grade turned on or off (the tier changed): paint every unlit part again for it.</summary>
        void Repaint()
        {
            if (!_built) return;
            var theme = BoardThemes.Get(ThemeId);
            PaintArena(theme);
            PaintFrame(theme);
            PaintOverlays();
        }

        /// <summary>
        /// The arena: painted on the painter's thread (urgent: it is small and fills most of the
        /// screen) into a half-float texture, so its gradient never bands. The camera's clear
        /// follows at once.
        /// </summary>
        void PaintArena(BoardTheme theme)
        {
            var rig = FindAnyObjectByType<CameraRig>();
            if (rig != null && rig.Camera != null) rig.Camera.backgroundColor = Arena.Clear(theme);
            bool graded = Grade.Active;
            string key = $"arena:{theme.Id}:{(graded ? "graded" : "raw")}";
            if (key == _arenaFor) return;
            _arenaFor = key;
            // Before the first paint the quad stays its theme's darkest colour, flat (Build).
            if (_arenaHalf == null) _arenaHalf = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf);
            bool half = _arenaHalf.Value;
            ArtCache.RequestWork(key, () => Arena.PaintFor(theme, graded, half), urgent: true);
            StartCoroutine(WaitForArena(key));
        }

        IEnumerator WaitForArena(string key)
        {
            _painting++;
            try
            {
                object painted;
                while (!ArtCache.TryTakeWork(key, out painted)) yield return null;
                // Superseded (another theme or grade was asked for meanwhile), or failed: the
                // last arena, or the flat colour, stays.
                if (key != _arenaFor || painted == null) yield break;
                bool half = painted is ushort[];
                var format = half ? TextureFormat.RGBAHalf : TextureFormat.RGBA32;
                if (_arenaTex == null || _arenaTex.format != format)
                {
                    if (_arenaTex != null) Destroy(_arenaTex);
                    // Half floats are linear; the 8-bit fallback is sRGB, as it was painted.
                    _arenaTex = new Texture2D(Arena.Width, Arena.Height, format, false, half)
                    {
                        name = "Arena", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                    };
                }
                if (painted is ushort[] halves) _arenaTex.SetPixelData(halves, 0);
                else _arenaTex.SetPixels32((Color32[])painted);
                _arenaTex.Apply(false);
                Materials.SetMaps(_arenaMat, _arenaTex, null, null);
                Materials.SetTint(_arenaMat, Color.white);
                ArenaPainted = true;
            }
            finally
            {
                _painting--;
            }
        }

        /// <summary>The rail's lacquer, the caps' metal and the rims' bead, painted for the tier in force.</summary>
        void PaintFrame(BoardTheme theme)
        {
            bool graded = Grade.Active;
            string tier = graded ? "graded" : "raw";
            int size = _look.FrameTexture;
            // Until the first rail arrives it is this theme's lacquer, flat; after that the last
            // theme's rail stays until this one's is painted.
            if (_rail.GetTexture("_BaseMap") == null) Materials.SetTint(_rail, Grade.Paint((Color)theme.Rail));
            Paint($"rail:{theme.Id}:{tier}:{size}", () => () => new PaintedMaps { Albedo = ProceduralTextures.Rail(size, theme, graded) }, maps =>
            {
                if (ThemeId != theme.Id || Grade.Active != graded || maps?.Albedo == null) return;
                maps.Albedo.wrapMode = TextureWrapMode.Clamp;
                Materials.SetMaps(_rail, maps.Albedo, null, null);
                Materials.SetTint(_rail, Color.white);
            }, urgent: true);
            // Until the first bead arrives the rims show its colour, flat; after that the last
            // theme's bead stays until this one's is painted, as the rail does.
            if (_rim.GetTexture("_BaseMap") == null) Materials.SetTint(_rim, Grade.Paint(ProceduralTextures.RimColour(theme)));
            Paint($"bead:{theme.Id}:{tier}", () => () => new PaintedMaps { Albedo = ProceduralTextures.PocketBead(128, theme, graded) }, maps =>
            {
                if (ThemeId != theme.Id || Grade.Active != graded || maps?.Albedo == null) return;
                // Round the hole: its two ends meet.
                maps.Albedo.wrapModeU = TextureWrapMode.Repeat;
                maps.Albedo.wrapModeV = TextureWrapMode.Clamp;
                Materials.SetMaps(_rim, maps.Albedo, null, null);
                Materials.SetTint(_rim, Color.white);
            }, urgent: true);
            var metal = theme.Cap ?? Metal.Gold;
            string capKey = $"caps:{metal.Light.r:X2}{metal.Light.g:X2}{metal.Light.b:X2}{metal.Mid.r:X2}{metal.Mid.g:X2}{metal.Mid.b:X2}:{tier}";
            // The caps' glint is brighter than scene white: painted down, restored by the tint.
            var capTint = Grade.Scale(ProceduralTextures.CapScale(metal, graded));
            Paint($"{capKey}:{size}", () => () => new PaintedMaps { Albedo = ProceduralTextures.CornerCaps(size, metal, graded) }, maps =>
            {
                if (ThemeId != theme.Id || Grade.Active != graded || maps?.Albedo == null) return;
                maps.Albedo.wrapMode = TextureWrapMode.Clamp;
                foreach (var m in _capMats)
                {
                    Materials.SetMaps(m, maps.Albedo, null, null);
                    Materials.SetTint(m, capTint);
                }
                foreach (var cap in _caps) cap.gameObject.SetActive(true);
            }, urgent: true);
        }

        /// <summary>One board in memory at a time: the theme on screen, at the size it is shown.</summary>
        void PaintBoard(BoardTheme theme, int size, bool mapleAsked = false)
        {
            string key = $"board:{theme.Id}:{size}";
            // The veneer is read first, without holding up the main thread; a board painted or
            // painting needs none.
            if (!mapleAsked && !ArtCache.MapleRead && !ArtCache.Known(key))
            {
                StartCoroutine(ReadMapleThenPaint(theme, size));
                return;
            }
            Paint(key, () =>
            {
                var maple = ArtCache.Maple();
                return () => new PaintedMaps { Albedo = ProceduralTextures.BoardSurface(size, theme, maple()) };
            }, maps =>
            {
                if (ThemeId != theme.Id || _boardSize != size) return;
                if (maps?.Albedo != null)
                {
                    Materials.SetMaps(_surface, maps.Albedo, _mapleNormal, _mapleGloss);
                    Materials.SetTint(_surface, SurfaceTint);
                }
                ArtCache.ReleaseAll("board:", key);
                // 16 MB of veneer pixels, needed again only for another theme's board, and
                // reading them back is a copy of its bytes (ArtCache.Maple), not a decode.
                ArtCache.ForgetMaple();
            });
        }

        IEnumerator ReadMapleThenPaint(BoardTheme theme, int size)
        {
            _painting++;
            try
            {
                yield return ArtCache.ReadMapleAsync();
            }
            finally
            {
                _painting--;
            }
            // Another theme or size was asked for meanwhile: that one paints instead.
            if (ThemeId != theme.Id || _boardSize != size) yield break;
            PaintBoard(theme, size, mapleAsked: true);
        }

        /// <summary>Show the coin set <paramref name="id"/> (unknown: the classic set).</summary>
        public void SetCoinSet(string id)
        {
            var set = Skins.Coins(id);
            CoinSetId = set.Id;
            if (!_built) return;
            PaintCoin(set, Kind.White, _white, 3);
            PaintCoin(set, Kind.Black, _black, 5);
            PaintCoin(set, Kind.Queen, _queen, 9);
        }

        void PaintCoin(CoinSet set, Kind kind, Material target, int seed)
        {
            int size = _look.PieceTexture;
            Paint($"coins:{set.Id}:{kind}:{size}", () => () => ProceduralTextures.Coin(size, set, kind, seed), maps =>
            {
                if (CoinSetId != set.Id || _look.PieceTexture != size || maps == null) return;
                Materials.SetMaps(target, maps.Albedo, maps.Normal, maps.Gloss);
                Materials.SetTint(target, Color.white);
                Materials.SetSmoothness(target, 1f);
                // A few sets (three maps each, per kind) at most: a shop browse must not keep them all.
                ArtCache.Trim("coins:", 9);
            });
        }

        /// <summary>Show the striker skin <paramref name="id"/> (unknown: the classic striker).</summary>
        public void SetStrikerSkin(string id)
        {
            var skin = Skins.Striker(id);
            StrikerSkinId = skin.Id;
            if (!_built) return;
            Fx.SetTrailColour(Skins.TrailColour(skin));
            int size = _look.PieceTexture;
            Paint($"striker:{skin.Id}:{size}", () => () => ProceduralTextures.Striker(size, skin), maps =>
            {
                if (StrikerSkinId != skin.Id || _look.PieceTexture != size || maps == null) return;
                Materials.SetMaps(_striker, maps.Albedo, maps.Normal, maps.Gloss);
                Materials.SetTint(_striker, Color.white);
                Materials.SetSmoothness(_striker, 1f);
                // A match swaps two strikers every turn; online opponents bring theirs. Keep a few.
                ArtCache.Trim("striker:", 4);
            });
        }

        /// <summary>
        /// Ask the painter for <paramref name="key"/> and apply it when done.
        /// <paramref name="prepare"/> runs on the main thread (it may read Unity
        /// assets) and returns the work for the painter thread.
        /// </summary>
        void Paint(string key, Func<Func<PaintedMaps>> prepare, Action<ArtCache.Maps> apply, bool urgent = false)
        {
            if (ArtCache.TryGet(key, out var ready))
            {
                apply(ready);
                return;
            }
            // Already painting (an earlier table asked): no need to prepare it again, which for a
            // board would read the veneer for nothing.
            if (!ArtCache.Known(key)) ArtCache.Request(key, prepare(), urgent);
            StartCoroutine(WaitForPaint(key, apply));
        }

        IEnumerator WaitForPaint(string key, Action<ArtCache.Maps> apply)
        {
            _painting++;
            try
            {
                ArtCache.Maps maps;
                while (!ArtCache.TryGet(key, out maps)) yield return null;
                apply(maps);
            }
            finally
            {
                _painting--;
            }
        }

        // ------------------------------------------------------------------
        // Pieces.

        /// <summary>Place every piece as the state has it. The striker is hidden between shots.</summary>
        public void ShowState(GameState s)
        {
            for (int id = 1; id < Layout.BodyCount; id++)
                Place(id, s.Pieces[id].X, s.Pieces[id].Y, s.Pieces[id].OnBoard);
            Place(Layout.Striker, 0, 0, false);
        }

        public void Place(int id, long x, long y, bool visible)
        {
            _placed[id]++;
            // Pieces move only when something happens; the frame after shows it at the full rate.
            FramePace.Poke();
            var p = _pieces[id];
            p.gameObject.SetActive(visible);
            _shadows[id].gameObject.SetActive(visible);
            if (id == Layout.Striker && !visible) _halo.gameObject.SetActive(false);
            if (!visible) return;
            var w = ToWorld(x, y);
            p.localPosition = w;
            // A drop interrupted mid-fall leaves a tilt, a shrink and a shade.
            p.localRotation = Upright;
            p.localScale = Vector3.one;
            p.GetComponent<MeshRenderer>().SetPropertyBlock(null);
            var o = ShadowOffset;
            _shadows[id].localPosition = w + new Vector3(o.x, 0.0004f, o.y);
        }

        /// <summary>
        /// A piece at rest, turned with the view: each piece's paint has its
        /// upper half brighter, and that has to stay up the screen whichever
        /// seat the view is from (it also shows a striker's print upright to
        /// whoever is playing).
        /// </summary>
        Quaternion Upright => Quaternion.Euler(0f, float.IsNaN(_viewYaw) ? 0f : _viewYaw, 0f);

        /// <summary>The contact shadow sits a little away from the key light, which turns with the view.</summary>
        Vector2 ShadowOffset => Lighting.ShadowDirection * _shadowReach;

        /// <summary>
        /// With real-time shadows (Medium and up) the blob is the contact darkening
        /// just under and behind a piece; on Low it is larger and further out, to
        /// stand in for the cast shadow. Follows the setting when it changes.
        /// </summary>
        void ApplyShadowQuality()
        {
            bool real = _look.RealShadows;
            _shadowReach = real ? 0.0032f : 0.004f;
            for (int id = 0; id < Layout.BodyCount; id++)
            {
                float size = (id == Layout.Striker ? StrikerRadius : CoinRadius) * 2f * (real ? 1.55f : 1.68f);
                _shadows[id].localScale = new Vector3(size, 1, size);
            }
        }

        /// <summary>Interpolated placement used during playback.</summary>
        public void PlaceWorld(int id, Vector3 w)
        {
            FramePace.Poke();
            _pieces[id].localPosition = w;
            var o = ShadowOffset;
            _shadows[id].localPosition = new Vector3(w.x + o.x, Mathf.Max(0.0004f, w.y + 0.0004f), w.z + o.y);
            if (id == Layout.Striker && _halo.gameObject.activeSelf) _halo.gameObject.SetActive(false);
        }

        /// <summary>Show a piece (and its shadow) where it is, upright: the start of a shot's playback.</summary>
        public void ShowPiece(int id)
        {
            var p = _pieces[id];
            if (p.gameObject.activeSelf) return;
            p.localRotation = Upright;
            p.localScale = Vector3.one;
            p.GetComponent<MeshRenderer>().SetPropertyBlock(null);
            p.gameObject.SetActive(true);
            _shadows[id].gameObject.SetActive(true);
        }

        public void HidePiece(int id)
        {
            _pieces[id].gameObject.SetActive(false);
            _shadows[id].gameObject.SetActive(false);
        }

        /// <summary>World position of a pocket's centre at the surface.</summary>
        public static Vector3 PocketWorld(int pocket) => ToWorld(Layout.Pockets()[pocket]);

        /// <summary>How long a pocketed piece takes to sink into the hole.</summary>
        public const float SinkSeconds = 0.16f;
        /// <summary>The burst starts as the piece is all but gone: the lip has swallowed it.</summary>
        public const float BurstAfter = 0.11f;
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness"), GlossinessId = Shader.PropertyToID("_Glossiness");

        /// <summary>
        /// A piece goes into pocket <paramref name="pocket"/>: it sinks
        /// (<see cref="Drop"/>) and, as the hole swallows it, the pocket bursts.
        /// </summary>
        public IEnumerator Pocket(int id, int pocket, BurstKind kind)
        {
            StartCoroutine(Drop(id, pocket));
            float t = 0;
            while (t < BurstAfter)
            {
                t += Time.deltaTime;
                yield return null;
            }
            if (Fx != null) Fx.PocketBurst(PocketWorld(pocket), kind);
        }

        /// <summary>
        /// Let a pocketed piece sink in: it stays solid, slides to the middle of
        /// the hole, shrinks to about 0.6 of its size and darkens to the
        /// hole's own colour, losing its gloss as it goes, so the lip swallows
        /// it. (Faded out instead, it turned into a see-through grey ghost
        /// hanging over the mouth: a darkened coin still mirrored the room.)
        /// </summary>
        public IEnumerator Drop(int id, int pocket)
        {
            int placed = _placed[id];
            var p = _pieces[id];
            var r = p.GetComponent<MeshRenderer>();
            var start = p.localPosition;
            var hole = ToWorld(Layout.Pockets()[pocket]);
            var down = hole + Vector3.down * 0.005f;
            var upright = Upright;
            _shadows[id].gameObject.SetActive(false);
            for (float t = 0; t < 1; t += Time.deltaTime / SinkSeconds)
            {
                if (_placed[id] != placed) yield break;
                FramePace.Poke();
                // Quick off the mark, settling into the hole.
                float e = 1f - (1f - t) * (1f - t);
                p.localPosition = Vector3.Lerp(start, down, e);
                float scale = Mathf.Lerp(1f, 0.6f, e);
                p.localScale = new Vector3(scale, scale, scale);
                p.localRotation = upright;
                float shade = Mathf.Lerp(1f, 0.06f, Mathf.Pow(e, 0.8f));
                _dim.SetColor(BaseColorId, new Color(shade, shade * 0.98f, shade * 0.96f, 1f));
                float gloss = Mathf.Lerp(1f, 0f, Mathf.Clamp01(t * 1.6f));
                _dim.SetFloat(SmoothnessId, gloss);
                _dim.SetFloat(GlossinessId, gloss);
                r.SetPropertyBlock(_dim);
                yield return null;
            }
            if (_placed[id] != placed) yield break;
            p.localRotation = upright;
            p.localScale = Vector3.one;
            r.SetPropertyBlock(null);
            p.gameObject.SetActive(false);
            Dropped?.Invoke(id, pocket);
        }

        /// <summary>
        /// Lift a piece off the board (the striker once a shot has spent it): it
        /// rises a touch toward you and is gone in a fifth of a second, its
        /// shadow with it.
        /// </summary>
        public IEnumerator Lift(int id)
        {
            int placed = _placed[id];
            var p = _pieces[id];
            var shadow = _shadows[id];
            var shadowSize = shadow.localScale;
            for (float t = 0; t < 1; t += Time.deltaTime / 0.2f)
            {
                if (_placed[id] != placed)
                {
                    shadow.localScale = shadowSize;
                    yield break;
                }
                FramePace.Poke();
                float k = t < 0.3f ? 1f + 0.1f * (t / 0.3f) : 1.1f * (1f - Mathf.SmoothStep(0f, 1f, (t - 0.3f) / 0.7f));
                p.localScale = new Vector3(k, k, k);
                shadow.localScale = shadowSize * Mathf.Min(1f, k);
                yield return null;
            }
            shadow.localScale = shadowSize;
            if (_placed[id] != placed) yield break;
            p.localScale = Vector3.one;
            HidePiece(id);
            if (id == Layout.Striker) _halo.gameObject.SetActive(false);
        }

        /// <summary>
        /// A piece has finished dropping into pocket <c>pocket</c> (not raised when
        /// the drop was cut short). The HUD can answer with <see cref="FlyCoin"/>.
        /// </summary>
        public event Action<int, int> Dropped;

        /// <summary>
        /// Fly a copy of piece <paramref name="id"/> from pocket
        /// <paramref name="pocket"/> up to <paramref name="screenPoint"/> (pixels,
        /// origin bottom left, as Camera.WorldToScreenPoint gives), the scorer's
        /// panel on the HUD: it rises out of the hole, swells as it arcs over,
        /// tilts so its lacquer catches the light, and settles into the panel in
        /// about half a second, trailing a thin tapering thread of light, and
        /// lands with a pop. <paramref name="arrived"/> is called as it lands,
        /// for the panel to count it in (and tick its counter).
        /// </summary>
        public void FlyCoin(int id, int pocket, Vector2 screenPoint, Camera cam, Action arrived = null)
        {
            if (cam == null || id < 0 || id >= Layout.BodyCount) return;
            var source = _pieces[id];
            var copy = new GameObject("FlyingCoin");
            copy.transform.SetParent(transform, false);
            copy.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            var r = copy.AddComponent<MeshRenderer>();
            r.sharedMaterial = source.GetComponent<MeshRenderer>().sharedMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.renderingLayerMask = Lighting.PieceLayer;
            StartCoroutine(Fly(copy.transform, ToWorld(Layout.Pockets()[pocket], -0.004f), screenPoint, cam, arrived, id == Layout.Queen));
        }

        IEnumerator Fly(Transform coin, Vector3 from, Vector2 screenPoint, Camera cam, Action arrived, bool queen)
        {
            const float seconds = 0.55f;
            // The landing point: on the ray through the panel, a hand's height over the
            // table, so the coin passes over everything on it (CameraRig's near plane is
            // about 35 cm above the board; above that the coin would be clipped).
            var ray = cam.ScreenPointToRay(screenPoint);
            float camHeight = cam.transform.position.y;
            const float landHeight = 0.24f;
            float along = (landHeight - ray.origin.y) / Mathf.Min(-1e-4f, ray.direction.y);
            var to = transform.InverseTransformPoint(ray.origin + ray.direction * along);
            var lift = new Vector3(from.x * 0.7f, landHeight * 0.45f, from.z * 0.7f);
            float spin = UnityEngine.Random.Range(0, 2) == 0 ? -1f : 1f;
            // A reward's trail: warm gold, not a cream thread.
            if (Fx != null) Fx.Trail(coin, queen ? Grade.Hex(0xFFB81A) : Grade.Hex(0xFFCC4A), CoinRadius * 0.9f);
            // Its shadow on the table, further off and softer the higher it flies, so it
            // reads as lifted off the board, not as paper floating over it.
            var shadowMat = Materials.Overlay(_contactTexture, new Color(0f, 0f, 0f, 0.5f));
            var shadow = Spawn("FlyingCoinShadow", ProceduralMeshes.FlatQuad(CoinRadius * 2.6f), shadowMat, transform, from, shadows: false);
            var cast = Lighting.ShadowDirection;
            // Toward the key light, in the board's space: the coin's face tips toward it.
            var key = transform.InverseTransformDirection(Lighting.KeyDirection);
            float size = 1f;
            for (float t = 0; t < 1f; t += Time.deltaTime / seconds)
            {
                FramePace.Poke();
                // Eased in and out along a quadratic arc: out of the pocket, over the board, into the panel.
                float e = t < 0.5f ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t);
                var a = Vector3.Lerp(from, lift, e);
                var b = Vector3.Lerp(lift, to, e);
                var at = Vector3.Lerp(a, b, e);
                coin.localPosition = at;
                // Nearer the camera looks bigger: undo that; then it swells to about 1.3
                // times its size at the top of the arc and settles into the panel.
                float near = Mathf.Max(0.05f, (camHeight - at.y) / camHeight);
                size = near * (1f + 0.32f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, e * 1.15f))) * Mathf.Lerp(1f, 0.8f, Mathf.SmoothStep(0.8f, 1f, e));
                coin.localScale = new Vector3(size, size, size);
                // Turning on its own axis, and tipped toward the key light as it flies: its
                // face passes the angle that mirrors the light (about 17°) on the way up and
                // again on the way down, so a glint runs across its lacquer. Tipped any
                // other way, it mirrored the dim room and flew grey.
                // The key light is 35° off vertical: up to 0.7 of that is about 24°.
                float tip = Mathf.Sin(t * Mathf.PI) * 0.7f;
                var face = Vector3.Slerp(Vector3.up, key, tip);
                coin.localRotation = Quaternion.FromToRotation(Vector3.up, face) * Quaternion.Euler(0f, spin * 220f * e, 0f);
                // On the table below (the board, or the arena past its edge), offset and
                // spread by the height, fading as it goes.
                float h = Mathf.Max(0f, at.y);
                bool onBoard = Mathf.Abs(at.x) < FrameShape.OuterHalf && Mathf.Abs(at.z) < FrameShape.OuterHalf;
                float floor = onBoard ? 0.0006f : TableLevel + 0.0006f;
                float drop = h - floor;
                shadow.localPosition = new Vector3(at.x + cast.x * drop * 0.55f, floor, at.z + cast.y * drop * 0.55f);
                float spread = 1f + drop * 9f;
                shadow.localScale = new Vector3(spread, 1f, spread);
                Materials.SetTint(shadowMat, new Color(0f, 0f, 0f, 0.55f / (1f + drop * 14f) * Mathf.Clamp01((1f - t) * 4f)));
                yield return null;
            }
            Destroy(shadow.GetComponent<MeshFilter>().sharedMesh);
            Destroy(shadow.gameObject);
            Destroy(shadowMat);
            if (Fx != null) Fx.Pop(to, CoinRadius * 2f * size);
            arrived?.Invoke();
            Destroy(coin.gameObject);
        }

        // ------------------------------------------------------------------
        // Aiming overlays, in the leading carrom games' language: a thick
        // rounded arrow out of the striker, red through orange to yellow with a
        // gold head, as long as the shot is hard; a fine guide with a soft glow
        // on to a ghost of the striker where it first touches; the struck
        // coin's line in gold; white dots for where the striker goes on,
        // drawn under the pieces and stopping at the first one; a gradient
        // power ring round the striker; and a breathing gold halo under it.

        /// <summary>Display colours of the overlays.</summary>
        static readonly Color GuideWhite = Grade.Hex(0xFFFFFF), DeflectGold = Grade.Hex(0xFFD23C), HaloGold = Grade.Hex(0xFAD411),
            HaloRed = Grade.Hex(0xFF3B30), Ink = Grade.Hex(0x1A0E06), ArrowEdge = Grade.Hex(0x3C1404);

        /// <summary>The power gauge's dark track, and the gradient arc set inside it so the track frames it (striker radii): the arc is about 9 px wide on a phone.</summary>
        const float TrackInner = 1.42f, TrackOuter = 1.9f, PowerInner = 1.5f, PowerOuter = 1.82f;
        /// <summary>The turn halo while a pull shows the power gauge: gone, so the gauge reads on its own (dimmed, it muddied the track).</summary>
        const float HaloWhilePulling = 0f;
        /// <summary>
        /// The struck coin's line when that coin already touches another or a cushion: one
        /// contact is all the guide models, so there it is a guess and is drawn faint.
        /// </summary>
        const float UnsureDeflect = 0.35f;
        /// <summary>Above the coins (7.5 mm), so the arrow and the coin's path are never hidden by the pack.</summary>
        const float AimLift = 0.0082f;
        /// <summary>Under the coins' tops: the striker's onward dots pass under the pieces, as a path on the board.</summary>
        const float DotLift = 0.0012f;
        const int TailDots = 9;
        /// <summary>The turn halo breathes 0.7 ↔ 1 once every 1.2 s.</summary>
        const float BreathSeconds = 1.2f;
        /// <summary>The arrow: about a third of the striker's width (18 px on a phone), its head twice as wide.</summary>
        static float ArrowWidth => StrikerRadius * 0.72f;
        /// <summary>The arrow's dark edge, about 1.5 px.</summary>
        const float ArrowOutline = 0.0011f;

        Transform _halo, _ghost, _ghostFill, _arrow, _arrowShade, _power, _powerTrack, _shot, _shotEdge;
        readonly Transform[] _tail = new Transform[TailDots];
        readonly Material[] _tailMats = new Material[TailDots];
        Material _haloMat, _ghostMat, _ghostFillMat, _arrowMat, _arrowShadeMat, _powerMat, _trackMat, _shotMat, _shotEdgeMat;
        LineRenderer _guide, _guideGlow, _guideShade, _deflect, _deflectGlow, _deflectShade, _shotShade;
        MeshFilter _powerMesh;
        Mesh _shotMesh, _shotEdgeMesh;
        float _powerScale = 1f, _shotScale = 1f;
        /// <summary>The power ring fills in this many steps, each its own mesh once shown.</summary>
        const int GaugeSteps = 48;
        readonly Mesh[] _gauge = new Mesh[GaugeSteps + 1];
        int _lastPower = -1;
        float _haloSince;
        bool _haloValid = true;
        bool _deflectUnsure;

        void BuildAim(Transform root, SpriteSheet sprites)
        {
            _haloMat = Materials.Overlay(sprites.Texture("TurnHalo"), Color.white);
            _halo = Spawn("Halo", ProceduralMeshes.FlatQuad(StrikerRadius * 3f), _haloMat, root, Vector3.zero, shadows: false);

            var soft = sprites.Texture("SoftLine");
            var glow = sprites.Texture("GlowLine");
            _guideShade = Line("AimGuideShadow", soft, 0.0046f, order: 0);
            _guideGlow = Line("AimGuideGlow", glow, 0.0105f, order: 1);
            _guide = Line("AimGuide", soft, 0.0026f, order: 2);
            _deflectShade = Line("DeflectShadow", soft, 0.0058f, order: 0);
            _deflectGlow = Line("DeflectGlow", glow, 0.0115f, order: 1);
            _deflect = Line("Deflect", soft, 0.0032f, order: 2);
            var head = ProceduralMeshes.Arrowhead(CoinRadius * 1.15f, CoinRadius * 1.1f);
            var headShade = ProceduralMeshes.Arrowhead(CoinRadius * 1.15f + 0.002f, CoinRadius * 1.1f + 0.003f);
            _arrowShadeMat = Materials.Overlay(null, Color.white);
            _arrowShade = Spawn("DeflectArrowShadow", headShade, _arrowShadeMat, root, Vector3.zero, shadows: false);
            _arrowMat = Materials.Overlay(null, Color.white);
            _arrow = Spawn("DeflectArrow", head, _arrowMat, root, Vector3.zero, shadows: false);
            Order(_arrowShade, 0);
            Order(_arrow, 3);
            // The shot arrow: a soft shadow, a dark edge, the gradient body.
            _shotShade = Line("ShotArrowShadow", glow, ArrowWidth * 2.3f, order: 1);
            _shotEdgeMat = Materials.Overlay(null, Color.white);
            _shotEdgeMesh = new Mesh { name = "ShotArrowEdge" };
            _shotEdge = Spawn("ShotArrowEdge", _shotEdgeMesh, _shotEdgeMat, root, Vector3.zero, shadows: false);
            _shotMat = Materials.Overlay(null, Color.white);
            _shotMesh = new Mesh { name = "ShotArrow" };
            _shot = Spawn("ShotArrow", _shotMesh, _shotMat, root, Vector3.zero, shadows: false);
            Order(_shotEdge, 4);
            Order(_shot, 5);
            // Where the striker will be when it first touches: a ghost of it, filled and outlined.
            _ghostFillMat = Materials.Overlay(null, Color.white);
            _ghostFill = Spawn("GhostFill", ProceduralMeshes.Ring(0f, StrikerRadius * 0.93f, 72), _ghostFillMat, root, Vector3.zero, shadows: false);
            _ghostMat = Materials.Overlay(null, Color.white);
            _ghost = Spawn("Ghost", ProceduralMeshes.Ring(StrikerRadius * 0.9f, StrikerRadius, 96), _ghostMat, root, Vector3.zero, shadows: false);
            Order(_ghostFill, 1);
            Order(_ghost, 3);
            var dot = sprites.Texture("Dot");
            var dotMesh = ProceduralMeshes.FlatQuad(0.0062f);
            for (int i = 0; i < TailDots; i++)
            {
                _tailMats[i] = Materials.Overlay(dot, Color.white);
                _tail[i] = Spawn("AimTail", dotMesh, _tailMats[i], root, Vector3.zero, shadows: false);
                Order(_tail[i], 2);
            }
            // Power: a dark translucent track round the striker and a gradient arc that
            // grows round both sides from the pull, green through yellow to red.
            _trackMat = Materials.Overlay(null, Color.white);
            _powerTrack = Spawn("PowerTrack", ProceduralMeshes.Ring(StrikerRadius * TrackInner, StrikerRadius * TrackOuter, 96), _trackMat, root, Vector3.zero, shadows: false);
            _powerMat = Materials.Overlay(null, Color.white);
            _gauge[0] = ProceduralMeshes.GaugeArc(StrikerRadius * PowerInner, StrikerRadius * PowerOuter, 0.02f);
            _power = Spawn("Power", _gauge[0], _powerMat, root, Vector3.zero, shadows: false);
            _powerMesh = _power.GetComponent<MeshFilter>();
            Order(_powerTrack, 0);
            Order(_power, 1);
            PaintOverlays(sprites);
        }

        /// <summary>
        /// The overlays' colours for the tier in force (Grade): the power ring's and the shot
        /// arrow's paint from <paramref name="sprites"/> when they were painted for it, else
        /// painted now (a tier change; they are small).
        /// </summary>
        void PaintOverlays(SpriteSheet sprites = null)
        {
            if (_guide == null) return;
            Materials.SetTint(_guideShade.sharedMaterial, Grade.Paint(new Color(Ink.r, Ink.g, Ink.b, 0.32f)));
            Materials.SetTint(_guide.sharedMaterial, Grade.Paint(GuideWhite));
            Materials.SetTint(_guideGlow.sharedMaterial, Grade.Paint(new Color(1f, 1f, 1f, 0.28f)));
            PaintDeflect();
            Materials.SetTint(_ghostMat, Grade.Paint(new Color(1f, 1f, 1f, 0.95f)));
            Materials.SetTint(_ghostFillMat, Grade.Paint(new Color(1f, 1f, 1f, 0.2f)));
            Materials.SetTint(_trackMat, Grade.Paint(new Color(0.05f, 0.03f, 0.02f, 0.6f)));
            if (sprites == null || !sprites.Has("PowerGradient"))
            {
                sprites = new SpriteSheet();
                sprites.Add("PowerGradient", ProceduralTextures.PowerGradient(64, Grade.Active, out sprites.PowerScale));
                sprites.Add("ShotArrow", ProceduralTextures.AimArrow(128, 32, Grade.Active, out sprites.ArrowScale));
            }
            _powerScale = sprites.PowerScale;
            _shotScale = sprites.ArrowScale;
            var gradient = sprites.Texture("PowerGradient");
            gradient.wrapMode = TextureWrapMode.Clamp;
            Materials.SetMaps(_powerMat, gradient, null, null);
            Materials.SetTint(_powerMat, Grade.Scale(_powerScale));
            var arrow = sprites.Texture("ShotArrow");
            arrow.wrapMode = TextureWrapMode.Clamp;
            Materials.SetMaps(_shotMat, arrow, null, null);
            Materials.SetTint(_shotMat, Grade.Scale(_shotScale));
            Materials.SetTint(_shotEdgeMat, Grade.Paint(new Color(ArrowEdge.r, ArrowEdge.g, ArrowEdge.b, 0.92f)));
            Materials.SetTint(_shotShade.sharedMaterial, Grade.Paint(new Color(0f, 0f, 0f, 0.3f)));
        }

        /// <summary>The struck coin's line and arrowhead, faint when <see cref="_deflectUnsure"/>.</summary>
        void PaintDeflect()
        {
            float a = _deflectUnsure ? UnsureDeflect : 1f;
            var shade = Grade.Paint(new Color(Ink.r, Ink.g, Ink.b, 0.42f * a));
            Materials.SetTint(_deflectShade.sharedMaterial, shade);
            Materials.SetTint(_arrowShadeMat, shade);
            Materials.SetTint(_deflect.sharedMaterial, Grade.Paint(new Color(DeflectGold.r, DeflectGold.g, DeflectGold.b, a)));
            Materials.SetTint(_deflectGlow.sharedMaterial, Grade.Paint(new Color(DeflectGold.r, DeflectGold.g, DeflectGold.b, 0.35f * a)));
            Materials.SetTint(_arrowMat, Grade.Paint(new Color(DeflectGold.r, DeflectGold.g, DeflectGold.b, a)));
        }

        static void Order(Transform t, int order) => t.GetComponent<MeshRenderer>().sortingOrder = order;

        LineRenderer Line(string name, Texture2D texture, float width, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.material = Materials.Overlay(texture, Color.white);
            lr.textureMode = LineTextureMode.Stretch;
            lr.startWidth = lr.endWidth = width;
            lr.numCapVertices = 4;
            lr.numCornerVertices = 3;
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            // Shadows first, glows over them, lines on top, whatever their distance to the camera.
            lr.sortingOrder = order;
            return lr;
        }

        public void ShowStriker(V2 at, bool valid)
        {
            Place(Layout.Striker, at.X, at.Y, true);
            if (!_halo.gameObject.activeSelf)
            {
                _halo.gameObject.SetActive(true);
                _haloSince = Time.time;
            }
            // Under the striker: it covers the halo's middle.
            _halo.localPosition = ToWorld(at, 0.0005f);
            _haloValid = valid;
        }

        void Update()
        {
            if (_built && !Mathf.Approximately(Lighting.ViewYaw, _viewYaw)) FaceView(Lighting.ViewYaw);
            if (_halo == null || !_halo.gameObject.activeSelf) return;
            // The turn halo: fades in, then breathes slowly; steady red on a spot you may not use.
            float age = Time.time - _haloSince;
            float breath = 0.85f + 0.15f * Mathf.Cos(age * Mathf.PI * 2f / BreathSeconds);
            float a = Mathf.Clamp01(age / 0.2f) * (_haloValid ? breath : 1f);
            if (_power.gameObject.activeSelf) a *= HaloWhilePulling;
            var c = _haloValid ? HaloGold : HaloRed;
            Materials.SetTint(_haloMat, Grade.Paint(new Color(c.r, c.g, c.b, a)));
            float swell = _haloValid ? 1f + 0.035f * (breath - 0.85f) / 0.15f : 1f;
            _halo.localScale = new Vector3(swell, 1f, swell);
        }

        public void HideStrikerHalo()
        {
            _halo.gameObject.SetActive(false);
        }

        /// <summary>
        /// The aiming overlay: the shot arrow out of the striker, as long as the
        /// shot is hard; a fine guide with a soft glow on to a ghost of the
        /// striker where it first touches; white dots along where the striker
        /// goes on from there (off the coin, or off the cushion), under the
        /// pieces and stopping at the first; the struck coin's likely path in
        /// gold with an arrowhead; and a power ring round the striker filling
        /// round both sides from the pull, green through yellow to red.
        /// <paramref name="contact"/> is the striker's centre at that touch.
        /// <paramref name="unsure"/>: the struck coin touches another or a cushion, so its
        /// line is a guess and is drawn faint.
        /// </summary>
        public void ShowAim(Vector3 from, Vector3 contact, Vector3? deflectTo, float power01, bool guide, bool unsure = false)
        {
            // An opponent's aim arrives without a touch on this phone: it moves all the same.
            FramePace.Poke();
            var up = Vector3.up * AimLift;
            var shadeShift = new Vector3(Lighting.ShadowDirection.x * 0.0011f, -0.0002f, Lighting.ShadowDirection.y * 0.0011f);
            var travel = contact - from;
            travel.y = 0;
            float length = travel.magnitude;
            var dir = length > 1e-6f ? travel / length : Vector3.forward;

            // The arrow: from just off the striker's edge, longer the harder the pull,
            // never past the ghost.
            float arrowStart = StrikerRadius * 1.12f;
            float room = guide ? length - StrikerRadius * 2.1f - arrowStart : StrikerRadius * 7f;
            float arrowLength = Mathf.Min(StrikerRadius * (1.5f + 4.8f * Mathf.Clamp01(power01)), Mathf.Max(StrikerRadius * 1.1f, room));
            bool drawArrow = power01 > 0.01f;
            ShowShotArrow(from + dir * arrowStart, dir, arrowLength, drawArrow);

            float lineFrom = arrowStart + arrowLength;
            bool drawLine = guide && length - StrikerRadius > lineFrom + StrikerRadius * 0.4f;
            _guide.gameObject.SetActive(drawLine);
            _guideGlow.gameObject.SetActive(drawLine);
            _guideShade.gameObject.SetActive(drawLine);
            bool ghost = guide && length > StrikerRadius * 1.5f;
            _ghost.gameObject.SetActive(ghost);
            _ghostFill.gameObject.SetActive(ghost);
            if (drawLine)
            {
                var a = from + dir * lineFrom + up;
                var b = contact - dir * StrikerRadius + up;
                SetLine(_guide, a, b);
                SetLine(_guideGlow, a, b);
                SetLine(_guideShade, a + shadeShift, b + shadeShift);
            }
            if (ghost)
            {
                _ghost.localPosition = new Vector3(contact.x, AimLift + 0.0003f, contact.z);
                _ghostFill.localPosition = new Vector3(contact.x, AimLift + 0.0002f, contact.z);
            }

            bool showDeflect = guide && deflectTo.HasValue;
            if (showDeflect && unsure != _deflectUnsure)
            {
                _deflectUnsure = unsure;
                PaintDeflect();
            }
            _deflect.gameObject.SetActive(showDeflect);
            _deflectGlow.gameObject.SetActive(showDeflect);
            _arrow.gameObject.SetActive(showDeflect);
            _deflectShade.gameObject.SetActive(showDeflect);
            _arrowShade.gameObject.SetActive(showDeflect);
            Vector3 onward = Vector3.zero;
            int struck = -1;
            if (showDeflect)
            {
                var path = deflectTo.Value - contact;
                path.y = 0;
                var d = path.normalized;
                // The struck coin's centre, one striker-and-coin reach along the line of centres.
                var coin = contact + d * (StrikerRadius + CoinRadius);
                struck = NearestPiece(coin, CoinRadius);
                var tip = deflectTo.Value;
                tip.y = 0;
                var start = coin + d * (CoinRadius * 1.15f) + up;
                // The line stops inside the arrowhead, which carries it to the point.
                var neck = tip - d * (CoinRadius * 0.85f) + up;
                SetLine(_deflect, start, neck);
                SetLine(_deflectGlow, start, neck);
                SetLine(_deflectShade, start + shadeShift, neck + shadeShift);
                var turn = Quaternion.LookRotation(d, Vector3.up);
                _arrow.SetPositionAndRotation(transform.TransformPoint(tip + up + Vector3.up * 0.0002f), transform.rotation * turn);
                _arrowShade.SetPositionAndRotation(transform.TransformPoint(tip + up + shadeShift + d * 0.0012f), transform.rotation * turn);
                // The striker goes on: what is left of its speed after giving the coin its share
                // along the line of centres (masses 15 and 5.5 g, restitution 0.85).
                float share = (1f + 0.85f) * 5.5f / (15f + 5.5f);
                onward = dir - d * (share * Vector3.Dot(dir, d));
            }
            else if (ghost)
            {
                // Off the cushion: the bounce, its square-on speed cut by the cushion.
                float edge = Half - StrikerRadius - 0.0005f;
                onward = dir;
                if (Mathf.Abs(contact.x) >= edge) onward.x *= -0.65f;
                if (Mathf.Abs(contact.z) >= edge) onward.z *= -0.65f;
                if (Mathf.Abs(contact.x) < edge && Mathf.Abs(contact.z) < edge) onward = Vector3.zero;
            }
            ShowTail(ghost ? contact : Vector3.zero, onward, ghost, struck);

            bool showPower = power01 > 0.01f;
            _power.gameObject.SetActive(showPower);
            _powerTrack.gameObject.SetActive(showPower);
            _power.localPosition = new Vector3(from.x, 0.0009f, from.z);
            _powerTrack.localPosition = new Vector3(from.x, 0.0008f, from.z);
            int step = Mathf.RoundToInt(Mathf.Clamp01(power01) * GaugeSteps);
            if (step != _lastPower)
            {
                _lastPower = step;
                // One mesh per step, made once and kept: a drag used to make and destroy one per step.
                var arc = _gauge[step];
                if (arc == null)
                    _gauge[step] = arc = ProceduralMeshes.GaugeArc(StrikerRadius * PowerInner, StrikerRadius * PowerOuter, Mathf.Max(0.02f, step / (float)GaugeSteps));
                _powerMesh.sharedMesh = arc;
            }
            // GaugeArc is centred on +x: turn it so its middle sits on the pull, behind the striker.
            var back = -dir;
            _power.localRotation = Quaternion.Euler(0f, Mathf.Atan2(-back.z, back.x) * Mathf.Rad2Deg, 0f);
        }

        /// <summary>The shot arrow from <paramref name="tail"/> along <paramref name="dir"/>, <paramref name="length"/> to its tip.</summary>
        void ShowShotArrow(Vector3 tail, Vector3 dir, float length, bool show)
        {
            _shot.gameObject.SetActive(show);
            _shotEdge.gameObject.SetActive(show);
            _shotShade.gameObject.SetActive(show);
            if (!show) return;
            float w = ArrowWidth;
            ArrowMesh(_shotMesh, length, w, false);
            ArrowMesh(_shotEdgeMesh, length, w, true);
            var turn = Quaternion.LookRotation(dir, Vector3.up);
            var at = new Vector3(tail.x, AimLift + 0.0004f, tail.z);
            _shot.localPosition = at;
            _shot.localRotation = turn;
            _shotEdge.localPosition = at - Vector3.up * 0.0001f;
            _shotEdge.localRotation = turn;
            var shift = new Vector3(Lighting.ShadowDirection.x * 0.0016f, 0f, Lighting.ShadowDirection.y * 0.0016f);
            var a = new Vector3(tail.x, AimLift - 0.0002f, tail.z) + shift;
            SetLine(_shotShade, a, a + dir * length);
        }

        /// <summary>
        /// The shot arrow's shape along +z from its tail (0) to its tip
        /// (<paramref name="length"/>): a rounded tail, a shaft of
        /// <paramref name="width"/>, and a head twice as wide. u runs along it
        /// (the shaft over 0–0.8 of the texture, the head over the rest), v
        /// across. <paramref name="edge"/>: the same shape grown by the outline.
        /// </summary>
        static void ArrowMesh(Mesh mesh, float length, float width, bool edge)
        {
            float o = edge ? ArrowOutline : 0f;
            float headLength = width * 1.25f, headHalf = width * 1.05f;
            float shaft = Mathf.Max(width * 0.3f, length - headLength);
            float hw = width / 2f + o, hh = headHalf + o * 1.6f;
            // Rebuilt at every move of a finger: the lists are kept, not made each time.
            var v = ArrowVerts;
            var uv = ArrowUvs;
            var tri = ArrowTris;
            v.Clear();
            uv.Clear();
            tri.Clear();
            const float neckU = 0.8f;
            float total = shaft + hw;
            float U(float z) => Mathf.Clamp01((z + hw) / total) * neckU;
            // The rounded tail: a fan round (0, 0).
            int centre = v.Count;
            v.Add(Vector3.zero);
            uv.Add(new Vector2(U(0f), 0.5f));
            const int arc = 10;
            for (int i = 0; i <= arc; i++)
            {
                float a = Mathf.PI + Mathf.PI * i / arc;
                var p = new Vector3(Mathf.Cos(a) * hw, 0f, Mathf.Sin(a) * hw);
                v.Add(p);
                uv.Add(new Vector2(U(p.z), 0.5f + p.x / (2f * hw)));
                if (i > 0) Tri(tri, centre, centre + i + 1, centre + i);
            }
            // The shaft.
            int s = v.Count;
            v.Add(new Vector3(-hw, 0f, 0f)); uv.Add(new Vector2(U(0f), 0f));
            v.Add(new Vector3(hw, 0f, 0f)); uv.Add(new Vector2(U(0f), 1f));
            v.Add(new Vector3(hw, 0f, shaft)); uv.Add(new Vector2(neckU, 1f));
            v.Add(new Vector3(-hw, 0f, shaft)); uv.Add(new Vector2(neckU, 0f));
            Tri(tri, s, s + 3, s + 2);
            Tri(tri, s, s + 2, s + 1);
            // The head.
            int h = v.Count;
            float tip = shaft + headLength + o * 2.2f;
            v.Add(new Vector3(-hh, 0f, shaft)); uv.Add(new Vector2(neckU, 0f));
            v.Add(new Vector3(hh, 0f, shaft)); uv.Add(new Vector2(neckU, 1f));
            v.Add(new Vector3(0f, 0f, tip)); uv.Add(new Vector2(1f, 0.5f));
            Tri(tri, h, h + 2, h + 1);
            var normals = ArrowNormals;
            while (normals.Count < v.Count) normals.Add(Vector3.up);
            if (normals.Count > v.Count) normals.RemoveRange(v.Count, normals.Count - v.Count);
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
        }

        static readonly List<Vector3> ArrowVerts = new List<Vector3>(), ArrowNormals = new List<Vector3>();
        static readonly List<Vector2> ArrowUvs = new List<Vector2>();
        static readonly List<int> ArrowTris = new List<int>();

        static void Tri(List<int> tri, int a, int b, int c)
        {
            tri.Add(a);
            tri.Add(b);
            tri.Add(c);
        }

        /// <summary>The coin on the board nearest <paramref name="at"/>, within <paramref name="within"/> (-1: none).</summary>
        int NearestPiece(Vector3 at, float within)
        {
            int best = -1;
            float bestD = within * within;
            for (int id = 1; id < Layout.BodyCount; id++)
            {
                var p = _pieces[id];
                if (p == null || !p.gameObject.activeSelf) continue;
                var d = p.localPosition - at;
                d.y = 0;
                if (d.sqrMagnitude < bestD)
                {
                    bestD = d.sqrMagnitude;
                    best = id;
                }
            }
            return best;
        }

        /// <summary>
        /// The dotted tail: dots spaced along <paramref name="onward"/> from the
        /// ghost's edge, fading out, on the board under the pieces, ending
        /// where the striker would meet the next one (<paramref name="struck"/> is
        /// the coin it hit, which it leaves).
        /// </summary>
        void ShowTail(Vector3 contact, Vector3 onward, bool show, int struck)
        {
            onward.y = 0;
            float speed = onward.magnitude;
            show &= speed > 0.12f;
            var d = show ? onward / speed : Vector3.zero;
            // Longer the more speed the striker keeps.
            float spacing = 0.0125f;
            int count = show ? Mathf.Clamp(Mathf.RoundToInt(TailDots * Mathf.Clamp01(speed * 1.2f)), 3, TailDots) : 0;
            bool blocked = false;
            for (int i = 0; i < TailDots; i++)
            {
                bool on = i < count && !blocked;
                var p = contact + d * (StrikerRadius + 0.006f + i * spacing);
                if (on && (Mathf.Abs(p.x) > Half - 0.004f || Mathf.Abs(p.z) > Half - 0.004f)) on = false;
                if (on)
                {
                    // The striker's circle along here would touch another piece: the path ends.
                    int hit = NearestPiece(p, StrikerRadius + CoinRadius);
                    if (hit >= 0 && hit != struck)
                    {
                        on = false;
                        blocked = true;
                    }
                }
                _tail[i].gameObject.SetActive(on);
                if (!on) continue;
                _tail[i].localPosition = new Vector3(p.x, DotLift, p.z);
                float fade = 1f - i / (float)count;
                Materials.SetTint(_tailMats[i], Grade.Paint(new Color(1f, 1f, 1f, 0.3f + 0.7f * fade)));
            }
        }

        static void SetLine(LineRenderer line, Vector3 a, Vector3 b)
        {
            if (line.positionCount != 2) line.positionCount = 2;
            line.SetPosition(0, a);
            line.SetPosition(1, b);
        }

        public void HideAim()
        {
            _guideShade.gameObject.SetActive(false);
            _guideGlow.gameObject.SetActive(false);
            _deflectShade.gameObject.SetActive(false);
            _deflectGlow.gameObject.SetActive(false);
            _arrowShade.gameObject.SetActive(false);
            _guide.gameObject.SetActive(false);
            _deflect.gameObject.SetActive(false);
            _arrow.gameObject.SetActive(false);
            _ghost.gameObject.SetActive(false);
            _ghostFill.gameObject.SetActive(false);
            _shot.gameObject.SetActive(false);
            _shotEdge.gameObject.SetActive(false);
            _shotShade.gameObject.SetActive(false);
            foreach (var t in _tail) t.gameObject.SetActive(false);
            _power.gameObject.SetActive(false);
            _powerTrack.gameObject.SetActive(false);
        }
    }
}
