// The interface kit for UI Toolkit, built in code: no UXML, no USS, no theme
// asset. Every style is set here or in the widgets beside it, so a screen
// looks the same whether or not a theme happened to be imported, and the
// whole UI can be reviewed as code. Surfaces come from the sprite kit
// (Kit.cs), type from Fonts.cs, icons from Icons.cs, motion from Tween.cs.
// Sizes are in reference pixels of a 1080-wide portrait panel, which is the
// 3x scale the kit is drawn at.
using System;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Ui
    {
        // ---- palette: warm lacquered wood, cream text, orange-gold accents --------------
        public static readonly Color Ink = Hex("#fff6e6");
        public static readonly Color Muted = Hex("#ecd6b2");
        // Secondary text on the brown cards and panels: at least 4.5:1 on the card's
        // middle (#61361b) and 4:1 at its lit top edge. Anything dimmer fails there.
        public static readonly Color Dim = Hex("#d9bc94");
        /// <summary>Secondary text on cream paper cards (5:1 on #f9ead0).</summary>
        public static readonly Color DimOnCream = Hex("#7a5532");
        public static readonly Color Gold = Hex("#ffd257");
        public static readonly Color Brown = Hex("#5a3816");
        /// <summary>Secondary text on cream (5.5:1 on #f9ead0; the old #8a6440 was 4.4:1).</summary>
        public static readonly Color BrownMuted = Hex("#7a5532");
        public static readonly Color Panel = Hex("#2a1508", 0.94f);
        public static readonly Color PanelLight = Hex("#46271a", 0.96f);
        public static readonly Color Accent = Hex("#ffb627");
        public static readonly Color AccentDark = Hex("#b8520c");
        public static readonly Color Good = Hex("#6cd23a");
        public static readonly Color Bad = Hex("#ff5a4a");
        // Blending happens in linear space, so a scrim needs a high alpha to read as
        // dimmed: 0.86 left about 41% of the page's perceived brightness, enough for its
        // titles to fight a popup's art. 0.975 leaves under 20%, darker than an sRGB 0.8 scrim.
        public static readonly Color Scrim = new Color(0.05f, 0.02f, 0.01f, 0.975f);
        /// <summary>The smallest touch target on either axis, in reference pixels (about 44 dp).</summary>
        public const float MinTouch = 120;
        /// <summary>The type floor in the menus: all-caps labels, then secondary and primary body text.</summary>
        public const float CapsFloor = 28, SecondaryFloor = 32, PrimaryFloor = 36;
        public static readonly Color TextShadow = Hex("#1a0a03", 0.85f);

        public static Color Hex(string hex, float alpha = 1f)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            c.a = alpha;
            return c;
        }

        // ---- layout helpers ------------------------------------------------------------------
        public static T Grow<T>(this T e, float grow = 1) where T : VisualElement
        {
            e.style.flexGrow = grow;
            return e;
        }

        public static T Pad<T>(this T e, float all) where T : VisualElement
        {
            e.style.paddingLeft = e.style.paddingRight = e.style.paddingTop = e.style.paddingBottom = all;
            return e;
        }

        public static T Pad<T>(this T e, float vertical, float horizontal) where T : VisualElement
        {
            e.style.paddingTop = e.style.paddingBottom = vertical;
            e.style.paddingLeft = e.style.paddingRight = horizontal;
            return e;
        }

        public static T Margin<T>(this T e, float vertical, float horizontal = 0) where T : VisualElement
        {
            e.style.marginTop = e.style.marginBottom = vertical;
            e.style.marginLeft = e.style.marginRight = horizontal;
            return e;
        }

        public static T Round<T>(this T e, float radius) where T : VisualElement
        {
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = radius;
            e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = radius;
            return e;
        }

        public static T Fill<T>(this T e) where T : VisualElement
        {
            e.style.position = Position.Absolute;
            e.style.left = e.style.top = e.style.right = e.style.bottom = 0;
            return e;
        }

        public static T Bg<T>(this T e, Color c) where T : VisualElement
        {
            e.style.backgroundColor = c;
            return e;
        }

        public static T Size<T>(this T e, float width, float height) where T : VisualElement
        {
            e.style.width = width;
            e.style.height = height;
            e.style.flexShrink = 0;
            return e;
        }

        public static T NoPick<T>(this T e) where T : VisualElement
        {
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        public static VisualElement Column(params VisualElement[] children)
        {
            var e = new VisualElement();
            e.style.flexDirection = FlexDirection.Column;
            e.style.alignItems = Align.Stretch;
            foreach (var c in children) e.Add(c);
            return e;
        }

        public static VisualElement Row(params VisualElement[] children)
        {
            var e = new VisualElement();
            e.style.flexDirection = FlexDirection.Row;
            e.style.alignItems = Align.Center;
            foreach (var c in children) e.Add(c);
            return e;
        }

        public static VisualElement Space(float size)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = e.style.height = size;
            e.style.flexShrink = 0;
            return e;
        }

        // ---- type ------------------------------------------------------------------------------

        /// <summary>Baloo 2 ExtraBold with a hard drop shadow: titles, numbers, buttons.</summary>
        public static Label Title(string text, float size, Color? colour = null, TextAnchor align = TextAnchor.MiddleCenter, Color? shadow = null)
        {
            var l = Plain(text, size, colour ?? Ink, align);
            l.style.unityFontDefinition = Fonts.Title;
            var sc = shadow ?? TextShadow;
            if (sc.a > 0) l.style.textShadow = new TextShadow { offset = new Vector2(0, Mathf.Max(2, size * 0.07f)), blurRadius = 0, color = sc };
            return l;
        }

        /// <summary>Poppins: body text (semibold for names and labels).</summary>
        public static Label Body(string text, float size, Color? colour = null, bool semibold = false, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var l = Plain(text, size, colour ?? Ink, align);
            l.style.unityFontDefinition = semibold ? Fonts.Bold : Fonts.Body;
            return l;
        }

        /// <summary>The older one-call text helper: bold large text is a title, the rest is body.</summary>
        public static Label Text(string text, int size = 40, Color? colour = null, bool bold = false, TextAnchor align = TextAnchor.MiddleCenter)
        {
            return bold && size >= 44 ? Title(text, size, colour, align) : Body(text, size, colour, bold, align);
        }

        /// <summary>
        /// A title over several lines, set tight (about 1.08 line height). Baloo's own line
        /// box is 1.6 em, which makes a wrapped two-line name read as two separate items, and
        /// UI Toolkit has no line-height: each line is its own label, pulled up into the one above.
        /// </summary>
        public static VisualElement TitleLines(string text, float size, Color? colour = null, int maxChars = 16, TextAnchor align = TextAnchor.MiddleLeft, Color? shadow = null)
        {
            var box = Column().NoPick();
            box.style.alignItems = align == TextAnchor.MiddleCenter || align == TextAnchor.UpperCenter ? Align.Center : Align.FlexStart;
            var lines = Wrap(text ?? "", maxChars);
            for (int i = 0; i < lines.Count; i++)
            {
                var l = Title(lines[i], size, colour, align, shadow);
                l.style.whiteSpace = WhiteSpace.NoWrap;
                if (i > 0) l.style.marginTop = -size * 0.5f;
                box.Add(l);
            }
            return box;
        }

        /// <summary>Greedy word wrap by character count; a title never ends on a lone short word.</summary>
        public static System.Collections.Generic.List<string> Wrap(string text, int maxChars)
        {
            var lines = new System.Collections.Generic.List<string>();
            var words = text.Split(' ');
            string line = "";
            foreach (var w in words)
            {
                if (line.Length > 0 && line.Length + 1 + w.Length > maxChars)
                {
                    lines.Add(line);
                    line = w;
                }
                else line = line.Length == 0 ? w : line + " " + w;
            }
            if (line.Length > 0) lines.Add(line);
            // "Chennai District / Championship" rather than "Chennai District Championship / up"
            if (lines.Count > 1 && lines[lines.Count - 1].Length <= 3)
            {
                var prev = lines[lines.Count - 2];
                int cut = prev.LastIndexOf(' ');
                if (cut > 0)
                {
                    lines[lines.Count - 1] = prev.Substring(cut + 1) + " " + lines[lines.Count - 1];
                    lines[lines.Count - 2] = prev.Substring(0, cut);
                }
            }
            return lines;
        }

        /// <summary>Joins a sentence's last two words with a no-break space, so a paragraph never ends on an orphan.</summary>
        public static string NoOrphan(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            int i = text.TrimEnd().LastIndexOf(' ');
            return i > 0 ? text.Substring(0, i) + "\u00A0" + text.Substring(i + 1) : text;
        }

        static Label Plain(string text, float size, Color colour, TextAnchor align)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.color = colour;
            l.style.unityTextAlign = align;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        public static Label Icon(string name, float size, Color? colour = null) => Icons.Icon(name, size, colour ?? Ink);

        // ---- buttons ----------------------------------------------------------------------------

        public enum Look
        {
            Primary,
            Secondary,
            Danger,
            Claim,
            Disabled,
            Cream,
        }

        static string Sprite(Look look) => look switch
        {
            Look.Primary => "btn_primary",
            Look.Secondary => "btn_secondary",
            Look.Danger => "btn_danger",
            Look.Claim => "btn_claim",
            Look.Disabled => "btn_disabled",
            _ => "btn_cream",
        };

        public static Color LabelColour(Look look) => look == Look.Cream ? Brown : look == Look.Disabled ? Hex("#f0ebe6") : Color.white;

        public static Color LabelShadow(Look look) => look switch
        {
            Look.Primary => Hex("#8a3a00", 0.9f),
            Look.Secondary => Hex("#0b2a5a", 0.9f),
            Look.Danger => Hex("#5a0a04", 0.9f),
            Look.Claim => Hex("#144a0c", 0.9f),
            Look.Disabled => Hex("#3a332e", 0.8f),
            _ => Hex("#ffffff", 0.6f),
        };

        /// <summary>The kit's drawn 3D button: orange-gold primary, blue, red, green, cream or disabled.</summary>
        public static Button KitButton(string label, Action onClick, Look look = Look.Primary, string icon = null, float height = 150, float fontSize = 0)
        {
            // Every button is a full touch target, however compact the card it sits in.
            height = Mathf.Max(height, MinTouch);
            float s = height / 150f;
            var b = new TapButton(() =>
            {
                Feedback.Tap();
                onClick?.Invoke();
            });
            ResetBox(b);
            b.style.height = height;
            b.style.flexShrink = 0;
            b.style.paddingLeft = b.style.paddingRight = 40 * s;
            b.style.justifyContent = Justify.Center;
            b.style.alignItems = Align.Center;
            b.Skin(Sprite(look), s);
            var content = Row();
            content.pickingMode = PickingMode.Ignore;
            content.style.marginBottom = 14 * s; // sit on the face, above the lip
            content.style.justifyContent = Justify.Center;
            float fs = fontSize > 0 ? fontSize : height * 0.36f;
            if (icon != null)
            {
                var i = Icons.Icon(icon, fs * 1.15f, LabelColour(look));
                i.style.marginRight = string.IsNullOrEmpty(label) ? 0 : fs * 0.3f;
                if (look != Look.Cream) i.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = LabelShadow(look) };
                content.Add(i);
            }
            if (!string.IsNullOrEmpty(label))
            {
                // Every button speaks in capitals, primary or not, so a row of buttons reads as one.
                var t = Title(label.ToUpperInvariant(), fs, LabelColour(look), shadow: LabelShadow(look));
                t.style.whiteSpace = WhiteSpace.NoWrap;
                content.Add(t);
            }
            b.Add(content);
            if (look == Look.Disabled) b.SetEnabled(false);
            Tween.Pressable(b);
            return b;
        }

        /// <summary>A kit button whose label leads with a kit sprite (a coin for a price) instead of a glyph.</summary>
        public static Button SpriteButton(string label, string sprite, Action onClick, Look look = Look.Primary, float height = 150, float fontSize = 0)
        {
            var b = KitButton(label, onClick, look, null, height, fontSize);
            VisualElement content = null;
            foreach (var child in b.Children()) if (child.name != Kit.SkinLayer) content = child;
            if (content != null)
            {
                float fs = fontSize > 0 ? fontSize : height * 0.36f;
                var art = Kit.ImageWidth(sprite, fs * 1.35f);
                art.style.marginRight = fs * 0.3f;
                content.Insert(0, art);
            }
            return b;
        }

        /// <summary>The older call: primary is orange-gold, the rest cream.</summary>
        public static Button Button(string text, Action onClick, bool primary = true, int size = 44)
        {
            var b = KitButton(text, onClick, primary ? Look.Primary : Look.Cream, null, Mathf.Round(size * 3.2f), size * 1.15f);
            b.Margin(10, 0);
            return b;
        }

        /// <summary>A round icon button (pause, close, settings, plus).</summary>
        public static Button IconButton(string icon, Action onClick, string disc = "wood", float size = 112)
        {
            float s = size / 120f;
            // A disc drawn smaller than a fingertip still answers a 120 px touch around it.
            var b = new TapButton(() =>
            {
                Feedback.Tap();
                onClick?.Invoke();
            });
            ResetBox(b);
            b.style.width = b.style.height = size;
            b.style.flexShrink = 0;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.Skin("disc_" + disc, s);
            var glyph = Icons.Icon(icon, size * 0.52f, disc == "cream" ? Brown : Color.white);
            glyph.style.marginBottom = 10 * s;
            glyph.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
            b.Add(glyph);
            Tween.Pressable(b, 0.92f);
            return b;
        }

        /// <summary>An option pill: selected ones are raised orange, the rest sunk.</summary>
        public static Button Chip(string text, bool selected, Action onClick, int size = 36)
        {
            float h = Mathf.Max(size * 2.5f, MinTouch);
            var b = new TapButton(() =>
            {
                Feedback.Tap();
                onClick?.Invoke();
            });
            ResetBox(b);
            b.style.height = h;
            b.style.flexGrow = 1;
            b.style.flexBasis = 0;
            b.style.justifyContent = Justify.Center;
            b.style.alignItems = Align.Center;
            b.Margin(8, 6);
            float s = h / 88f;
            if (selected) b.Skin("seg_on", s);
            else b.Skin("well", h / 100f);
            // Selected is a cream pill with brown text: the orange bevel belongs to the screen's one call to action.
            var t = Title(text, size * 1.05f, selected ? Brown : Muted, shadow: selected ? Hex("#ffffff", 0.5f) : new Color(0, 0, 0, 0));
            // Every label sits on the raised face (above its lip), selected or not, so a row's baselines match.
            t.style.marginBottom = 8 * s;
            t.style.whiteSpace = WhiteSpace.NoWrap;
            b.Add(t);
            Tween.Pressable(b);
            return b;
        }

        /// <summary>A segmented control on a sunk track; pick is called with the new index.</summary>
        public static VisualElement Segmented(string[] options, int selected, Action<int> pick, float height = 120, float fontSize = 40) =>
            Segmented(options, selected, pick, out _, out _, height, fontSize);

        /// <summary>
        /// The same control, which code can also move: <paramref name="select"/> marks a segment
        /// without calling pick, for a choice another picker has just changed, and
        /// <paramref name="dim"/> greys one out that another choice rules out. A dimmed segment
        /// still takes a tap, so picking it can change that other choice.
        /// </summary>
        public static VisualElement Segmented(string[] options, int selected, Action<int> pick, out Action<int> select, out Action<int, bool> dim,
            float height = 120, float fontSize = 40)
        {
            height = Mathf.Max(height, MinTouch);
            var track = Row();
            track.Skin("seg_track", height / 104f);
            track.style.height = height;
            track.style.flexShrink = 0;
            track.Pad(8, 8);
            var skins = new VisualElement[options.Length];
            var labels = new Label[options.Length];
            var dimmed = new bool[options.Length];
            int current = selected;
            void Mark(int index)
            {
                current = index;
                for (int i = 0; i < options.Length; i++)
                {
                    bool on = i == index;
                    skins[i].style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                    labels[i].style.color = on ? Brown : dimmed[i] ? Dim : Muted;
                    labels[i].style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = on ? Hex("#ffffff", 0.5f) : new Color(0, 0, 0, 0) };
                    // The same lift for every segment: the selected pill's face sits above its lip,
                    // and unselected labels share that baseline instead of the track's centre.
                    labels[i].style.marginBottom = 8 * (height - 16) / 88f;
                }
            }
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                var seg = new TapButton(() =>
                {
                    Feedback.Tap();
                    Mark(index);
                    pick(index);
                });
                ResetBox(seg);
                seg.style.flexGrow = 1;
                seg.style.flexBasis = 0;
                seg.style.height = height - 16;
                seg.style.justifyContent = Justify.Center;
                seg.style.alignItems = Align.Center;
                seg.Skin("seg_on", (height - 16) / 88f);
                skins[i] = Kit.SkinOf(seg);
                labels[i] = Title(options[i], fontSize, Muted);
                labels[i].style.whiteSpace = WhiteSpace.NoWrap;
                seg.Add(labels[i]);
                track.Add(seg);
            }
            Mark(selected);
            select = Mark;
            dim = (index, off) =>
            {
                if (index < 0 || index >= options.Length || dimmed[index] == off) return;
                dimmed[index] = off;
                Mark(current);
            };
            return track;
        }

        /// <summary>An on/off switch.</summary>
        public static VisualElement Toggle(bool on, Action<bool> changed)
        {
            bool state = on;
            TapButton t = null;
            t = new TapButton(() =>
            {
                Feedback.Tap();
                state = !state;
                t.Skin(state ? "toggle_on" : "toggle_off");
                changed(state);
            });
            ResetBox(t);
            t.style.width = 150;
            t.style.height = 84;
            t.style.flexShrink = 0;
            t.Skin(state ? "toggle_on" : "toggle_off");
            return t;
        }

        static void ResetBox(VisualElement b)
        {
            b.style.backgroundColor = Color.clear;
            b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.paddingTop = b.style.paddingBottom = 0;
        }

        // ---- surfaces --------------------------------------------------------------------------

        public const string SheetClass = "carrom-sheet";

        /// <summary>A bottom sheet: lacquered wood with a gold top lip, sliding up when shown.</summary>
        public static VisualElement Sheet()
        {
            var s = new Kit.Surface("sheet");
            s.AddToClassList(SheetClass);
            s.style.position = Position.Absolute;
            s.style.left = s.style.right = s.style.bottom = 0;
            s.Pad(64, 56);
            s.style.paddingBottom = 80;
            return s;
        }

        /// <summary>A dark wood card for grouped content.</summary>
        public static VisualElement Card() => new Kit.Surface("card").Pad(40);

        /// <summary>The gold-rimmed dialog panel.</summary>
        public static VisualElement Dialog() => new Kit.Surface("panel").Pad(56, 48);

        /// <summary>A 0..1 slider: the gold rail with a striker for a thumb.</summary>
        public static VisualElement Slider(float value, Action<float> changed, out Action<float> set)
        {
            var track = new VisualElement();
            track.style.height = 150;
            track.style.justifyContent = Justify.Center;
            track.style.marginLeft = track.style.marginRight = 70; // the thumb overhangs the ends
            var rail = new VisualElement { pickingMode = PickingMode.Ignore };
            rail.style.height = 70;
            rail.style.marginLeft = rail.style.marginRight = -70;
            rail.Skin("slider_track");
            var chevrons = Row(Icon("chevron_left", 54, Hex("#ffd06a", 0.55f)), Space(0).Grow(), Icon("chevron_right", 54, Hex("#ffd06a", 0.55f)));
            chevrons.style.position = Position.Absolute;
            chevrons.style.left = chevrons.style.right = 8;
            chevrons.style.top = 8;
            chevrons.pickingMode = PickingMode.Ignore;
            rail.Add(chevrons);
            var thumb = Kit.ImageWidth("striker", 140);
            thumb.style.position = Position.Absolute;
            thumb.style.top = 5;
            track.Add(rail);
            track.Add(thumb);
            void Place(float v)
            {
                thumb.style.left = new Length(Mathf.Clamp01(v) * 100f, LengthUnit.Percent);
                thumb.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            }
            set = Place;
            Place(value);
            bool dragging = false;
            void Report(Vector2 local)
            {
                float v = Mathf.Clamp01(local.x / Mathf.Max(1, track.layout.width));
                Place(v);
                changed(v);
            }
            track.RegisterCallback<PointerDownEvent>(e =>
            {
                dragging = true;
                track.CapturePointer(e.pointerId);
                Report(e.localPosition);
                Tween.Scale(thumb, 1f, 1.1f, 120, Ease.OutBack);
                e.StopPropagation();
            });
            track.RegisterCallback<PointerMoveEvent>(e => { if (dragging) Report(e.localPosition); });
            void Let(int pointerId)
            {
                if (!dragging) return;
                dragging = false;
                track.ReleasePointer(pointerId);
                Tween.Scale(thumb, 1.1f, 1f, 160, Ease.OutBack);
            }
            track.RegisterCallback<PointerUpEvent>(e => Let(e.pointerId));
            // A touch the OS takes back (the shade, a call) ends with a cancel, not a lift: left
            // dragging, the next finger to cross the track moved the striker on its own.
            track.RegisterCallback<PointerCancelEvent>(e => Let(e.pointerId));
            return track;
        }
    }

    /// <summary>
    /// A button whose touch area is at least <see cref="Ui.MinTouch"/> on each axis, however
    /// small it is drawn. An invisible child reaches past the edges (picking only visits an
    /// element whose bounds, children included, hold the point), and ContainsPoint answers
    /// for that whole area, so both the pick and the click's release test see it.
    /// </summary>
    public sealed class TapButton : Button
    {
        readonly VisualElement _reach;
        float _dx, _dy;

        public TapButton(Action onClick) : base(onClick)
        {
            text = "";
            _reach = new VisualElement { name = "tap-reach", pickingMode = PickingMode.Ignore };
            _reach.style.position = Position.Absolute;
            hierarchy.Add(_reach);
            RegisterCallback<GeometryChangedEvent>(_ => Reach());
        }

        /// <summary>How far the touch area reaches past the drawn edges, sideways and up/down.</summary>
        public Vector2 Slop => new Vector2(_dx, _dy);

        void Reach()
        {
            var r = layout;
            if (float.IsNaN(r.width) || float.IsNaN(r.height)) return;
            _dx = Mathf.Max(0, (Ui.MinTouch - r.width) / 2);
            _dy = Mathf.Max(0, (Ui.MinTouch - r.height) / 2);
            _reach.style.left = _reach.style.right = -_dx;
            _reach.style.top = _reach.style.bottom = -_dy;
        }

        public override bool ContainsPoint(Vector2 localPoint)
        {
            var r = layout;
            return localPoint.x >= -_dx && localPoint.x <= r.width + _dx && localPoint.y >= -_dy && localPoint.y <= r.height + _dy;
        }
    }

    /// <summary>Taps click, and fail silently: sound is decoration only.</summary>
    static class Feedback
    {
        public static void Tap()
        {
            try
            {
                var app = App.Instance;
                if (app != null && app.Sound != null) app.Sound.Play(Sfx.Tap, 0.55f);
            }
            catch (Exception)
            {
                // a missing sound is never worth a broken button
            }
        }
    }
}
