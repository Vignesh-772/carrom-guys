// URP setup for the table camera, built in code: Neutral tonemapping with a
// light grade (Art/Grade holds the numbers and models them, so painted
// things can be drawn in the exact colours they must show), a bloom that
// only deliberate glows pass, plus the camera's shadow and post-processing
// switches by tier (QualityTier; Low turns both off). No screen vignette:
// the arena paints its own (the same on every tier), and one over the board
// darkened its corners and the caps away from their colours. The scene's
// default profile still carries a 0.2 vignette, so this one overrides it to
// nothing.
//
// Not ACES: its hue and saturation rolloff cannot show a saturated colour at
// all (#FEE82E came out cream, the queen's red came out brick), so gold caps,
// a gold halo and a green-to-red power gauge were impossible under it.
//
// What each tier costs, and why it is set where it is:
//   - Bloom runs only while a hot burst sprite is alive (Fx.AnyHot): nothing
//     else on the table reaches its threshold, and its prefilter, mip chain
//     and composite were about a third of every frame's bandwidth.
//   - Under an opaque page (CameraRig.Covered) the camera has no shadows and
//     no post-processing either, so URP only clears straight to the screen.
//   - Per-camera switches (HDR, MSAA, shadows, post) take effect next frame.
//     MSAA's sample count and the shadow map's size live on the pipeline
//     asset; they are set on the loaded asset in a player only, because in
//     the editor that object is the project's own file and would be saved.
//
// Its own assembly because it needs URP's runtime types, which Carrom.Game
// does not reference (and the dotnet compile harness cannot build). It hooks
// itself in before the first scene loads and configures every camera the
// rig attaches, so App needs no change.
//
// The profile is made at runtime. That is safe for the build: URP strips
// post-processing variants by the VolumeProfile assets in the project, and
// the shipped default profile already has Bloom (low-quality filtering, as
// here) and Tonemapping, so their variants stay. Every switch here only turns
// a feature off relative to the shipped asset, which URP handles without a
// variant of its own (shadows off renders an empty shadow map for the
// stripped "off" variant; additional lights off leaves an empty light loop).
using Carrom.Game.Art;
using Carrom.Game.Effects;
using Carrom.Game.Play;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Carrom.Rendering
{
    public static class TableRendering
    {
        /// <summary>Bloom's strength while a burst is alive.</summary>
        public const float BloomIntensity = 0.3f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            CameraRig.Attached -= Configure;
            CameraRig.Attached += Configure;
        }

        static void Configure(Camera cam)
        {
            var volume = new GameObject("Table post-processing").AddComponent<Volume>();
            volume.transform.SetParent(cam.transform, false);
            volume.isGlobal = true;
            volume.priority = 10;
            volume.sharedProfile = Profile(out var bloom);
            if (!cam.TryGetComponent<QualityWatcher>(out var watcher)) watcher = cam.gameObject.AddComponent<QualityWatcher>();
            watcher.Volume = volume;
            watcher.Bloom = bloom;
            watcher.Apply(QualityTier.Current, cam.TryGetComponent<CameraRig>(out var rig) && rig.Covered);
            LimitLamp();
        }

        /// <summary>
        /// The glint lights only the pieces and the fill only the table. URP reads a
        /// light's layers from its additional data, which Carrom.Game cannot reach.
        /// Lighting is set up before the camera is attached.
        /// </summary>
        static void LimitLamp()
        {
            foreach (var (light, layers) in Lighting.Layered)
                if (light != null)
                    light.GetUniversalAdditionalLightData().renderingLayers = layers;
        }

        static VolumeProfile Profile(out Bloom bloom)
        {
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            p.name = "Table";

            var tone = p.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);

            bloom = p.Add<Bloom>(true);
            bloom.threshold.Override(Grade.BloomThreshold);
            // Off until a burst is alive (QualityWatcher).
            bloom.intensity.Override(0f);
            bloom.scatter.Override(0.6f);
            bloom.tint.Override(new Color(1f, 0.94f, 0.84f));
            bloom.highQualityFiltering.Override(false);

            // Grade models exactly these: change them there, not here.
            var grade = p.Add<ColorAdjustments>(true);
            grade.postExposure.Override(Grade.PostExposure);
            grade.contrast.Override(Grade.Contrast);
            grade.saturation.Override(Grade.Saturation);

            var vignette = p.Add<Vignette>(true);
            vignette.intensity.Override(0f);
            return p;
        }
    }

    /// <summary>Applies the tier and the covered state to the camera, and runs bloom only while a burst needs it.</summary>
    public sealed class QualityWatcher : MonoBehaviour
    {
        public Volume Volume;
        public Bloom Bloom;
        Quality _tier = (Quality)(-1);
        bool _covered, _post;
        CameraRig _rig;
        /// <summary>Frames left with bloom forced on, so its shaders exist before the first pot.</summary>
        int _warm;
        bool _warmed;

        public void Apply(Quality tier, bool covered)
        {
            _tier = tier;
            _covered = covered;
            var look = TierLook.For(tier);
            var cam = GetComponent<Camera>();
            _post = look.Post && !covered;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = _post;
            data.renderShadows = look.RealShadows && !covered;
            data.antialiasing = AntialiasingMode.None;
            data.dithering = _post;
            if (Volume != null) Volume.enabled = _post;
            // The tier's light and grade, not the cover's: the painted parts are painted for
            // the grade, and repainting them every time a page opened would be the opposite
            // of saving work.
            Lighting.ApplyQuality(look);
            Grade.SetActive(look.Post);
            ApplyToAsset(look);
            if (Bloom != null)
            {
                // Medium starts bloom's chain at a quarter size and stops it sooner.
                bool medium = tier == Quality.Medium;
                Bloom.downscale.Override(medium ? BloomDownscaleMode.Quarter : BloomDownscaleMode.Half);
                Bloom.maxIterations.Override(medium ? 4 : 6);
            }
            if (_post && !_warmed)
            {
                // The first frame with bloom builds its shaders and pipeline states: better
                // behind the opening of a match than at its first pot.
                _warmed = true;
                _warm = 2;
            }
        }

        static void ApplyToAsset(TierLook look)
        {
#if !UNITY_EDITOR
            var asset = UniversalRenderPipeline.asset;
            if (asset == null) return;
            if (asset.msaaSampleCount != look.Msaa) asset.msaaSampleCount = look.Msaa;
            if (look.ShadowMap > 0 && asset.mainLightShadowmapResolution != look.ShadowMap) asset.mainLightShadowmapResolution = look.ShadowMap;
            // The pipeline copies the asset's MSAA to the back buffer only when it is created;
            // a change rebuilds the back buffer, so only a real one is made.
            int backBuffer = look.Msaa > 1 ? look.Msaa : 0;
            if (QualitySettings.antiAliasing != backBuffer) QualitySettings.antiAliasing = backBuffer;
#endif
        }

        // After every Update and coroutine of the frame, so a burst spawned this frame blooms this frame.
        void LateUpdate()
        {
            if (_rig == null) TryGetComponent(out _rig);
            var tier = QualityTier.Current;
            bool covered = _rig != null && _rig.Covered;
            if (tier != _tier || covered != _covered) Apply(tier, covered);
            if (Bloom == null) return;
            bool on = _post && (Fx.AnyHot || _warm > 0);
            if (_warm > 0) _warm--;
            float want = on ? TableRendering.BloomIntensity : 0f;
            if (Bloom.intensity.value != want) Bloom.intensity.value = want;
        }
    }
}
