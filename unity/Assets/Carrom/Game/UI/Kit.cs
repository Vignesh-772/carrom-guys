// The sprite kit drawn by tools/make_ui_kit.py: buttons, cards, panels,
// ribbons, badges and counters, rendered at 3x with their drop shadows baked
// in. kit.json says, for each sprite, its 9-slice borders and how far the
// shadow spills outside the shape ("pad").
//
// A skinned element lays out as the shape alone: the sprite goes on an
// absolutely positioned first child that reaches `pad` past each edge, so
// shadows overhang without pushing neighbours away. The skin is a child, not
// the element's own background, because UI Toolkit draws children over an
// element's own text: put labels in children of a skinned element.
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Kit
    {
        public sealed class Info
        {
            public int Width, Height;
            public int SliceLeft, SliceTop, SliceRight, SliceBottom;
            public int PadLeft, PadTop, PadRight, PadBottom;

            /// <summary>The shape without its shadow padding.</summary>
            public float ShapeWidth => Width - PadLeft - PadRight;
            public float ShapeHeight => Height - PadTop - PadBottom;
        }

        public const string SkinLayer = "kit-skin";

        static Dictionary<string, Info> _info;
        static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
        static readonly Info Missing = new Info();

        /// <summary>The kit texture by name (cached); null if it was never generated.</summary>
        public static Texture2D Sprite(string name)
        {
            if (Textures.TryGetValue(name, out var t)) return t;
            t = Resources.Load<Texture2D>("Carrom/UI/Kit/" + name);
            if (t == null) Debug.LogWarning($"[carrom] kit sprite '{name}' missing; run tools/make_ui_kit.py");
            Textures[name] = t;
            return t;
        }

        /// <summary>
        /// Let a large picture go once the only screen that shows it has closed (a story scene,
        /// 1200×2600); the next <see cref="Sprite"/> loads it again. Never for the kit's frames
        /// and icons, which every screen shares.
        /// </summary>
        public static void Release(string name)
        {
            if (!Textures.TryGetValue(name, out var t)) return;
            Textures.Remove(name);
            if (t != null) Resources.UnloadAsset(t);
        }

        /// <summary>Every sprite kit.json describes.</summary>
        public static IEnumerable<string> Names
        {
            get
            {
                if (_info == null) Load();
                return _info.Keys;
            }
        }

        /// <summary>The kit has this sprite (a theme or skin without a thumbnail falls back).</summary>
        public static bool Has(string name)
        {
            if (_info == null) Load();
            return name != null && _info.ContainsKey(name);
        }

        public static Info About(string name)
        {
            if (_info == null) Load();
            return _info.TryGetValue(name, out var i) ? i : Missing;
        }

        /// <summary>
        /// Skin an element with a kit sprite. <paramref name="scale"/> shrinks or grows the
        /// sprite's borders and shadow together (0.5 draws a 3x sprite at 1.5x).
        /// </summary>
        public static T Skin<T>(this T e, string name, float scale = 1f, Color? tint = null) where T : VisualElement
        {
            var layer = SkinOf(e);
            if (layer == null)
            {
                layer = new VisualElement { name = SkinLayer, pickingMode = PickingMode.Ignore };
                layer.style.position = Position.Absolute;
                // hierarchy, not Insert: a Surface redirects Insert to its content.
                e.hierarchy.Insert(0, layer);
            }
            var info = About(name);
            layer.style.left = -info.PadLeft * scale;
            layer.style.top = -info.PadTop * scale;
            layer.style.right = -info.PadRight * scale;
            layer.style.bottom = -info.PadBottom * scale;
            layer.style.backgroundImage = new StyleBackground(Sprite(name));
            layer.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            layer.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            layer.style.unitySliceLeft = info.SliceLeft;
            layer.style.unitySliceTop = info.SliceTop;
            layer.style.unitySliceRight = info.SliceRight;
            layer.style.unitySliceBottom = info.SliceBottom;
            layer.style.unitySliceScale = scale;
            layer.style.unityBackgroundImageTintColor = tint ?? Color.white;
            return e;
        }

        /// <summary>The skin layer of an element, if it has one.</summary>
        public static VisualElement SkinOf(VisualElement e)
        {
            return e.hierarchy.childCount > 0 && e.hierarchy[0].name == SkinLayer ? e.hierarchy[0] : null;
        }

        /// <summary>A plain element wearing a sprite (size it yourself).</summary>
        public static VisualElement Box(string name, float scale = 1f) => new VisualElement().Skin(name, scale);

        /// <summary>A fixed sprite (badge, star, trophy) at its natural shape size times scale.</summary>
        public static VisualElement Image(string name, float scale = 1f)
        {
            var info = About(name);
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = info.ShapeWidth * scale;
            e.style.height = info.ShapeHeight * scale;
            e.style.flexShrink = 0;
            return e.Skin(name, scale);
        }

        /// <summary>A fixed sprite scaled to a given shape width.</summary>
        public static VisualElement ImageWidth(string name, float width)
        {
            var info = About(name);
            return Image(name, info.ShapeWidth > 0 ? width / info.ShapeWidth : 1f);
        }

        /// <summary>Fill an element with a plain texture (no slices, no shadow pad), e.g. a portrait.</summary>
        public static T Picture<T>(this T e, Texture2D texture, Color? tint = null) where T : VisualElement
        {
            e.style.backgroundImage = new StyleBackground(texture);
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            e.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            e.style.unityBackgroundImageTintColor = tint ?? Color.white;
            return e;
        }

        /// <summary>
        /// A skinned container whose children go in an inner column, so Clear()
        /// and Add() never touch the skin (screens rebuild their content freely).
        /// </summary>
        public sealed class Surface : VisualElement
        {
            readonly VisualElement _content;
            public override VisualElement contentContainer => _content;
            public VisualElement Content => _content;

            public Surface(string skin, float scale = 1f)
            {
                this.Skin(skin, scale);
                _content = new VisualElement { name = "surface-content" };
                _content.style.flexGrow = 1;
                _content.style.flexDirection = FlexDirection.Column;
                _content.style.alignItems = Align.Stretch;
                _content.pickingMode = PickingMode.Ignore;
                hierarchy.Add(_content);
            }
        }

        static void Load()
        {
            _info = new Dictionary<string, Info>();
            var asset = Resources.Load<TextAsset>("Carrom/UI/Kit/kit");
            if (asset == null)
            {
                Debug.LogWarning("[carrom] kit.json missing; run tools/make_ui_kit.py");
                return;
            }
            var sprites = (JObject)JObject.Parse(asset.text)["sprites"];
            foreach (var p in sprites.Properties())
            {
                var o = (JObject)p.Value;
                var s = (JArray)o["slice"];
                var pad = (JArray)o["pad"];
                _info[p.Name] = new Info
                {
                    Width = (int)o["w"],
                    Height = (int)o["h"],
                    SliceLeft = (int)s[0], SliceTop = (int)s[1], SliceRight = (int)s[2], SliceBottom = (int)s[3],
                    PadLeft = (int)pad[0], PadTop = (int)pad[1], PadRight = (int)pad[2], PadBottom = (int)pad[3],
                };
            }
        }
    }
}
