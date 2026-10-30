// What the project and the build promise a launch (owner, items 10 and 11):
// one launch colour from the OS's splash to the loading view, never white;
// risky phones kept off Vulkan with GLES3 behind them; game data in the
// faster-loading LZ4HC; and the board's veneer imported so that reading it
// is a copy, not a decode on the main thread.
using System.IO;
using System.Text.RegularExpressions;
using Carrom.Editor;
using Carrom.Game.Art;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Progress.Tests
{
    public class LaunchSettingsTests
    {
        static string ProjectSettingsText() =>
            File.ReadAllText(Path.Combine(Application.dataPath, "..", "ProjectSettings", "ProjectSettings.asset"));

        /// <summary>A Unity ColorRGBA32 as ProjectSettings stores it: red in the low byte.</summary>
        static uint Packed(Color c)
        {
            Color32 b = c;
            return b.r | (uint)b.g << 8 | (uint)b.b << 16 | (uint)b.a << 24;
        }

        [Test]
        public void AndroidsSplashIsTheLaunchColour()
        {
            Color32 splash = PlayerSettings.SplashScreen.backgroundColor;
            Color32 launch = LoadingScreen.Colour;
            Assert.That(splash, Is.EqualTo(launch),
                $"Android's static splash and its Android 12 splash are {LoadingScreen.LaunchHex}, as the loading view after them: the hand-over shows nothing");
        }

        [Test]
        public void TheIosLaunchScreenIsTheLaunchColourNotUnitysWhiteDefault()
        {
            string text = ProjectSettingsText();
            Assert.That(Regex.Match(text, @"\n  iOSLaunchScreenType: (\d+)").Groups[1].Value, Is.EqualTo(((int)iOSLaunchScreenType.ImageAndBackgroundRelative).ToString()),
                "a background-colour launch screen: Unity's Default storyboard has a white root view");
            var colour = Regex.Match(text, @"\n  iOSLaunchScreenBackgroundColor:\n    serializedVersion: 2\n    rgba: (\d+)").Groups[1].Value;
            Assert.That(colour, Is.EqualTo(Packed(LoadingScreen.Colour).ToString()), $"the iPhone's launch screen is {LoadingScreen.LaunchHex}");
            var pad = Regex.Match(text, @"\n  iOSLaunchScreeniPadBackgroundColor:\n    serializedVersion: 2\n    rgba: (\d+)").Groups[1].Value;
            Assert.That(pad, Is.EqualTo(Packed(LoadingScreen.Colour).ToString()), "and an iPad's, should one ever run it");
        }

        [Test]
        public void ReleaseBuildsCompressGameDataWithLz4Hc()
        {
            Assert.That(BuildScript.Compressed(BuildOptions.None), Is.EqualTo(BuildOptions.CompressWithLz4HC),
                "a release's data loads from LZ4HC, not Android's default ZIP (Unity: the slowest to load)");
            var dev = BuildScript.Compressed(BuildOptions.Development);
            Assert.That(dev, Is.EqualTo(BuildOptions.Development | BuildOptions.CompressWithLz4), "a development build uses LZ4, which builds faster");
        }

        [Test]
        public void ReleaseBuildsWalkNoStackForOrdinaryLogLines()
        {
            Assert.That(BuildScript.QuietLogs(BuildOptions.None), Is.EquivalentTo(new[] { LogType.Log, LogType.Warning }),
                "a release records no stack for log lines and warnings: each is a stack walk on a slow phone's main thread");
            Assert.That(BuildScript.QuietLogs(BuildOptions.None), Has.None.EqualTo(LogType.Error).And.None.EqualTo(LogType.Exception),
                "errors and exceptions keep their stacks: a crash report needs them");
            Assert.That(BuildScript.QuietLogs(BuildOptions.Development), Is.Empty, "development builds keep every stack");
        }

        [Test]
        public void OldAndroidAndRiskyGpusRunOnGles3()
        {
            Assert.That(VulkanFilters.Denied("Adreno (TM) 506", "9"), Is.True, "Android 9 keeps off Vulkan, whatever the GPU");
            Assert.That(VulkanFilters.Denied("Mali-G72 MP3", "8.1.0"), Is.True, "Android 8.1 too");
            Assert.That(VulkanFilters.Denied("Mali-T880", "12"), Is.True, "a Mali Midgard, on any Android");
            Assert.That(VulkanFilters.Denied("Mali-G71", "10"), Is.True, "the first Bifrost Malis");
            Assert.That(VulkanFilters.Denied("PowerVR Rogue GE8320", "11"), Is.True, "PowerVR GE8xxx budget phones");
            Assert.That(VulkanFilters.Denied("Mali-G710 MC10", "13"), Is.False, "a modern Mali whose name starts like an old one keeps Vulkan");
            Assert.That(VulkanFilters.Denied("Mali-G52 MC2", "10"), Is.False, "Android 10 with a G52 keeps Vulkan");
            Assert.That(VulkanFilters.Denied("Adreno (TM) 610", "14"), Is.False, "a current Adreno keeps Vulkan");
        }

        [Test]
        public void Gles3IsListedAfterVulkanSoADeniedPhoneHasSomethingToRunOn()
        {
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            Assert.That(apis, Is.EqualTo(new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 }),
                "Vulkan first, GLES3 behind it: without GLES3 a phone the filter denies would not start at all");
            foreach (var rule in VulkanFilters.Deny)
            {
                if (rule.DeviceName != null) Assert.DoesNotThrow(() => new Regex(rule.DeviceName, RegexOptions.ECMAScript), rule.Why);
                if (rule.AndroidOsVersion != null) Assert.DoesNotThrow(() => new Regex(rule.AndroidOsVersion, RegexOptions.ECMAScript), rule.Why);
            }
        }

        [Test]
        public void TheVeneerIsImportedSoReadingItIsACopyNotADecode()
        {
            string path = "Assets/Carrom/Resources/" + ArtCache.MapleResource + ".jpg";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.That(importer, Is.Not.Null, $"{path} is the veneer the board is painted on");
            Assert.That(importer.isReadable, Is.True, "the painter reads it on the CPU");
            Assert.That(importer.mipmapEnabled, Is.False, "one level is all the painter reads");
            foreach (var platform in new[] { "Android", "iPhone" })
                Assert.That(importer.GetPlatformTextureSettings(platform).format, Is.EqualTo(TextureImporterFormat.RGB24),
                    $"{platform}: uncompressed, so the launch copies its bytes; ASTC had the engine decode it on the main thread");
        }
    }
}
