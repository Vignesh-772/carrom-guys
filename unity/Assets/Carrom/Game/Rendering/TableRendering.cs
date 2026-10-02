// URP setup for the table camera, built in code: ACES tonemapping (Neutral
// left the lit maple pale: it compresses and desaturates right where the
// board sits) with its saturation pulled back, a gentle bloom on highlights,
// a light vignette, plus the camera's shadow and post-processing switches by
// quality tier (Low turns both off).
//
// Its own assembly because it needs URP's runtime types, which Carrom.Game
// does not reference (and the dotnet compile harness cannot build). It hooks
// itself in before the first scene loads and configures every camera the
// rig attaches, so App needs no change.
//
// The profile is made at runtime. That is safe for the build: URP strips
// post-processing variants by the VolumeProfile assets in the project, and
// the shipped default profile already has Bloom (low-quality filtering, as
// here) and Tonemapping, so their variants stay.
using Carrom.Game.Art;
using Carrom.Game.Play;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Carrom.Rendering
{
    public static class TableRendering
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            CameraRig.Attached -= Configure;
            CameraRig.Attached += Configure;
        }

        /// <summary>The tier actually in force: Auto decided by memory, as App does.</summary>
        public static Quality Effective(Quality q)
        {
            if (q != Quality.Auto) return q;
            return SystemInfo.systemMemorySize >= 4000 ? Quality.High : Quality.Medium;
        }

        static void Configure(Camera cam)
        {
            var volume = new GameObject("Table post-processing").AddComponent<Volume>();
            volume.transform.SetParent(cam.transform, false);
            volume.isGlobal = true;
            volume.priority = 10;
            volume.sharedProfile = Profile();
            if (!cam.TryGetComponent<QualityWatcher>(out var watcher)) watcher = cam.gameObject.AddComponent<QualityWatcher>();
            watcher.Volume = volume;
            watcher.Apply(Effective(Settings.Quality));
            LimitLamp();
        }

        /// <summary>
        /// The lamp lights only the table and the glint only the pieces. URP
        /// reads a light's layers from its additional data, which Carrom.Game
        /// cannot reach. Lighting is set up before the camera is attached.
        /// </summary>
        static void LimitLamp()
        {
            foreach (var (light, layers) in Lighting.Layered)
                if (light != null)
                    light.GetUniversalAdditionalLightData().renderingLayers = layers;
        }

        static VolumeProfile Profile()
        {
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            p.name = "Table";

            var tone = p.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);

            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(1.15f);
            bloom.intensity.Override(0.22f);
            bloom.scatter.Override(0.6f);
            bloom.tint.Override(new Color(1f, 0.94f, 0.84f));
            bloom.highQualityFiltering.Override(false);

            // Soft and light: it frames the board, it does not black out the table.
            var vignette = p.Add<Vignette>(true);
            vignette.color.Override(new Color(0.08f, 0.04f, 0.015f));
            vignette.intensity.Override(0.17f);
            vignette.smoothness.Override(0.6f);
            vignette.center.Override(new Vector2(0.5f, 0.53f));

            // ACES pushes warm midtones toward orange; pull the saturation back so the
            // maple reads as honey-cream lacquer and the frame as wood, not oxblood.
            var grade = p.Add<ColorAdjustments>(true);
            grade.postExposure.Override(0.15f);
            grade.contrast.Override(4f);
            grade.saturation.Override(-14f);
            return p;
        }
    }

    /// <summary>Re-applies the quality tier when the player changes it in settings.</summary>
    public sealed class QualityWatcher : MonoBehaviour
    {
        public Volume Volume;
        Quality _applied = (Quality)(-1);
        float _next;

        public void Apply(Quality q)
        {
            _applied = q;
            var cam = GetComponent<Camera>();
            bool rich = q != Quality.Low;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = rich;
            data.renderShadows = rich;
            data.antialiasing = AntialiasingMode.None;
            data.dithering = rich;
            if (Volume != null) Volume.enabled = rich;
            Lighting.ApplyQuality(q);
        }

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            var q = TableRendering.Effective(Settings.Quality);
            if (q != _applied) Apply(q);
        }
    }
}
