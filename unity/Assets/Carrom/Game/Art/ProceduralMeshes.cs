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
            public readonly List<int> T = new List<int>();

            public int Add(Vector3 v, Vector3 n, Vector2 uv)
            {
                V.Add(v);
                N.Add(n);
                Uv.Add(uv);
                return V.Count - 1;
            }

            public void Tri(int a, int b, int c)
            {
                T.Add(a);
                T.Add(b);
                T.Add(c);
            }

            public void Quad(int a, int b, int c, int d)
            {
                Tri(a, b, c);
                Tri(a, c, d);
            }

            public Mesh Build(string name, bool recalcNormals = false)
            {
                var m = new Mesh { name = name };
                if (V.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetUVs(0, Uv);
                m.SetTriangles(T, 0);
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
        public static Mesh Surface(float half, float pocketInset, float pocketRadius, int segments = 48)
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
                // Tile spans from the corner inward by c on both axes; hole centre at its middle.
                float cx = sx * (half - pocketInset), cz = sz * (half - pocketInset);
                float minX = Math.Min(sx * half, sx * (half - c)), maxX = Math.Max(sx * half, sx * (half - c));
                float minZ = Math.Min(sz * half, sz * (half - c)), maxZ = Math.Max(sz * half, sz * (half - c));
                int first = -1, prevIn = -1, prevOut = -1;
                for (int i = 0; i <= segments; i++)
                {
                    float a = i * Mathf.PI * 2 / segments;
                    float dx = Mathf.Cos(a), dz = Mathf.Sin(a);
                    // Ray from the hole centre to the tile's boundary square.
                    float tx = dx > 0 ? (maxX - cx) / dx : dx < 0 ? (minX - cx) / dx : float.MaxValue;
                    float tz = dz > 0 ? (maxZ - cz) / dz : dz < 0 ? (minZ - cz) / dz : float.MaxValue;
                    float t = Math.Min(tx, tz);
                    var inner = new Vector3(cx + dx * pocketRadius, 0, cz + dz * pocketRadius);
                    var outer = new Vector3(cx + dx * t, 0, cz + dz * t);
                    int vi = b.Add(inner, Vector3.up, Uv(inner.x, inner.z));
                    int vo = b.Add(outer, Vector3.up, Uv(outer.x, outer.z));
                    if (i == 0) first = vi;
                    else b.Quad(prevIn, vi, vo, prevOut);
                    prevIn = vi;
                    prevOut = vo;
                }
            }
            return b.Build("BoardSurface");
        }

        /// <summary>
        /// The frame: a cross-section profile swept around the square, mitred at
        /// the corners. Profile points are (outward from the inner edge, height).
        /// </summary>
        public static Mesh Frame(float innerHalf, Vector2[] profile)
        {
            var b = new Builder();
            // Four sides; each side sweeps the profile along an edge from one mitred corner to the next.
            var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            for (int side = 0; side < 4; side++)
            {
                Vector2 c0 = corners[side], c1 = corners[(side + 1) % 4];
                float length = 2 * innerHalf;
                for (int k = 0; k < profile.Length - 1; k++)
                {
                    Vector2 p0 = profile[k], p1 = profile[k + 1];
                    Vector3 Corner(Vector2 corner, Vector2 p) =>
                        new Vector3(corner.x * (innerHalf + p.x), p.y, corner.y * (innerHalf + p.x));
                    var a = Corner(c0, p0);
                    var bb = Corner(c1, p0);
                    var c = Corner(c1, p1);
                    var d = Corner(c0, p1);
                    // The wood texture's grain runs along v, so v follows the rail's
                    // length (grain along the rail, as on a real frame) and u crosses
                    // the profile, using a narrow slice of the texture.
                    float across0 = 0.3f * k / (profile.Length - 1), across1 = 0.3f * (k + 1) / (profile.Length - 1);
                    float along = length / 0.5f;
                    // Clockwise seen from the side the profile faces (checked for the
                    // inner cushion face and the top): Unity culls the other side.
                    int ia = b.Add(a, Vector3.up, new Vector2(across0, 0));
                    int ib = b.Add(bb, Vector3.up, new Vector2(across0, along));
                    int ic = b.Add(c, Vector3.up, new Vector2(across1, along));
                    int id = b.Add(d, Vector3.up, new Vector2(across1, 0));
                    b.Quad(ia, ib, ic, id);
                }
            }
            return b.Build("BoardFrame", recalcNormals: true);
        }

        /// <summary>A disc with chamfered edges: top cap, bevel, wall, bottom cap. y from 0 to height.</summary>
        public static Mesh Disc(float radius, float height, float bevel, int segments = 40)
        {
            var b = new Builder();
            float rTop = radius - bevel;
            // Rings from top centre outward and down.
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

                // Bevel.
                var n0 = (d0 + Vector3.up).normalized;
                var n1 = (d1 + Vector3.up).normalized;
                int b0 = b.Add(d0 * rTop + Vector3.up * height, n0, CapUv(d0, rTop));
                int b1 = b.Add(d1 * rTop + Vector3.up * height, n1, CapUv(d1, rTop));
                int b2 = b.Add(d1 * radius + Vector3.up * (height - bevel), n1, CapUv(d1, radius));
                int b3 = b.Add(d0 * radius + Vector3.up * (height - bevel), n0, CapUv(d0, radius));
                b.Quad(b0, b1, b2, b3);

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

        /// <summary>The inside of a pocket: an open cylinder facing inward, and a floor.</summary>
        public static Mesh PocketWell(float radius, float depth, int segments = 40)
        {
            var b = new Builder();
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2 / segments, a1 = (i + 1) * Mathf.PI * 2 / segments;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0));
                var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                int w0 = b.Add(d0 * radius, -d0, new Vector2(i / (float)segments, 1));
                int w1 = b.Add(d1 * radius, -d1, new Vector2((i + 1) / (float)segments, 1));
                int w2 = b.Add(d1 * radius + Vector3.down * depth, -d1, new Vector2((i + 1) / (float)segments, 0));
                int w3 = b.Add(d0 * radius + Vector3.down * depth, -d0, new Vector2(i / (float)segments, 0));
                b.Quad(w0, w3, w2, w1);
                int c = b.Add(Vector3.down * depth, Vector3.up, new Vector2(0.5f, 0.5f));
                int f0 = b.Add(d0 * radius + Vector3.down * depth, Vector3.up, new Vector2(0.5f + d0.x * 0.5f, 0.5f + d0.z * 0.5f));
                int f1 = b.Add(d1 * radius + Vector3.down * depth, Vector3.up, new Vector2(0.5f + d1.x * 0.5f, 0.5f + d1.z * 0.5f));
                b.Tri(c, f1, f0);
            }
            return b.Build("PocketWell");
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
