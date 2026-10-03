// The table as a 1080×2400 phone shows it, composited from the painted
// parts without Unity: the arena, the board's drop shadow, the rails, the
// corner caps, and the surface with a few pieces on it. The frame and the
// arena are drawn unlit in the game, so they come out here as on a phone;
// the surface and the pieces are lit in the game, so here they are only
// their textures. For judging the frame and arena quickly.
using System;
using System.IO;
using Carrom.Core;
using Carrom.Game.Art;
using UnityEngine;

static class Table
{
    const int W = 1080, H = 2400;

    public static void Run(string root, string outDir, string themeId)
    {
        var maple = Program.LoadMaple(root);
        if (themeId == "all")
        {
            foreach (var t in BoardThemes.All) Draw(outDir, t, maple);
            return;
        }
        Draw(outDir, BoardThemes.Get(themeId), maple);
    }

    static void Draw(string outDir, BoardTheme theme, Pixels maple)
    {
        // The framing contract: the board's outer width is the screen less 16 px gutters, centred at 47%.
        float k = (W - 32) / (2f * FrameShape.OuterHalf);
        float cy = 0.47f * H;
        // The arena lies 6 cm under the board: seen from the camera (~3.6 m up) it is that much smaller.
        float back = 1f + 0.06f / 3.6f;
        var rail = ProceduralTextures.Rail(1024, theme, false);
        var cap = ProceduralTextures.CornerCaps(512, theme.Cap, false);
        var surface = ProceduralTextures.BoardSurface(2048, theme, maple);
        var coins = Skins.Coins(theme.CoinSet);
        var state = new GameState(new GameConfig(Mode.Freestyle, 2));
        foreach (var id in new[] { 1, 2, 3 }) state.Pieces[id] = new Piece { OnBoard = false };
        Program.Stamp(surface, ProceduralTextures.Coin(128, coins, Kind.White, 3).Albedo, Fixed.Mm(-150), Fixed.Mm(120), Params.CoinRadius);
        Program.Stamp(surface, ProceduralTextures.Coin(128, coins, Kind.Black, 5).Albedo, Fixed.Mm(210), Fixed.Mm(-60), Params.CoinRadius);
        Program.Stamp(surface, ProceduralTextures.Coin(128, coins, Kind.Queen, 9).Albedo, Fixed.Mm(-98), Fixed.Mm(58), Params.CoinRadius);
        var s = Layout.StrikerPosition(0, 0);
        Program.Stamp(surface, ProceduralTextures.Striker(128, Skins.Striker(Skins.DefaultStriker)).Albedo, s.X, s.Y, Params.StrikerRadius);

        var img = new byte[W * H * 4];
        float sh = FrameShape.SurfaceHalf, oh = FrameShape.OuterHalf;
        float pocketR = (float)(Params.PocketCapture / (Fixed.UnitsPerMm * 1000.0));
        float inset = (float)(Params.PocketInset / (Fixed.UnitsPerMm * 1000.0));
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            var p = new Vector2((x + 0.5f - W / 2f) / k, (cy - (y + 0.5f)) / k);
            var c = Arena.At(theme, p * back);
            float ax = Mathf.Abs(p.x), ay = Mathf.Abs(p.y);
            if (ax < sh && ay < sh)
            {
                c = Sample(surface, p.x / (2 * sh) + 0.5f, p.y / (2 * sh) + 0.5f);
                // The pockets, as a plain dark gradient (the game's are lit meshes).
                var corner = new Vector2(Mathf.Sign(p.x) * (sh - inset), Mathf.Sign(p.y) * (sh - inset));
                float r = (p - corner).magnitude / pocketR;
                if (r < 1f) c = Color.Lerp(new Color(0.18f, 0.18f, 0.18f), Color.black, r * r);
            }
            else if (ax <= oh && ay <= oh)
            {
                // Which rail: the side the point is furthest out on.
                int side = ay >= ax ? (p.y < 0 ? 0 : 2) : (p.x > 0 ? 1 : 3);
                float across = (side == 0 || side == 2 ? ay : ax) - sh;
                float along = side == 0 || side == 2 ? p.x : p.y;
                if (Mathf.Abs(along) <= oh - FrameShape.RailEnd)
                {
                    float t = across / FrameShape.RailWidth;
                    c = Sample(rail, along / ProceduralTextures.RailTile + 0.5f, (side + Mathf.Clamp(t, 0.002f, 0.998f)) / 4f);
                }
            }
            // The caps: each screen corner has its own quarter of the texture.
            float lo = ProceduralTextures.CapLow, hi = ProceduralTextures.CapHigh;
            if (ax > lo && ay > lo && ax < hi && ay < hi)
            {
                int cx = p.x > 0 ? 1 : 0, cyc = p.y > 0 ? 1 : 0;
                float x0 = cx == 1 ? lo : -hi, y0 = cyc == 1 ? lo : -hi;
                var cc = Sample(cap, (cx + (p.x - x0) / (hi - lo)) / 2f, (cyc + (p.y - y0) / (hi - lo)) / 2f);
                c = Color.Lerp(c, new Color(cc.r, cc.g, cc.b, 1f), cc.a);
            }
            int i = (y * W + x) * 4;
            img[i] = (byte)(Mathf.Clamp01(c.r) * 255f + 0.5f);
            img[i + 1] = (byte)(Mathf.Clamp01(c.g) * 255f + 0.5f);
            img[i + 2] = (byte)(Mathf.Clamp01(c.b) * 255f + 0.5f);
            img[i + 3] = 255;
        }
        string path = Path.Combine(outDir, $"table_{theme.Id}.png");
        Png.WriteRgba(path, W, H, img);
        Console.WriteLine($"wrote {path}");
    }

    /// <summary>Bilinear, clamped; texture rows bottom-up.</summary>
    static Color Sample(Pixels px, float u, float v)
    {
        int n = px.Size;
        float fx = Mathf.Clamp(u * n - 0.5f, 0, n - 1), fy = Mathf.Clamp(v * n - 0.5f, 0, n - 1);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(n - 1, x0 + 1), y1 = Math.Min(n - 1, y0 + 1);
        float tx = fx - x0, ty = fy - y0;
        Color a = px.Data[y0 * n + x0], b = px.Data[y0 * n + x1], c = px.Data[y1 * n + x0], d = px.Data[y1 * n + x1];
        return Color.Lerp(Color.Lerp(a, b, tx), Color.Lerp(c, d, tx), ty);
    }
}
