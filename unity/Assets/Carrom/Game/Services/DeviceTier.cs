// How Auto puts a phone on a graphics tier, and what each tier draws. Low is
// the lite board for old phones: the same physics and rules as every other
// tier, a cheaper picture (no real-time shadows, no HDR or post-processing,
// no extra lights, smaller painted maps, a capped render size). The physics
// never changes per device: online, the server decides every shot.
//
// The rules look only at what the OS says about the device, so they are pure
// and testable. The cut-offs are Remote Config's (ClientConfig), because only
// real phones can tell where they belong: a phone Auto misjudges is fixed in
// the console, not by a release.
//
// Pure managed code, no Unity API: QualityTier reads the device and holds the
// tier in force.
using System;
using System.Collections.Generic;

namespace Carrom.Game.Services
{
    /// <summary>What Auto looks at. Zero (or null) is unknown and never trips a rule.</summary>
    public readonly struct DeviceFacts
    {
        /// <summary>Memory as the OS reports it, MB: Android says about 3700 for a 4 GB phone, 2800 for 3 GB.</summary>
        public readonly int RamMb;
        public readonly int Cores;
        /// <summary>SystemInfo.graphicsDeviceName, e.g. "Mali-G52 MC2" or "Adreno (TM) 610".</summary>
        public readonly string Gpu;
        /// <summary>The screen's own short side, pixels (before any render-size cap).</summary>
        public readonly int ScreenShortSide;

        public DeviceFacts(int ramMb, int cores, string gpu, int screenShortSide)
        {
            RamMb = ramMb;
            Cores = cores;
            Gpu = gpu;
            ScreenShortSide = screenShortSide;
        }

        public override string ToString() => $"{RamMb} MB, {Cores} cores, {Gpu}, {ScreenShortSide} px";
    }

    public static class DeviceTier
    {
        /// <summary>
        /// Auto's tier for a device. Any one sign of a budget phone puts it on Low: little
        /// memory, a GPU on the list, few cores, an HD+ screen. Otherwise plenty of memory
        /// makes it High and anything else Medium. <paramref name="why"/> says which rule
        /// decided, for the log.
        /// </summary>
        public static Quality Detect(DeviceFacts f, ClientConfig c, out string why)
        {
            if (f.RamMb > 0 && f.RamMb < c.LowTierRamMb)
            {
                why = $"{f.RamMb} MB of memory is under {c.LowTierRamMb}";
                return Quality.Low;
            }
            var gpu = WeakGpu(f.Gpu, c.LowTierGpus);
            if (gpu != null)
            {
                why = $"the GPU ({f.Gpu}) is on the low list ({gpu})";
                return Quality.Low;
            }
            if (f.Cores > 0 && f.Cores <= c.LowTierCores)
            {
                why = $"{f.Cores} cores is at most {c.LowTierCores}";
                return Quality.Low;
            }
            if (f.ScreenShortSide > 0 && f.ScreenShortSide <= c.LowTierScreenPx)
            {
                why = $"a {f.ScreenShortSide} px screen is at most {c.LowTierScreenPx}";
                return Quality.Low;
            }
            if (f.RamMb >= c.HighTierRamMb)
            {
                why = $"{f.RamMb} MB of memory is at least {c.HighTierRamMb}";
                return Quality.High;
            }
            why = $"{f.RamMb} MB of memory is under {c.HighTierRamMb}";
            return Quality.Medium;
        }

        public static Quality Detect(DeviceFacts f, ClientConfig c) => Detect(f, c, out _);

        /// <summary>The entry of <paramref name="list"/> that <paramref name="gpu"/>'s name contains (case ignored), or null.</summary>
        public static string WeakGpu(string gpu, IReadOnlyList<string> list)
        {
            if (string.IsNullOrEmpty(gpu) || list == null) return null;
            foreach (var entry in list)
                if (!string.IsNullOrEmpty(entry) && gpu.IndexOf(entry, StringComparison.OrdinalIgnoreCase) >= 0) return entry;
            return null;
        }

        /// <summary>
        /// The tier in force: the player's choice when they made one; otherwise Auto's,
        /// no higher than the step-down <paramref name="cap"/> (Auto: none) this phone earned.
        /// </summary>
        public static Quality Resolve(Quality chosen, Quality detected, Quality cap)
        {
            if (chosen != Quality.Auto) return chosen;
            if (detected == Quality.Auto) detected = Quality.High;
            return cap != Quality.Auto && cap < detected ? cap : detected;
        }

        /// <summary>One tier down (Low stays Low).</summary>
        public static Quality Below(Quality q) => q == Quality.High || q == Quality.Auto ? Quality.Medium : Quality.Low;

        /// <summary>The most pixels a tier renders across the screen's short side; 0 is the screen's own size.</summary>
        public static int RenderCap(Quality tier, ClientConfig c) =>
            tier == Quality.Low ? c.LowTierRenderWidth : tier == Quality.Medium ? c.MediumTierRenderWidth : 0;

        /// <summary>
        /// The render size for a screen of <paramref name="width"/>×<paramref name="height"/>
        /// whose short side may be at most <paramref name="cap"/> pixels (0: no cap): the same
        /// shape, scaled down, in even pixels. The phone's compositor scales it up to the
        /// screen for free, unlike a render scale, which costs a full-screen pass.
        /// </summary>
        public static (int width, int height) RenderSize(int width, int height, int cap)
        {
            int shortSide = Math.Min(width, height);
            if (cap <= 0 || shortSide <= cap || shortSide <= 0) return (width, height);
            double k = cap / (double)shortSide;
            int w = width <= height ? cap : Even(width * k);
            int h = width <= height ? Even(height * k) : cap;
            return (w, h);
        }

        static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);

        /// <summary>What Settings shows for a choice: Auto says which tier it picked.</summary>
        public static string Label(Quality option, Quality inForce) =>
            option == Quality.Auto ? $"Auto ({inForce})" : option.ToString();
    }

    /// <summary>What a tier draws. The physics, the rules and the layout are the same on all of them.</summary>
    public sealed class TierLook
    {
        public Quality Tier { get; private set; }
        /// <summary>Real-time shadows from the key light. Without them the contact blobs grow to stand in.</summary>
        public bool RealShadows { get; private set; }
        /// <summary>An HDR target and post-processing: the tonemap, the grade, and bloom while a burst is alive.</summary>
        public bool Post { get; private set; }
        /// <summary>MSAA samples: 1 is off.</summary>
        public int Msaa { get; private set; }
        /// <summary>The key light's shadow map, pixels square (0: no shadows).</summary>
        public int ShadowMap { get; private set; }
        /// <summary>The fill and glint lights. Low lights the table with the key light alone, so no lit pixel loops over extra lights.</summary>
        public bool ExtraLights { get; private set; }
        /// <summary>The largest board surface painted (the screen may ask for less, never more).</summary>
        public int MaxBoardTexture { get; private set; }
        /// <summary>Coins and striker, square. A coin is about 50 px on a 1080-wide phone.</summary>
        public int PieceTexture { get; private set; }
        /// <summary>The rail's lacquer and the caps' metal, square.</summary>
        public int FrameTexture { get; private set; }
        /// <summary>Confetti flakes for a win.</summary>
        public int Confetti { get; private set; }
        /// <summary>
        /// Segments round a coin (the striker has a third more). Even 24 leaves less than a
        /// quarter of a pixel between a 50 px coin's edge and a circle; set as the table is built.
        /// </summary>
        public int CoinSegments { get; private set; }

        public static TierLook For(Quality tier)
        {
            switch (tier)
            {
                case Quality.Low:
                    return new TierLook
                    {
                        Tier = tier, RealShadows = false, Post = false, Msaa = 1, ShadowMap = 0, ExtraLights = false,
                        MaxBoardTexture = 1024, PieceTexture = 128, FrameTexture = 256, Confetti = 40, CoinSegments = 24,
                    };
                case Quality.Medium:
                    return new TierLook
                    {
                        Tier = tier, RealShadows = true, Post = true, Msaa = 2, ShadowMap = 1024, ExtraLights = true,
                        MaxBoardTexture = 2048, PieceTexture = 256, FrameTexture = 512, Confetti = 100, CoinSegments = 48,
                    };
                default:
                    return new TierLook
                    {
                        Tier = Quality.High, RealShadows = true, Post = true, Msaa = 4, ShadowMap = 2048, ExtraLights = true,
                        MaxBoardTexture = 2048, PieceTexture = 256, FrameTexture = 512, Confetti = 140, CoinSegments = 48,
                    };
            }
        }
    }
}
