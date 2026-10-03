// Board, frame, coins and pockets, built from the physics dimensions so the
// hole you see is the hole a coin falls through. World units are metres,
// the surface is at y = 0, board +y maps to world +z.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class ProceduralMeshes
    {
        sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> Uv = new List<Vector2>();
            public readonly List<int>[] T;

            public Builder(int subMeshes = 1)
            {
                T = new List<int>[subMeshes];
                for (int i = 0; i < subMeshes; i++) T[i] = new List<int>();
            }

            public int Add(Vector3 v, Vector3 n, Vector2 uv)
            {
                V.Add(v);
                N.Add(n);
                Uv.Add(uv);
                return V.Count - 1;
            }

            public void Tri(int a, int b, int c, int sub = 0)
            {
                T[sub].Add(a);
                T[sub].Add(b);
                T[sub].Add(c);
            }

            public void Quad(int a, int b, int c, int d, int sub = 0)
            {
                Tri(a, b, c, sub);
                Tri(a, c, d, sub);
            }

            /// <summary>A quad wound so its front face looks along the vertex normals (Unity culls the back).</summary>
            public void FacingQuad(int a, int b, int c, int d, int sub = 0)
            {
                var face = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
                var want = N[a] + N[b] + N[c] + N[d];
                if (Vector3.Dot(face, want) >= 0) Quad(a, b, c, d, sub);
                else Quad(a, d, c, b, sub);
            }

            public Mesh Build(string name, bool recalcNormals = false)
            {
                var m = new Mesh { name = name };
                if (V.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetUVs(0, Uv);
                m.subMeshCount = T.Length;
                for (int i = 0; i < T.Length; i++) m.SetTriangles(T[i], i);
                if (recalcNormals) m.RecalculateNormals();
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>
        /// The playing surface: a square with a round hole at each corner.
        /// A plus-shaped body of three quads, and four corner tiles each built
        /// radially around its hole so the hole edge is a true circle.
        /// </summary>
        public static Mesh Surface(float half, float pocketInset, float holeRadius, int segments = 64)
        {
            var b = new Builder();
            float c = pocketInset * 2; // corner tile size
            Vector2 Uv(float x, float z) => new Vector2(x / (2 * half) + 0.5f, z / (2 * half) + 0.5f);
            void Rect(float x0, float z0, float x1, float z1)
            {
                int a = b.Add(new Vector3(x0, 0, z0), Vector3.up, Uv(x0, z0));
                int d = b.Add(new Vector3(x0, 0, z1), Vector3.up, Uv(x0, z1));
                int e = b.Add(new Vector3(x1, 0, z1), Vector3.up, Uv(x1, z1));
                int f = b.Add(new Vector3(x1, 0, z0), Vector3.up, Uv(x1, z0));
                b.Quad(a, d, e, f);
            }
            Rect(-half + c, -half, half - c, half);
            Rect(-half, -half + c, -half + c, half - c);
            Rect(half - c, -half + c, half, half - c);

            foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                float cx = sx * (half - pocketInset), cz = sz * (half - pocketInset);
                float minX = Math.Min(sx * half, sx * (half - c)), maxX = Math.Max(sx * half, sx * (half - c));
                float minZ = Math.Min(sz * half, sz * (half - c)), maxZ = Math.Max(sz * half, sz * (half - c));
                int prevIn = -1, prevOut = -1;
                for (int i = 0; i <= segments; i++)
                {
                    float a = i * Mathf.PI * 2 / segments;
                    float dx = Mathf.Cos(a), dz = Mathf.Sin(a);
                    // Ray from the hole centre to the tile's boundary square.
                    float tx = dx > 0 ? (maxX - cx) / dx : dx < 0 ? (minX - cx) / dx : float.MaxValue;
                    float tz = dz > 0 ? (maxZ - cz) / dz : dz < 0 ? (minZ - cz) / dz : float.MaxValue;
                    float t = Math.Max(holeRadius, Math.Min(tx, tz));
                    var inner = new Vector3(cx + dx * holeRadius, 0, cz + dz * holeRadius);
                    var outer = new Vector3(cx + dx * t, 0, cz + dz * t);
                    int vi = b.Add(inner, Vector3.up, Uv(inner.x, inner.z));
                    int vo = b.Add(outer, Vector3.up, Uv(outer.x, outer.z));
                    if (i > 0) b.Quad(prevIn, vi, vo, prevOut);
                    prevIn = vi;
                    prevOut = vo;
                }
            }
            return b.Build("BoardSurface");
        }

        /// <summary>
        /// The frame's cross-section, (outward from the inner edge, height),
        /// from the foot of the cushion over the rounded top to the foot of the
        /// outer wall. The first <paramref name="bandEnd"/> segments are the
        /// dark inner band: the cushion face and the inner round-over.
        /// </summary>
        public static Vector2[] FrameProfile(float width, float bottom, out int bandEnd)
        {
            var p = new List<Vector2>();
            // The crown is high enough (it leans up to about 26°) for each rail to
            // mirror a light 30° off vertical as a stripe along its length.
            const float wall = 0.0085f, inner = 0.0045f, crown = 0.0095f, outer = 0.0065f;
            p.Add(new Vector2(0, 0));
            p.Add(new Vector2(0, wall));
            // Inner round-over: a quarter circle up onto the top.
            for (int i = 1; i <= 5; i++)
            {
                float a = Mathf.PI - i * (Mathf.PI / 2) / 5;
                p.Add(new Vector2(inner + inner * Mathf.Cos(a), wall + inner * Mathf.Sin(a)));
            }
            bandEnd = p.Count - 1;
            // The top: a gentle crown from the band to the outer round-over.
            float top = wall + inner;
            float x0 = inner, x1 = width - outer;
            for (int i = 1; i <= 12; i++)
            {
                float t = i / 12f;
                p.Add(new Vector2(Mathf.Lerp(x0, x1, t), top + crown * Mathf.Sin(t * Mathf.PI) * (1 - 0.35f * t)));
            }
            // Outer round-over and wall.
            for (int i = 1; i <= 6; i++)
            {
                float a = Mathf.PI / 2 - i * (Mathf.PI / 2) / 6;
                p.Add(new Vector2(x1 + outer * Mathf.Cos(a), top - outer + outer * Mathf.Sin(a)));
            }
            p.Add(new Vector2(width, bottom));
            return p.ToArray();
        }

        /// <summary>
        /// The frame: <paramref name="profile"/> swept round the square and
        /// mitred at the corners, as a joiner makes it. Smooth normals across
        /// the profile; UVs in metres over <paramref name="metresPerUv"/>, with
        /// u along each rail all the way to its mitre, so the grain runs along
        /// every rail and the corners are joints between two rails, not
        /// separate blocks. Submesh 0 is the inner band, 1 the rails.
        /// </summary>
        public static Mesh Frame(float innerHalf, Vector2[] profile, int bandEnd, float metresPerUv)
        {
            var b = new Builder(2);
            int count = profile.Length;
            // Profile normals: (outward, up), averaged from the neighbouring segments.
            var normals = new Vector2[count];
            var arc = new float[count];
            for (int k = 0; k < count; k++)
            {
                Vector2 n = Vector2.zero;
                if (k > 0) n += SegmentNormal(profile[k - 1], profile[k]);
                if (k < count - 1) n += SegmentNormal(profile[k], profile[k + 1]);
                normals[k] = n.normalized;
                arc[k] = k == 0 ? 0 : arc[k - 1] + Vector2.Distance(profile[k - 1], profile[k]);
            }
            var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            for (int side = 0; side < 4; side++)
            {
                Vector2 c0 = corners[side], c1 = corners[(side + 1) % 4];
                var along2 = (c1 - c0).normalized;
                var outward2 = new Vector2(along2.y, -along2.x);
                var along = new Vector3(along2.x, 0, along2.y);
                var outward = new Vector3(outward2.x, 0, outward2.y);
                // Each rail takes a different stretch of the texture, as separate boards would,
                // from the scan's calmer bands: its edge band is a mass of dark streaks.
                float uOffset = side * 0.37f;
                float vOffset = RailBands[side];
                int prevA = -1, prevB = -1;
                for (int k = 0; k < count; k++)
                {
                    var p = profile[k];
                    float reach = innerHalf + p.x;
                    var n = outward * normals[k].x + Vector3.up * normals[k].y;
                    var mid = outward * reach + Vector3.up * p.y;
                    // Mitre to mitre: the rail's ends lie on the board's diagonals.
                    var a = mid - along * reach;
                    var bb = mid + along * reach;
                    float v = arc[k] / metresPerUv + vOffset;
                    int ia = b.Add(a, n, new Vector2(Vector3.Dot(a, along) / metresPerUv + uOffset, v));
                    int ib = b.Add(bb, n, new Vector2(Vector3.Dot(bb, along) / metresPerUv + uOffset, v));
                    if (k > 0) b.FacingQuad(prevA, prevB, ib, ia, k <= bandEnd ? 0 : 1);
                    prevA = ia;
                    prevB = ib;
                }
            }
            return b.Build("BoardFrame");
        }

        /// <summary>Where across the wood scan each rail is cut from (bottom, right, top, left), in UV metres: the dark_wood scan's evenest bands.</summary>
        static readonly float[] RailBands = { 0.75f, 0.65f, 0.8f, 0.6f };

        /// <summary>Where a corner inlay sits on the frame: the crown of the profile, on the mitre. (outward reach, height)</summary>
        public static Vector2 Crown(Vector2[] profile)
        {
            var best = profile[0];
            foreach (var p in profile)
                if (p.y > best.y) best = p;
            return best;
        }

        /// <summary>The profile runs from the cushion foot up, over and down the outside, so this faces out of the wood.</summary>
        static Vector2 SegmentNormal(Vector2 a, Vector2 b)
        {
            var t = (b - a).normalized;
            return new Vector2(-t.y, t.x);
        }

        /// <summary>
        /// The turned ring round a pocket: from the surface at
        /// <paramref name="holeRadius"/> + <paramref name="width"/>, up over a
        /// low bead (its outer slope catches the key light, its inner one falls
        /// into shadow) and down a round-over into the hole at
        /// <paramref name="holeRadius"/>, <paramref name="width"/> below the surface.
        /// </summary>
        public static Mesh PocketRim(float holeRadius, float width, int segments = 72)
        {
            // (inward from the outer edge, height), in fractions of the width.
            var shape = new[]
            {
                new Vector2(0f, 0f), new Vector2(0.09f, 0.045f), new Vector2(0.2f, 0.113f), new Vector2(0.345f, 0.145f),
                new Vector2(0.49f, 0.113f), new Vector2(0.6f, 0.036f), new Vector2(0.71f, -0.09f), new Vector2(0.82f, -0.29f),
                new Vector2(0.91f, -0.545f), new Vector2(0.965f, -0.78f), new Vector2(1f, -1f),
            };
            int count = shape.Length;
            var normals = new Vector2[count];
            for (int k = 0; k < count; k++)
            {
                Vector2 n = Vector2.zero;
                // Going inward, (-t.y, t.x) faces up and out of the wood.
                if (k > 0) n += Perp(shape[k] - shape[k - 1]);
                if (k < count - 1) n += Perp(shape[k + 1] - shape[k]);
                normals[k] = n.normalized;
            }
            var b = new Builder();
            float outer = holeRadius + width;
            var prev = new int[count];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var row = new int[count];
                for (int k = 0; k < count; k++)
                {
                    float r = outer - shape[k].x * width;
                    // The normal's first component points inward: toward the hole's centre is -d.
                    var n = -d * normals[k].x + Vector3.up * normals[k].y;
                    row[k] = b.Add(d * r + Vector3.up * (shape[k].y * width), n.normalized, new Vector2(i / (float)segments, k / (float)(count - 1)));
                }
                if (i > 0)
                    for (int k = 0; k < count - 1; k++)
                        b.FacingQuad(prev[k], row[k], row[k + 1], prev[k + 1]);
                prev = row;
            }
            return b.Build("PocketRim");
        }

        static Vector2 Perp(Vector2 t)
        {
            t.Normalize();
            return new Vector2(-t.y, t.x);
        }

        /// <summary>The inside of a pocket below its lip: an inward-facing wall (submesh 0) and the net floor (submesh 1).</summary>
        public static Mesh PocketWell(float radius, float top, float depth, int segments = 48)
        {
            var b = new Builder(2);
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2 / segments, a1 = (i + 1) * Mathf.PI * 2 / segments;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0));
                var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                int w0 = b.Add(d0 * radius + Vector3.up * top, -d0, new Vector2(i / (float)segments, 1));
                int w1 = b.Add(d1 * radius + Vector3.up * top, -d1, new Vector2((i + 1) / (float)segments, 1));
                int w2 = b.Add(d1 * radius + Vector3.down * depth, -d1, new Vector2((i + 1) / (float)segments, 0));
                int w3 = b.Add(d0 * radius + Vector3.down * depth, -d0, new Vector2(i / (float)segments, 0));
                b.FacingQuad(w0, w1, w2, w3, 0);
                int c = b.Add(Vector3.down * depth, Vector3.up, new Vector2(0.5f, 0.5f));
                int f0 = b.Add(d0 * radius + Vector3.down * depth, Vector3.up, new Vector2(0.5f + d0.x * 0.5f, 0.5f + d0.z * 0.5f));
                int f1 = b.Add(d1 * radius + Vector3.down * depth, Vector3.up, new Vector2(0.5f + d1.x * 0.5f, 0.5f + d1.z * 0.5f));
                b.Tri(c, f1, f0, 1);
            }
            return b.Build("PocketWell");
        }

        /// <summary>Where a coin's flat top ends and its round-over begins, as a fraction of the radius.</summary>
        public const float CoinTop = 0.85f;

        /// <summary>
        /// A piece: a pillowed top (flat, but its normals lean out up to
        /// <paramref name="pillowDegrees"/> toward the edge, so the key light lays
        /// a highlight crescent on the lit side and the far side falls off, the
        /// way a turned, lacquered puck shades), a round-over of radius
        /// <paramref name="bevel"/> down to a straight wall, and a bottom cap.
        /// y from 0 to <paramref name="height"/>. The top's texture runs on over
        /// the round-over to the wall.
        /// </summary>
        public static Mesh Disc(float radius, float height, float bevel, int segments = 48, float pillowDegrees = 24f)
        {
            var b = new Builder();
            float rTop = radius - bevel;
            // The profile: (radius, height, lean of the normal from vertical in degrees).
            var profile = new List<Vector3>();
            const int capRings = 7, roundSteps = 7;
            for (int k = 1; k <= capRings; k++)
            {
                float r = rTop * k / capRings;
                float t = r / rTop;
                profile.Add(new Vector3(r, height, pillowDegrees * t * t));
            }
            for (int s = 1; s <= roundSteps; s++)
            {
                float phi = 90f * s / roundSteps;
                float rad = phi * Mathf.Deg2Rad;
                profile.Add(new Vector3(rTop + bevel * Mathf.Sin(rad), height - bevel + bevel * Mathf.Cos(rad), pillowDegrees + (90f - pillowDegrees) * phi / 90f));
            }
            profile.Add(new Vector3(radius, 0f, 90f));
            int count = profile.Count;
            Vector2 CapUv(Vector3 d, float r) => new Vector2(0.5f + d.x * r / radius * 0.5f, 0.5f + d.z * r / radius * 0.5f);

            int centre = b.Add(new Vector3(0, height, 0), Vector3.up, new Vector2(0.5f, 0.5f));
            var prev = new int[count];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var row = new int[count];
                for (int k = 0; k < count; k++)
                {
                    var p = profile[k];
                    float lean = p.z * Mathf.Deg2Rad;
                    var n = d * Mathf.Sin(lean) + Vector3.up * Mathf.Cos(lean);
                    row[k] = b.Add(d * p.x + Vector3.up * p.y, n, CapUv(d, Mathf.Min(p.x, radius)));
                }
                if (i > 0)
                {
                    b.Tri(centre, row[0], prev[0]);
                    for (int k = 0; k < count - 1; k++)
                        b.FacingQuad(prev[k], row[k], row[k + 1], prev[k + 1]);
                }
                prev = row;
            }
            // Bottom cap: seen only as a piece tips into a pocket.
            int bottom = b.Add(Vector3.zero, Vector3.down, new Vector2(0.5f, 0.5f));
            int last = -1;
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                int v = b.Add(d * radius, Vector3.down, CapUv(d, radius));
                if (i > 0) b.Tri(bottom, last, v);
                last = v;
            }
            return b.Build("Disc");
        }

        /// <summary>A flat triangle on the XZ plane pointing along +z: an arrowhead of <paramref name="length"/> and <paramref name="width"/>, its tip at the origin.</summary>
        public static Mesh Arrowhead(float length, float width, float notch = 0.28f)
        {
            var b = new Builder();
            int tip = b.Add(Vector3.zero, Vector3.up, new Vector2(0.5f, 1f));
            int l = b.Add(new Vector3(-width / 2, 0, -length), Vector3.up, new Vector2(0f, 0f));
            int n = b.Add(new Vector3(0, 0, -length * (1 - notch)), Vector3.up, new Vector2(0.5f, notch));
            int r = b.Add(new Vector3(width / 2, 0, -length), Vector3.up, new Vector2(1f, 0f));
            b.Tri(tip, r, n);
            b.Tri(tip, n, l);
            return b.Build("Arrowhead");
        }

        /// <summary>A length of plank in the table top: where its centre is (x, z), its size, and where on the wood scan it was cut.</summary>
        public struct PlankPiece
        {
            public Vector2 Centre;
            public float Width, Length;
            /// <summary>Where on the scan (in tiles) the piece starts; the scan's grain runs along u, laid along the plank (z).</summary>
            public Vector2 Uv0;
            /// <summary>The piece is turned end for end.</summary>
            public bool Flip;
        }

        /// <summary>
        /// Lengths of plank for the table top, in one mesh: each a flat top
        /// with a narrow eased edge down each long side (the lamp catches the
        /// side facing it and the other falls dark, so the joints read as cut,
        /// not drawn). Tops at y = 0; UVs in tiles of the wood scan of
        /// <paramref name="tileMetres"/>.
        /// </summary>
        public static Mesh Planks(IList<PlankPiece> pieces, float edge, float drop, float tileMetres)
        {
            var b = new Builder();
            foreach (var piece in pieces)
            {
                float h = piece.Width / 2, l = piece.Length / 2;
                // Across the plank: (x, y, lean of the normal toward +x in degrees).
                var across = new[]
                {
                    new Vector3(-h, -drop, -55f), new Vector3(-h + edge * 0.45f, -drop * 0.35f, -38f), new Vector3(-h + edge, 0f, -3f),
                    new Vector3(h - edge, 0f, 3f), new Vector3(h - edge * 0.45f, -drop * 0.35f, 38f), new Vector3(h, -drop, 55f),
                };
                float sign = piece.Flip ? -1f : 1f;
                var rows = new int[2][];
                for (int end = 0; end < 2; end++)
                {
                    float z = end == 0 ? -l : l;
                    rows[end] = new int[across.Length];
                    for (int k = 0; k < across.Length; k++)
                    {
                        var a = across[k];
                        float lean = a.z * Mathf.Deg2Rad;
                        var uv = new Vector2(piece.Uv0.x + sign * (z + l) / tileMetres, piece.Uv0.y + (a.x + h) / tileMetres);
                        rows[end][k] = b.Add(new Vector3(piece.Centre.x + a.x, a.y, piece.Centre.y + z), new Vector3(Mathf.Sin(lean), Mathf.Cos(lean), 0f), uv);
                    }
                }
                for (int k = 0; k < across.Length - 1; k++)
                    b.FacingQuad(rows[0][k], rows[1][k], rows[1][k + 1], rows[0][k + 1]);
            }
            return b.Build("Planks");
        }

        /// <summary>A flat quad on the XZ plane, centred, for shadows, rings and the table.</summary>
        public static Mesh FlatQuad(float size, float uvRepeat = 1)
        {
            var b = new Builder();
            float h = size / 2;
            int a = b.Add(new Vector3(-h, 0, -h), Vector3.up, new Vector2(0, 0));
            int d = b.Add(new Vector3(-h, 0, h), Vector3.up, new Vector2(0, uvRepeat));
            int c = b.Add(new Vector3(h, 0, h), Vector3.up, new Vector2(uvRepeat, uvRepeat));
            int e = b.Add(new Vector3(h, 0, -h), Vector3.up, new Vector2(uvRepeat, 0));
            b.Quad(a, d, c, e);
            return b.Build("Quad");
        }

        /// <summary>A flat ring on the XZ plane (power meter, placement halo).</summary>
        public static Mesh Ring(float inner, float outer, int segments = 64, float arc = 1f)
        {
            var b = new Builder();
            int steps = Math.Max(2, (int)(segments * arc));
            for (int i = 0; i <= steps; i++)
            {
                float a = -Mathf.PI / 2 + i * Mathf.PI * 2 * arc / steps;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                int vi = b.Add(d * inner, Vector3.up, new Vector2(i / (float)steps, 0));
                int vo = b.Add(d * outer, Vector3.up, new Vector2(i / (float)steps, 1));
                if (i > 0) b.Quad(vi - 2, vi, vo, vo - 2);
            }
            return b.Build("Ring");
        }
    }
}
