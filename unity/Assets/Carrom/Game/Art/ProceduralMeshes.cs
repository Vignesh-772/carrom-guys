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
            const float wall = 0.0085f, inner = 0.0045f, crown = 0.0042f, outer = 0.0065f;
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
        /// The frame: <paramref name="profile"/> swept round the square, mitred
        /// at the corners. Smooth normals across the profile; UVs in metres
        /// over <paramref name="metresPerUv"/>. Submesh 0 is the inner band,
        /// 1 the four rails, with u along each rail so the grain runs along
        /// every rail; 2 the corner blocks (the frame beyond the ends of the
        /// playing surface), with the grain running diagonally, so each corner
        /// reads as its own piece of wood set between the rails.
        /// </summary>
        public static Mesh Frame(float innerHalf, Vector2[] profile, int bandEnd, float metresPerUv)
        {
            var b = new Builder(3);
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
            const float diag = 0.70710678f;
            Vector2 CornerUv(Vector3 p) => new Vector2((p.x + p.z) * diag / metresPerUv + 0.11f, (p.z - p.x) * diag / metresPerUv + 0.29f);
            for (int side = 0; side < 4; side++)
            {
                Vector2 c0 = corners[side], c1 = corners[(side + 1) % 4];
                var along2 = (c1 - c0).normalized;
                var outward2 = new Vector2(along2.y, -along2.x);
                var along = new Vector3(along2.x, 0, along2.y);
                var outward = new Vector3(outward2.x, 0, outward2.y);
                // Each rail takes a different stretch of the texture, as separate boards would.
                float uOffset = side * 0.37f;
                float vOffset = side * 0.23f;
                var prev = new int[6];
                for (int k = 0; k < count; k++)
                {
                    var p = profile[k];
                    float reach = innerHalf + p.x;
                    var n = outward * normals[k].x + Vector3.up * normals[k].y;
                    var mid = outward * reach + Vector3.up * p.y;
                    // The row across the rail: mitre end, start of the rail proper,
                    // end of the rail proper, mitre end.
                    var a = mid - along * reach;
                    var a1 = mid - along * innerHalf;
                    var b1 = mid + along * innerHalf;
                    var bb = mid + along * reach;
                    float v = arc[k] / metresPerUv + vOffset;
                    Vector2 RailUv(Vector3 q) => new Vector2(Vector3.Dot(q, along) / metresPerUv + uOffset, v);
                    var row = new[]
                    {
                        b.Add(a, n, CornerUv(a)), b.Add(a1, n, CornerUv(a1)),
                        b.Add(a1, n, RailUv(a1)), b.Add(b1, n, RailUv(b1)),
                        b.Add(b1, n, CornerUv(b1)), b.Add(bb, n, CornerUv(bb)),
                    };
                    if (k > 0)
                    {
                        bool band = k <= bandEnd;
                        b.FacingQuad(prev[2], prev[3], row[3], row[2], band ? 0 : 1);
                        b.FacingQuad(prev[0], prev[1], row[1], row[0], band ? 0 : 2);
                        b.FacingQuad(prev[4], prev[5], row[5], row[4], band ? 0 : 2);
                    }
                    prev = row;
                }
            }
            return b.Build("BoardFrame");
        }

        /// <summary>The profile runs from the cushion foot up, over and down the outside, so this faces out of the wood.</summary>
        static Vector2 SegmentNormal(Vector2 a, Vector2 b)
        {
            var t = (b - a).normalized;
            return new Vector2(-t.y, t.x);
        }

        /// <summary>
        /// The polished lip of a pocket: a quarter-round from the surface at
        /// <paramref name="holeRadius"/> + <paramref name="width"/> down into
        /// the hole at <paramref name="holeRadius"/>.
        /// </summary>
        public static Mesh PocketRim(float holeRadius, float width, int segments = 64, int steps = 7)
        {
            var b = new Builder();
            var prev = new int[steps + 1];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var row = new int[steps + 1];
                for (int s = 0; s <= steps; s++)
                {
                    float th = Mathf.PI / 2 + (Mathf.PI / 2) * s / steps;
                    float r = holeRadius + width + width * Mathf.Cos(th);
                    float y = -width + width * Mathf.Sin(th);
                    var n = d * Mathf.Cos(th) + Vector3.up * Mathf.Sin(th);
                    row[s] = b.Add(d * r + Vector3.up * y, n.normalized, new Vector2(i / (float)segments, s / (float)steps));
                }
                if (i > 0)
                    for (int s = 0; s < steps; s++)
                        b.FacingQuad(prev[s], row[s], row[s + 1], prev[s + 1]);
                prev = row;
            }
            return b.Build("PocketRim");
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

        /// <summary>A disc with chamfered edges: top cap, bevel, wall, bottom cap. y from 0 to height.</summary>
        public static Mesh Disc(float radius, float height, float bevel, int segments = 48)
        {
            var b = new Builder();
            float rTop = radius - bevel;
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2 / segments, a1 = (i + 1) * Mathf.PI * 2 / segments;
                Vector3 D(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var d0 = D(a0);
                var d1 = D(a1);
                Vector2 CapUv(Vector3 d, float r) => new Vector2(0.5f + d.x * r / radius * 0.5f, 0.5f + d.z * r / radius * 0.5f);

                // Top cap.
                int c = b.Add(new Vector3(0, height, 0), Vector3.up, new Vector2(0.5f, 0.5f));
                int t0 = b.Add(d0 * rTop + Vector3.up * height, Vector3.up, CapUv(d0, rTop));
                int t1 = b.Add(d1 * rTop + Vector3.up * height, Vector3.up, CapUv(d1, rTop));
                b.Tri(c, t1, t0);

                // Bevel, rounded: two steps so its highlight is a band, not a line.
                var mid0 = (d0 * (rTop + bevel * 0.7f) + Vector3.up * (height - bevel * 0.3f));
                var mid1 = (d1 * (rTop + bevel * 0.7f) + Vector3.up * (height - bevel * 0.3f));
                var nm0 = (d0 + Vector3.up * 1.6f).normalized;
                var nm1 = (d1 + Vector3.up * 1.6f).normalized;
                var nb0 = (d0 + Vector3.up * 0.35f).normalized;
                var nb1 = (d1 + Vector3.up * 0.35f).normalized;
                int b0 = b.Add(d0 * rTop + Vector3.up * height, Vector3.up, CapUv(d0, rTop));
                int b1 = b.Add(d1 * rTop + Vector3.up * height, Vector3.up, CapUv(d1, rTop));
                int m1 = b.Add(mid1, nm1, CapUv(d1, rTop + bevel * 0.7f));
                int m0 = b.Add(mid0, nm0, CapUv(d0, rTop + bevel * 0.7f));
                b.Quad(b0, b1, m1, m0);
                int e1 = b.Add(d1 * radius + Vector3.up * (height - bevel), nb1, CapUv(d1, radius));
                int e0 = b.Add(d0 * radius + Vector3.up * (height - bevel), nb0, CapUv(d0, radius));
                int m1b = b.Add(mid1, nm1, CapUv(d1, rTop + bevel * 0.7f));
                int m0b = b.Add(mid0, nm0, CapUv(d0, rTop + bevel * 0.7f));
                b.Quad(m0b, m1b, e1, e0);

                // Wall.
                int w0 = b.Add(d0 * radius + Vector3.up * (height - bevel), d0, new Vector2(i / (float)segments, 1));
                int w1 = b.Add(d1 * radius + Vector3.up * (height - bevel), d1, new Vector2((i + 1) / (float)segments, 1));
                int w2 = b.Add(d1 * radius, d1, new Vector2((i + 1) / (float)segments, 0));
                int w3 = b.Add(d0 * radius, d0, new Vector2(i / (float)segments, 0));
                b.Quad(w0, w1, w2, w3);

                // Bottom cap.
                int bc = b.Add(Vector3.zero, Vector3.down, new Vector2(0.5f, 0.5f));
                int u0 = b.Add(d0 * radius, Vector3.down, CapUv(d0, radius));
                int u1 = b.Add(d1 * radius, Vector3.down, CapUv(d1, radius));
                b.Tri(bc, u0, u1);
            }
            return b.Build("Disc");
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
