// A CPU canvas for procedural textures: plain Color32 pixels that can be
// filled on a worker thread and uploaded to a Texture2D on the main thread.
// The mip chain is built here too, on the same worker, so the main thread
// only copies finished levels to the GPU: Apply(updateMipmaps: true) on a
// 4096² board took long enough to drop frames.
using System;
using UnityEngine;

namespace Carrom.Game.Art
{
    public sealed class Pixels
    {
        public readonly int Size;
        public readonly Color32[] Data;

        /// <summary>Levels 1..n (level 0 is <see cref="Data"/>), once <see cref="BuildMips"/> has run.</summary>
        public Color32[][] Mips { get; private set; }

        /// <summary>Holds non-colour data (normals, gloss): uploaded as a linear texture.</summary>
        public bool Linear;

        public Pixels(int size)
        {
            Size = size;
            Data = new Color32[size * size];
        }

        public Pixels(int size, Color32[] data)
        {
            if (data.Length != size * size) throw new ArgumentException("pixel count does not match size");
            Size = size;
            Data = data;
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

        /// <summary>Bilinear sample at UV (clamped), as floats 0–255.</summary>
        public void Sample(float u, float v, out float r, out float g, out float b)
        {
            float fx = u * Size - 0.5f, fy = v * Size - 0.5f;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = Math.Min(Size - 1, Math.Max(0, x0 + 1)), y1 = Math.Min(Size - 1, Math.Max(0, y0 + 1));
            x0 = Math.Min(Size - 1, Math.Max(0, x0));
            y0 = Math.Min(Size - 1, Math.Max(0, y0));
            Color32 a = Data[y0 * Size + x0], bb = Data[y0 * Size + x1], c = Data[y1 * Size + x0], d = Data[y1 * Size + x1];
            float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
            r = a.r * w00 + bb.r * w10 + c.r * w01 + d.r * w11;
            g = a.g * w00 + bb.g * w10 + c.g * w01 + d.g * w11;
            b = a.b * w00 + bb.b * w10 + c.b * w01 + d.b * w11;
        }

        /// <summary>When set, every blend also records its coverage here (the most a pixel was painted): an inlay is shaded from it afterwards.</summary>
        public byte[] Mask;

        /// <summary>Alpha-blend <paramref name="c"/> over a pixel with coverage <paramref name="a"/> (0–1).</summary>
        public void Blend(int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= Size || y >= Size || a <= 0) return;
            a = Math.Min(1f, a * (c.a / 255f));
            if (Mask != null)
            {
                byte m = (byte)(a * 255f + 0.5f);
                if (m > Mask[y * Size + x]) Mask[y * Size + x] = m;
            }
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
            // The distance is a true (1-Lipschitz) distance, so one sample at a
            // tile's centre says whether the whole tile is outside, inside, or
            // on the edge; only edge tiles are shaded per pixel. A 4096² board's
            // markings cost what their outlines cost, not their bounding boxes.
            const int tile = 8;
            float px = 1f / Size;
            float reach = (tile * 0.7072f + 1f) * px;
            int x0 = Math.Max(0, (int)(bounds.xMin * Size) - 2), x1 = Math.Min(Size - 1, (int)(bounds.xMax * Size) + 2);
            int y0 = Math.Max(0, (int)(bounds.yMin * Size) - 2), y1 = Math.Min(Size - 1, (int)(bounds.yMax * Size) + 2);
            for (int ty = y0; ty <= y1; ty += tile)
            {
                int tyEnd = Math.Min(y1, ty + tile - 1);
                for (int tx = x0; tx <= x1; tx += tile)
                {
                    int txEnd = Math.Min(x1, tx + tile - 1);
                    float cd = distance((tx + txEnd + 1) * 0.5f / Size, (ty + tyEnd + 1) * 0.5f / Size);
                    if (cd > reach) continue;
                    bool inside = cd < -reach;
                    for (int y = ty; y <= tyEnd; y++)
                    {
                        float v = (y + 0.5f) / Size;
                        for (int x = tx; x <= txEnd; x++)
                        {
                            if (inside)
                            {
                                Blend(x, y, c, 1f);
                                continue;
                            }
                            float d = distance((x + 0.5f) / Size, v);
                            float coverage = Mathf.Clamp01(0.5f - d / px);
                            if (coverage > 0) Blend(x, y, c, coverage);
                        }
                    }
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

        public static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-9f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        static float[] _toLinear;
        static byte[] _toSrgb;

        static void Tables()
        {
            if (_toSrgb != null) return;
            var lin = new float[256];
            for (int i = 0; i < 256; i++)
            {
                double c = i / 255.0;
                lin[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
            }
            var srgb = new byte[4096];
            for (int i = 0; i < 4096; i++)
            {
                double l = i / 4095.0;
                double c = l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
                srgb[i] = (byte)Math.Round(Math.Max(0, Math.Min(1, c)) * 255);
            }
            _toLinear = lin;
            _toSrgb = srgb;
        }

        /// <summary>
        /// Build the mip chain down to 1×1 with a 2×2 box filter — in linear
        /// light for colour, so thin dark lines fade into the wood instead of
        /// thickening at a distance. Safe on a worker thread.
        /// </summary>
        public void BuildMips()
        {
            if ((Size & (Size - 1)) != 0) throw new InvalidOperationException("mips need a power-of-two size");
            bool srgb = !Linear;
            if (srgb) Tables();
            int levels = 0;
            for (int s = Size; s > 1; s >>= 1) levels++;
            var mips = new Color32[levels][];
            var src = Data;
            int size = Size;
            for (int l = 0; l < levels; l++)
            {
                int half = size >> 1;
                var dst = new Color32[half * half];
                for (int y = 0; y < half; y++)
                {
                    int row0 = 2 * y * size, row1 = row0 + size;
                    for (int x = 0; x < half; x++)
                    {
                        Color32 a = src[row0 + 2 * x], b = src[row0 + 2 * x + 1], c = src[row1 + 2 * x], d = src[row1 + 2 * x + 1];
                        if (srgb)
                        {
                            var t = _toLinear;
                            dst[y * half + x] = new Color32(
                                _toSrgb[(int)((t[a.r] + t[b.r] + t[c.r] + t[d.r]) * (4095f / 4f) + 0.5f)],
                                _toSrgb[(int)((t[a.g] + t[b.g] + t[c.g] + t[d.g]) * (4095f / 4f) + 0.5f)],
                                _toSrgb[(int)((t[a.b] + t[b.b] + t[c.b] + t[d.b]) * (4095f / 4f) + 0.5f)],
                                (byte)((a.a + b.a + c.a + d.a + 2) >> 2));
                        }
                        else
                        {
                            dst[y * half + x] = new Color32(
                                (byte)((a.r + b.r + c.r + d.r + 2) >> 2),
                                (byte)((a.g + b.g + c.g + d.g + 2) >> 2),
                                (byte)((a.b + b.b + c.b + d.b + 2) >> 2),
                                (byte)((a.a + b.a + c.a + d.a + 2) >> 2));
                        }
                    }
                }
                mips[l] = dst;
                src = dst;
                size = half;
            }
            Mips = mips;
        }

        /// <summary>Upload to a new texture. Main thread only.</summary>
        public Texture2D ToTexture(string name, bool linear = false)
        {
            linear |= Linear;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            if (Mips != null && Mips.Length == tex.mipmapCount - 1)
            {
                tex.SetPixelData(Data, 0);
                for (int l = 0; l < Mips.Length; l++) tex.SetPixelData(Mips[l], l + 1);
                tex.Apply(false, true);
            }
            else
            {
                tex.SetPixels32(Data);
                tex.Apply(true, true);
            }
            return tex;
        }
    }
}
