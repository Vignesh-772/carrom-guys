// Board themes as data: what the playing surface is tinted, which photo wood
// the frame is and how it is stained, the colour of the printed markings, the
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
        public FrameWood FrameWood;
        /// <summary>Stain multiplied over the frame wood (white leaves it as photographed).</summary>
        public Color32 FrameStain;
        /// <summary>Printed lines.</summary>
        public Color32 Ink;
        /// <summary>The filled circles at the baseline ends and the centre design.</summary>
        public Color32 Accent;
        /// <summary>The centre design's second colour.</summary>
        public Color32 Accent2 = new Color32(0xD9, 0xA4, 0x41, 255);
        public Motif Motif = Motif.Rosette;
        /// <summary>The polished ring round each pocket.</summary>
        public Color32 Rim;
        /// <summary>The thin band where the frame meets the playing surface.</summary>
        public Color32 Band;
        public string CoinSet = Skins.DefaultCoins;
        /// <summary>Lacquer smoothness of the playing surface.</summary>
        public float Gloss = 0.75f;
    }

    public static class BoardThemes
    {
        public const string Default = "board.classic";

        static Color32 Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        static readonly BoardTheme[] List =
        {
            new BoardTheme { Id = "board.classic", Name = "Classic", SurfaceTint = Hex(0xFADEAA), FrameWood = FrameWood.Dark, FrameStain = Hex(0xD6B4A6),
                Ink = Hex(0x1E140C), Accent = Hex(0xB8141E), Rim = Hex(0x1A100B), Band = Hex(0x120A06) },
            new BoardTheme { Id = "board.chennai", Name = "Chennai Classic", SurfaceTint = Hex(0xF9D69C), FrameWood = FrameWood.Dark, FrameStain = Hex(0xFFD8C8),
                Ink = Hex(0x2A1208), Accent = Hex(0xA8101A), Accent2 = Hex(0xD9A441), Motif = Motif.Kolam, Rim = Hex(0x2A120C), Band = Hex(0x2A0C08) },
            new BoardTheme { Id = "board.tamilnadu", Name = "Tamil Nadu Teak", SurfaceTint = Hex(0xEDBE82), FrameWood = FrameWood.Maple, FrameStain = Hex(0x9A6232),
                Ink = Hex(0x2B160A), Accent = Hex(0xB0341A), Accent2 = Hex(0x2E6B3A), Motif = Motif.Kolam, Rim = Hex(0x24140A), Band = Hex(0x2A1408), CoinSet = "coins.sandalwood" },
            new BoardTheme { Id = "board.india", Name = "National Ebony", SurfaceTint = Hex(0xFBE3B4), FrameWood = FrameWood.Dark, FrameStain = Hex(0x6E605C),
                Ink = Hex(0x121212), Accent = Hex(0xD9641A), Accent2 = Hex(0x1C2F86), Motif = Motif.Chakra, Rim = Hex(0x0A0A0A), Band = Hex(0x0B4F2A), Gloss = 0.78f },
            new BoardTheme { Id = "board.mumbai", Name = "Mumbai", SurfaceTint = Hex(0xF6D9A2), FrameWood = FrameWood.Dark, FrameStain = Hex(0xC7A69C),
                Ink = Hex(0x14203A), Accent = Hex(0x1F5FA8), Accent2 = Hex(0xE0A030), Motif = Motif.Sun, Rim = Hex(0x101828), Band = Hex(0x0E1A30) },
            new BoardTheme { Id = "board.kolkata", Name = "Kolkata", SurfaceTint = Hex(0xF5DCB0), FrameWood = FrameWood.Dark, FrameStain = Hex(0xE6B8A0),
                Ink = Hex(0x2A0E0A), Accent = Hex(0x9E1B1B), Accent2 = Hex(0xE8C27A), Motif = Motif.Mandala, Rim = Hex(0x220C08), Band = Hex(0x5A0E0E) },
            new BoardTheme { Id = "board.goa", Name = "Goa", SurfaceTint = Hex(0xFCE6BE), FrameWood = FrameWood.Maple, FrameStain = Hex(0xB98250),
                Ink = Hex(0x0F3B3F), Accent = Hex(0x138C8C), Accent2 = Hex(0xF08A3C), Motif = Motif.Sun, Rim = Hex(0x0F2A2C), Band = Hex(0x0F4A4A) },
            new BoardTheme { Id = "board.jaipur", Name = "Jaipur", SurfaceTint = Hex(0xF8D5B2), FrameWood = FrameWood.Dark, FrameStain = Hex(0xF2B8B0),
                Ink = Hex(0x3A1020), Accent = Hex(0xC2185B), Accent2 = Hex(0xF4A6C0), Motif = Motif.Lotus, Rim = Hex(0x2A0C18), Band = Hex(0x6A1036) },
            new BoardTheme { Id = "board.kerala", Name = "Kerala", SurfaceTint = Hex(0xF4D99A), FrameWood = FrameWood.Dark, FrameStain = Hex(0xB89C78),
                Ink = Hex(0x1A2A10), Accent = Hex(0x1E7A3A), Accent2 = Hex(0xE2B54A), Motif = Motif.Lotus, Rim = Hex(0x12200C), Band = Hex(0x123A1C), CoinSet = "coins.sandalwood" },
            new BoardTheme { Id = "board.teak", Name = "Teak", SurfaceTint = Hex(0xEEC086), FrameWood = FrameWood.Maple, FrameStain = Hex(0x8E5426),
                Ink = Hex(0x2A160A), Accent = Hex(0xA8281A), Rim = Hex(0x20120A), Band = Hex(0x1E0E06) },
            new BoardTheme { Id = "board.rosewood", Name = "Rosewood", SurfaceTint = Hex(0xF7D6A0), FrameWood = FrameWood.Dark, FrameStain = Hex(0xE09A8A),
                Ink = Hex(0x24100A), Accent = Hex(0x8E1020), Rim = Hex(0x1E0A08), Band = Hex(0x1A0806) },
            new BoardTheme { Id = "board.ebony", Name = "Ebony", SurfaceTint = Hex(0xFBE5BA), FrameWood = FrameWood.Dark, FrameStain = Hex(0x4C4240),
                Ink = Hex(0x101010), Accent = Hex(0xB01818), Rim = Hex(0x050505), Band = Hex(0x000000), Gloss = 0.78f },
            new BoardTheme { Id = "board.royal", Name = "Royal", SurfaceTint = Hex(0xF9DCA6), FrameWood = FrameWood.Dark, FrameStain = Hex(0x8A5A6E),
                Ink = Hex(0x3A2408), Accent = Hex(0x6B1A7A), Accent2 = Hex(0xC9A040), Motif = Motif.Mandala, Rim = Hex(0x1C0E14), Band = Hex(0xB08A2E), CoinSet = "coins.marble", Gloss = 0.8f },
            // The server catalog's shop board.
            new BoardTheme { Id = "board.midnight", Name = "Midnight", SurfaceTint = Hex(0xEBD5AA), FrameWood = FrameWood.Dark, FrameStain = Hex(0x50586E),
                Ink = Hex(0x0C1430), Accent = Hex(0x2850A8), Rim = Hex(0x080C18), Band = Hex(0x0A1228), Gloss = 0.78f },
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
