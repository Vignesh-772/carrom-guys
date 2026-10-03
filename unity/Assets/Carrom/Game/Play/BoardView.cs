// The table as seen: board, frame, pockets, pieces, contact shadows and the
// aiming overlays. It draws positions it is given and decides nothing.
// World units are metres; board +y is world +z; the surface is at y = 0.
//
// Looks are data (Art/BoardThemes, Art/Skins): ApplyTheme and SetStrikerSkin
// swap them at any time. Painted maps arrive from the painter thread a moment
// later; until then the previous ones (or flat colours) stay on screen.
using System;
using System.Collections;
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
        /// <summary>Width of the frame from the playing surface's edge to its outside.</summary>
        public const float FrameWidth = 0.072f;
        /// <summary>The table top, which the frame stands on.</summary>
        public const float TableLevel = -0.06f;
        /// <summary>The net at the bottom of a pocket.</summary>
        public const float PocketDepth = 0.05f;
        /// <summary>The turned ring at a pocket's mouth: about 7 px on a 1080-wide phone. The hole inside it still clears a coin.</summary>
        const float RimWidth = 0.0055f;

        /// <summary>Real size of each photo wood's tile, in metres (from Poly Haven).</summary>
        static float TileMetres(FrameWood w) => w == FrameWood.Dark ? 2f : w == FrameWood.Maple ? 1f : 0.55f;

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
        Material _surface, _frame, _band, _rim, _inlay, _well, _net, _white, _black, _queen, _striker;
        readonly Transform[] _inlays = new Transform[4];
        Transform _halo, _glow, _ghost, _ghostFill, _arrow, _arrowShade;
        Material _haloMat, _glowMat, _powerMat;
        LineRenderer _guide, _deflect, _guideShade, _deflectShade;
        Transform _power, _powerTrack;
        MeshFilter _powerMesh;
        MaterialPropertyBlock _dim;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        float _lastPower = -1;
        float _shadowReach;
        bool _realShadows;
        float _qualityCheck;
        bool _built;
        int _painting;
        int _boardSize;
        Color _glowColour = Color.white;
        float _glowSince;

        public Transform Piece(int id) => _pieces[id];

        /// <summary>The effects drawn on the table (bursts, puffs, the striker's trail).</summary>
        public Fx Fx { get; private set; }

        public string ThemeId { get; private set; } = BoardThemes.Default;
        public string StrikerSkinId { get; private set; } = Skins.DefaultStriker;
        public string CoinSetId { get; private set; } = Skins.DefaultCoins;

        /// <summary>Every requested painted map (board, coins, striker) is on screen.</summary>
        public bool TexturesReady => _built && _painting == 0;

        /// <param name="textureSize">App's quality hint: 512 or less asks for the light board (2048 px), otherwise 4096 px where memory allows.</param>
        public void Build(int textureSize)
        {
            var root = transform;
            _boardSize = BoardTextureSize(textureSize);

            // Flat stand-ins until the painter delivers; close to the final colours so the swap is quiet.
            _surface = Materials.Pbr(null, null, null, new Color(0.87f, 0.72f, 0.5f), 0.75f);
            // Lacquer over the grain: the coat is smooth, so the grain's relief shows
            // only faintly in its highlight (at full strength the stripe broke into
            // silvery streaks, like weathered wood).
            _frame = Materials.Pbr(null, null, null, new Color(0.3f, 0.13f, 0.07f), 0.7f, normalStrength: 0.35f);
            _band = Materials.Pbr(null, null, null, new Color(0.05f, 0.03f, 0.02f), 0.82f);
            _rim = Materials.Pbr(null, null, null, new Color(0.08f, 0.05f, 0.04f), 0.88f);
            _inlay = Materials.Pbr(null, null, null, (Color)BoardThemes.Brass, 0.86f);
            Materials.SetMetal(_inlay, BrassMetal);
            _well = Materials.Lit(null, new Color(0.07f, 0.055f, 0.045f), 0.15f);
            // The net is painted with its own light (bright in the middle, dark under the
            // rim) rather than lit: from straight above, a lit floor read as a shallow dish.
            // Over 1: the tonemapper's toe would otherwise crush the net back to black.
            _net = Materials.Overlay(ProceduralTextures.PocketNet(256).ToTexture("PocketNet"), new Color(1.1f, 1.1f, 1.1f, 1f));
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
            var profile = ProceduralMeshes.FrameProfile(FrameWidth, TableLevel, out int bandEnd);
            var frame = Spawn("Frame", ProceduralMeshes.Frame(half, profile, bandEnd, 1f), _band, root, Vector3.zero, shadows: true);
            frame.GetComponent<MeshRenderer>().sharedMaterials = new[] { _band, _frame };
            // The rail lights: each rail mirrors one as a stripe along its crown.
            frame.GetComponent<MeshRenderer>().renderingLayerMask = 1u | Lighting.FrameLayer;
            // Brass bosses on the mitres (premium themes): on the crown of the rail, a hair sunk in.
            var crown = ProceduralMeshes.Crown(profile);
            var boss = ProceduralMeshes.Disc(0.0072f, 0.0016f, 0.0011f, 40, 30f);
            int corner = 0;
            foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                float reach = half + crown.x;
                _inlays[corner] = Spawn("CornerInlay", boss, _inlay, root, new Vector3(sx * reach, crown.y - 0.0007f, sz * reach), shadows: false);
                _inlays[corner++].gameObject.SetActive(false);
            }
            var rimMesh = ProceduralMeshes.PocketRim(pocketR - RimWidth, RimWidth);
            var wellMesh = ProceduralMeshes.PocketWell(pocketR - RimWidth, -RimWidth, PocketDepth);
            foreach (var p in Layout.Pockets())
            {
                var rim = Spawn("PocketRim", rimMesh, _rim, root, ToWorld(p), shadows: false);
                // The turned bead catches the rail lights too, so it reads as a ring at any size.
                rim.GetComponent<MeshRenderer>().renderingLayerMask = 1u | Lighting.FrameLayer;
                var well = Spawn("Pocket", wellMesh, _well, root, ToWorld(p), shadows: false);
                well.GetComponent<MeshRenderer>().sharedMaterials = new[] { _well, _net };
            }

            BuildTable(root, half);

            var contact = Materials.Overlay(ProceduralTextures.ContactShadow(128, 0.58f, 236).ToTexture("ContactShadow"), Color.white);
            var coinMesh = ProceduralMeshes.Disc(CoinRadius, CoinHeight, CoinRadius * (1f - ProceduralMeshes.CoinTop), 48, 24f);
            var strikerMesh = ProceduralMeshes.Disc(StrikerRadius, StrikerHeight, StrikerRadius * 0.12f, 64, 18f);
            var shadowMesh = ProceduralMeshes.FlatQuad(1f);
            // With real-time shadows the blob is the contact darkening just under and
            // behind the piece (a 7 mm coin's own shadow is only a few shadow-map
            // texels wide); on Low (no shadows) it is offset to stand in for the cast shadow.
            _realShadows = Settings.Quality != Quality.Low;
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
                _pieces[id].GetComponent<MeshRenderer>().renderingLayerMask = 1u | Lighting.PieceLayer;
                float r = id == Layout.Striker ? StrikerRadius : CoinRadius;
                _shadows[id] = Spawn("Shadow_" + id, shadowMesh, contact, root, Vector3.zero, shadows: false);
            }
            ApplyShadowQuality();
            ApplyLowLook();

            // Placement ring: a crisp line round the striker, white when the spot is
            // legal and red when not. Under it, the turn glow in the skin's colour: a
            // thin bright ring hugging the striker's edge with a short soft falloff.
            _haloMat = Materials.Overlay(null, Color.white);
            _halo = Spawn("Halo", ProceduralMeshes.Ring(StrikerRadius * 1.09f, StrikerRadius * 1.18f, 96), _haloMat, root, Vector3.zero, shadows: false);
            _glowMat = Materials.Additive(ProceduralTextures.RimGlow(256, GlowRingAt).ToTexture("TurnGlow"), Color.white);
            _glow = Spawn("TurnGlow", ProceduralMeshes.FlatQuad(StrikerRadius * 1.02f / GlowRingAt * 2f), _glowMat, root, Vector3.zero, shadows: false);
            _glow.gameObject.SetActive(false);
            // The guide: a bold white line over a soft dark outline, so it reads on pale
            // maple and on dark coins alike, drawn just above the coins; the struck
            // coin's path in gold with a filled arrowhead.
            var soft = ProceduralTextures.SoftLine(64).ToTexture("SoftLine");
            // The bright colours are over 1 on purpose: the tonemapper rolls plain white
            // down to about the maple's own brightness, and the line vanished into it.
            // Over 1 it stays white and the bloom gives it a soft glow.
            var shade = new Color(0.05f, 0.025f, 0.01f, 0.8f);
            _guideShade = Line("AimGuideShadow", soft, shade, 0.0125f, order: 0);
            _deflectShade = Line("DeflectShadow", soft, shade, 0.011f, order: 0);
            _guide = Line("AimGuide", soft, new Color(2f, 2f, 1.95f, 1f), 0.006f);
            _deflect = Line("Deflect", soft, DeflectColour, 0.0052f);
            var head = ProceduralMeshes.Arrowhead(CoinRadius * 1.25f, CoinRadius * 1.2f);
            var headShade = ProceduralMeshes.Arrowhead(CoinRadius * 1.25f + 0.003f, CoinRadius * 1.2f + 0.004f);
            _arrowShade = Spawn("DeflectArrowShadow", headShade, Materials.Overlay(null, shade), root, Vector3.zero, shadows: false);
            _arrow = Spawn("DeflectArrow", head, Materials.Overlay(null, DeflectColour), root, Vector3.zero, shadows: false);
            // Where the striker will be when it first touches: a ghost of it, filled and outlined.
            _ghostFill = Spawn("GhostFill", ProceduralMeshes.Ring(0f, StrikerRadius * 0.95f, 72), Materials.Overlay(null, new Color(1.25f, 1.25f, 1.25f, 0.24f)), root, Vector3.zero, shadows: false);
            _ghost = Spawn("Ghost", ProceduralMeshes.Ring(StrikerRadius * 0.89f, StrikerRadius, 72), Materials.Overlay(null, new Color(1.7f, 1.7f, 1.65f, 0.95f)), root, Vector3.zero, shadows: false);
            // Power: a gauge round the striker, a dark track and a fill that grows round
            // both sides from the pull, warming from gold to red.
            _powerTrack = Spawn("PowerTrack", ProceduralMeshes.Ring(StrikerRadius * PowerInner, StrikerRadius * PowerOuter, 72), Materials.Overlay(null, new Color(0.05f, 0.03f, 0.01f, 0.4f)), root, Vector3.zero, shadows: false);
            _powerMat = Materials.Overlay(null, new Color(1f, 0.62f, 0.2f, 0.97f));
            _power = Spawn("Power", ProceduralMeshes.Ring(StrikerRadius * PowerInner, StrikerRadius * PowerOuter), _powerMat, root, Vector3.zero, shadows: false);
            _powerMesh = _power.GetComponent<MeshFilter>();
            _dim = new MaterialPropertyBlock();
            HideAim();

            Fx = gameObject.AddComponent<Fx>();
            Fx.Init(_pieces[Layout.Striker]);

            _built = true;
            ApplyTheme(BoardThemes.Default);
            SetStrikerSkin(Skins.DefaultStriker);
        }

        Color _frameTint = Color.white;
        Material _tableVignette;

        // Low has no tonemapper or grading: ACES rolls the highlights off and the
        // grade pulls the warm tones back, so without them the table came out
        // brighter than High's and the maple more orange. Low's materials are
        // pre-tinted toward what High shows.
        static readonly Color LowSurface = new Color(0.98f, 1.06f, 1.22f);
        const float LowTable = 0.58f, LowFrame = 0.76f;

        Color SurfaceTint => _realShadows ? Color.white : LowSurface;
        Color FrameTint => _realShadows ? _frameTint : _frameTint * LowFrame;

        /// <summary>Tint the table, surface and frame for the tier in force (see <see cref="LowSurface"/>).</summary>
        void ApplyLowLook()
        {
            for (int i = 0; i < _planks.Count; i++)
                Materials.SetTint(_planks[i], _realShadows ? _plankTints[i] : _plankTints[i] * LowTable);
            // Low has no screen vignette, nor ACES's toe to sink the far table: the
            // table's own vignette does both.
            if (_tableVignette != null) Materials.SetTint(_tableVignette, new Color(1f, 1f, 1f, _realShadows ? 1f : 1.85f));
            if (_surface != null && _surface.GetTexture("_BaseMap") != null) Materials.SetTint(_surface, SurfaceTint);
            if (_frame != null) Materials.SetTint(_frame, FrameTint);
        }

        /// <summary>The turn glow's bright ring, as a fraction of its sprite's half-size.</summary>
        const float GlowRingAt = 0.76f;
        /// <summary>How metallic brass trim is (partly: a fully metallic ring mirrors only the dim room).</summary>
        const float BrassMetal = 0.7f;
        static readonly Color DeflectColour = new Color(1.35f, 0.82f, 0.1f, 1f);

        static int BoardTextureSize(int hint)
        {
            if (hint <= 512) return 2048;
            // 4096² with its mips is about 85 MB on the GPU; only where there is room.
            return SystemInfo.systemMemorySize >= 3000 ? 4096 : 2048;
        }

        /// <summary>The table's stain: a dark, cool walnut, well below the rosewood frame, so the board is what you look at.</summary>
        static readonly Color32 TableColour = new Color32(0x3A, 0x27, 0x1E, 255);
        /// <summary>Width of a plank of the table top, metres.</summary>
        public const float PlankWidth = 0.19f;
        /// <summary>The table top's extent either way from the board's centre: past the screen's edges in every view.</summary>
        public const float TableReach = 1.7f;
        /// <summary>
        /// One tile of the table's wood, metres: the 2 m scan let out a little,
        /// so a plank never shows the same stretch twice on a 20:9 phone (about
        /// 2.1 m of table top to bottom).
        /// </summary>
        public const float TableTileMetres = 2.3f;
        /// <summary>How many shades of plank the table is laid from (one material, one draw, each).</summary>
        const int PlankShades = 5;

        readonly System.Collections.Generic.List<Material> _planks = new System.Collections.Generic.List<Material>();
        readonly System.Collections.Generic.List<Color> _plankTints = new System.Collections.Generic.List<Color>();

        /// <summary>
        /// The table: lacquered planks of the straight-grained dark wood laid
        /// in courses, each length its own stretch of the scan (a tile is
        /// taller than the screen, so nothing repeats in view) in one of a few
        /// close shades, with eased edges over a dark gap and staggered end
        /// joints, so it reads as a table top rather than a fence. The lamp
        /// lays a soft sheen on the lacquer round the board; the board's own
        /// shadow and a vignette take the far planks down.
        /// </summary>
        void BuildTable(Transform root, float half)
        {
            var albedo = Resources.Load<Texture2D>("Carrom/Art/Wood/dark_wood_diff_2k");
            var normal = Resources.Load<Texture2D>("Carrom/Art/Wood/dark_wood_nor_gl_2k");
            var gloss = Resources.Load<Texture2D>("Carrom/Art/Wood/dark_wood_rough_2k");
            var stain = albedo != null ? Stain(TableColour, ScanMean(FrameWood.Dark)) : (Color)TableColour;
            var rng = new System.Random(1957);
            float R() => (float)rng.NextDouble();
            var pieces = new System.Collections.Generic.List<ProceduralMeshes.PlankPiece>[PlankShades];
            for (int k = 0; k < PlankShades; k++) pieces[k] = new System.Collections.Generic.List<ProceduralMeshes.PlankPiece>();
            int count = Mathf.CeilToInt(2f * TableReach / PlankWidth);
            float start = -count * PlankWidth / 2f;
            const float gap = 0.0012f;
            for (int i = 0; i < count; i++)
            {
                float x = start + (i + 0.5f) * PlankWidth;
                // Lengths of 1.1 to 2 m, the joints staggered from course to course.
                float z = -TableReach - R() * 1.2f;
                while (z < TableReach)
                {
                    float length = 1.1f + 0.9f * R();
                    pieces[rng.Next(PlankShades)].Add(new ProceduralMeshes.PlankPiece
                    {
                        Centre = new Vector2(x, z + length / 2f),
                        Width = PlankWidth - gap,
                        Length = length - gap,
                        Uv0 = new Vector2(R(), R()),
                        Flip = R() < 0.5f,
                    });
                    z += length;
                }
            }
            for (int k = 0; k < PlankShades; k++)
            {
                // Planks from different boards: close shades, a little warmer or cooler.
                float shade = 0.9f + 0.18f * k / (PlankShades - 1f);
                float warm = 0.97f + 0.06f * ((k * 3) % PlankShades) / (PlankShades - 1f);
                var tint = new Color(stain.r * shade * warm, stain.g * shade, stain.b * shade / warm);
                // Lacquered, but rubbed: a broad sheen, not a mirror (the scan's gloss map is made at 0.70).
                var m = Materials.Pbr(albedo, normal, gloss, tint, 0.86f, normalStrength: 0.6f);
                _planks.Add(m);
                _plankTints.Add(tint);
                var planks = Spawn("Table", ProceduralMeshes.Planks(pieces[k], 0.0026f, 0.0016f, TableTileMetres), m, root, new Vector3(0, TableLevel, 0), shadows: false);
                // The lamp's pool falls on the table (and the pieces), not on the board's lacquer.
                planks.GetComponent<MeshRenderer>().renderingLayerMask = 1u | Lighting.TableLayer;
            }
            // What shows through the joints.
            var under = Materials.Lit(null, new Color(0.012f, 0.008f, 0.006f), 0f);
            Spawn("TableUnder", ProceduralMeshes.FlatQuad(2f * TableReach + 0.4f), under, root, new Vector3(0, TableLevel - 0.004f, 0), shadows: false);

            float outer = half + FrameWidth;
            // The board sits in its own soft shadow (the key light adds the cast one), and
            // the table falls away into the dark beyond a pool of light round the board.
            var drop = Materials.Overlay(ProceduralTextures.SoftSquare(256, 0.3f, 215).ToTexture("BoardShadow"), Color.white);
            var shadow = Spawn("BoardShadow", ProceduralMeshes.FlatQuad(outer * 2f * 1.2f), drop, root, new Vector3(0, TableLevel + 0.0004f, 0), shadows: false);
            shadow.GetComponent<MeshRenderer>().receiveShadows = false;
            _tableVignette = Materials.Overlay(ProceduralTextures.Vignette(256, 0.36f, 0.98f, 0.62f).ToTexture("TableVignette"), Color.white);
            Spawn("TableVignette", ProceduralMeshes.FlatQuad(2.5f), _tableVignette, root, new Vector3(0, TableLevel + 0.0008f, 0), shadows: false);
        }

        LineRenderer Line(string name, Texture2D texture, Color c, float width, int order = 1)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.material = Materials.Overlay(texture, c);
            lr.textureMode = LineTextureMode.Stretch;
            lr.startWidth = lr.endWidth = width;
            lr.numCapVertices = 0;
            lr.numCornerVertices = 3;
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            // Shadows first, lines over them, whatever their distance to the camera.
            lr.sortingOrder = order;
            return lr;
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
        // Looks.

        /// <summary>
        /// Show the board theme <paramref name="id"/> (an unknown id is the
        /// classic board): frame wood and stain, rims and band at once, the
        /// painted surface and the theme's coin set as soon as they are painted.
        /// </summary>
        public void ApplyTheme(string id)
        {
            var theme = BoardThemes.Get(id);
            ThemeId = theme.Id;
            if (!_built) return;

            var wood = theme.FrameWood;
            string name = wood == FrameWood.Dark ? "dark_wood" : wood == FrameWood.Maple ? "white_maple_veneer" : "wood_table_worn";
            var normal = Resources.Load<Texture2D>($"Carrom/Art/Wood/{name}_nor_gl_2k");
            var gloss = Resources.Load<Texture2D>($"Carrom/Art/Wood/{name}_rough_2k");
            float tile = 1f / TileMetres(wood);
            Materials.SetTiling(_frame, new Vector2(tile, tile));
            _frameTint = Stain(theme.FrameColour, ScanMean(wood));
            Materials.SetTint(_frame, FrameTint);
            // The gloss map (0.70) carries the smoothness from here on, lifted to a lacquer's.
            Materials.SetSmoothness(_frame, gloss != null ? 1.1f : 0.77f);
            if (wood == FrameWood.Maple)
            {
                // The maple's colour map is read by the painter, not drawn; the frame
                // gets a mip-mapped copy from the painter instead.
                Materials.SetMaps(_frame, null, normal, gloss);
                Paint("wood:maple", () =>
                {
                    var maple = ArtCache.Maple();
                    return () => new PaintedMaps { Albedo = maple != null ? ProceduralTextures.FrameMaple(maple) : ProceduralTextures.Wood(1024, ProceduralTextures.Birch) };
                }, maps =>
                {
                    if (ThemeId == theme.Id && maps?.Albedo != null)
                    {
                        maps.Albedo.wrapMode = TextureWrapMode.Repeat;
                        Materials.SetMaps(_frame, maps.Albedo, normal, gloss);
                    }
                });
            }
            else
            {
                var albedo = Resources.Load<Texture2D>($"Carrom/Art/Wood/{name}_diff_2k");
                Materials.SetMaps(_frame, albedo, normal, gloss);
                if (albedo == null)
                {
                    _frameTint = new Color(0.3f, 0.13f, 0.07f);
                    Materials.SetTint(_frame, FrameTint);
                }
            }

            // Brass is less polished on the bead than on the rims: a mirror-bright metal
            // bead caught a rail light along its whole length and bloomed over the board.
            Trim(_band, theme.Band, theme.BrassBand, 0.82f, 0.58f);
            Trim(_rim, theme.Rim, theme.BrassRim, 0.88f, 0.72f);
            foreach (var inlay in _inlays) inlay.gameObject.SetActive(theme.CornerInlay);

            var mapleNormal = Resources.Load<Texture2D>("Carrom/Art/Wood/white_maple_veneer_nor_gl_2k");
            var mapleGloss = Resources.Load<Texture2D>("Carrom/Art/Wood/white_maple_veneer_rough_2k");
            // The maple's gloss map is made at 0.75 (ArtImportRules); the theme scales it.
            Materials.SetMaps(_surface, null, mapleNormal, mapleGloss);
            Materials.SetSmoothness(_surface, mapleGloss != null ? theme.Gloss / 0.75f : theme.Gloss);
            // A 2048 board first — painted in a second or two — then, after the coins
            // and striker, the full-size one where memory allows.
            PaintBoard(theme, Math.Min(2048, _boardSize), mapleNormal, mapleGloss, then: _boardSize > 2048);

            SetCoinSet(theme.CoinSet);
        }

        /// <summary>The average colour of each frame albedo, linear (measured from the 2K scans; the maple frame is the veneer, contrast-stretched round its mean).</summary>
        static Vector3 ScanMean(FrameWood w) => w switch
        {
            FrameWood.Dark => new Vector3(0.1151f, 0.0256f, 0.0094f),
            FrameWood.Maple => new Vector3(0.769f, 0.6588f, 0.4835f),
            _ => new Vector3(0.0887f, 0.0297f, 0.008f),
        };

        /// <summary>
        /// The tint that moves a scan whose linear average is <paramref name="mean"/>
        /// to the average <paramref name="target"/> (sRGB): channel by channel in
        /// linear light, returned as the sRGB colour a material expects. Over 1
        /// where the scan is darker than the target.
        /// </summary>
        public static Color Stain(Color32 target, Vector3 mean)
        {
            var t = ((Color)target).linear;
            return new Color(t.r / Mathf.Max(1e-4f, mean.x), t.g / Mathf.Max(1e-4f, mean.y), t.b / Mathf.Max(1e-4f, mean.z)).gamma;
        }

        /// <summary>Dark lacquer, or polished brass.</summary>
        static void Trim(Material m, Color32 colour, bool brass, float lacquerGloss, float brassGloss)
        {
            Materials.SetTint(m, (Color)colour);
            Materials.SetMetal(m, brass ? BrassMetal : 0f);
            Materials.SetSmoothness(m, brass ? brassGloss : lacquerGloss);
        }

        void PaintBoard(BoardTheme theme, int size, Texture2D normal, Texture2D gloss, bool then)
        {
            string key = $"board:{theme.Id}:{size}";
            string full = $"board:{theme.Id}:{_boardSize}";
            // Already holding the full-size board for this theme: nothing to upgrade.
            if (then && ArtCache.TryGet(full, out var done) && done != null)
            {
                PaintBoard(theme, _boardSize, normal, gloss, then: false);
                return;
            }
            Paint(key, () =>
            {
                var maple = ArtCache.Maple();
                return () => new PaintedMaps { Albedo = ProceduralTextures.BoardSurface(size, theme, maple) };
            }, maps =>
            {
                if (ThemeId != theme.Id) return;
                if (maps?.Albedo != null)
                {
                    Materials.SetMaps(_surface, maps.Albedo, normal, gloss);
                    Materials.SetTint(_surface, SurfaceTint);
                }
                ArtCache.ReleaseAll("board:", key, full);
                if (then) PaintBoard(theme, _boardSize, normal, gloss, then: false);
            });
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
            Paint($"coins:{set.Id}:{kind}", () => () => ProceduralTextures.Coin(512, set, kind, seed), maps =>
            {
                if (CoinSetId != set.Id || maps == null) return;
                Materials.SetMaps(target, maps.Albedo, maps.Normal, maps.Gloss);
                Materials.SetTint(target, Color.white);
                Materials.SetSmoothness(target, 1f);
            });
        }

        /// <summary>Show the striker skin <paramref name="id"/> (unknown: the classic striker).</summary>
        public void SetStrikerSkin(string id)
        {
            var skin = Skins.Striker(id);
            StrikerSkinId = skin.Id;
            _glowColour = (Color)skin.Glow;
            if (!_built) return;
            Fx.SetTrailColour(Skins.TrailColour(skin));
            Paint($"striker:{skin.Id}", () => () => ProceduralTextures.Striker(512, skin), maps =>
            {
                if (StrikerSkinId != skin.Id || maps == null) return;
                Materials.SetMaps(_striker, maps.Albedo, maps.Normal, maps.Gloss);
                Materials.SetTint(_striker, Color.white);
                Materials.SetSmoothness(_striker, 1f);
            });
        }

        /// <summary>
        /// Ask the painter for <paramref name="key"/> and apply it when done.
        /// <paramref name="prepare"/> runs on the main thread (it may read Unity
        /// assets) and returns the work for the painter thread.
        /// </summary>
        void Paint(string key, Func<Func<PaintedMaps>> prepare, Action<ArtCache.Maps> apply)
        {
            if (ArtCache.TryGet(key, out var ready))
            {
                apply(ready);
                return;
            }
            ArtCache.Request(key, prepare());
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
            var p = _pieces[id];
            p.gameObject.SetActive(visible);
            _shadows[id].gameObject.SetActive(visible);
            if (id == Layout.Striker && !visible) _glow.gameObject.SetActive(false);
            if (!visible) return;
            var w = ToWorld(x, y);
            p.localPosition = w;
            // A drop interrupted mid-fall leaves a tilt, a shrink and a shade.
            p.localRotation = Quaternion.identity;
            p.localScale = Vector3.one;
            p.GetComponent<MeshRenderer>().SetPropertyBlock(null);
            var o = ShadowOffset;
            _shadows[id].localPosition = w + new Vector3(o.x, 0.0004f, o.y);
        }

        /// <summary>The contact shadow sits a little away from the key light, which turns with the view.</summary>
        Vector2 ShadowOffset => Lighting.ShadowDirection * _shadowReach;

        /// <summary>
        /// With real-time shadows (Medium and up) the blob is the contact darkening
        /// just under and behind a piece; on Low it is larger and further out, to
        /// stand in for the cast shadow. Follows the setting when it changes.
        /// </summary>
        void ApplyShadowQuality()
        {
            _shadowReach = _realShadows ? 0.0032f : 0.004f;
            for (int id = 0; id < Layout.BodyCount; id++)
            {
                float size = (id == Layout.Striker ? StrikerRadius : CoinRadius) * 2f * (_realShadows ? 1.55f : 1.68f);
                _shadows[id].localScale = new Vector3(size, 1, size);
            }
        }

        /// <summary>Interpolated placement used during playback.</summary>
        public void PlaceWorld(int id, Vector3 w)
        {
            _pieces[id].localPosition = w;
            var o = ShadowOffset;
            _shadows[id].localPosition = new Vector3(w.x + o.x, Mathf.Max(0.0004f, w.y + 0.0004f), w.z + o.y);
            if (id == Layout.Striker && _glow.gameObject.activeSelf) _glow.gameObject.SetActive(false);
        }

        /// <summary>Show a piece (and its shadow) where it is, upright: the start of a shot's playback.</summary>
        public void ShowPiece(int id)
        {
            var p = _pieces[id];
            if (p.gameObject.activeSelf) return;
            p.localRotation = Quaternion.identity;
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

        /// <summary>
        /// Let a pocketed piece fall in: from the first frame it darkens, tips
        /// its leading edge down and shrinks a little, and it slides on toward
        /// the corner as it drops, so the far lip of the pocket swallows it
        /// instead of it sitting, lit, on top of the hole.
        /// </summary>
        public IEnumerator Drop(int id, int pocket)
        {
            int placed = _placed[id];
            var p = _pieces[id];
            var r = p.GetComponent<MeshRenderer>();
            var start = p.localPosition;
            var hole = ToWorld(Layout.Pockets()[pocket]);
            var outward = new Vector3(hole.x, 0f, hole.z).normalized;
            float holeR = (float)(Params.PocketCapture * MetresPerUnit) - RimWidth;
            float radius = id == Layout.Striker ? StrikerRadius : CoinRadius;
            // Just inside the mouth, then on under the far lip and down.
            var mouth = hole + outward * (holeR * 0.25f) + Vector3.down * 0.006f;
            var under = hole + outward * (holeR + radius * 0.35f) + Vector3.down * 0.02f;
            var tipAxis = Vector3.Cross(Vector3.up, outward);
            _shadows[id].gameObject.SetActive(false);
            void Look(float shade, float scale, float tip)
            {
                _dim.SetColor(BaseColorId, new Color(shade, shade, shade, 1f));
                r.SetPropertyBlock(_dim);
                p.localScale = new Vector3(scale, scale, scale);
                p.localRotation = Quaternion.AngleAxis(tip, tipAxis);
            }
            Look(0.82f, 0.97f, 6f);
            for (float t = 0; t < 1; t += Time.deltaTime / 0.09f)
            {
                if (_placed[id] != placed) yield break;
                float e = t * (2f - t);
                p.localPosition = Vector3.Lerp(start, mouth, e);
                Look(Mathf.Lerp(0.82f, 0.4f, t), Mathf.Lerp(0.97f, 0.9f, t), Mathf.Lerp(6f, 22f, t));
                yield return null;
            }
            for (float t = 0; t < 1; t += Time.deltaTime / 0.14f)
            {
                if (_placed[id] != placed) yield break;
                float e = t * t;
                p.localPosition = Vector3.Lerp(mouth, under, e);
                Look(Mathf.Lerp(0.4f, 0.04f, t), Mathf.Lerp(0.9f, 0.8f, t), Mathf.Lerp(22f, 40f, t));
                yield return null;
            }
            if (_placed[id] != placed) yield break;
            p.localRotation = Quaternion.identity;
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
                float k = t < 0.3f ? 1f + 0.1f * (t / 0.3f) : 1.1f * (1f - Mathf.SmoothStep(0f, 1f, (t - 0.3f) / 0.7f));
                p.localScale = new Vector3(k, k, k);
                shadow.localScale = shadowSize * Mathf.Min(1f, k);
                yield return null;
            }
            shadow.localScale = shadowSize;
            if (_placed[id] != placed) yield break;
            p.localScale = Vector3.one;
            HidePiece(id);
            if (id == Layout.Striker) _glow.gameObject.SetActive(false);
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
        /// spins a little and settles into the panel in about half a second,
        /// trailing a short gold ribbon, and lands with a pop.
        /// <paramref name="arrived"/> is called as it lands, for the panel to
        /// count it in (and tick its counter).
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
            r.renderingLayerMask = 1u | Lighting.PieceLayer;
            StartCoroutine(Fly(copy.transform, ToWorld(Layout.Pockets()[pocket], -0.004f), screenPoint, cam, arrived));
        }

        /// <summary>The flight's gold: HDR, so the ribbon glows.</summary>
        static readonly Color FlightGold = new Color(2.4f, 1.7f, 0.5f, 0.85f);

        IEnumerator Fly(Transform coin, Vector3 from, Vector2 screenPoint, Camera cam, Action arrived)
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
            if (Fx != null) Fx.Trail(coin, FlightGold, CoinRadius * 1.5f);
            float size = 1f;
            for (float t = 0; t < 1f; t += Time.deltaTime / seconds)
            {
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
                coin.localRotation = Quaternion.Euler(Mathf.Sin(t * Mathf.PI) * 35f, spin * 360f * e, 0f);
                yield return null;
            }
            if (Fx != null) Fx.Pop(to, CoinRadius * 2f * size);
            arrived?.Invoke();
            Destroy(coin.gameObject);
        }

        // ------------------------------------------------------------------
        // Aiming overlays.

        public void ShowStriker(V2 at, bool valid)
        {
            Place(Layout.Striker, at.X, at.Y, true);
            _halo.gameObject.SetActive(true);
            _halo.localPosition = ToWorld(at, 0.0006f);
            Materials.SetTint(_haloMat, valid ? new Color(1.3f, 1.3f, 1.26f, 0.8f) : new Color(1.6f, 0.3f, 0.24f, 0.95f));
            if (!_glow.gameObject.activeSelf)
            {
                _glow.gameObject.SetActive(true);
                _glowSince = Time.time;
            }
            _glow.localPosition = ToWorld(at, 0.0005f);
            _glowValid = valid;
        }

        bool _glowValid = true;

        void Update()
        {
            if (_built && Time.unscaledTime >= _qualityCheck)
            {
                _qualityCheck = Time.unscaledTime + 1f;
                bool real = Settings.Quality != Quality.Low;
                if (real != _realShadows)
                {
                    _realShadows = real;
                    ApplyShadowQuality();
                    ApplyLowLook();
                }
            }
            if (_glow == null || !_glow.gameObject.activeSelf) return;
            // The turn glow: fades in, then breathes slowly.
            float age = Time.time - _glowSince;
            float pulse = 0.7f + 0.3f * Mathf.Sin(age * 3.4f);
            float a = Mathf.Clamp01(age / 0.25f) * pulse * (_glowValid ? 0.85f : 0.5f);
            var c = _glowValid ? _glowColour : new Color(1f, 0.3f, 0.25f);
            Materials.SetTint(_glowMat, new Color(c.r, c.g, c.b, a));
        }

        public void HideStrikerHalo()
        {
            _halo.gameObject.SetActive(false);
            _glow.gameObject.SetActive(false);
        }

        const float PowerInner = 1.42f, PowerOuter = 1.78f;

        /// <summary>
        /// The aiming overlay: a bold line from the striker to a ghost of it where
        /// it first touches, the struck coin's likely path in gold with a filled
        /// arrowhead, and a power gauge round the striker that fills round both
        /// sides from the pull and warms from gold to red.
        /// <paramref name="contact"/> is the striker's centre at that touch.
        /// </summary>
        public void ShowAim(Vector3 from, Vector3 contact, Vector3? deflectTo, float power01, bool guide)
        {
            // Above the coins (7.5 mm), so the coin's path is never hidden by the pack.
            const float lift = 0.0082f;
            var up = Vector3.up * lift;
            var shadeShift = new Vector3(Lighting.ShadowDirection.x * 0.0012f, -0.0002f, Lighting.ShadowDirection.y * 0.0012f);
            var travel = contact - from;
            travel.y = 0;
            float length = travel.magnitude;
            var dir = length > 1e-6f ? travel / length : Vector3.forward;
            bool drawLine = guide && length > StrikerRadius * 2.2f;
            _guide.gameObject.SetActive(drawLine);
            _guideShade.gameObject.SetActive(drawLine);
            bool ghost = guide && length > StrikerRadius * 1.5f;
            _ghost.gameObject.SetActive(ghost);
            _ghostFill.gameObject.SetActive(ghost);
            if (guide)
            {
                if (drawLine)
                {
                    var a = from + dir * (StrikerRadius * 1.25f) + up;
                    var b = contact - dir * StrikerRadius + up;
                    SetLine(_guide, a, b);
                    SetLine(_guideShade, a + shadeShift, b + shadeShift);
                }
                _ghost.localPosition = new Vector3(contact.x, lift + 0.0003f, contact.z);
                _ghostFill.localPosition = new Vector3(contact.x, lift + 0.0002f, contact.z);
            }
            bool showDeflect = guide && deflectTo.HasValue;
            _deflect.gameObject.SetActive(showDeflect);
            _arrow.gameObject.SetActive(showDeflect);
            _deflectShade.gameObject.SetActive(showDeflect);
            _arrowShade.gameObject.SetActive(showDeflect);
            if (showDeflect)
            {
                var path = deflectTo.Value - contact;
                path.y = 0;
                var d = path.normalized;
                // The struck coin's centre, one striker-and-coin reach along the line of centres.
                var coin = contact + d * (StrikerRadius + CoinRadius);
                var tip = deflectTo.Value;
                tip.y = 0;
                var start = coin + d * (CoinRadius * 1.15f) + up;
                // The line stops inside the arrowhead, which carries it to the point.
                var neck = tip - d * (CoinRadius * 0.9f) + up;
                SetLine(_deflect, start, neck);
                SetLine(_deflectShade, start + shadeShift, neck + shadeShift);
                var turn = Quaternion.LookRotation(d, Vector3.up);
                _arrow.SetPositionAndRotation(transform.TransformPoint(tip + up + Vector3.up * 0.0002f), transform.rotation * turn);
                _arrowShade.SetPositionAndRotation(transform.TransformPoint(tip + up + shadeShift + d * 0.0015f), transform.rotation * turn);
            }
            bool showPower = power01 > 0.01f;
            _power.gameObject.SetActive(showPower);
            _powerTrack.gameObject.SetActive(showPower);
            _power.localPosition = new Vector3(from.x, 0.0009f, from.z);
            _powerTrack.localPosition = new Vector3(from.x, 0.0008f, from.z);
            float stepped = Mathf.Round(power01 * 40f) / 40f;
            if (!Mathf.Approximately(stepped, _lastPower))
            {
                _lastPower = stepped;
                if (_powerMesh.sharedMesh != null) Destroy(_powerMesh.sharedMesh);
                _powerMesh.sharedMesh = ProceduralMeshes.Ring(StrikerRadius * PowerInner, StrikerRadius * PowerOuter, 72, Mathf.Max(0.02f, stepped));
                var warm = Color.Lerp(new Color(1f, 0.82f, 0.2f), new Color(0.95f, 0.18f, 0.08f), Mathf.SmoothStep(0.3f, 1f, stepped));
                Materials.SetTint(_powerMat, new Color(warm.r * 1.7f, warm.g * 1.7f, warm.b * 1.7f, 0.97f));
            }
            // Ring() starts at -90° and runs anticlockwise; turn it so the fill is
            // centred on the pull, behind the striker.
            float arcMiddle = -90f + 180f * Mathf.Max(0.02f, stepped);
            float back = Mathf.Atan2(-dir.z, -dir.x) * Mathf.Rad2Deg;
            _power.localRotation = Quaternion.Euler(0f, arcMiddle - back, 0f);
        }

        static void SetLine(LineRenderer line, params Vector3[] points)
        {
            line.positionCount = points.Length;
            line.SetPositions(points);
        }

        public void HideAim()
        {
            _guideShade.gameObject.SetActive(false);
            _deflectShade.gameObject.SetActive(false);
            _arrowShade.gameObject.SetActive(false);
            _guide.gameObject.SetActive(false);
            _deflect.gameObject.SetActive(false);
            _arrow.gameObject.SetActive(false);
            _ghost.gameObject.SetActive(false);
            _ghostFill.gameObject.SetActive(false);
            _power.gameObject.SetActive(false);
            _powerTrack.gameObject.SetActive(false);
        }
    }
}
