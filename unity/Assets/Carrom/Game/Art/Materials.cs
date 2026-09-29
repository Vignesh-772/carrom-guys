// Materials are cloned from three templates in Resources/Carrom so the URP
// shaders (and the keyword variants we use) are guaranteed to be in the
// build. Shader.Find alone would return null on a device whenever no shipped
// material happened to reference the shader.
using UnityEngine;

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

        static Material _lit, _unlit;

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

        public static void SetTint(Material m, Color tint)
        {
            m.SetColor(BaseColor, tint);
            m.SetColor(ColorId, tint);
        }
    }
}
