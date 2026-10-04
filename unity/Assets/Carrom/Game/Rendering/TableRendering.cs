// URP setup for the table camera, built in code: Neutral tonemapping with a
// light grade (Art/Grade holds the numbers and models them, so painted
// things can be drawn in the exact colours they must show), a bloom that
// only deliberate glows pass, plus the camera's shadow and post-processing
// switches by quality tier (Low turns both off). No screen vignette: the
// arena paints its own (the same on every tier), and one over the board
// darkened its corners and the caps away from their colours.
//
// Not ACES: its hue and saturation rolloff cannot show a saturated colour at
// all (#FEE82E came out cream, the queen's red came out brick), so gold caps,
// a gold halo and a green-to-red power gauge were impossible under it.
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
            return SystemInfo.systemMemorySize >= ClientConfig.Current.HighQualityMinRamMb ? Quality.High : Quality.Medium;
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
        /// The glint lights only the pieces and the rail lights only the pocket
        /// rims. URP reads a light's layers from its additional data, which
        /// Carrom.Game cannot reach. Lighting is set up before the camera is attached.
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
            tone.mode.Override(TonemappingMode.Neutral);

            var bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(Grade.BloomThreshold);
            bloom.intensity.Override(0.3f);
            bloom.scatter.Override(0.6f);
            bloom.tint.Override(new Color(1f, 0.94f, 0.84f));
            bloom.highQualityFiltering.Override(false);

            // Grade models exactly these: change them there, not here.
            var grade = p.Add<ColorAdjustments>(true);
            grade.postExposure.Override(Grade.PostExposure);
            grade.contrast.Override(Grade.Contrast);
            grade.saturation.Override(Grade.Saturation);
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
            Grade.SetActive(rich);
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
