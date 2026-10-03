// The arena the board floats in, as the leading games stage it: a lamp's
// glow in the theme's colour centred just above the board's top edge,
// falling to a dark edge, a soft vignette toward the screen's corners, a
// trace of fine noise, and under the board a real drop shadow that fades
// out over about 90 px.
//
// Painted in display colours and turned into scene colours by Grade, into a
// half-float texture: a smooth gradient in 8 bits banded into rings across a
// phone's screen. It is laid out in screen terms (up is up the screen), and
// BoardView turns the quad it is drawn on with the view.
//
// Pure arithmetic: safe on any thread.
using System;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class Arena
    {
        /// <summary>What the texture covers, metres from the board's centre along the screen (x right, y up): past every screen shape's edges.</summary>
        public const float Left = -0.66f, Right = 0.66f, Bottom = -1.16f, Top = 1.06f;
        public const int Width = 192, Height = 320;

        /// <summary>The lamp's centre: just above the board's top edge.</summary>
        public static readonly Vector2 GlowCentre = new Vector2(0f, FrameShape.OuterHalf + 0.035f);
        /// <summary>The glow's reach: about three quarters of a phone screen's width.</summary>
        public const float GlowRadius = 0.6f;
        /// <summary>The drop shadow lies this far down the screen from the board…</summary>
        public const float ShadowDrop = 0.02f;
        /// <summary>…and fades out over this (about 90 px on a 1080-wide phone).</summary>
        public const float ShadowFade = 0.067f;

        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }

        /// <summary>The display colour (sRGB) of the arena at screen-aligned point <paramref name="p"/> (metres from the board's centre).</summary>
        public static Color At(BoardTheme theme, Vector2 p)
        {
            Color glow = theme.Glow, edge = theme.Edge, shadow = theme.Shadow;
            float d = (p - GlowCentre).magnitude / GlowRadius;
            // A lamp: full near its centre, falling off smoothly, a little light left far out.
            float lamp = (float)Math.Exp(-d * d * 1.7f) * 0.92f + 0.08f * (float)Math.Exp(-d * 0.6f);
            var c = Color.Lerp(edge, glow, lamp);
            // A second, fainter pool of light low on the screen, under the striker's
            // controls: the band below the board was a flat dark field.
            var low = new Vector2(0f, -FrameShape.OuterHalf - 0.36f);
            float dl = (p - low).magnitude / 0.5f;
            c = Color.Lerp(c, glow, 0.27f * (float)Math.Exp(-dl * dl * 1.6f));
            // The screen's corners, a touch darker still.
            float vx = p.x / 0.5f, vy = (p.y + 0.05f) / 1.0f;
            float vignette = Smooth(0.7f, 1.45f, (float)Math.Sqrt(vx * vx + vy * vy));
            c = Color.Lerp(c, Color.Lerp(edge, Color.black, 0.35f), vignette * 0.6f);
            // Under the board: its shadow, dropped a little down the screen.
            float sd = ProceduralTextures.Silhouette(new Vector2(p.x, p.y + ShadowDrop));
            float under = 1f - Smooth(-0.012f, ShadowFade, sd);
            c = Color.Lerp(c, shadow, 0.94f * under * under);
            c.a = 1f;
            return c;
        }

        /// <summary>
        /// The texture's texels, linear scene colours as RGBA floats, row by
        /// row from the bottom of the screen: what <paramref name="theme"/>'s
        /// arena shows on screen under the stated tier.
        /// </summary>
        public static float[] Paint(BoardTheme theme, bool graded)
        {
            var data = new float[Width * Height * 4];
            for (int y = 0; y < Height; y++)
            {
                float py = Bottom + (y + 0.5f) / Height * (Top - Bottom);
                for (int x = 0; x < Width; x++)
                {
                    float px = Left + (x + 0.5f) / Width * (Right - Left);
                    // A trace of fine noise (about a level of 8-bit colour) breaks up the
                    // bands a slow dark gradient makes where nothing dithers it (Low).
                    var c = At(theme, new Vector2(px, py));
                    float grain = (Hash(x, y) - 0.5f) * (1.6f / 255f);
                    c = new Color(c.r + grain, c.g + grain, c.b + grain, 1f);
                    var s = Grade.Scene(c, graded);
                    int i = (y * Width + x) * 4;
                    data[i] = s.x;
                    data[i + 1] = s.y;
                    data[i + 2] = s.z;
                    data[i + 3] = 1f;
                }
            }
            return data;
        }

        /// <summary>A repeatable value in [0, 1) for texel (x, y).</summary>
        static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        /// <summary>The camera's clear colour for screens wider than the arena: its darkest edge, as a material colour.</summary>
        public static Color Clear(BoardTheme theme) => Grade.Paint(Color.Lerp(theme.Edge, Color.black, 0.2f));
    }
}
