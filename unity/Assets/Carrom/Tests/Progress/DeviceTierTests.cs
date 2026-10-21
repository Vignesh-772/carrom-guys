// How Auto puts a phone on a graphics tier, what each tier draws, and how big
// the painted board is. The phones in these tests are real classes of device:
// Android reports a 3 GB phone as about 2800 MB and a 4 GB one as about 3700.
using System.Collections.Generic;
using Carrom.Game.Play;
using Carrom.Game.Services;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class DeviceTierTests
    {
        static Quality Auto(int ramMb, int cores, string gpu, int screen, ClientConfig c = null) =>
            DeviceTier.Detect(new DeviceFacts(ramMb, cores, gpu, screen), c ?? ClientConfig.Defaults);

        [Test]
        public void AutoPutsA3GbMaliG52PhoneOnLow()
        {
            Assert.That(Auto(2800, 8, "Mali-G52 MC2", 1080), Is.EqualTo(Quality.Low),
                "a 3 GB phone is the old phone the lite board is for, whatever else it has");
        }

        [Test]
        public void AnyOneSignOfABudgetPhonePutsItOnLow()
        {
            Assert.That(Auto(3700, 8, "Adreno (TM) 610", 1080), Is.EqualTo(Quality.Low), "a 4 GB phone with a GPU on the low list");
            Assert.That(Auto(3700, 4, "Adreno (TM) 618", 1080), Is.EqualTo(Quality.Low), "four cores");
            Assert.That(Auto(3700, 8, "Adreno (TM) 619", 720), Is.EqualTo(Quality.Low), "an HD+ screen (720 px across)");
            Assert.That(Auto(8000, 8, "Mali-G52 MC2", 1080), Is.EqualTo(Quality.Low),
                "plenty of memory does not lift a GPU on the low list: it is the GPU that draws the table");
        }

        [Test]
        public void AMidRangePhoneIsMediumAndOnlyPlentyOfMemoryMakesHigh()
        {
            Assert.That(Auto(3700, 8, "Adreno (TM) 619", 1080), Is.EqualTo(Quality.Medium), "a 4 GB phone with a decent GPU");
            Assert.That(Auto(5600, 8, "Mali-G68 MC4", 1080), Is.EqualTo(Quality.Medium), "a 6 GB phone reports about 5600 MB: under the High cut-off");
            Assert.That(Auto(7500, 8, "Adreno (TM) 730", 1440), Is.EqualTo(Quality.High), "an 8 GB phone");
        }

        [Test]
        public void WhatTheOsDoesNotSayNeverCountsAgainstAPhone()
        {
            Assert.That(Auto(0, 0, null, 0), Is.EqualTo(Quality.Medium), "unknown memory, cores, GPU and screen trip no Low rule");
        }

        [Test]
        public void GpuNamesMatchByFragmentWhateverTheirCase()
        {
            var list = ClientConfig.Defaults.LowTierGpus;
            Assert.That(DeviceTier.WeakGpu("MALI-G52 MC2", list), Is.EqualTo("Mali-G52"), "Vulkan and GLES spell the names differently in places; case never matters");
            Assert.That(DeviceTier.WeakGpu("Adreno (TM) 506", list), Is.EqualTo("Adreno (TM) 50"), "the 50x family is old");
            Assert.That(DeviceTier.WeakGpu("Adreno (TM) 650", list), Is.Null, "an Adreno 650 is not an Adreno 50x");
            Assert.That(DeviceTier.WeakGpu("Mali-G57 MC2", list), Is.Null, "only the single-core G57 is on the list");
            Assert.That(DeviceTier.WeakGpu(null, list), Is.Null);
        }

        [Test]
        public void TheCutOffsAreRemoteConfigs()
        {
            var c = ClientConfig.From(new Dictionary<string, string> { ["low_tier_ram_mb"] = "2500", ["low_tier_gpus"] = "[]", ["high_tier_ram_mb"] = "2800" });
            Assert.That(Auto(2800, 8, "Mali-G52 MC2", 1080, c), Is.EqualTo(Quality.High),
                "with the memory cut-off lowered and the GPU list emptied in the console, the same phone is no longer Low");
        }

        [Test]
        public void APlayersPickBeatsAutoAndAStepDownOnlyEverLowersAuto()
        {
            Assert.That(DeviceTier.Resolve(Quality.Low, Quality.High, Quality.Auto), Is.EqualTo(Quality.Low), "a player who picks Low gets Low");
            Assert.That(DeviceTier.Resolve(Quality.High, Quality.Low, Quality.Low), Is.EqualTo(Quality.High), "and one who picks High gets High, step-down or not");
            Assert.That(DeviceTier.Resolve(Quality.Auto, Quality.High, Quality.Medium), Is.EqualTo(Quality.Medium), "Auto stays under the step-down");
            Assert.That(DeviceTier.Resolve(Quality.Auto, Quality.Medium, Quality.High), Is.EqualTo(Quality.Medium), "a cap never raises a tier");
            Assert.That(DeviceTier.Below(Quality.High), Is.EqualTo(Quality.Medium));
            Assert.That(DeviceTier.Below(Quality.Medium), Is.EqualTo(Quality.Low));
            Assert.That(DeviceTier.Below(Quality.Low), Is.EqualTo(Quality.Low), "there is nothing below Low");
        }

        [Test]
        public void LowRendersAt720AcrossMediumAt1080AndHighAtTheScreensOwnSize()
        {
            var c = ClientConfig.Defaults;
            Assert.That(DeviceTier.RenderSize(1080, 2400, DeviceTier.RenderCap(Quality.Low, c)), Is.EqualTo((720, 1600)), "Low on a 1080p phone");
            Assert.That(DeviceTier.RenderSize(1440, 3200, DeviceTier.RenderCap(Quality.Medium, c)), Is.EqualTo((1080, 2400)), "Medium on a 1440p phone");
            Assert.That(DeviceTier.RenderSize(1440, 3200, DeviceTier.RenderCap(Quality.High, c)), Is.EqualTo((1440, 3200)), "High keeps the screen's own size");
            Assert.That(DeviceTier.RenderSize(720, 1600, 720), Is.EqualTo((720, 1600)), "a screen already that narrow is left alone");
            Assert.That(DeviceTier.RenderSize(2400, 1080, 720), Is.EqualTo((1600, 720)), "the cap is on the short side, either way round");
            Assert.That(DeviceTier.RenderSize(1080, 2400, 0), Is.EqualTo((1080, 2400)), "0 in the console turns the cap off");
        }

        [Test]
        public void LowDrawsNoShadowsNoHdrOrPostNoMsaaAndNoExtraLights()
        {
            var low = TierLook.For(Quality.Low);
            Assert.That(low.RealShadows || low.Post || low.ExtraLights, Is.False, "Low: the contact blobs, no post-processing, the key light alone");
            Assert.That(low.Msaa, Is.EqualTo(1), "Low has no MSAA");
            var medium = TierLook.For(Quality.Medium);
            Assert.That((medium.Msaa, medium.ShadowMap), Is.EqualTo((2, 1024)), "Medium: 2x MSAA and a smaller shadow map");
            var high = TierLook.For(Quality.High);
            Assert.That((high.Msaa, high.ShadowMap, high.Post, high.RealShadows), Is.EqualTo((4, 2048, true, true)), "High is the full look");
            Assert.That(TierLook.For(Quality.Auto).Tier, Is.EqualTo(Quality.High), "an unresolved Auto draws as High, never as nothing");
        }

        [Test]
        public void SettingsSaysWhichTierAutoPicked()
        {
            Assert.That(DeviceTier.Label(Quality.Auto, Quality.Low), Is.EqualTo("Auto (Low)"), "a player on Low can see why the table looks plainer");
            Assert.That(DeviceTier.Label(Quality.High, Quality.Low), Is.EqualTo("High"));
        }

        [Test]
        public void TheBoardTextureIsAboutTheBoardsSizeOnScreenAndNever4096()
        {
            var high = TierLook.For(Quality.High);
            Assert.That(BoardView.BoardTextureSize(high, 1080, 2400), Is.EqualTo(1024), "a 1080-wide phone shows the surface about 996 px across");
            Assert.That(BoardView.BoardTextureSize(high, 1440, 3200), Is.EqualTo(2048), "a 1440-wide one about 1330");
            Assert.That(BoardView.BoardTextureSize(TierLook.For(Quality.Low), 1440, 3200), Is.EqualTo(1024), "Low paints at most 1024");
            foreach (var (w, h) in new[] { (720f, 1600f), (1080f, 2400f), (1440f, 3200f), (1536f, 2048f), (2048f, 2732f), (1812f, 2176f) })
            {
                int size = BoardView.BoardTextureSize(high, w, h);
                var fit = CameraRig.Fit(w, h, CameraRig.FieldOfView, CameraRig.BoardSpan);
                float surface = fit.BoardPixels * 2f * BoardView.Half / CameraRig.BoardSpan;
                Assert.That(size, Is.LessThanOrEqualTo(2048), $"{w}x{h}: never 4096 (85 MB of GPU memory whose top mip is never sampled)");
                Assert.That(size, Is.LessThanOrEqualTo(System.Math.Max(512f, 2f * surface)), $"{w}x{h}: {size} is no more than twice the {surface:0} px on screen");
            }
        }
    }
}
