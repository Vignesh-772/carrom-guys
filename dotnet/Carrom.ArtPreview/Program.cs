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
        int size = args.Length > 0 ? int.Parse(args[0]) : 1024;

        var board = ProceduralTextures.BoardSurface(size, ProceduralTextures.Birch);
        Png.Write(Path.Combine(outDir, "board.png"), board);
        Png.Write(Path.Combine(outDir, "rosewood.png"), ProceduralTextures.Wood(512, ProceduralTextures.Rosewood));
        var white = ProceduralTextures.CoinTop(128, new Color32(236, 228, 206, 255), new Color32(196, 176, 140, 255), 3);
        var black = ProceduralTextures.CoinTop(128, new Color32(34, 30, 28, 255), new Color32(92, 78, 64, 255), 5);
        var queen = ProceduralTextures.CoinTop(128, new Color32(196, 26, 36, 255), new Color32(120, 12, 20, 255), 9);
        var striker = ProceduralTextures.StrikerTop(128, new Color32(244, 242, 236, 255), new Color32(30, 90, 170, 255), new Color32(214, 160, 40, 255));
        Png.Write(Path.Combine(outDir, "coin_white.png"), white);
        Png.Write(Path.Combine(outDir, "striker.png"), striker);

        // Composite: the opening position drawn onto the board, plus a striker on seat 0's baseline.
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

    static void Stamp(Pixels board, Pixels disc, long x, long y, long radius)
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
                raw[dst++] = c.r; raw[dst++] = c.g; raw[dst++] = c.b; raw[dst++] = 255;
            }
        }
        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
            idat = ms.ToArray();
        }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, n); BE(ihdr, 4, n); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(f, "IHDR", ihdr);
        Chunk(f, "IDAT", idat);
        Chunk(f, "IEND", Array.Empty<byte>());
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
