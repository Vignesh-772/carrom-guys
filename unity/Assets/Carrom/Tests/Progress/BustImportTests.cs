// The story busts are shown at about their own size, so they import with one
// level and as ASTC 4x4 on phones: with mips Unity left all thirty uncompressed
// (2.6 MB each). Two import rules touch them, UiAssetImport (every interface
// image) and ArtImportRules (the busts alone), and the narrower one must win
// whatever order Unity happens to run them in.
using System.Linq;
using Carrom.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class BustImportTests
    {
        [Test]
        public void StoryBustsImportWithoutMipsSoPhonesGetThemCompressed()
        {
            var paths = AssetDatabase.FindAssets("t:Texture2D", new[] { ArtImportRules.BustRoot.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath).ToArray();
            Assert.That(paths, Is.Not.Empty, $"the story busts live under {ArtImportRules.BustRoot}");
            foreach (var path in paths)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.mipmapEnabled, Is.False,
                    $"{path}: a bust has no mips (UiAssetImport gives portraits mips; ArtImportRules must have the last word)");
                Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>(path).mipmapCount, Is.EqualTo(1),
                    $"{path}: imported with a single level");
                foreach (var platform in new[] { "Android", "iPhone" })
                {
                    var s = importer.GetPlatformTextureSettings(platform);
                    Assert.That(s.overridden, Is.True, $"{path}: {platform} has its own setting");
                    Assert.That(s.format, Is.EqualTo(TextureImporterFormat.ASTC_4x4), $"{path}: ASTC 4x4 on {platform}");
                }
            }
        }
    }
}
