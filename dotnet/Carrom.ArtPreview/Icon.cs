// The app icon, painted from the game's own art: the classic board's veneer
// and markings, the opening rosette and the striker, close up. Store icons
// must be image files (Xcode's asset catalog and Android's mipmaps are built
// from them at export), so the output is committed under
// unity/Assets/Carrom/Icons/ — the one deliberate exception to "art is
// generated, not shipped". Rerun this after changing the board, coin or
// striker painters:
//
//   dotnet run --project dotnet/Carrom.ArtPreview -c Release -- icon
//
// Three files: icon-1024.png (opaque RGB: the App Store refuses an icon with
// alpha; also iOS's home screen and Android's legacy icon), and the two layers
// of Android's adaptive icon: icon-background-1024.png (the veneer alone) and
// icon-foreground-1024.png (the pieces and their shadows on transparent).
// Android masks an adaptive icon to its middle 66% (72 of 108 dp), so every
// piece sits inside that circle; iOS shows the whole square, rounded.
using System;
using System.IO;
using Carrom.Core;
using Carrom.Game.Art;
using UnityEngine;

static class Icon
{
    const int Out = 1024;
    // How much finer than the output the board is painted, so the downsample is clean.
    const int Supersample = 4;
    // The board painted at this size covers its 740 mm; the icon shows a 440 mm window of it.
    const int BoardPx = 4096;
    const float WindowMm = 440f, CentreYMm = -12f;
    // Where the striker stands for the picture: lined up just under the rosette, not on
    // the baseline, so the icon reads as a carrom board at 60 px and fits Android's mask.
    const float StrikerYMm = -128f;

    public static void Run(string root, string outDir)
    {
        var maple = Program.LoadMaple(root);
        if (maple == null) Console.WriteLine("note: build/art-src/maple_2k.rgba missing, painting on the procedural veneer (see the .csproj)");
        var theme = BoardThemes.Get(BoardThemes.Default);
        var coins = Skins.Coins(theme.CoinSet);

        var board = ProceduralTextures.BoardSurface(BoardPx, theme, maple);
        // The pieces go on their own layer, so Android can float them over the board.
        var pieces = new Pixels(BoardPx);
        var white = ProceduralTextures.Coin(512, coins, Kind.White, 3).Albedo;
        var black = ProceduralTextures.Coin(512, coins, Kind.Black, 5).Albedo;
        var queen = ProceduralTextures.Coin(512, coins, Kind.Queen, 9).Albedo;
        var striker = ProceduralTextures.Striker(512, Skins.Striker(Skins.DefaultStriker)).Albedo;
        var state = new GameState(new GameConfig(Mode.Freestyle, 2));
        for (int id = 1; id < Layout.BodyCount; id++) Shadow(pieces, state.Pieces[id].X, state.Pieces[id].Y, Params.CoinRadius);
        long sy = Fixed.Mm((int)StrikerYMm);
        Shadow(pieces, 0, sy, Params.StrikerRadius);
        for (int id = 1; id < Layout.BodyCount; id++)
        {
            var tex = Layout.KindOf(id) switch { Kind.White => white, Kind.Black => black, _ => queen };
            Disc(pieces, tex, state.Pieces[id].X, state.Pieces[id].Y, Params.CoinRadius);
        }
        Disc(pieces, striker, 0, sy, Params.StrikerRadius);

        var background = Window(board, null, vignette: true);
        var foreground = Window(null, pieces, vignette: false);
        var full = Window(board, pieces, vignette: true);

        string icons = Path.Combine(root, "unity", "Assets", "Carrom", "Icons");
        Directory.CreateDirectory(icons);
        Png.WriteRgb(Path.Combine(icons, "icon-1024.png"), Out, Out, full);
        Png.WriteRgb(Path.Combine(icons, "icon-background-1024.png"), Out, Out, background);
        Png.WriteRgba(Path.Combine(icons, "icon-foreground-1024.png"), Out, Out, foreground);
        // A preview with Android's mask drawn on, to check nothing important is cut.
        Png.WriteRgba(Path.Combine(outDir, "icon-adaptive-mask.png"), Out, Out, Masked(full));
        Console.WriteLine($"wrote {icons}/icon-1024.png, icon-background-1024.png, icon-foreground-1024.png");
    }

    /// <summary>
    /// The icon's window onto the board, RGBA rows top-down, averaged from
    /// <see cref="Supersample"/>² samples per pixel. Either layer may be null.
    /// </summary>
    static byte[] Window(Pixels board, Pixels pieces, bool vignette)
    {
        var img = new byte[Out * Out * 4];
        float half = WindowMm / 2f;
        int n = Supersample;
        for (int y = 0; y < Out; y++)
        for (int x = 0; x < Out; x++)
        {
            float r = 0, g = 0, b = 0, a = 0;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float mmX = ((x + (i + 0.5f) / n) / Out * 2f - 1f) * half;
                float mmY = CentreYMm - ((y + (j + 0.5f) / n) / Out * 2f - 1f) * half;
                float u = mmX / 740f + 0.5f, v = mmY / 740f + 0.5f;
                Color c = board != null ? Sample(board, u, v) : new Color(0, 0, 0, 0);
                if (pieces != null)
                {
                    var p = Sample(pieces, u, v);
                    // Premultiplied over: the pieces' layer keeps straight alpha.
                    c = board != null
                        ? new Color(Mathf.Lerp(c.r, p.r, p.a), Mathf.Lerp(c.g, p.g, p.a), Mathf.Lerp(c.b, p.b, p.a), 1f)
                        : new Color(p.r * p.a, p.g * p.a, p.b * p.a, p.a);
                }
                r += c.r; g += c.g; b += c.b; a += c.a;
            }
            float k = 1f / (n * n);
            r *= k; g *= k; b *= k; a *= k;
            if (board == null && a > 0) { r /= a; g /= a; b /= a; }
            if (vignette)
            {
                // A soft darkening toward the corners, as the table's own lighting falls off.
                float dx = (x + 0.5f) / Out - 0.5f, dy = (y + 0.5f) / Out - 0.5f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 0.7071f;
                float shade = 1f - 0.34f * Smooth(0.35f, 1f, d);
                r *= shade; g *= shade; b *= shade;
            }
            int o = (y * Out + x) * 4;
            img[o] = (byte)(Mathf.Clamp01(r) * 255f + 0.5f);
            img[o + 1] = (byte)(Mathf.Clamp01(g) * 255f + 0.5f);
            img[o + 2] = (byte)(Mathf.Clamp01(b) * 255f + 0.5f);
            img[o + 3] = board != null ? (byte)255 : (byte)(Mathf.Clamp01(a) * 255f + 0.5f);
        }
        return img;
    }

    /// <summary>A piece's albedo disc, bilinear, with an antialiased rim, over whatever the layer holds.</summary>
    static void Disc(Pixels layer, Pixels disc, long x, long y, long radius)
    {
        float radiusPx = (float)(radius / (2.0 * Params.BoardHalf) * layer.Size);
        Each(layer, x, y, radius, 1.02f, (px, du, dv, d) =>
        {
            float cover = Mathf.Clamp01((1f - d) * radiusPx + 0.5f);
            if (cover <= 0) return;
            var c = Sample(disc, du * 0.5f + 0.5f, dv * 0.5f + 0.5f);
            var under = (Color)layer.Data[px];
            float a = Mathf.Lerp(under.a, 1f, cover);
            var mix = (under * under.a * (1 - cover) + c * cover) / a;
            mix.a = a;
            layer.Data[px] = mix;
        });
    }

    /// <summary>The soft shadow a piece casts toward the bottom right, as the table's key light does.</summary>
    static void Shadow(Pixels layer, long x, long y, long radius)
    {
        Each(layer, x + Fixed.Mm(3), y - Fixed.Mm(5), radius, 1.35f, (px, du, dv, d) =>
        {
            float s = 0.55f * (1f - Smooth(0.85f, 1.35f, d));
            var under = (Color)layer.Data[px];
            if (s > under.a) layer.Data[px] = new Color(0.05f, 0.03f, 0.02f, s);
        });
    }

    /// <summary>
    /// Calls <paramref name="paint"/> for every layer pixel within <paramref name="reach"/> radii of a
    /// board point, with its offset (du, dv) and distance d in radii of the piece.
    /// </summary>
    static void Each(Pixels layer, long x, long y, long radius, float reach, Action<int, float, float, float> paint)
    {
        double span = 2.0 * Params.BoardHalf;
        double cu = x / span + 0.5, cv = y / span + 0.5, ru = radius / span;
        int size = layer.Size;
        int x0 = Math.Max(0, (int)((cu - ru * reach) * size)), x1 = Math.Min(size - 1, (int)((cu + ru * reach) * size) + 1);
        int y0 = Math.Max(0, (int)((cv - ru * reach) * size)), y1 = Math.Min(size - 1, (int)((cv + ru * reach) * size) + 1);
        for (int py = y0; py <= y1; py++)
        for (int px = x0; px <= x1; px++)
        {
            float du = (float)(((px + 0.5) / size - cu) / ru), dv = (float)(((py + 0.5) / size - cv) / ru);
            float d = Mathf.Sqrt(du * du + dv * dv);
            if (d > reach) continue;
            paint(py * size + px, du, dv, d);
        }
    }

    /// <summary>GLSL's smoothstep (Unity's Mathf.SmoothStep is an interpolation, not this).</summary>
    static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    static Color Sample(Pixels px, float u, float v)
    {
        int n = px.Size;
        float fx = Mathf.Clamp(u * n - 0.5f, 0, n - 1), fy = Mathf.Clamp(v * n - 0.5f, 0, n - 1);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(n - 1, x0 + 1), y1 = Math.Min(n - 1, y0 + 1);
        float tx = fx - x0, ty = fy - y0;
        Color a = px.Data[y0 * n + x0], b = px.Data[y0 * n + x1], c = px.Data[y1 * n + x0], d = px.Data[y1 * n + x1];
        return Color.Lerp(Color.Lerp(a, b, tx), Color.Lerp(c, d, tx), ty);
    }

    /// <summary>The icon with everything outside Android's adaptive mask greyed out.</summary>
    static byte[] Masked(byte[] rgba)
    {
        var img = (byte[])rgba.Clone();
        for (int y = 0; y < Out; y++)
        for (int x = 0; x < Out; x++)
        {
            float dx = (x + 0.5f) / Out - 0.5f, dy = (y + 0.5f) / Out - 0.5f;
            if (Mathf.Sqrt(dx * dx + dy * dy) <= 72f / 108f / 2f) continue;
            int o = (y * Out + x) * 4;
            for (int c = 0; c < 3; c++) img[o + c] = (byte)(img[o + c] / 3 + 120);
        }
        return img;
    }
}
