// The table as seen: board, frame, pockets, pieces, contact shadows and the
// aiming overlays. It draws positions it is given and decides nothing.
// World units are metres; board +y is world +z; the surface is at y = 0.
using System.Collections;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Art;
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

        public static Vector3 ToWorld(long x, long y, float height = 0) =>
            new Vector3((float)(x * MetresPerUnit), height, (float)(y * MetresPerUnit));

        public static Vector3 ToWorld(V2 p, float height = 0) => ToWorld(p.X, p.Y, height);

        /// <summary>World point on the board plane to fixed-point board coordinates (rounded).</summary>
        public static V2 ToBoard(Vector3 w) =>
            new V2((long)System.Math.Round(w.x / MetresPerUnit), (long)System.Math.Round(w.z / MetresPerUnit));

        readonly Transform[] _pieces = new Transform[Layout.BodyCount];
        readonly Transform[] _shadows = new Transform[Layout.BodyCount];
        Material _surface, _frame, _white, _black, _queen, _striker;
        Transform _halo;
        Material _haloMat;
        LineRenderer _guide, _deflect;
        Transform _power;
        MeshFilter _powerMesh;
        float _lastPower = -1;

        public Transform Piece(int id) => _pieces[id];

        public void Build(int textureSize)
        {
            var root = transform;
            _surface = Materials.Lit(null, new Color(0.92f, 0.8f, 0.62f), 0.72f);
            _frame = Materials.Lit(null, new Color(0.35f, 0.16f, 0.09f), 0.6f);
            _white = Materials.Lit(null, new Color(0.93f, 0.89f, 0.8f), 0.55f);
            _black = Materials.Lit(null, new Color(0.13f, 0.11f, 0.1f), 0.6f);
            _queen = Materials.Lit(null, new Color(0.78f, 0.1f, 0.13f), 0.6f);
            _striker = Materials.Lit(null, new Color(0.95f, 0.95f, 0.93f), 0.82f);
            var table = Materials.Lit(null, new Color(0.2f, 0.13f, 0.08f), 0.35f);
            var well = Materials.Lit(null, new Color(0.04f, 0.035f, 0.03f), 0.1f);

            float half = Half;
            float inset = (float)(Params.PocketInset * MetresPerUnit);
            float pocketR = (float)(Params.PocketCapture * MetresPerUnit);

            Spawn("Surface", ProceduralMeshes.Surface(half, inset, pocketR), _surface, root, Vector3.zero, shadows: false);
            var profile = new[]
            {
                new Vector2(0f, 0f), new Vector2(0f, 0.013f), new Vector2(0.003f, 0.018f), new Vector2(0.01f, 0.021f),
                new Vector2(0.058f, 0.021f), new Vector2(0.066f, 0.018f), new Vector2(0.071f, 0.011f), new Vector2(0.072f, -0.04f),
            };
            Spawn("Frame", ProceduralMeshes.Frame(half, profile), _frame, root, Vector3.zero, shadows: true);
            foreach (var p in Layout.Pockets())
                Spawn("Pocket", ProceduralMeshes.PocketWell(pocketR, 0.03f), well, root, ToWorld(p), shadows: false);
            Spawn("Table", ProceduralMeshes.FlatQuad(6f, 6f), table, root, new Vector3(0, -0.04f, 0), shadows: false);

            // Underside of the board, so nothing shows through the pocket wells' gaps.
            var under = Spawn("Underside", ProceduralMeshes.FlatQuad(2 * half + 0.14f), Materials.Lit(null, new Color(0.1f, 0.06f, 0.04f), 0.2f), root,
                new Vector3(0, -0.031f, 0), shadows: false);
            under.GetComponent<MeshRenderer>().receiveShadows = false;

            var blob = Materials.Overlay(ProceduralTextures.RadialFade(64, new Color32(0, 0, 0, 150)).ToTexture("Blob"), Color.white);
            var coinMesh = ProceduralMeshes.Disc(CoinRadius, CoinHeight, 0.0012f);
            var strikerMesh = ProceduralMeshes.Disc(StrikerRadius, StrikerHeight, 0.0016f);
            var shadowMesh = ProceduralMeshes.FlatQuad(1f);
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
                float size = (id == Layout.Striker ? StrikerRadius : CoinRadius) * 3.2f;
                _shadows[id] = Spawn("Shadow_" + id, shadowMesh, blob, root, Vector3.zero, shadows: false);
                _shadows[id].localScale = new Vector3(size, 1, size);
            }

            _haloMat = Materials.Overlay(ProceduralTextures.RadialFade(64, new Color32(255, 255, 255, 170)).ToTexture("Halo"), Color.white);
            _halo = Spawn("Halo", ProceduralMeshes.Ring(StrikerRadius * 1.15f, StrikerRadius * 1.6f), _haloMat, root, Vector3.zero, shadows: false);
            _guide = Line("AimGuide", new Color(1f, 1f, 1f, 0.75f), 0.0035f);
            _deflect = Line("Deflect", new Color(1f, 0.85f, 0.3f, 0.7f), 0.0025f);
            _power = Spawn("Power", ProceduralMeshes.Ring(StrikerRadius * 1.7f, StrikerRadius * 2.1f), Materials.Overlay(null, new Color(1f, 0.6f, 0.15f, 0.85f)), root, Vector3.zero, shadows: false);
            _powerMesh = _power.GetComponent<MeshFilter>();
            HideAim();
            StartCoroutine(PaintTextures(textureSize));
        }

        LineRenderer Line(string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.material = Materials.Overlay(null, c);
            lr.startWidth = lr.endWidth = width;
            lr.numCapVertices = 4;
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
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

        /// <summary>Paint wood and markings on a worker thread, then swap them in.</summary>
        IEnumerator PaintTextures(int size)
        {
            var surface = Task.Run(() => ProceduralTextures.BoardSurface(size, ProceduralTextures.Birch));
            var frame = Task.Run(() => ProceduralTextures.Wood(size / 2, ProceduralTextures.Rosewood));
            var white = Task.Run(() => ProceduralTextures.CoinTop(256, new Color32(236, 228, 206, 255), new Color32(196, 176, 140, 255), 3));
            var black = Task.Run(() => ProceduralTextures.CoinTop(256, new Color32(34, 30, 28, 255), new Color32(92, 78, 64, 255), 5));
            var queen = Task.Run(() => ProceduralTextures.CoinTop(256, new Color32(196, 26, 36, 255), new Color32(120, 12, 20, 255), 9));
            var striker = Task.Run(() => ProceduralTextures.StrikerTop(256, new Color32(244, 242, 236, 255), new Color32(30, 90, 170, 255), new Color32(214, 160, 40, 255)));
            while (!(surface.IsCompleted && frame.IsCompleted && white.IsCompleted && black.IsCompleted && queen.IsCompleted && striker.IsCompleted))
                yield return null;
            if (surface.Status != TaskStatus.RanToCompletion) yield break;
            Apply(_surface, surface.Result.ToTexture("BoardSurface"));
            Apply(_frame, frame.Result.ToTexture("Rosewood"), repeat: true);
            Apply(_white, white.Result.ToTexture("WhiteCoin"));
            Apply(_black, black.Result.ToTexture("BlackCoin"));
            Apply(_queen, queen.Result.ToTexture("Queen"));
            Apply(_striker, striker.Result.ToTexture("Striker"));
        }

        static void Apply(Material m, Texture2D tex, bool repeat = false)
        {
            if (repeat) tex.wrapMode = TextureWrapMode.Repeat;
            m.SetTexture("_BaseMap", tex);
            m.SetTexture("_MainTex", tex);
            Materials.SetTint(m, Color.white);
        }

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
            if (!visible) return;
            var w = ToWorld(x, y);
            p.localPosition = w;
            p.localRotation = Quaternion.identity; // a drop interrupted mid-fall leaves a tilt
            _shadows[id].localPosition = w + new Vector3(0.002f, 0.0004f, -0.002f);
        }

        /// <summary>Interpolated placement used during playback.</summary>
        public void PlaceWorld(int id, Vector3 w)
        {
            _pieces[id].localPosition = w;
            _shadows[id].localPosition = new Vector3(w.x + 0.002f, Mathf.Max(0.0004f, w.y + 0.0004f), w.z - 0.002f);
        }

        public void HidePiece(int id)
        {
            _pieces[id].gameObject.SetActive(false);
            _shadows[id].gameObject.SetActive(false);
        }

        /// <summary>Slide a pocketed piece to the pocket centre and let it drop into the net.</summary>
        public IEnumerator Drop(int id, int pocket)
        {
            var p = _pieces[id];
            var start = p.localPosition;
            var hole = ToWorld(Layout.Pockets()[pocket], -0.028f);
            _shadows[id].gameObject.SetActive(false);
            for (float t = 0; t < 1; t += Time.deltaTime / 0.18f)
            {
                float e = t * t;
                p.localPosition = Vector3.Lerp(start, hole, e);
                p.localRotation = Quaternion.Euler(e * 25f, 0, e * 10f);
                yield return null;
            }
            p.localRotation = Quaternion.identity;
            p.gameObject.SetActive(false);
        }

        public void ShowStriker(V2 at, bool valid)
        {
            Place(Layout.Striker, at.X, at.Y, true);
            _halo.gameObject.SetActive(true);
            _halo.localPosition = ToWorld(at, 0.0006f);
            Materials.SetTint(_haloMat, valid ? new Color(1f, 1f, 1f, 0.9f) : new Color(1f, 0.25f, 0.2f, 0.95f));
        }

        public void HideStrikerHalo() => _halo.gameObject.SetActive(false);

        /// <summary>The aiming overlay: a line to the first contact, the struck coin's likely path, and a power arc.</summary>
        public void ShowAim(Vector3 from, Vector3 contact, Vector3? deflectTo, float power01, bool guide)
        {
            _guide.gameObject.SetActive(guide);
            if (guide)
            {
                _guide.positionCount = 2;
                _guide.SetPosition(0, from + Vector3.up * 0.001f);
                _guide.SetPosition(1, contact + Vector3.up * 0.001f);
            }
            _deflect.gameObject.SetActive(guide && deflectTo.HasValue);
            if (guide && deflectTo.HasValue)
            {
                _deflect.positionCount = 2;
                _deflect.SetPosition(0, contact + Vector3.up * 0.001f);
                _deflect.SetPosition(1, deflectTo.Value + Vector3.up * 0.001f);
            }
            _power.gameObject.SetActive(power01 > 0.01f);
            _power.localPosition = new Vector3(from.x, 0.0008f, from.z);
            float stepped = Mathf.Round(power01 * 40f) / 40f;
            if (!Mathf.Approximately(stepped, _lastPower))
            {
                _lastPower = stepped;
                if (_powerMesh.sharedMesh != null) Destroy(_powerMesh.sharedMesh);
                _powerMesh.sharedMesh = ProceduralMeshes.Ring(StrikerRadius * 1.7f, StrikerRadius * 2.1f, 64, Mathf.Max(0.02f, stepped));
            }
        }

        public void HideAim()
        {
            _guide.gameObject.SetActive(false);
            _deflect.gameObject.SetActive(false);
            _power.gameObject.SetActive(false);
        }

        public void SetStrikerSkin(Color32 body, Color32 inlay, Color32 accent)
        {
            var tex = ProceduralTextures.StrikerTop(256, body, inlay, accent).ToTexture("StrikerSkin");
            Apply(_striker, tex);
        }
    }
}
