// A small UI kit for UI Toolkit, built in code: no UXML, no USS, no theme
// asset. Every style is set here, so a screen looks the same whether or not
// a theme happened to be imported, and the whole UI can be reviewed as code.
// Sizes are in reference pixels of a 1080-wide portrait panel.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Ui
    {
        public static readonly Color Ink = new Color(0.98f, 0.94f, 0.86f);
        public static readonly Color Muted = new Color(0.86f, 0.78f, 0.66f);
        public static readonly Color Panel = new Color(0.16f, 0.09f, 0.05f, 0.94f);
        public static readonly Color PanelLight = new Color(0.27f, 0.16f, 0.09f, 0.96f);
        public static readonly Color Accent = new Color(0.93f, 0.55f, 0.13f);
        public static readonly Color AccentDark = new Color(0.64f, 0.33f, 0.06f);
        public static readonly Color Good = new Color(0.36f, 0.72f, 0.36f);
        public static readonly Color Bad = new Color(0.86f, 0.28f, 0.22f);
        public static readonly Color Scrim = new Color(0, 0, 0, 0.45f);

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

        public static Label Text(string text, int size = 40, Color? colour = null, bool bold = false, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.color = colour ?? Ink;
            l.style.unityTextAlign = align;
            l.style.whiteSpace = WhiteSpace.Normal;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        public static Button Button(string text, Action onClick, bool primary = true, int size = 44)
        {
            var b = new Button(() => onClick?.Invoke()) { text = text };
            b.style.height = size * 2.6f;
            b.style.fontSize = size;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.color = primary ? new Color(0.18f, 0.09f, 0.02f) : Ink;
            b.style.backgroundColor = primary ? Accent : PanelLight;
            b.style.borderBottomWidth = 6;
            b.style.borderTopWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 0;
            b.style.borderBottomColor = primary ? AccentDark : new Color(0.1f, 0.05f, 0.02f);
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.Round(size * 0.6f).Margin(14, 0);
            return b;
        }

        /// <summary>A pill that shows whether it is selected; used for options.</summary>
        public static Button Chip(string text, bool selected, Action onClick, int size = 36)
        {
            var b = Button(text, onClick, selected, size);
            b.style.height = size * 2.2f;
            b.style.flexGrow = 1;
            b.Margin(8, 8);
            if (!selected) b.style.backgroundColor = new Color(0.22f, 0.13f, 0.07f, 0.95f);
            return b;
        }

        /// <summary>A rounded card that sits at the bottom of the screen.</summary>
        public static VisualElement Sheet()
        {
            var s = Column().Bg(Panel).Pad(48);
            s.style.borderTopLeftRadius = s.style.borderTopRightRadius = 56;
            s.style.position = Position.Absolute;
            s.style.left = s.style.right = s.style.bottom = 0;
            s.style.paddingBottom = 72;
            return s;
        }

        public static VisualElement Card()
        {
            return Column().Bg(Panel).Pad(40).Round(48);
        }

        /// <summary>A 0..1 slider built from two boxes (themes are not assumed).</summary>
        public static VisualElement Slider(float value, Action<float> changed, out Action<float> set)
        {
            var track = new VisualElement();
            track.style.height = 96;
            track.style.justifyContent = Justify.Center;
            var line = new VisualElement().Bg(new Color(1, 1, 1, 0.25f)).Round(8);
            line.style.height = 16;
            line.pickingMode = PickingMode.Ignore;
            var thumb = new VisualElement().Bg(Ink).Round(40);
            thumb.style.width = thumb.style.height = 80;
            thumb.style.position = Position.Absolute;
            thumb.style.borderBottomWidth = 6;
            thumb.style.borderBottomColor = Muted;
            thumb.pickingMode = PickingMode.Ignore;
            track.Add(line);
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
            track.RegisterCallback<PointerDownEvent>(e => { dragging = true; track.CapturePointer(e.pointerId); Report(e.localPosition); e.StopPropagation(); });
            track.RegisterCallback<PointerMoveEvent>(e => { if (dragging) Report(e.localPosition); });
            track.RegisterCallback<PointerUpEvent>(e => { dragging = false; track.ReleasePointer(e.pointerId); });
            return track;
        }
    }
}
