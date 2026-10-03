// Cosmetics as data: a striker skin is a palette and a printed pattern, a
// coin set is three palettes and a finish. The painter turns these into
// textures; nothing here is an image. Ids match progression.json, career.json
// and the server catalog, and an unknown id falls back to the classic look
// instead of failing — a newer server may grant a skin this build has never
// heard of.
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Art
{
    public enum StrikerPattern
    {
        Petals,
        Rings,
        Gem,
        Sunburst,
        Brilliant,
        Laurel,
        Chakra,
        Crown,
        Flame,
        Frost,
        Wave,
        /// <summary>Rings of petals and dots round a jewel.</summary>
        Mandala,
    }

    public sealed class StrikerSkin
    {
        public string Id;
        public string Name;
        /// <summary>The acrylic itself.</summary>
        public Color32 Body;
        /// <summary>The main printed colour.</summary>
        public Color32 Print;
        /// <summary>The second printed colour.</summary>
        public Color32 Accent;
        /// <summary>The band printed round the edge.</summary>
        public Color32 Rim;
        public StrikerPattern Pattern;
        /// <summary>The main print is foil (gold, silver, copper): metallic in the gloss map.</summary>
        public bool Foil;
        /// <summary>The rim band is foil.</summary>
        public bool FoilRim;
        /// <summary>The glow ring shown under it on your turn.</summary>
        public Color32 Glow;
        /// <summary>Champion and top-tier strikers: a double rim and a brighter glow.</summary>
        public bool Premium;
    }

    public enum CoinFinish
    {
        Lacquer,
        Wood,
        Marble,
        Neon,
    }

    public sealed class CoinSet
    {
        public string Id;
        public string Name;
        public Color32 White, WhiteGroove;
        public Color32 Black, BlackGroove;
        public Color32 Queen, QueenRing;
        public CoinFinish Finish;
        public float Smoothness = 0.86f;
        /// <summary>A ring inlaid in the bead of the white and black coins (alpha 0: none).</summary>
        public Color32 Inlay;
        /// <summary>Where the inlaid ring sits (fraction of the radius) and its half-width.</summary>
        public float InlayAt = 0.74f, InlayWidth = 0.03f;
        /// <summary>The inlay is gold leaf: metallic in the gloss map.</summary>
        public bool InlayFoil;
    }

    public static class Skins
    {
        public const string DefaultStriker = "striker.classic";
        public const string DefaultCoins = "coins.classic";

        static Color32 Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        static readonly StrikerSkin[] StrikerList =
        {
            new StrikerSkin { Id = "striker.classic", Name = "Classic", Body = Hex(0xF4F1EA), Print = Hex(0x1E3C78), Accent = Hex(0xD4A23A), Rim = Hex(0x1E3C78), Pattern = StrikerPattern.Petals, Glow = Hex(0xFFE7A8) },
            new StrikerSkin { Id = "striker.copper", Name = "Copper", Body = Hex(0x6E3416), Print = Hex(0xE08A50), Accent = Hex(0xF6D2B0), Rim = Hex(0xC8703A), Pattern = StrikerPattern.Rings, Foil = true, FoilRim = true, Glow = Hex(0xFFB27A) },
            new StrikerSkin { Id = "striker.ruby", Name = "Ruby", Body = Hex(0x8E0C22), Print = Hex(0xE23A58), Accent = Hex(0xFFD6DE), Rim = Hex(0xF1E4E6), Pattern = StrikerPattern.Gem, Glow = Hex(0xFF7A8E) },
            new StrikerSkin { Id = "striker.sapphire", Name = "Sapphire", Body = Hex(0x0E2F7A), Print = Hex(0x3C7BE0), Accent = Hex(0xD6E6FF), Rim = Hex(0xE6EDF7), Pattern = StrikerPattern.Gem, Glow = Hex(0x8CC4FF) },
            new StrikerSkin { Id = "striker.gold", Name = "Gold", Body = Hex(0x3A250C), Print = Hex(0xE0AE36), Accent = Hex(0xFFF0C0), Rim = Hex(0xE0AE36), Pattern = StrikerPattern.Sunburst, Foil = true, FoilRim = true, Glow = Hex(0xFFD86A), Premium = true },
            new StrikerSkin { Id = "striker.diamond", Name = "Diamond", Body = Hex(0xF4F8FC), Print = Hex(0xBFD0E2), Accent = Hex(0x3E8FD6), Rim = Hex(0xBFD0E2), Pattern = StrikerPattern.Brilliant, Foil = true, FoilRim = true, Glow = Hex(0xBFE6FF), Premium = true },
            new StrikerSkin { Id = "striker.district", Name = "District Champion", Body = Hex(0xF4F0E8), Print = Hex(0xA9692E), Accent = Hex(0x23364F), Rim = Hex(0x23364F), Pattern = StrikerPattern.Laurel, Foil = true, Glow = Hex(0xFFC38A), Premium = true },
            // Navy acrylic and silver leaf, so it never reads as the District's white and bronze.
            new StrikerSkin { Id = "striker.state", Name = "State Champion", Body = Hex(0x15264E), Print = Hex(0xC9D2DC), Accent = Hex(0xF2F5FA), Rim = Hex(0xC9D2DC), Pattern = StrikerPattern.Laurel, Foil = true, FoilRim = true, Glow = Hex(0xBFD6FF), Premium = true },
            new StrikerSkin { Id = "striker.national", Name = "National Champion", Body = Hex(0xFBF8F1), Print = Hex(0x1C2F86), Accent = Hex(0xCFA23A), Rim = Hex(0xE8741C), Pattern = StrikerPattern.Chakra, FoilRim = false, Glow = Hex(0xFFD27A), Premium = true },
            new StrikerSkin { Id = "striker.champion", Name = "Champion", Body = Hex(0x17140F), Print = Hex(0xD9AE48), Accent = Hex(0x8C6A1E), Rim = Hex(0xD9AE48), Pattern = StrikerPattern.Crown, Foil = true, FoilRim = true, Glow = Hex(0xFFD45C), Premium = true },
            // The server catalog's shop strikers.
            new StrikerSkin { Id = "striker.ember", Name = "Ember", Body = Hex(0x2A0E06), Print = Hex(0xF06A1C), Accent = Hex(0xFFD040), Rim = Hex(0xE2541A), Pattern = StrikerPattern.Flame, Glow = Hex(0xFF9A4A) },
            new StrikerSkin { Id = "striker.frost", Name = "Frost", Body = Hex(0xF2F9FF), Print = Hex(0x3F95D0), Accent = Hex(0xBFE4FF), Rim = Hex(0x1F5F94), Pattern = StrikerPattern.Frost, Glow = Hex(0xA6DCFF) },
            new StrikerSkin { Id = "striker.royal", Name = "Royal", Body = Hex(0x3A1458), Print = Hex(0xE0B048), Accent = Hex(0xE85A9A), Rim = Hex(0xE0B048), Pattern = StrikerPattern.Mandala, Foil = true, FoilRim = true, Glow = Hex(0xD9B8FF), Premium = true },
            new StrikerSkin { Id = "striker.wave", Name = "Wave", Body = Hex(0xEAF8F6), Print = Hex(0x0F8A8A), Accent = Hex(0x7FD8D0), Rim = Hex(0x0B5A5A), Pattern = StrikerPattern.Wave, Glow = Hex(0x8FF0E6) },
        };

        static readonly CoinSet[] CoinList =
        {
            new CoinSet
            {
                Id = "coins.classic", Name = "Classic", Finish = CoinFinish.Lacquer,
                // Ivory, not chalk: a white near 1 had nothing left to shade with.
                White = Hex(0xF2E0C6), WhiteGroove = Hex(0xD2B590),
                // A neutral dark, not near-black: too dark and the form disappears.
                Black = Hex(0x3A3735), BlackGroove = Hex(0x6E6862),
                Queen = Hex(0xC8102E), QueenRing = Hex(0xE2B54A),
            },
            new CoinSet
            {
                Id = "coins.sandalwood", Name = "Sandalwood", Finish = CoinFinish.Wood,
                White = Hex(0xE6C596), WhiteGroove = Hex(0xB08250),
                Black = Hex(0x4A2414), BlackGroove = Hex(0x8C5732),
                Queen = Hex(0xA3122A), QueenRing = Hex(0xE2B54A),
            },
            new CoinSet
            {
                Id = "coins.marble", Name = "Marble", Finish = CoinFinish.Marble, Smoothness = 0.82f,
                White = Hex(0xEFEEEA), WhiteGroove = Hex(0xA9A7A2),
                Black = Hex(0x1F1F24), BlackGroove = Hex(0x8C8C96),
                Queen = Hex(0xB3122E), QueenRing = Hex(0xE8C25A),
            },
            // Chennai: warm ivory with a vermilion ring, ebony with a vermilion ring.
            new CoinSet
            {
                Id = "coins.temple", Name = "Temple", Finish = CoinFinish.Lacquer,
                White = Hex(0xF4E2C2), WhiteGroove = Hex(0xBE9A6A),
                Black = Hex(0x2A1E1A), BlackGroove = Hex(0x8E6E50),
                Queen = Hex(0xC8102E), QueenRing = Hex(0xE2B54A),
                Inlay = Hex(0xC4281E),
            },
            // National: ivory turned with navy grooves, ebony with saffron ones.
            new CoinSet
            {
                Id = "coins.national", Name = "National", Finish = CoinFinish.Lacquer,
                White = Hex(0xF6F0E2), WhiteGroove = Hex(0x3A4C9A),
                Black = Hex(0x23211F), BlackGroove = Hex(0xD07A34),
                Queen = Hex(0xC8102E), QueenRing = Hex(0xE2B54A),
            },
            // Goa: shell white with teal grooves, sea-dark coins, a coral queen.
            new CoinSet
            {
                Id = "coins.coastal", Name = "Coastal", Finish = CoinFinish.Lacquer,
                White = Hex(0xF8F4EA), WhiteGroove = Hex(0x6FB6AE),
                Black = Hex(0x123A40), BlackGroove = Hex(0x5AAEA6),
                Queen = Hex(0xE0483A), QueenRing = Hex(0xF2C14E),
            },
            // Ebony Gold: ivory and charcoal with a broad gold-leaf ring at the lip. The
            // dark coins are charcoal, not ebony: on an ebony board, ebony coins vanished
            // and only their rims gave them away.
            new CoinSet
            {
                Id = "coins.gilded", Name = "Gilded", Finish = CoinFinish.Lacquer, Smoothness = 0.88f,
                White = Hex(0xF2E0C6), WhiteGroove = Hex(0xD2B590),
                Black = Hex(0x55524F), BlackGroove = Hex(0x7A746E),
                Queen = Hex(0xB80C26), QueenRing = Hex(0xE2B54A),
                Inlay = Hex(0xEAC060), InlayFoil = true, InlayAt = 0.79f, InlayWidth = 0.062f,
            },
            new CoinSet
            {
                Id = "coins.neon", Name = "Neon", Finish = CoinFinish.Neon, Smoothness = 0.8f,
                White = Hex(0xEAFBF6), WhiteGroove = Hex(0x14D6C4),
                Black = Hex(0x1C1733), BlackGroove = Hex(0xFF3FA4),
                Queen = Hex(0xFF2E4C), QueenRing = Hex(0xFFD23F),
            },
        };

        static Dictionary<string, StrikerSkin> _strikers;
        static Dictionary<string, CoinSet> _coins;

        public static IReadOnlyList<StrikerSkin> Strikers => StrikerList;
        public static IReadOnlyList<CoinSet> CoinSets => CoinList;

        public static bool HasStriker(string id) => id != null && Index().ContainsKey(id);
        public static bool HasCoinSet(string id) => id != null && CoinIndex().ContainsKey(id);

        /// <summary>The skin for <paramref name="id"/>, or the classic striker for an id this build does not know.</summary>
        public static StrikerSkin Striker(string id) =>
            id != null && Index().TryGetValue(id, out var s) ? s : Index()[DefaultStriker];

        /// <summary>
        /// The colour of a skin's ribbon behind a fast striker: whichever of its
        /// colours (print, rim, accent, glow) stands out most from a pale maple
        /// board, as a strong hue or a clearly darker tone. A gold ribbon on
        /// gold maple could not be seen at all.
        /// </summary>
        public static Color TrailColour(StrikerSkin skin)
        {
            var maple = new Color(0.78f, 0.62f, 0.41f);
            Color.RGBToHSV(maple, out float mh, out _, out float mv);
            Color best = skin.Glow;
            float score = float.MinValue;
            foreach (var c32 in new[] { skin.Print, skin.Rim, skin.Accent, skin.Glow })
            {
                var c = (Color)c32;
                Color.RGBToHSV(c, out float h, out float sat, out float v);
                float hue = Mathf.Min(Mathf.Abs(h - mh), 1f - Mathf.Abs(h - mh)) * 2f;
                float s = Mathf.Abs(v - mv) + hue * sat * 1.2f + sat * 0.3f;
                if (s > score)
                {
                    score = s;
                    best = c;
                }
            }
            return best;
        }

        /// <summary>The coin set for <paramref name="id"/>, or the classic set.</summary>
        public static CoinSet Coins(string id) =>
            id != null && CoinIndex().TryGetValue(id, out var c) ? c : CoinIndex()[DefaultCoins];

        static Dictionary<string, StrikerSkin> Index()
        {
            if (_strikers != null) return _strikers;
            var d = new Dictionary<string, StrikerSkin>();
            foreach (var s in StrikerList) d[s.Id] = s;
            return _strikers = d;
        }

        static Dictionary<string, CoinSet> CoinIndex()
        {
            if (_coins != null) return _coins;
            var d = new Dictionary<string, CoinSet>();
            foreach (var c in CoinList) d[c.Id] = c;
            return _coins = d;
        }
    }
}
