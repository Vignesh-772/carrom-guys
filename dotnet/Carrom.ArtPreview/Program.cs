// Writes the procedural textures and a top-down composite of the opening
// position to build/art-preview/. See the .csproj for why this runs outside Unity.
using System;
using System.IO;
using System.IO.Compression;
using Carrom.Core;
using Carrom.Game.Art;
using UnityEngine;

static class Program
{
    static void Main(string[] args)
    {
        string root = FindRoot();
        string outDir = Path.Combine(root, "build", "art-preview");
        Directory.CreateDirectory(outDir);
        if (args.Length > 0 && args[0] == "table")
        {
            Table.Run(root, outDir, args.Length > 1 ? args[1] : BoardThemes.Default);
            return;
        }
        if (args.Length > 0 && args[0] == "icon")
        {
            Icon.Run(root, outDir);
            return;
        }
        int size = args.Length > 0 ? int.Parse(args[0]) : 1024;
        var theme = BoardThemes.Get(args.Length > 1 ? args[1] : BoardThemes.Default);

        Pixels maple = LoadMaple(root);

        var board = ProceduralTextures.BoardSurface(size, theme, maple);
        Png.Write(Path.Combine(outDir, $"board_{theme.Id}.png"), board);

        var coins = Skins.Coins(theme.CoinSet);
        foreach (var set in Skins.CoinSets)
        foreach (var kind in new[] { Kind.White, Kind.Black, Kind.Queen })
        {
            var m = ProceduralTextures.Coin(512, set, kind, 3);
            Png.Write(Path.Combine(outDir, $"coin_{set.Id}_{kind}.png"), m.Albedo);
            Png.Write(Path.Combine(outDir, $"coin_{set.Id}_{kind}_normal.png"), m.Normal);
        }
        foreach (var skin in Skins.Strikers)
        {
            var m = ProceduralTextures.Striker(512, skin);
            Png.Write(Path.Combine(outDir, $"striker_{skin.Id}.png"), m.Albedo);
            Png.Write(Path.Combine(outDir, $"striker_{skin.Id}_gloss.png"), m.Gloss);
        }
        Png.Write(Path.Combine(outDir, "pocket_net.png"), ProceduralTextures.PocketNet(256));

        // Composite: the opening position drawn onto the board, plus a striker on seat 0's baseline.
        var white = ProceduralTextures.Coin(128, coins, Kind.White, 3).Albedo;
        var black = ProceduralTextures.Coin(128, coins, Kind.Black, 5).Albedo;
        var queen = ProceduralTextures.Coin(128, coins, Kind.Queen, 9).Albedo;
        var striker = ProceduralTextures.Striker(128, Skins.Striker(Skins.DefaultStriker)).Albedo;
        var state = new GameState(new GameConfig(Mode.Freestyle, 2));
        for (int id = 1; id < Layout.BodyCount; id++)
        {
            var tex = Layout.KindOf(id) switch { Kind.White => white, Kind.Black => black, _ => queen };
            Stamp(board, tex, state.Pieces[id].X, state.Pieces[id].Y, Params.CoinRadius);
        }
        var s = Layout.StrikerPosition(0, 0);
        Stamp(board, striker, s.X, s.Y, Params.StrikerRadius);
        Png.Write(Path.Combine(outDir, "opening.png"), board);
        Console.WriteLine($"wrote previews to {outDir}");
    }

    public static Pixels LoadMaple(string root)
    {
        string raw = Path.Combine(root, "build", "art-src", "maple_2k.rgba");
        if (!File.Exists(raw)) return null;
        var bytes = File.ReadAllBytes(raw);
        int n = (int)Math.Sqrt(bytes.Length / 4);
        var data = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            int i = ((n - 1 - y) * n + x) * 4; // raw is top-down; textures are bottom-up
            data[y * n + x] = new Color32(bytes[i], bytes[i + 1], bytes[i + 2], 255);
        }
        return new Pixels(n, data);
    }

    public static void Stamp(Pixels board, Pixels disc, long x, long y, long radius)
    {
        double span = 2.0 * Params.BoardHalf;
        double cu = x / span + 0.5, cv = y / span + 0.5, ru = radius / span;
        int x0 = (int)((cu - ru) * board.Size), x1 = (int)((cu + ru) * board.Size);
        int y0 = (int)((cv - ru) * board.Size), y1 = (int)((cv + ru) * board.Size);
        for (int py = y0; py <= y1; py++)
        for (int px = x0; px <= x1; px++)
        {
            double u = (px + 0.5) / board.Size, v = (py + 0.5) / board.Size;
            double du = (u - cu) / ru, dv = (v - cv) / ru;
            if (du * du + dv * dv > 1) continue;
            int sx = (int)((du * 0.5 + 0.5) * (disc.Size - 1)), sy = (int)((dv * 0.5 + 0.5) * (disc.Size - 1));
            if (px >= 0 && py >= 0 && px < board.Size && py < board.Size)
                board.Data[py * board.Size + px] = disc.Data[sy * disc.Size + sx];
        }
    }

    static string FindRoot()
    {
        var d = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "conformance"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}

static class Png
{
    /// <summary>An RGBA image of any size, rows top-down.</summary>
    public static void WriteRgba(string path, int w, int h, byte[] rgba)
    {
        var raw = new byte[h * (w * 4 + 1)];
        for (int row = 0; row < h; row++)
        {
            raw[row * (w * 4 + 1)] = 0;
            Buffer.BlockCopy(rgba, row * w * 4, raw, row * (w * 4 + 1) + 1, w * 4);
        }
        Encode(path, w, h, raw);
    }

    /// <summary>An opaque image of any size from RGBA rows top-down, written without an alpha channel.</summary>
    public static void WriteRgb(string path, int w, int h, byte[] rgba)
    {
        var raw = new byte[h * (w * 3 + 1)];
        for (int row = 0; row < h; row++)
        {
            int dst = row * (w * 3 + 1);
            raw[dst++] = 0;
            for (int x = 0; x < w; x++)
            {
                int src = (row * w + x) * 4;
                raw[dst++] = rgba[src]; raw[dst++] = rgba[src + 1]; raw[dst++] = rgba[src + 2];
            }
        }
        Encode(path, w, h, raw, colourType: 2);
    }

    public static void Write(string path, Pixels px)
    {
        int n = px.Size;
        var raw = new byte[n * (n * 4 + 1)];
        for (int row = 0; row < n; row++)
        {
            int src = (n - 1 - row) * n; // textures are bottom-up, PNG is top-down
            int dst = row * (n * 4 + 1);
            raw[dst++] = 0;
            for (int i = 0; i < n; i++)
            {
                var c = px.Data[src + i];
                raw[dst++] = c.r; raw[dst++] = c.g; raw[dst++] = c.b; raw[dst++] = c.a;
            }
        }
        Encode(path, n, n, raw);
    }

    static void Encode(string path, int w, int h, byte[] raw, byte colourType = 6)
    {
        Filter(raw, w * (colourType == 2 ? 3 : 4), colourType == 2 ? 3 : 4, h);
        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
            idat = ms.ToArray();
        }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = colourType;
        Chunk(f, "IHDR", ihdr);
        Chunk(f, "IDAT", idat);
        Chunk(f, "IEND", Array.Empty<byte>());
    }

    /// <summary>
    /// PNG's per-row filters, each row taking whichever leaves the smallest sum of
    /// residuals (the usual heuristic): painted wood compresses to about half of unfiltered.
    /// Rows arrive with filter byte 0 and unfiltered bytes, and are rewritten in place.
    /// </summary>
    static void Filter(byte[] raw, int stride, int bpp, int h)
    {
        var original = (byte[])raw.Clone();
        var best = new byte[stride];
        var trial = new byte[stride];
        for (int row = 0; row < h; row++)
        {
            int at = row * (stride + 1) + 1, up = at - (stride + 1);
            long bestSum = long.MaxValue;
            byte bestType = 0;
            for (byte type = 0; type <= 4; type++)
            {
                long sum = 0;
                for (int i = 0; i < stride; i++)
                {
                    int x = original[at + i];
                    int a = i >= bpp ? original[at + i - bpp] : 0;
                    int b = row > 0 ? original[up + i] : 0;
                    int c = i >= bpp && row > 0 ? original[up + i - bpp] : 0;
                    int pred = type switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, _ => Paeth(a, b, c) };
                    byte v = (byte)(x - pred);
                    trial[i] = v;
                    sum += v < 128 ? v : 256 - v;
                }
                if (sum < bestSum)
                {
                    bestSum = sum;
                    bestType = type;
                    Buffer.BlockCopy(trial, 0, best, 0, stride);
                }
            }
            raw[at - 1] = bestType;
            Buffer.BlockCopy(best, 0, raw, at, stride);
        }
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t); s.Write(data);
        uint crc = Crc(Crc(0xffffffff, t), data) ^ 0xffffffff;
        var c = new byte[4]; BE(c, 0, (int)crc); s.Write(c);
    }

    static uint[] _table;
    static uint Crc(uint crc, byte[] data)
    {
        if (_table == null)
        {
            _table = new uint[256];
            for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1; _table[i] = c; }
        }
        foreach (var b in data) crc = _table[(crc ^ b) & 0xff] ^ (crc >> 8);
        return crc;
    }
}
