// Board themes as data: what the playing surface is tinted, the colour of
// the printed markings and the pocket rims, the rail's lacquer and the
// corner caps' metal, the arena the board sits in (a lamp's glow and the
// board's drop shadow), and which coin set comes with it. Chapter boards
// (board.chennai, …) and earned or bought boards (board.teak, …) are all
// themes; an unknown id is the classic board.
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Art
{
    /// <summary>
    /// Polished metal for the corner caps, as three display colours: the
    /// ridge of the bevel (lit), its shoulders, and the thin dark edge that
    /// cuts it out of the rail. Painted, not lit, so it reads as metal on
    /// every phone.
    /// </summary>
    public sealed class Metal
    {
        /// <summary>
        /// Lit, shoulders, edge, and the glint where it mirrors the light. A
        /// warm metal keeps red ahead of green in every one of them: a light
        /// stop as green as it is red (#FEE82E) read as lime on screen.
        /// </summary>
        public Color32 Light, Mid, Edge, Shine;

        public static readonly Metal Gold = new Metal { Light = Hex(0xFFD75A), Mid = Hex(0xF0B31B), Edge = Hex(0xA45C01), Shine = Hex(0xFFF1C2) };
        public static readonly Metal Saffron = new Metal { Light = Hex(0xFFC24A), Mid = Hex(0xF57F00), Edge = Hex(0x8A3A00), Shine = Hex(0xFFE7BC) };
        public static readonly Metal Silver = new Metal { Light = Hex(0xF4F7FB), Mid = Hex(0xAAB3C3), Edge = Hex(0x48505F), Shine = Hex(0xFFFFFF) };
        public static readonly Metal RoseGold = new Metal { Light = Hex(0xFFD6BC), Mid = Hex(0xDA8C6C), Edge = Hex(0x7A3A22), Shine = Hex(0xFFEEE2) };
        public static readonly Metal Copper = new Metal { Light = Hex(0xFFB47A), Mid = Hex(0xC8662E), Edge = Hex(0x5E2A0A), Shine = Hex(0xFFE2C8) };

        static Color32 Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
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
        /// <summary>
        /// Brightens the stained veneer past what a tint alone can (the scan
        /// is already pale): a light maple that is not also saturated needs it.
        /// </summary>
        public float SurfaceLift = 1f;
        /// <summary>
        /// The rail's lacquer as it shows on screen (its median: the painted
        /// shading runs lighter on the lit slope and darker at the edges).
        /// Thin and themed, as the leading games draw it, never a mahogany
        /// that reads orange.
        /// </summary>
        public Color32 Rail;
        /// <summary>The fine bright line along the rail's inner edge (the cushion's lip catching the light).</summary>
        public Color32 Bead;
        /// <summary>The corner caps.</summary>
        public Metal Cap = Metal.Gold;
        /// <summary>The arena: a lamp's glow behind the top of the board (display colour)…</summary>
        public Color32 Glow;
        /// <summary>…falling to this at the screen's edges.</summary>
        public Color32 Edge;
        /// <summary>The board's drop shadow on the arena.</summary>
        public Color32 Shadow;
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

        // Each theme is its own arena: the lamp's glow behind the board, the rail's
        // lacquer and the caps' metal change together, so a theme reads at a glance
        // even before the board's own colours do. Glow pairs (glow, then edge) follow
        // the leading games' arenas: warm red, teal, blue, purple; the rest fill
        // the colour wheel so no two chapters share a hue.
        static readonly BoardTheme[] List =
        {
            // A pale, honey maple (not mustard), walnut rail, gold caps, in the warm red hall.
            // The baseline spots are a deep brick, so the queen is the only pure red on the board.
            new BoardTheme { Id = "board.classic", Name = "Classic", SurfaceTint = Hex(0xFFE2CC), SurfaceLift = 1.07f,
                Rail = Hex(0x4A2A1A), Bead = Hex(0xC08A5C), Glow = Hex(0xA73A2D), Edge = Hex(0x43120D), Shadow = Hex(0x210C09),
                Ink = Hex(0x1E140C), Accent = Hex(0xB0261E), Rim = Hex(0x2A1A12) },
            // A deeper (but not mustard) board with maroon markings, a kolam and temple coins, in an emerald hall.
            new BoardTheme { Id = "board.chennai", Name = "Chennai Classic", SurfaceTint = Hex(0xF8D6C4), SurfaceLift = 1.04f,
                Rail = Hex(0x5A1E16), Bead = Hex(0xD08A64), Glow = Hex(0x1E8C66), Edge = Hex(0x072E22), Shadow = Hex(0x031A13),
                Ink = Hex(0x5A0E12), Accent = Hex(0xA8101A), Accent2 = Hex(0xD9A441), Motif = Motif.Kolam, Rim = Hex(0x3A1210),
                CoinSet = "coins.temple" },
            new BoardTheme { Id = "board.tamilnadu", Name = "Tamil Nadu Teak", SurfaceTint = Hex(0xE2AE6E), SurfaceGrain = 1.3f,
                Rail = Hex(0x6A3E1C), Bead = Hex(0xE0A868), Cap = Metal.Copper, Glow = Hex(0xB87A1E), Edge = Hex(0x452506), Shadow = Hex(0x231203),
                Ink = Hex(0x2B160A), Accent = Hex(0xB0341A), Accent2 = Hex(0x2E6B3A), Motif = Motif.Kolam, Rim = Hex(0x24140A), CoinSet = "coins.sandalwood" },
            // Cream, navy and saffron: the national board, navy lacquer and saffron caps in a blue hall.
            new BoardTheme { Id = "board.india", Name = "National", SurfaceTint = Hex(0xFFF1D4), SurfaceGrain = 0.85f,
                Rail = Hex(0x22305E), Bead = Hex(0x9AA8D8), Cap = Metal.Saffron, Glow = Hex(0x2556A7), Edge = Hex(0x0F1E48), Shadow = Hex(0x060C22),
                Ink = Hex(0x1C2A6E), Accent = Hex(0xE07020), Accent2 = Hex(0x1C2F86), Motif = Motif.Chakra, Rim = Hex(0x141C3C), Gloss = 0.78f,
                CoinSet = "coins.national" },
            new BoardTheme { Id = "board.mumbai", Name = "Mumbai", SurfaceTint = Hex(0xF2DCB0),
                Rail = Hex(0x2C4A55), Bead = Hex(0x9CC4CE), Cap = Metal.Silver, Glow = Hex(0x1F6F8B), Edge = Hex(0x0B2A3A), Shadow = Hex(0x04141C),
                Ink = Hex(0x14203A), Accent = Hex(0x1F5FA8), Accent2 = Hex(0xE0A030), Motif = Motif.Sun, Rim = Hex(0x101828) },
            new BoardTheme { Id = "board.kolkata", Name = "Kolkata", SurfaceTint = Hex(0xF2D2A2),
                Rail = Hex(0x5A2618), Bead = Hex(0xD49068), Glow = Hex(0xB0532E), Edge = Hex(0x45180B), Shadow = Hex(0x220B05),
                Ink = Hex(0x2A0E0A), Accent = Hex(0x9E1B1B), Accent2 = Hex(0xE8C27A), Motif = Motif.Mandala, Rim = Hex(0x220C08) },
            // Sun-bleached: a pale board, teal and coral, shell-white and sea-dark coins; a sea-teal
            // lacquered rail in the leading games' teal arena.
            new BoardTheme { Id = "board.goa", Name = "Goa", SurfaceTint = Hex(0xFFF6E6), SurfaceGrain = 0.9f,
                Rail = Hex(0x2E6E6C), Bead = Hex(0xA8E0D8), Glow = Hex(0x00AAA4), Edge = Hex(0x005756), Shadow = Hex(0x00201F),
                Ink = Hex(0x0E4A50), Accent = Hex(0x14898A), Accent2 = Hex(0xF07A42), Motif = Motif.Sun, Rim = Hex(0x0F2E30),
                CoinSet = "coins.coastal" },
            new BoardTheme { Id = "board.jaipur", Name = "Jaipur", SurfaceTint = Hex(0xF8D6BC),
                Rail = Hex(0x6A2A3E), Bead = Hex(0xE8A0B4), Cap = Metal.RoseGold, Glow = Hex(0xB8457A), Edge = Hex(0x4A1230), Shadow = Hex(0x240818),
                Ink = Hex(0x3A1020), Accent = Hex(0xC2185B), Accent2 = Hex(0xF4A6C0), Motif = Motif.Lotus, Rim = Hex(0x2A0C18) },
            new BoardTheme { Id = "board.kerala", Name = "Kerala", SurfaceTint = Hex(0xF0D492),
                Rail = Hex(0x4A3A1E), Bead = Hex(0xC8B070), Cap = Metal.Copper, Glow = Hex(0x4C8E2E), Edge = Hex(0x16300C), Shadow = Hex(0x0A1805),
                Ink = Hex(0x1A2A10), Accent = Hex(0x1E7A3A), Accent2 = Hex(0xE2B54A), Motif = Motif.Lotus, Rim = Hex(0x12200C), CoinSet = "coins.sandalwood" },
            new BoardTheme { Id = "board.teak", Name = "Teak", SurfaceTint = Hex(0xE6B47A), SurfaceGrain = 1.25f,
                Rail = Hex(0x7A4A22), Bead = Hex(0xE8B47A), Glow = Hex(0xA8682A), Edge = Hex(0x3E2208), Shadow = Hex(0x1E1004),
                Ink = Hex(0x2A160A), Accent = Hex(0xA8281A), Rim = Hex(0x20120A) },
            new BoardTheme { Id = "board.rosewood", Name = "Rosewood", SurfaceTint = Hex(0xF2C99A),
                Rail = Hex(0x4E1A1E), Bead = Hex(0xC8808A), Glow = Hex(0x8E2A42), Edge = Hex(0x330C18), Shadow = Hex(0x18050B),
                Ink = Hex(0x24100A), Accent = Hex(0x8E1020), Rim = Hex(0x1E0A08) },
            // Ebony Gold: an ebony-dark streaked surface with inlaid gold markings, black
            // lacquer warmed by the light, a gold bead and caps, gilded coins, in a plum hall.
            new BoardTheme { Id = "board.ebony", Name = "Ebony Gold", SurfaceTint = Hex(0x40343A), SurfaceGrain = 2.6f,
                Rail = Hex(0x231816), Bead = Hex(0xE8C266), Glow = Hex(0x7E3486), Edge = Hex(0x250A2E), Shadow = Hex(0x120416),
                Ink = Hex(0xE8C266), Accent = Hex(0xD2A038), Accent2 = Hex(0xF6E2A6), Rim = Brass, BrassRim = true,
                InlayMarkings = true, CoinSet = "coins.gilded", Gloss = 0.82f },
            new BoardTheme { Id = "board.royal", Name = "Royal", SurfaceTint = Hex(0xF4D8A8),
                Rail = Hex(0x3A2450), Bead = Hex(0xE8C266), Glow = Hex(0x6A3AB0), Edge = Hex(0x1E0E44), Shadow = Hex(0x0E0622),
                Ink = Hex(0x3A2408), Accent = Hex(0x6B1A7A), Accent2 = Hex(0xC9A040), Motif = Motif.Mandala, Rim = Brass, BrassRim = true,
                CoinSet = "coins.marble", Gloss = 0.8f },
            // The server catalog's shop board.
            new BoardTheme { Id = "board.midnight", Name = "Midnight", SurfaceTint = Hex(0xDCD2BE),
                Rail = Hex(0x2A3046), Bead = Hex(0xA8B4D8), Cap = Metal.Silver, Glow = Hex(0x3B4A8A), Edge = Hex(0x0E1230), Shadow = Hex(0x060818),
                Ink = Hex(0x0C1430), Accent = Hex(0x2850A8), Rim = Hex(0x080C18), Gloss = 0.78f },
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
