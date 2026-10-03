// Icons by name from the CarromIcons font (a Material Symbols Rounded
// subset). icons.json maps each name to its codepoint; a name that is not in
// it was not baked into the font, so add it to tools/make_icon_font.py.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Icons
    {
        static Dictionary<string, string> _glyphs;
        static readonly HashSet<string> Warned = new HashSet<string>();

        /// <summary>The glyph for an icon name, or an empty string if the font lacks it.</summary>
        public static string Get(string name)
        {
            if (_glyphs == null) Load();
            if (name != null && _glyphs.TryGetValue(name, out var glyph)) return glyph;
            if (Warned.Add(name ?? "")) Debug.LogWarning($"[carrom] icon '{name}' is not in CarromIcons; add it to tools/make_icon_font.py");
            return "";
        }

        /// <summary>A square icon glyph that never takes touches.</summary>
        public static Label Icon(string name, float size, Color colour)
        {
            var l = new Label(Get(name));
            l.style.unityFontDefinition = Fonts.Icons;
            l.style.fontSize = size;
            l.style.color = colour;
            l.style.width = l.style.height = size;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.flexShrink = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        static void Load()
        {
            _glyphs = new Dictionary<string, string>();
            var asset = Resources.Load<TextAsset>("Carrom/UI/Fonts/icons");
            if (asset == null)
            {
                Debug.LogWarning("[carrom] icons.json missing");
                return;
            }
            foreach (var p in JObject.Parse(asset.text).Properties())
                _glyphs[p.Name] = char.ConvertFromUtf32(Convert.ToInt32((string)p.Value, 16));
        }
    }
}
