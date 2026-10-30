// Import settings for the shipped art under Resources/Carrom/Art, decided by
// file name so a new map dropped in by tools/fetch_art.sh is set up the same
// way without anyone touching the inspector:
//   *_nor_gl*  OpenGL-convention normal maps (Unity's convention);
//   *_rough*   turned into URP's metallic/smoothness map at import: the scans
//              are raw wood (roughness ~0.77), the board is lacquered, so the
//              roughness only varies a set gloss by a few hundredths;
//   *_diff*    colour; the maple is also read on the CPU, because the board's
//              markings are composited onto it on the painting thread. It
//              ships uncompressed (RGB24): reading it is then a copy of its
//              bytes, where an ASTC copy had the engine decode four million
//              texels on the main thread at every launch;
//   *.hdr      the environment, as a specular-convolved cubemap.
// Android gets ASTC (normal maps at a finer block size, since their errors
// show as lighting artefacts) and capped sizes.
//
// The story busts (Resources/Carrom/UI/Portraits/Busts, from
// tools/make_portraits.mjs) are drawn by the interface at about their own
// size, so they have no mips; with mips their 640×800 size was not
// compressed at all (2.6 MB each, 78 MB for the cast). ASTC 4x4 keeps their
// painted edges and gradients clean.
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Carrom.Editor
{
    public sealed class ArtImportRules : AssetPostprocessor
    {
        public const string ArtRoot = "Assets/Carrom/Resources/Carrom/Art/";

        /// <summary>Gloss each wood's roughness map becomes: (base smoothness, how far the roughness may move it).</summary>
        public static (float gloss, float spread) GlossFor(string file)
        {
            if (file.StartsWith("white_maple_veneer")) return (0.75f, 0.05f);
            if (file.StartsWith("dark_wood")) return (0.70f, 0.05f);
            if (file.StartsWith("wood_table_worn")) return (0.40f, 0.08f);
            return (0.5f, 0.1f);
        }

        /// <summary>Colour maps the painter composites on the CPU: readable, single level.</summary>
        public static bool IsComposited(string file) => file.StartsWith("white_maple_veneer") && file.Contains("_diff");

        public static int MaxSize(string file) => file.StartsWith("wood_table_worn") ? 1024 : 2048;

        public const string BustRoot = "Assets/Carrom/Resources/Carrom/UI/Portraits/Busts/";

        // The busts are interface images too, so UiAssetImport sets them up as well; this
        // rule is the narrower one and must have the last word. Postprocessors of equal
        // order run in no promised order (Unity ran UiAssetImport last and gave the busts mips).
        public override int GetPostprocessOrder() => 1;

        // Raised whenever a rule here changes: a Library imported under the old rules
        // (busts with mips, from the order above) reimports instead of keeping them.
        public override uint GetVersion() => 1;

        void OnPreprocessTexture()
        {
            if (assetPath.StartsWith(BustRoot))
            {
                var bust = (TextureImporter)assetImporter;
                bust.mipmapEnabled = false;
                SetMobile(bust, 1024, TextureImporterFormat.ASTC_4x4);
                return;
            }
            if (!assetPath.StartsWith(ArtRoot)) return;
            var ti = (TextureImporter)assetImporter;
            string file = Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();

            if (assetPath.EndsWith(".hdr"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.textureShape = TextureImporterShape.TextureCube;
                var settings = new TextureImporterSettings();
                ti.ReadTextureSettings(settings);
                settings.generateCubemap = TextureImporterGenerateCubemap.AutoCubemap;
                // Pre-blurred mips, so rough lacquer samples a soft room and polished acrylic a sharp one.
                settings.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
                ti.SetTextureSettings(settings);
                ti.mipmapEnabled = true;
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Trilinear;
                ti.maxTextureSize = 256;
                SetMobile(ti, 256, TextureImporterFormat.RGB9E5);
                return;
            }

            ti.textureShape = TextureImporterShape.Texture2D;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 4;
            int max = MaxSize(file);
            ti.maxTextureSize = max;

            if (file.Contains("_nor_gl"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
                SetMobile(ti, max, TextureImporterFormat.ASTC_5x5);
            }
            else if (file.Contains("_rough"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;
                // Grey to alpha so the texture has an alpha channel to write gloss into.
                ti.alphaSource = TextureImporterAlphaSource.FromGrayScale;
                ti.alphaIsTransparency = false;
                SetMobile(ti, max, TextureImporterFormat.ASTC_6x6);
            }
            else
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.alphaSource = TextureImporterAlphaSource.None;
                if (IsComposited(file))
                {
                    ti.isReadable = true;
                    ti.mipmapEnabled = false;
                    ti.textureCompression = TextureImporterCompression.Uncompressed;
                    SetMobile(ti, max, TextureImporterFormat.RGB24);
                }
                else
                {
                    SetMobile(ti, max, TextureImporterFormat.ASTC_6x6);
                }
            }
        }

        public const string AudioRoot = "Assets/Carrom/Resources/Carrom/Audio/";

        /// <summary>
        /// The one-shots are a few kilobytes each and play many at a time in a
        /// break: decompressed when loaded (no decoding on the audio thread),
        /// stored as ADPCM on phones, mono.
        /// </summary>
        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(AudioRoot)) return;
            var ai = (AudioImporter)assetImporter;
            ai.forceToMono = true;
            ai.loadInBackground = false;
            var s = ai.defaultSampleSettings;
            s.loadType = AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.ADPCM;
            s.preloadAudioData = true;
            ai.defaultSampleSettings = s;
        }

        static void SetMobile(TextureImporter ti, int max, TextureImporterFormat format)
        {
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = max;
                s.format = format;
                s.compressionQuality = 50;
                ti.SetPlatformTextureSettings(s);
            }
        }

        /// <summary>
        /// Roughness to URP's MetallicGlossMap: metallic 0 in RGB, smoothness in
        /// alpha. The map's own mean maps to the wood's set gloss and its
        /// spread to at most ±spread, so a scan's raw-wood roughness only adds
        /// variation to the lacquer instead of deciding how glossy it is.
        /// </summary>
        void OnPostprocessTexture(Texture2D texture)
        {
            if (!assetPath.StartsWith(ArtRoot)) return;
            string file = Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();
            if (!file.Contains("_rough")) return;
            var (gloss, spread) = GlossFor(file);
            var top = texture.GetPixels(0);
            double sum = 0, sq = 0;
            foreach (var c in top)
            {
                sum += c.r;
                sq += c.r * c.r;
            }
            float mean = (float)(sum / top.Length);
            float std = Mathf.Max(1e-3f, Mathf.Sqrt((float)(sq / top.Length) - mean * mean));
            float gain = spread / (2f * std);
            for (int m = 0; m < texture.mipmapCount; m++)
            {
                var px = m == 0 ? top : texture.GetPixels(m);
                for (int i = 0; i < px.Length; i++)
                {
                    float s = gloss + Mathf.Clamp((mean - px[i].r) * gain, -spread, spread);
                    px[i] = new Color(0f, 0f, 0f, s);
                }
                texture.SetPixels(px, m);
            }
        }
    }
}
