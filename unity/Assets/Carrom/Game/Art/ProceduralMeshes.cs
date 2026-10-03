// Board, frame, coins, pockets and the aim gauge, built from the physics
// dimensions so the hole you see is the hole a coin falls through. World units are metres,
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

            /// <summary>A triangle wound so it faces up the vertex normals.</summary>
            public void FacingTri(int a, int b, int c, int sub = 0)
            {
                var face = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
                if (Vector3.Dot(face, N[a]) >= 0) Tri(a, b, c, sub);
                else Tri(a, c, b, sub);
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
        /// The four rails, each a straight run of the frame between its corner
        /// caps (whose ends it stops under), in one mesh: an inner face at the
        /// cushion, a flat top at <see cref="FrameShape.RailHeight"/> and an
        /// outer face. The look is painted (ProceduralTextures.Rail), so UV v
        /// runs across the rail (0 at the cushion, 1 outside) inside the band
        /// of the texture for the screen side the rail is on,
        /// <paramref name="bandOfSide"/>[side] for world sides bottom (−z),
        /// right (+x), top (+z), left (−x); u runs along it in tiles of
        /// <paramref name="tile"/> metres, centred.
        /// </summary>
        public static Mesh Rails(int[] bandOfSide, float tile)
        {
            var b = new Builder();
            float half = FrameShape.SurfaceHalf, width = FrameShape.RailWidth, top = FrameShape.RailHeight;
            float reach = FrameShape.OuterHalf - FrameShape.RailEnd;
            // (outward from the cushion, height, across in the texture)
            var profile = new[]
            {
                new Vector3(0f, -0.002f, 0f), new Vector3(0f, top, 0f), new Vector3(width, top, 1f), new Vector3(width, -0.03f, 1f),
            };
            var outwards = new[] { new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0) };
            for (int side = 0; side < 4; side++)
            {
                var outward = outwards[side];
                var along = new Vector3(outward.z, 0, -outward.x);
                // Inside the band, a hair in from its edges: mip levels still blend outline into outline.
                float v0 = (bandOfSide[side] + 0.004f) / 4f, v1 = (bandOfSide[side] + 0.996f) / 4f;
                int prevA = -1, prevB = -1;
                for (int k = 0; k < profile.Length; k++)
                {
                    var q = profile[k];
                    var mid = outward * (half + q.x) + Vector3.up * q.y;
                    float v = Mathf.Lerp(v0, v1, q.z);
                    var n = k == 0 ? -outward : k == profile.Length - 1 ? outward : Vector3.up;
                    int ia = b.Add(mid - along * reach, n, new Vector2(-reach / tile + 0.5f, v));
                    int ib = b.Add(mid + along * reach, n, new Vector2(reach / tile + 0.5f, v));
                    if (k > 0) b.FacingQuad(prevA, prevB, ib, ia);
                    prevA = ia;
                    prevB = ib;
                }
            }
            return b.Build("Rails");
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

        /// <summary>
        /// A gauge's fill: an arc of the ring between <paramref name="inner"/>
        /// and <paramref name="outer"/>, centred on +x and reaching
        /// <paramref name="sweep"/> (0–1 of a half turn) round each way, with
        /// round ends. UV u runs from 0 at the middle to <paramref name="sweep"/>
        /// at both tips (the gradient's position), v across.
        /// </summary>
        public static Mesh GaugeArc(float inner, float outer, float sweep, int segments = 48)
        {
            var b = new Builder();
            sweep = Mathf.Clamp01(sweep);
            float reach = sweep * Mathf.PI;
            float mid = (inner + outer) / 2f, cap = (outer - inner) / 2f;
            int steps = Math.Max(2, (int)(segments * sweep));
            int prevIn = -1, prevOut = -1;
            for (int i = 0; i <= steps; i++)
            {
                float a = -reach + 2f * reach * i / steps;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                float u = Mathf.Abs(a) / Mathf.PI;
                int vi = b.Add(d * inner, Vector3.up, new Vector2(u, 0));
                int vo = b.Add(d * outer, Vector3.up, new Vector2(u, 1));
                if (i > 0) b.FacingQuad(prevIn, vi, vo, prevOut);
                prevIn = vi;
                prevOut = vo;
            }
            // Round ends: half discs past each tip.
            foreach (float end in new[] { -reach, reach })
            {
                var d = new Vector3(Mathf.Cos(end), 0, Mathf.Sin(end));
                var tangent = new Vector3(-d.z, 0, d.x) * Mathf.Sign(end);
                var centre = d * mid;
                int c = b.Add(centre, Vector3.up, new Vector2(sweep, 0.5f));
                const int fan = 10;
                int prev = -1;
                for (int j = 0; j <= fan; j++)
                {
                    float t = Mathf.PI * j / fan;
                    var p = centre + (-d * Mathf.Cos(t) + tangent * Mathf.Sin(t)) * cap;
                    int v = b.Add(p, Vector3.up, new Vector2(sweep, 0.5f));
                    if (j > 0) b.FacingTri(c, prev, v);
                    prev = v;
                }
            }
            return b.Build("GaugeArc");
        }
    }
}
