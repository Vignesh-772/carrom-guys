// Board themes as data: what the playing surface is tinted, which photo wood
// the frame is and its colour, the colour of the printed markings, the
// pocket rims and the inner band, and which coin set comes with it. Chapter
// boards (board.chennai, …) and earned or bought boards (board.teak, …) are
// all themes; an unknown id is the classic board.
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Art
{
    /// <summary>The three photo woods shipped (Poly Haven, CC0).</summary>
    public enum FrameWood
    {
        /// <summary>dark_wood: mahogany / dark cherry.</summary>
        Dark,
        /// <summary>white_maple_veneer stained: teak, honey and light frames.</summary>
        Maple,
        /// <summary>wood_table_worn: a rustic, open-grained frame.</summary>
        Worn,
    }

    /// <summary>The design printed in the centre circle, round the queen's spot.</summary>
    public enum Motif
    {
        /// <summary>The eight-point star of the classic Indian board.</summary>
        Rosette,
        /// <summary>A star of two squares with a dot at each point, after a kolam.</summary>
        Kolam,
        /// <summary>The 24-spoke wheel.</summary>
        Chakra,
        /// <summary>A sun of long and short rays.</summary>
        Sun,
        /// <summary>Two rings of pointed petals.</summary>
        Lotus,
        /// <summary>Scallops, dots and petals in rings.</summary>
        Mandala,
    }

    public sealed class BoardTheme
    {
        public string Id;
        public string Name;
        /// <summary>Multiplies the maple veneer: #FADEAA is the classic yellow Indian board.</summary>
        public Color32 SurfaceTint;
        /// <summary>How strongly the veneer's figure shows (1: as on the classic board). Dark stains need more.</summary>
        public float SurfaceGrain = 1f;
        public FrameWood FrameWood;
        /// <summary>
        /// The frame wood's average colour after staining. The stain is worked
        /// out from the scan's own average, so the photographed grain stays and
        /// only its colour moves: the dark_wood scan alone is a saturated
        /// mahogany that read as oxblood under the table light.
        /// </summary>
        public Color32 FrameColour;
        /// <summary>Printed lines.</summary>
        public Color32 Ink;
        /// <summary>The filled circles at the baseline ends and the centre design.</summary>
        public Color32 Accent;
        /// <summary>The centre design's second colour.</summary>
        public Color32 Accent2 = new Color32(0xD9, 0xA4, 0x41, 255);
        public Motif Motif = Motif.Rosette;
        /// <summary>The turned ring round each pocket.</summary>
        public Color32 Rim;
        /// <summary>The rings are brass (metallic), not lacquer.</summary>
        public bool BrassRim;
        /// <summary>The thin band where the frame meets the playing surface: dark lacquer matched to the frame, or a brass bead.</summary>
        public Color32 Band;
        public bool BrassBand;
        /// <summary>A brass boss set into each corner mitre (premium boards).</summary>
        public bool CornerInlay;
        public string CoinSet = Skins.DefaultCoins;
        /// <summary>The markings are inlaid metal, not ink: bevelled, lit from the key light's side, with a dark seam round them.</summary>
        public bool InlayMarkings;
        /// <summary>Lacquer smoothness of the playing surface.</summary>
        public float Gloss = 0.75f;
    }

    public static class BoardThemes
    {
        public const string Default = "board.classic";

        /// <summary>Polished brass for rims, beads and inlays.</summary>
        public static readonly Color32 Brass = new Color32(0xD8, 0xB0, 0x5C, 255);

        static Color32 Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        // Each theme differs in what the eye reads first, at thumbnail size: the
        // surface's colour, the markings' colour and the coins. Accent colours stay
        // in the markings and the centre design; bands and rims are lacquer or brass.
        static readonly BoardTheme[] List =
        {
            new BoardTheme { Id = "board.classic", Name = "Classic", SurfaceTint = Hex(0xFADEAA), FrameWood = FrameWood.Dark, FrameColour = Hex(0x7A3E26),
                Ink = Hex(0x1E140C), Accent = Hex(0xB8141E), Rim = Hex(0x2A1A12), Band = Hex(0x1C0F09) },
            // A deeper yellow board with maroon markings, a kolam and temple coins.
            new BoardTheme { Id = "board.chennai", Name = "Chennai Classic", SurfaceTint = Hex(0xF5C978), FrameWood = FrameWood.Dark, FrameColour = Hex(0x6E2E1E),
                Ink = Hex(0x5A0E12), Accent = Hex(0xA8101A), Accent2 = Hex(0xD9A441), Motif = Motif.Kolam, Rim = Hex(0x3A1210), Band = Hex(0x220C08),
                CoinSet = "coins.temple" },
            new BoardTheme { Id = "board.tamilnadu", Name = "Tamil Nadu Teak", SurfaceTint = Hex(0xE2AE6E), SurfaceGrain = 1.3f, FrameWood = FrameWood.Maple, FrameColour = Hex(0xA8703E),
                Ink = Hex(0x2B160A), Accent = Hex(0xB0341A), Accent2 = Hex(0x2E6B3A), Motif = Motif.Kolam, Rim = Hex(0x24140A), Band = Hex(0x2A1408), CoinSet = "coins.sandalwood" },
            // Cream, navy and saffron: the national board.
            new BoardTheme { Id = "board.india", Name = "National", SurfaceTint = Hex(0xFFF1D4), SurfaceGrain = 0.85f, FrameWood = FrameWood.Dark, FrameColour = Hex(0x4A3A34),
                Ink = Hex(0x1C2A6E), Accent = Hex(0xE07020), Accent2 = Hex(0x1C2F86), Motif = Motif.Chakra, Rim = Hex(0x141C3C), Band = Hex(0x120E10), Gloss = 0.78f,
                CoinSet = "coins.national" },
            new BoardTheme { Id = "board.mumbai", Name = "Mumbai", SurfaceTint = Hex(0xF2DCB0), FrameWood = FrameWood.Dark, FrameColour = Hex(0x5A4034),
                Ink = Hex(0x14203A), Accent = Hex(0x1F5FA8), Accent2 = Hex(0xE0A030), Motif = Motif.Sun, Rim = Hex(0x101828), Band = Hex(0x140C0A) },
            new BoardTheme { Id = "board.kolkata", Name = "Kolkata", SurfaceTint = Hex(0xF2D2A2), FrameWood = FrameWood.Dark, FrameColour = Hex(0x74382A),
                Ink = Hex(0x2A0E0A), Accent = Hex(0x9E1B1B), Accent2 = Hex(0xE8C27A), Motif = Motif.Mandala, Rim = Hex(0x220C08), Band = Hex(0x1E0A06) },
            // Sun-bleached: a pale board and frame, teal and coral, shell-white and sea-dark coins.
            // The frame is honey teak, well darker than the bleached board, with a dark band between.
            new BoardTheme { Id = "board.goa", Name = "Goa", SurfaceTint = Hex(0xFFF6E6), SurfaceGrain = 0.9f, FrameWood = FrameWood.Maple, FrameColour = Hex(0x8A552C),
                Ink = Hex(0x0E4A50), Accent = Hex(0x14898A), Accent2 = Hex(0xF07A42), Motif = Motif.Sun, Rim = Hex(0x0F2E30), Band = Hex(0x1E120A),
                CoinSet = "coins.coastal" },
            new BoardTheme { Id = "board.jaipur", Name = "Jaipur", SurfaceTint = Hex(0xF8D6BC), FrameWood = FrameWood.Dark, FrameColour = Hex(0x7C3A3A),
                Ink = Hex(0x3A1020), Accent = Hex(0xC2185B), Accent2 = Hex(0xF4A6C0), Motif = Motif.Lotus, Rim = Hex(0x2A0C18), Band = Hex(0x200A0C) },
            new BoardTheme { Id = "board.kerala", Name = "Kerala", SurfaceTint = Hex(0xF0D492), FrameWood = FrameWood.Dark, FrameColour = Hex(0x684A2C),
                Ink = Hex(0x1A2A10), Accent = Hex(0x1E7A3A), Accent2 = Hex(0xE2B54A), Motif = Motif.Lotus, Rim = Hex(0x12200C), Band = Hex(0x160E08), CoinSet = "coins.sandalwood" },
            new BoardTheme { Id = "board.teak", Name = "Teak", SurfaceTint = Hex(0xE6B47A), SurfaceGrain = 1.25f, FrameWood = FrameWood.Maple, FrameColour = Hex(0x9C6234),
                Ink = Hex(0x2A160A), Accent = Hex(0xA8281A), Rim = Hex(0x20120A), Band = Hex(0x1E0E06) },
            new BoardTheme { Id = "board.rosewood", Name = "Rosewood", SurfaceTint = Hex(0xF2C99A), FrameWood = FrameWood.Dark, FrameColour = Hex(0x6E2A22),
                Ink = Hex(0x24100A), Accent = Hex(0x8E1020), Rim = Hex(0x1E0A08), Band = Hex(0x1A0806) },
            // Ebony Gold: an ebony-dark streaked surface, inlaid gold markings, a black
            // lacquer frame with a brass bead, brass pocket rings and corner bosses, gilded coins.
            new BoardTheme { Id = "board.ebony", Name = "Ebony Gold", SurfaceTint = Hex(0x40343A), SurfaceGrain = 2.6f, FrameWood = FrameWood.Dark, FrameColour = Hex(0x2C1E19),
                Ink = Hex(0xE8C266), Accent = Hex(0xD2A038), Accent2 = Hex(0xF6E2A6), Rim = Brass, BrassRim = true, Band = Brass, BrassBand = true, CornerInlay = true,
                InlayMarkings = true, CoinSet = "coins.gilded", Gloss = 0.82f },
            new BoardTheme { Id = "board.royal", Name = "Royal", SurfaceTint = Hex(0xF4D8A8), FrameWood = FrameWood.Dark, FrameColour = Hex(0x5A3444),
                Ink = Hex(0x3A2408), Accent = Hex(0x6B1A7A), Accent2 = Hex(0xC9A040), Motif = Motif.Mandala, Rim = Brass, BrassRim = true, Band = Brass, BrassBand = true,
                CornerInlay = true, CoinSet = "coins.marble", Gloss = 0.8f },
            // The server catalog's shop board.
            new BoardTheme { Id = "board.midnight", Name = "Midnight", SurfaceTint = Hex(0xDCD2BE), FrameWood = FrameWood.Dark, FrameColour = Hex(0x3A3E4A),
                Ink = Hex(0x0C1430), Accent = Hex(0x2850A8), Rim = Hex(0x080C18), Band = Hex(0x0A0C14), Gloss = 0.78f },
        };

        static Dictionary<string, BoardTheme> _index;

        public static IReadOnlyList<BoardTheme> All => List;

        public static bool Has(string id) => id != null && Index().ContainsKey(id);

        /// <summary>The theme for <paramref name="id"/>, or the classic board for an id this build does not know.</summary>
        public static BoardTheme Get(string id) =>
            id != null && Index().TryGetValue(id, out var t) ? t : Index()[Default];

        static Dictionary<string, BoardTheme> Index()
        {
            if (_index != null) return _index;
            var d = new Dictionary<string, BoardTheme>();
            foreach (var t in List) d[t.Id] = t;
            return _index = d;
        }
    }
}
