// The "Sign in with Apple" button, drawn as Apple's Human Interface Guidelines
// ask of a custom one: Apple's logo and "Sign in with Apple" in white on black,
// both the same height, nothing else on it. The game's own kit look (wood,
// gold, a lip) is deliberately not used here; Apple reviews this button.
//
// The logo is Apple's mark, painted from its outline (an SVG path, 24 units
// square; the outline is Simple Icons' "apple", CC0) with Painter2D, like every
// other piece of art in the game, so no image file ships for it.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class AppleButton
    {
        public const string Label = "Sign in with Apple";

        /// <summary>A black button with Apple's logo and "Sign in with Apple". <paramref name="height"/> is at least a full touch target.</summary>
        public static Button Build(Action onClick, float height = 130)
        {
            height = Mathf.Max(height, Ui.MinTouch);
            var b = new TapButton(() =>
            {
                Feedback.Tap();
                onClick?.Invoke();
            });
            b.name = "sign-in-with-apple";
            b.style.height = height;
            b.style.flexShrink = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.justifyContent = Justify.Center;
            b.style.alignItems = Align.Center;
            b.style.backgroundColor = Color.black;
            b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.paddingLeft = b.style.paddingRight = height * 0.3f;
            b.Round(height * 0.22f);
            // Apple's proportions: the title about 43% of the button's height, the logo as tall as the title's capitals.
            float text = Mathf.Round(height * 0.36f);
            var logo = new AppleLogo(text * 1.05f, Color.white);
            logo.style.marginRight = text * 0.3f;
            logo.style.marginBottom = text * 0.12f;
            b.Add(logo);
            var title = Ui.Body(Label, text, Color.white, semibold: true);
            title.style.whiteSpace = WhiteSpace.NoWrap;
            title.pickingMode = PickingMode.Ignore;
            b.Add(title);
            Tween.Pressable(b);
            return b;
        }
    }

    /// <summary>Apple's logo, filled in one colour, at <c>size</c> high.</summary>
    public sealed class AppleLogo : VisualElement
    {
        /// <summary>Apple's mark in a 24-unit box (Simple Icons "apple", CC0).</summary>
        public const string Outline =
            "M12.152 6.896c-.948 0-2.415-1.078-3.96-1.04-2.04.027-3.91 1.183-4.961 3.014-2.117 3.675-.546 9.103 1.519 12.09 " +
            "1.013 1.454 2.208 3.09 3.792 3.039 1.52-.065 2.09-.987 3.935-.987 1.831 0 2.35.987 3.96.948 1.637-.026 2.676-1.48 " +
            "3.676-2.948 1.156-1.688 1.636-3.325 1.662-3.415-.039-.013-3.182-1.221-3.22-4.857-.026-3.04 2.48-4.494 2.597-4.559" +
            "-1.429-2.09-3.623-2.324-4.39-2.376-2-.156-3.675 1.09-4.61 1.09zM15.53 3.83c.843-1.012 1.4-2.427 1.245-3.83-1.207" +
            ".052-2.662.805-3.532 1.818-.78.896-1.454 2.338-1.273 3.714 1.338.104 2.715-.688 3.559-1.701";
        const float Box = 24;

        static List<SvgPath.Segment> _outline;
        readonly Color _colour;

        public AppleLogo(float size, Color colour)
        {
            _colour = colour;
            pickingMode = PickingMode.Ignore;
            style.width = style.height = size;
            style.flexShrink = 0;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width <= 0 || r.height <= 0) return;
            _outline ??= SvgPath.Parse(Outline);
            float scale = Mathf.Min(r.width, r.height) / Box;
            var origin = new Vector2(r.x + (r.width - Box * scale) / 2, r.y + (r.height - Box * scale) / 2);
            Vector2 At(Vector2 p) => origin + p * scale;
            var p2 = ctx.painter2D;
            p2.fillColor = _colour;
            p2.BeginPath();
            foreach (var s in _outline)
            {
                switch (s.Kind)
                {
                    case SvgPath.Kind.Move:
                        p2.MoveTo(At(s.To));
                        break;
                    case SvgPath.Kind.Line:
                        p2.LineTo(At(s.To));
                        break;
                    case SvgPath.Kind.Cubic:
                        p2.BezierCurveTo(At(s.C1), At(s.C2), At(s.To));
                        break;
                    case SvgPath.Kind.Close:
                        p2.ClosePath();
                        break;
                }
            }
            p2.Fill(FillRule.NonZero);
        }
    }

    /// <summary>
    /// Enough of SVG's path syntax for an icon outline: M, L, H, V, C, S and Z, absolute or
    /// relative, with numbers run together as SVG allows ("2.04.027" is 2.04 then .027).
    /// Everything comes out absolute, as moves, lines and cubic curves.
    /// </summary>
    public static class SvgPath
    {
        public enum Kind { Move, Line, Cubic, Close }

        public readonly struct Segment
        {
            public readonly Kind Kind;
            public readonly Vector2 C1, C2, To;

            public Segment(Kind kind, Vector2 c1, Vector2 c2, Vector2 to)
            {
                Kind = kind;
                C1 = c1;
                C2 = c2;
                To = to;
            }
        }

        public static List<Segment> Parse(string d)
        {
            var output = new List<Segment>();
            int i = 0;
            char command = ' ';
            var at = Vector2.zero;
            var start = Vector2.zero;
            var lastControl = Vector2.zero;
            bool lastWasCubic = false;
            while (true)
            {
                Skip(d, ref i);
                if (i >= d.Length) break;
                if (char.IsLetter(d[i])) command = d[i++];
                else if (command == ' ') throw new FormatException($"path data starts without a command at {i}");
                bool rel = char.IsLower(command);
                var origin = rel ? at : Vector2.zero;
                switch (char.ToUpperInvariant(command))
                {
                    case 'M':
                        at = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        start = at;
                        output.Add(new Segment(Kind.Move, at, at, at));
                        // Pairs after a move's first are lines, as SVG says.
                        command = rel ? 'l' : 'L';
                        lastWasCubic = false;
                        break;
                    case 'L':
                        at = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        output.Add(new Segment(Kind.Line, at, at, at));
                        lastWasCubic = false;
                        break;
                    case 'H':
                        at = new Vector2((rel ? at.x : 0) + Number(d, ref i), at.y);
                        output.Add(new Segment(Kind.Line, at, at, at));
                        lastWasCubic = false;
                        break;
                    case 'V':
                        at = new Vector2(at.x, (rel ? at.y : 0) + Number(d, ref i));
                        output.Add(new Segment(Kind.Line, at, at, at));
                        lastWasCubic = false;
                        break;
                    case 'C':
                    {
                        var c1 = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        var c2 = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        var to = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        output.Add(new Segment(Kind.Cubic, c1, c2, to));
                        lastControl = c2;
                        at = to;
                        lastWasCubic = true;
                        break;
                    }
                    case 'S':
                    {
                        // The first control mirrors the last curve's second, or sits on the point.
                        var c1 = lastWasCubic ? at * 2 - lastControl : at;
                        var c2 = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        var to = origin + new Vector2(Number(d, ref i), Number(d, ref i));
                        output.Add(new Segment(Kind.Cubic, c1, c2, to));
                        lastControl = c2;
                        at = to;
                        lastWasCubic = true;
                        break;
                    }
                    case 'Z':
                        output.Add(new Segment(Kind.Close, start, start, start));
                        at = start;
                        lastWasCubic = false;
                        command = ' ';
                        break;
                    default:
                        throw new FormatException($"path command '{command}' is not supported");
                }
            }
            return output;
        }

        static void Skip(string d, ref int i)
        {
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
        }

        static float Number(string d, ref int i)
        {
            Skip(d, ref i);
            int from = i;
            if (i < d.Length && (d[i] == '-' || d[i] == '+')) i++;
            bool dot = false, digits = false;
            while (i < d.Length)
            {
                char c = d[i];
                if (char.IsDigit(c)) digits = true;
                else if (c == '.' && !dot) dot = true;
                else break;
                i++;
            }
            if (i < d.Length && (d[i] == 'e' || d[i] == 'E') && digits)
            {
                i++;
                if (i < d.Length && (d[i] == '-' || d[i] == '+')) i++;
                while (i < d.Length && char.IsDigit(d[i])) i++;
            }
            if (!digits) throw new FormatException($"a number was expected at {from}");
            return float.Parse(d.Substring(from, i - from), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
