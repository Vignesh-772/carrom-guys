// Materials are cloned from templates in Resources/Carrom so the URP shaders
// (and the keyword variants we use) are guaranteed to be in the build.
// Shader.Find alone would return null on a device whenever no shipped
// material happened to reference the shader, and a keyword set no shipped
// material uses has no variant on the device. Templates:
//   Carrom/Lit                      plain lit colour
//   Carrom/Art/Materials/LitPbr     _NORMALMAP + _METALLICSPECGLOSSMAP: wood, coins, strikers
//   Carrom/UnlitTransparent         overlays, shadows and (with additive blending) glows
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Game.Art
{
    public static class Materials
    {
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int Smoothness = Shader.PropertyToID("_Smoothness");
        static readonly int Glossiness = Shader.PropertyToID("_Glossiness");
        static readonly int Metallic = Shader.PropertyToID("_Metallic");
        static readonly int BumpMap = Shader.PropertyToID("_BumpMap");
        static readonly int BumpScale = Shader.PropertyToID("_BumpScale");
        static readonly int MetallicGlossMap = Shader.PropertyToID("_MetallicGlossMap");
        static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        static readonly int SrcBlendAlpha = Shader.PropertyToID("_SrcBlendAlpha");
        static readonly int DstBlendAlpha = Shader.PropertyToID("_DstBlendAlpha");

        static Material _lit, _pbr, _unlit;
        static Texture2D _flatGloss;
        static readonly System.Collections.Generic.Dictionary<int, Texture2D> _metal = new System.Collections.Generic.Dictionary<int, Texture2D>();

        static Material Template(ref Material cache, string resource, string shader)
        {
            if (cache != null) return cache;
            cache = Resources.Load<Material>(resource);
            if (cache == null)
            {
                var s = Shader.Find(shader) ?? Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
                cache = new Material(s);
            }
            return cache;
        }

        public static Material Lit(Texture2D texture, Color tint, float smoothness, float metallic = 0f)
        {
            var m = new Material(Template(ref _lit, "Carrom/Lit", "Universal Render Pipeline/Lit"));
            if (texture != null)
            {
                m.SetTexture(BaseMap, texture);
                m.SetTexture(MainTex, texture);
            }
            m.SetColor(BaseColor, tint);
            m.SetColor(ColorId, tint);
            m.SetFloat(Smoothness, smoothness);
            m.SetFloat(Glossiness, smoothness);
            m.SetFloat(Metallic, metallic);
            m.enableInstancing = true;
            return m;
        }

        /// <summary>
        /// Physically based: albedo, normal map and a metallic (R) /
        /// smoothness (A) map. The map's smoothness is multiplied by
        /// <paramref name="smoothnessScale"/>; with no map, it is the
        /// smoothness. <paramref name="tiling"/> applies to all three maps.
        /// </summary>
        public static Material Pbr(Texture albedo, Texture normal, Texture gloss, Color tint, float smoothnessScale, Vector2? tiling = null, float normalStrength = 1f)
        {
            var m = new Material(Template(ref _pbr, "Carrom/Art/Materials/LitPbr", "Universal Render Pipeline/Lit"));
            m.EnableKeyword("_NORMALMAP");
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            SetMaps(m, albedo, normal, gloss);
            m.SetColor(BaseColor, tint);
            m.SetColor(ColorId, tint);
            m.SetFloat(Smoothness, smoothnessScale);
            m.SetFloat(Glossiness, smoothnessScale);
            m.SetFloat(BumpScale, normalStrength);
            m.SetFloat(Metallic, 0f);
            if (tiling.HasValue) m.SetTextureScale(BaseMap, tiling.Value);
            m.enableInstancing = true;
            return m;
        }

        public static void SetMaps(Material m, Texture albedo, Texture normal, Texture gloss)
        {
            if (albedo != null)
            {
                m.SetTexture(BaseMap, albedo);
                m.SetTexture(MainTex, albedo);
            }
            if (normal != null) m.SetTexture(BumpMap, normal);
            m.SetTexture(MetallicGlossMap, gloss != null ? gloss : FlatGloss());
        }

        public static void SetSmoothness(Material m, float s)
        {
            m.SetFloat(Smoothness, s);
            m.SetFloat(Glossiness, s);
        }

        public static void SetTiling(Material m, Vector2 tiling) => m.SetTextureScale(BaseMap, tiling);

        /// <summary>Non-metal, full smoothness: the material's smoothness value decides.</summary>
        static Texture2D FlatGloss()
        {
            if (_flatGloss != null) return _flatGloss;
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "FlatGloss", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
            t.SetPixels32(px);
            t.Apply(false, true);
            return _flatGloss = t;
        }

        /// <summary>
        /// Make <paramref name="m"/> (a Pbr material with no painted maps) an
        /// even metal or not. With the gloss-map keyword on, URP reads metallic
        /// from the map, so the map, not _Metallic, decides. Partly metallic
        /// keeps brass golden under a dim room's reflection.
        /// </summary>
        public static void SetMetal(Material m, float metallic)
        {
            if (metallic <= 0f)
            {
                m.SetTexture(MetallicGlossMap, FlatGloss());
                return;
            }
            int level = Mathf.Clamp(Mathf.RoundToInt(metallic * 255f), 1, 255);
            if (!_metal.TryGetValue(level, out var t) || t == null)
            {
                t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "FlatMetal" + level, hideFlags = HideFlags.DontUnloadUnusedAsset };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)level, 0, 0, 255);
                t.SetPixels32(px);
                t.Apply(false, true);
                _metal[level] = t;
            }
            m.SetTexture(MetallicGlossMap, t);
        }

        /// <summary>Unlit, alpha-blended: guides, halos, shadows under pieces.</summary>
        public static Material Overlay(Texture2D texture, Color tint)
        {
            var m = new Material(Template(ref _unlit, "Carrom/UnlitTransparent", "Universal Render Pipeline/Unlit"));
            if (texture != null)
            {
                m.SetTexture(BaseMap, texture);
                m.SetTexture(MainTex, texture);
            }
            m.SetColor(BaseColor, tint);
            m.SetColor(ColorId, tint);
            return m;
        }

        static readonly int ZWrite = Shader.PropertyToID("_ZWrite");

        /// <summary>
        /// Unlit, for the painted parts that must show exactly their painted
        /// colours (the arena, the rail, the caps). Opaque ones are drawn with
        /// the opaque geometry and write depth, so the pieces' soft shadows
        /// never lie over them. Built on the transparent template with its blend
        /// switched off: blend and depth writes are material properties, so it
        /// needs no shader variant the build might not have.
        /// </summary>
        public static Material Unlit(Texture2D texture, Color tint, bool opaque)
        {
            var m = Overlay(texture, tint);
            if (!opaque) return m;
            m.SetFloat(SrcBlend, (float)BlendMode.One);
            m.SetFloat(DstBlend, (float)BlendMode.Zero);
            m.SetFloat(SrcBlendAlpha, (float)BlendMode.One);
            m.SetFloat(DstBlendAlpha, (float)BlendMode.Zero);
            m.SetFloat(ZWrite, 1f);
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = (int)RenderQueue.Geometry;
            return m;
        }

        /// <summary>Unlit, additive: glows, flashes and sparks. Blend state is a material property, so no extra variant.</summary>
        public static Material Additive(Texture2D texture, Color tint)
        {
            var m = Overlay(texture, tint);
            m.SetFloat(SrcBlend, (float)BlendMode.SrcAlpha);
            m.SetFloat(DstBlend, (float)BlendMode.One);
            m.SetFloat(SrcBlendAlpha, (float)BlendMode.Zero);
            m.SetFloat(DstBlendAlpha, (float)BlendMode.One);
            return m;
        }

        public static void SetTint(Material m, Color tint)
        {
            m.SetColor(BaseColor, tint);
            m.SetColor(ColorId, tint);
        }
    }
}
