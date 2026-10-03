// The frame round the playing surface, in metres: a thin lacquered rail
// with gold L-caps on the corners, as the leading carrom games draw it. It
// is decoration only: the surface, cushions, pockets and pieces are Params
// and never move for it. Shared by the meshes (BoardView), the painters
// (ProceduralTextures, Arena) and the camera framing.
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
    }
}
