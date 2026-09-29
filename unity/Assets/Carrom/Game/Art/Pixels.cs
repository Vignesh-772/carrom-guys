// A CPU canvas for procedural textures: plain Color32 pixels that can be
// filled on a worker thread and uploaded to a Texture2D on the main thread.
using System;
using UnityEngine;

namespace Carrom.Game.Art
{
    public sealed class Pixels
    {
        public readonly int Size;
        public readonly Color32[] Data;

        public Pixels(int size)
        {
            Size = size;
            Data = new Color32[size * size];
        }

        public void Fill(Func<float, float, Color32> shader)
        {
            for (int y = 0; y < Size; y++)
            {
                float v = (y + 0.5f) / Size;
                for (int x = 0; x < Size; x++)
                    Data[y * Size + x] = shader((x + 0.5f) / Size, v);
            }
        }

        /// <summary>Alpha-blend <paramref name="c"/> over a pixel with coverage <paramref name="a"/> (0–1).</summary>
        public void Blend(int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= Size || y >= Size || a <= 0) return;
            a = Math.Min(1f, a * (c.a / 255f));
            ref Color32 p = ref Data[y * Size + x];
            p.r = (byte)(p.r + (c.r - p.r) * a);
            p.g = (byte)(p.g + (c.g - p.g) * a);
            p.b = (byte)(p.b + (c.b - p.b) * a);
        }

        /// <summary>
        /// Paint every pixel whose centre lies within the shape, with a one-pixel
        /// antialiased edge. <paramref name="distance"/> is a signed distance in
        /// UV units (negative inside); <paramref name="bounds"/> limits the scan.
        /// </summary>
        public void Shape(Rect bounds, Func<float, float, float> distance, Color32 c)
        {
            float px = 1f / Size;
            int x0 = Math.Max(0, (int)(bounds.xMin * Size) - 2), x1 = Math.Min(Size - 1, (int)(bounds.xMax * Size) + 2);
            int y0 = Math.Max(0, (int)(bounds.yMin * Size) - 2), y1 = Math.Min(Size - 1, (int)(bounds.yMax * Size) + 2);
            for (int y = y0; y <= y1; y++)
            {
                float v = (y + 0.5f) / Size;
                for (int x = x0; x <= x1; x++)
                {
                    float d = distance((x + 0.5f) / Size, v);
                    float coverage = Mathf.Clamp01(0.5f - d / px);
                    if (coverage > 0) Blend(x, y, c, coverage);
                }
            }
        }

        public void Ring(Vector2 centre, float radius, float width, Color32 c)
        {
            float r = radius + width;
            Shape(new Rect(centre.x - r, centre.y - r, 2 * r, 2 * r),
                (u, v) => Math.Abs(Vector2.Distance(new Vector2(u, v), centre) - radius) - width / 2, c);
        }

        public void Disc(Vector2 centre, float radius, Color32 c)
        {
            Shape(new Rect(centre.x - radius, centre.y - radius, 2 * radius, 2 * radius),
                (u, v) => Vector2.Distance(new Vector2(u, v), centre) - radius, c);
        }

        public void Line(Vector2 a, Vector2 b, float width, Color32 c)
        {
            var min = Vector2.Min(a, b) - Vector2.one * width;
            var max = Vector2.Max(a, b) + Vector2.one * width;
            Shape(Rect.MinMaxRect(min.x, min.y, max.x, max.y), (u, v) => SegmentDistance(new Vector2(u, v), a, b) - width / 2, c);
        }

        static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-9f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        public Texture2D ToTexture(string name, bool linear = false)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            tex.SetPixels32(Data);
            tex.Apply(true, true);
            return tex;
        }
    }
}
