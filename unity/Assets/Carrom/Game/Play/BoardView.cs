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
        /// <summary>The polished round-over at a pocket's mouth.</summary>
        const float RimWidth = 0.0042f;

        /// <summary>Real size of each photo wood's tile, in metres (from Poly Haven).</summary>
        static float TileMetres(FrameWood w) => w == FrameWood.Dark ? 2f : w == FrameWood.Maple ? 1f : 0.55f;

        public static Vector3 ToWorld(long x, long y, float height = 0) =>
            new Vector3((float)(x * MetresPerUnit), height, (float)(y * MetresPerUnit));

        public static Vector3 ToWorld(V2 p, float height = 0) => ToWorld(p.X, p.Y, height);

        /// <summary>World point on the board plane to fixed-point board coordinates (rounded).</summary>
        public static V2 ToBoard(Vector3 w) =>
            new V2((long)System.Math.Round(w.x / MetresPerUnit), (long)System.Math.Round(w.z / MetresPerUnit));

        readonly Transform[] _pieces = new Transform[Layout.BodyCount];
        readonly Transform[] _shadows = new Transform[Layout.BodyCount];
        Material _surface, _frame, _corner, _band, _rim, _well, _net, _table, _white, _black, _queen, _striker;
        Transform _halo, _glow, _ghost;
        Material _haloMat, _glowMat, _powerMat;
        LineRenderer _guide, _deflect, _arrow, _guideShade, _deflectShade, _arrowShade;
        Transform _power;
        MeshFilter _powerMesh;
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
            _frame = Materials.Pbr(null, null, null, new Color(0.3f, 0.13f, 0.07f), 0.7f);
            _corner = Materials.Pbr(null, null, null, new Color(0.25f, 0.11f, 0.06f), 0.7f);
            _band = Materials.Pbr(null, null, null, new Color(0.05f, 0.03f, 0.02f), 0.8f);
            _rim = Materials.Pbr(null, null, null, new Color(0.08f, 0.05f, 0.04f), 0.88f);
            _well = Materials.Lit(null, new Color(0.035f, 0.028f, 0.022f), 0.15f);
            // The net is painted with its own light (bright in the middle, dark under the
            // rim) rather than lit: from straight above, a lit floor read as a shallow dish.
            _net = Materials.Overlay(ProceduralTextures.PocketNet(256).ToTexture("PocketNet"), Color.white);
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
            frame.GetComponent<MeshRenderer>().sharedMaterials = new[] { _band, _frame, _corner };
            var rimMesh = ProceduralMeshes.PocketRim(pocketR - RimWidth, RimWidth);
            var wellMesh = ProceduralMeshes.PocketWell(pocketR - RimWidth, -RimWidth, PocketDepth);
            foreach (var p in Layout.Pockets())
            {
                Spawn("PocketRim", rimMesh, _rim, root, ToWorld(p), shadows: false);
                var well = Spawn("Pocket", wellMesh, _well, root, ToWorld(p), shadows: false);
                well.GetComponent<MeshRenderer>().sharedMaterials = new[] { _well, _net };
            }

            BuildTable(root, half);

            var contact = Materials.Overlay(ProceduralTextures.ContactShadow(128, 0.56f, 205).ToTexture("ContactShadow"), Color.white);
            var coinMesh = ProceduralMeshes.Disc(CoinRadius, CoinHeight, 0.0013f);
            var strikerMesh = ProceduralMeshes.Disc(StrikerRadius, StrikerHeight, 0.0017f, 64);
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
                float r = id == Layout.Striker ? StrikerRadius : CoinRadius;
                _shadows[id] = Spawn("Shadow_" + id, shadowMesh, contact, root, Vector3.zero, shadows: false);
            }
            ApplyShadowQuality();

            // Placement ring: a crisp line round the striker, white when the spot is
            // legal and red when not. Under it, the turn glow in the skin's colour.
            _haloMat = Materials.Overlay(null, Color.white);
            _halo = Spawn("Halo", ProceduralMeshes.Ring(StrikerRadius * 1.1f, StrikerRadius * 1.19f, 72), _haloMat, root, Vector3.zero, shadows: false);
            _glowMat = Materials.Additive(ProceduralTextures.RingGlow(256, 0.6f, 0.13f).ToTexture("TurnGlow"), Color.white);
            _glow = Spawn("TurnGlow", ProceduralMeshes.FlatQuad(StrikerRadius * 4f), _glowMat, root, Vector3.zero, shadows: false);
            _glow.gameObject.SetActive(false);
            // Guide lines are white over a soft dark shadow, so they read on pale maple
            // and on dark coins alike; they are drawn just above the coins.
            var soft = ProceduralTextures.SoftLine(64).ToTexture("SoftLine");
            var shade = new Color(0.08f, 0.04f, 0.01f, 0.38f);
            _guideShade = Line("AimGuideShadow", soft, shade, 0.0075f, order: 0);
            _deflectShade = Line("DeflectShadow", soft, shade, 0.0068f, order: 0);
            _arrowShade = Line("DeflectArrowShadow", soft, shade, 0.0068f, order: 0);
            _guide = Line("AimGuide", soft, new Color(1f, 1f, 1f, 0.95f), 0.0036f);
            _deflect = Line("Deflect", soft, new Color(1f, 0.93f, 0.7f, 0.95f), 0.003f);
            _arrow = Line("DeflectArrow", soft, new Color(1f, 0.93f, 0.7f, 0.95f), 0.003f);
            // Where the striker will be when it first touches: its outline, as a ghost.
            _ghost = Spawn("Ghost", ProceduralMeshes.Ring(StrikerRadius * 0.9f, StrikerRadius, 72), Materials.Overlay(null, new Color(1f, 1f, 1f, 0.9f)), root, Vector3.zero, shadows: false);
            _powerMat = Materials.Overlay(null, new Color(1f, 0.62f, 0.2f, 0.95f));
            _power = Spawn("Power", ProceduralMeshes.Ring(StrikerRadius * PowerInner, StrikerRadius * PowerOuter), _powerMat, root, Vector3.zero, shadows: false);
            _powerMesh = _power.GetComponent<MeshFilter>();
            HideAim();

            Fx = gameObject.AddComponent<Fx>();
            Fx.Init(_pieces[Layout.Striker]);

            _built = true;
            ApplyTheme(BoardThemes.Default);
            SetStrikerSkin(Skins.DefaultStriker);
        }

        static int BoardTextureSize(int hint)
        {
            if (hint <= 512) return 2048;
            // 4096² with its mips is about 85 MB on the GPU; only where there is room.
            return SystemInfo.systemMemorySize >= 3000 ? 4096 : 2048;
        }

        void BuildTable(Transform root, float half)
        {
            var worn = Resources.Load<Texture2D>("Carrom/Art/Wood/wood_table_worn_diff_2k");
            var wornN = Resources.Load<Texture2D>("Carrom/Art/Wood/wood_table_worn_nor_gl_2k");
            var wornG = Resources.Load<Texture2D>("Carrom/Art/Wood/wood_table_worn_rough_2k");
            // Tiled every 0.55 m (the scan's real size) and darkened about 35%, so the board is what you look at.
            _table = Materials.Pbr(worn, wornN, wornG, worn != null ? new Color(0.56f, 0.52f, 0.49f) : new Color(0.16f, 0.1f, 0.06f), 1f, new Vector2(1f / 0.55f, 1f / 0.55f));
            Spawn("Table", ProceduralMeshes.FlatQuad(8f, 8f), _table, root, new Vector3(0, TableLevel, 0), shadows: false);

            float outer = half + FrameWidth;
            // The board sits in its own soft shadow (the key light adds the cast one), and
            // the table falls away into the dark beyond a pool of light round the board.
            var drop = Materials.Overlay(ProceduralTextures.SoftSquare(256, 0.3f, 205).ToTexture("BoardShadow"), Color.white);
            var shadow = Spawn("BoardShadow", ProceduralMeshes.FlatQuad(outer * 2f * 1.2f), drop, root, new Vector3(0, TableLevel + 0.0004f, 0), shadows: false);
            shadow.GetComponent<MeshRenderer>().receiveShadows = false;
            var vignette = Materials.Overlay(ProceduralTextures.Vignette(256, 0.33f, 0.82f, 0.9f).ToTexture("TableVignette"), Color.white);
            Spawn("TableVignette", ProceduralMeshes.FlatQuad(2.7f), vignette, root, new Vector3(0, TableLevel + 0.0008f, 0), shadows: false);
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
            Materials.SetTint(_frame, (Color)theme.FrameStain);
            // The gloss map carries the smoothness from here on.
            Materials.SetSmoothness(_frame, gloss != null ? 1f : 0.7f);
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
                        MatchCorners(theme);
                    }
                });
            }
            else
            {
                var albedo = Resources.Load<Texture2D>($"Carrom/Art/Wood/{name}_diff_2k");
                Materials.SetMaps(_frame, albedo, normal, gloss);
                if (albedo == null) Materials.SetTint(_frame, new Color(0.3f, 0.13f, 0.07f));
            }
            MatchCorners(theme);

            Materials.SetTint(_band, (Color)theme.Band);
            Materials.SetTint(_rim, (Color)theme.Rim);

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

        /// <summary>The corner blocks: the frame's wood, a shade deeper, so they read as separate pieces.</summary>
        void MatchCorners(BoardTheme theme)
        {
            _corner.CopyPropertiesFromMaterial(_frame);
            var stain = (Color)theme.FrameStain;
            Materials.SetTint(_corner, new Color(stain.r * 0.8f, stain.g * 0.78f, stain.b * 0.76f));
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
                    Materials.SetTint(_surface, Color.white);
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
            var p = _pieces[id];
            p.gameObject.SetActive(visible);
            _shadows[id].gameObject.SetActive(visible);
            if (id == Layout.Striker && !visible) _glow.gameObject.SetActive(false);
            if (!visible) return;
            var w = ToWorld(x, y);
            p.localPosition = w;
            p.localRotation = Quaternion.identity; // a drop interrupted mid-fall leaves a tilt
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
            _shadowReach = _realShadows ? 0.0024f : 0.0035f;
            for (int id = 0; id < Layout.BodyCount; id++)
            {
                float size = (id == Layout.Striker ? StrikerRadius : CoinRadius) * 2f * (_realShadows ? 1.42f : 1.6f);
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

        public void HidePiece(int id)
        {
            _pieces[id].gameObject.SetActive(false);
            _shadows[id].gameObject.SetActive(false);
        }

        /// <summary>World position of a pocket's centre at the surface.</summary>
        public static Vector3 PocketWorld(int pocket) => ToWorld(Layout.Pockets()[pocket]);

        /// <summary>Slide a pocketed piece to the pocket centre and let it drop into the net.</summary>
        public IEnumerator Drop(int id, int pocket)
        {
            var p = _pieces[id];
            var start = p.localPosition;
            var mouth = ToWorld(Layout.Pockets()[pocket], -0.006f);
            var net = ToWorld(Layout.Pockets()[pocket], -PocketDepth + 0.002f);
            _shadows[id].gameObject.SetActive(false);
            for (float t = 0; t < 1; t += Time.deltaTime / 0.12f)
            {
                float e = t * t;
                p.localPosition = Vector3.Lerp(start, mouth, e);
                p.localRotation = Quaternion.Euler(e * 18f, 0, e * 8f);
                yield return null;
            }
            for (float t = 0; t < 1; t += Time.deltaTime / 0.12f)
            {
                p.localPosition = Vector3.Lerp(mouth, net, t * t);
                p.localRotation = Quaternion.Euler(18f + t * 20f, 0, 8f + t * 6f);
                yield return null;
            }
            p.localRotation = Quaternion.identity;
            p.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------
        // Aiming overlays.

        public void ShowStriker(V2 at, bool valid)
        {
            Place(Layout.Striker, at.X, at.Y, true);
            _halo.gameObject.SetActive(true);
            _halo.localPosition = ToWorld(at, 0.0006f);
            Materials.SetTint(_haloMat, valid ? new Color(1f, 1f, 1f, 0.8f) : new Color(1f, 0.22f, 0.18f, 0.95f));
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
                }
            }
            if (_glow == null || !_glow.gameObject.activeSelf) return;
            // The turn glow: fades in, then breathes slowly.
            float age = Time.time - _glowSince;
            float pulse = 0.75f + 0.25f * Mathf.Sin(age * 3.2f);
            float a = Mathf.Clamp01(age / 0.25f) * pulse * (_glowValid ? 0.9f : 0.45f);
            var c = _glowValid ? _glowColour : new Color(1f, 0.3f, 0.25f);
            Materials.SetTint(_glowMat, new Color(c.r, c.g, c.b, a));
        }

        public void HideStrikerHalo()
        {
            _halo.gameObject.SetActive(false);
            _glow.gameObject.SetActive(false);
        }

        const float PowerInner = 1.55f, PowerOuter = 1.82f;

        /// <summary>
        /// The aiming overlay: a line from the striker to a ghost of it where it
        /// first touches, the struck coin's likely path with an arrowhead, and a
        /// power arc round the striker that warms from gold to red.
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
            bool drawLine = guide && length > StrikerRadius * 2.2f;
            _guide.gameObject.SetActive(drawLine);
            _guideShade.gameObject.SetActive(drawLine);
            _ghost.gameObject.SetActive(guide && length > StrikerRadius * 1.5f);
            if (guide)
            {
                var dir = length > 1e-6f ? travel / length : Vector3.forward;
                if (drawLine)
                {
                    var a = from + dir * (StrikerRadius * 1.25f) + up;
                    var b = contact - dir * StrikerRadius + up;
                    SetLine(_guide, a, b);
                    SetLine(_guideShade, a + shadeShift, b + shadeShift);
                }
                _ghost.localPosition = new Vector3(contact.x, 0.0012f, contact.z);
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
                var start = coin + d * (CoinRadius * 1.15f) + up;
                SetLine(_deflect, start, tip + up);
                SetLine(_deflectShade, start + shadeShift, tip + up + shadeShift);
                var side = new Vector3(-d.z, 0, d.x);
                float head = CoinRadius * 0.9f;
                var w0 = tip - d * head + side * head * 0.7f + up;
                var w1 = tip + d * 0.0012f + up;
                var w2 = tip - d * head - side * head * 0.7f + up;
                SetLine(_arrow, w0, w1, w2);
                SetLine(_arrowShade, w0 + shadeShift, w1 + shadeShift, w2 + shadeShift);
            }
            _power.gameObject.SetActive(power01 > 0.01f);
            _power.localPosition = new Vector3(from.x, 0.0008f, from.z);
            float stepped = Mathf.Round(power01 * 40f) / 40f;
            if (!Mathf.Approximately(stepped, _lastPower))
            {
                _lastPower = stepped;
                if (_powerMesh.sharedMesh != null) Destroy(_powerMesh.sharedMesh);
                _powerMesh.sharedMesh = ProceduralMeshes.Ring(StrikerRadius * PowerInner, StrikerRadius * PowerOuter, 64, Mathf.Max(0.02f, stepped));
                var warm = Color.Lerp(new Color(1f, 0.78f, 0.16f), new Color(0.92f, 0.16f, 0.08f), Mathf.SmoothStep(0.25f, 1f, stepped));
                Materials.SetTint(_powerMat, new Color(warm.r, warm.g, warm.b, 0.95f));
            }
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
            _power.gameObject.SetActive(false);
        }
    }
}
