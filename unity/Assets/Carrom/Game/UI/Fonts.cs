// The interface's three typefaces and the icon font, loaded once from
// Resources/Carrom/UI/Fonts (built by tools/make_icon_font.py). Without a
// UI theme there is no default font at all, so if a file is missing the
// engine's LegacyRuntime font stands in rather than leaving text invisible.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Fonts
    {
        static readonly Dictionary<string, FontDefinition> Cache = new Dictionary<string, FontDefinition>();

        /// <summary>Baloo 2 ExtraBold: titles, numbers and buttons.</summary>
        public static FontDefinition Title => Load("Baloo2-ExtraBold");

        /// <summary>Poppins Regular: body text.</summary>
        public static FontDefinition Body => Load("Poppins-Regular");

        /// <summary>Poppins SemiBold: names, labels and emphasis.</summary>
        public static FontDefinition Bold => Load("Poppins-SemiBold");

        /// <summary>The Material Symbols subset; look glyphs up with Icons.Get.</summary>
        public static FontDefinition Icons => Load("CarromIcons");

        static FontDefinition Load(string name)
        {
            if (Cache.TryGetValue(name, out var cached)) return cached;
            var font = Resources.Load<Font>("Carrom/UI/Fonts/" + name);
            if (font == null)
            {
                Debug.LogWarning($"[carrom] UI font {name} missing; using LegacyRuntime");
                font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            var def = FontDefinition.FromFont(font);
            Cache[name] = def;
            return def;
        }
    }
}
