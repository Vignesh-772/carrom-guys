// The frame round the playing surface, in metres: a thin lacquered rail
// with gold L-caps on the corners, as the leading carrom games draw it. It
// is decoration only: the surface, cushions, pockets and pieces are Params
// and never move for it. Shared by the meshes (BoardView), the painters
// (ProceduralTextures, Arena) and the camera framing.
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class FrameShape
    {
        /// <summary>The surface is 740 mm square (Params.BoardHalf × 2).</summary>
        public const float SurfaceHalf = 0.37f;

        /// <summary>
        /// The rail, from the cushion to the outside: 2.5% of the board's outer
        /// width (the leaders draw about 2%; ICF boards are about 9%, which
        /// shrank everything on a phone).
        /// </summary>
        public const float RailWidth = 0.0195f;

        /// <summary>Half the board's outer width, rail included.</summary>
        public const float OuterHalf = SurfaceHalf + RailWidth;

        /// <summary>The rail's top, above the surface.</summary>
        public const float RailHeight = 0.008f;

        /// <summary>How far each corner cap runs along each side from the outer corner: about 10% of the outer width.</summary>
        public const float CapLength = 0.078f;

        /// <summary>The caps' outer corner radius: it rounds the board's silhouette.</summary>
        public const float CapCornerRadius = 0.013f;

        /// <summary>The radius of the corners at the caps' ends.</summary>
        public const float CapEndRadius = 0.0045f;

        /// <summary>The caps sit on the rail.</summary>
        public const float CapHeight = 0.0095f;

        /// <summary>The highest thing on the frame: what the camera frames.</summary>
        public const float Top = CapHeight;

        /// <summary>Each rail stops this far from the outer corner, out of sight under its caps.</summary>
        public const float RailEnd = 0.04f;

        /// <summary>The dark line along both edges of the rail: about 2 px on a 1080-wide phone.</summary>
        public const float Outline = 0.0015f;

        /// <summary>The fine bright line just inside the inner outline: about 1 px.</summary>
        public const float BeadWidth = 0.0009f;

        /// <summary>
        /// The pocket rim's cross-section: (inward from its outer edge, height), in fractions
        /// of its width. Its mesh is built from it and its bead painted from it, so the paint's
        /// light falls where the mesh's slopes are.
        /// </summary>
        public static readonly Vector2[] RimShape =
        {
            new Vector2(0f, 0f), new Vector2(0.09f, 0.045f), new Vector2(0.2f, 0.113f), new Vector2(0.345f, 0.145f),
            new Vector2(0.49f, 0.113f), new Vector2(0.6f, 0.036f), new Vector2(0.71f, -0.09f), new Vector2(0.82f, -0.29f),
            new Vector2(0.91f, -0.545f), new Vector2(0.965f, -0.78f), new Vector2(1f, -1f),
        };

        /// <summary>The normals at each point of <see cref="RimShape"/>: (inward, up), unit length.</summary>
        public static Vector2[] RimNormals()
        {
            var shape = RimShape;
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
            return normals;
        }

        /// <summary>
        /// The rim's normal (inward, up) at <paramref name="v"/> across it, 0 at its outer edge
        /// and 1 at the hole, as its mesh's v runs (one even step per profile point), from
        /// <see cref="RimNormals"/>. Pure arithmetic, safe on the painter thread.
        /// </summary>
        public static Vector2 RimNormal(float v, Vector2[] normals)
        {
            float k = Mathf.Clamp01(v) * (normals.Length - 1);
            int i = Mathf.Min((int)k, normals.Length - 2);
            return Vector2.Lerp(normals[i], normals[i + 1], k - i).normalized;
        }

        static Vector2 Perp(Vector2 t)
        {
            t.Normalize();
            return new Vector2(-t.y, t.x);
        }
    }
}
