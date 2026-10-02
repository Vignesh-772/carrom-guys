// The table's lighting: a warm key light about 55° up with soft shadows, a
// warm trilight ambient, a weak lamp over the board for a lacquer sheen, and
// a CC0 interior HDRI (Poly Haven wooden_lounge) as the reflection the
// lacquer and acrylic mirror. Owned by the art side, called once by App.
//
// The key light turns with the view: in pass-and-play the camera snaps to
// the next player's side, and shadows that suddenly fell the other way
// across the screen read as a glitch. They always fall down and to the right.
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Game.Art
{
    public static class Lighting
    {
        public const float KeyElevation = 55f;
        /// <summary>Key light bearing relative to the view: from the top left of the screen.</summary>
        const float KeyBearing = 140f;
        public const string Environment = "Carrom/Art/Env/wooden_lounge_1k";

        static Light _key, _lamp;
        static float _viewYaw;

        /// <summary>Where shadows fall, in world XZ, for the current view (unit length).</summary>
        public static Vector2 ShadowDirection
        {
            get
            {
                var f = Quaternion.Euler(0, KeyBearing + _viewYaw, 0) * Vector3.forward;
                return new Vector2(f.x, f.z).normalized;
            }
        }

        public static void SetUp(Quality quality)
        {
            _key = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) _key = l;
            if (_key == null) _key = new GameObject("Key light").AddComponent<Light>();
            _key.type = LightType.Directional;
            _key.color = new Color(1f, 0.93f, 0.82f);
            _key.shadowStrength = 0.72f;
            Aim();

            RenderSettings.ambientMode = AmbientMode.Trilight;
            var env = Resources.Load<Cubemap>(Environment);
            if (env != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = env;
            }
            ApplyQuality(quality);

            _lamp = new GameObject("Lamp").AddComponent<Light>();
            _lamp.type = LightType.Point;
            _lamp.range = 3.2f;
            _lamp.intensity = 0.12f;
            _lamp.color = new Color(1f, 0.88f, 0.7f);
            _lamp.shadows = LightShadows.None;
            Aim();
        }

        /// <summary>
        /// Low turns real-time shadows off (the pieces keep their contact
        /// shadows). It also has no tonemapping to roll the highlights off, so
        /// its light is a little lower, or the maple burns out to flat orange.
        /// </summary>
        public static void ApplyQuality(Quality quality)
        {
            bool low = quality == Quality.Low;
            float k = low ? 0.82f : 1f;
            if (_key != null)
            {
                _key.shadows = low ? LightShadows.None : LightShadows.Soft;
                _key.intensity = 1.35f * k;
            }
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.5f, 0.44f) * k;
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.34f, 0.27f) * k;
            RenderSettings.ambientGroundColor = new Color(0.16f, 0.12f, 0.09f) * k;
            RenderSettings.reflectionIntensity = 0.9f * k;
        }

        /// <summary>Turn the lights with the camera (yaw in degrees, as CameraRig sets it).</summary>
        public static void FaceView(float yaw)
        {
            _viewYaw = yaw;
            Aim();
        }

        static void Aim()
        {
            if (_key != null) _key.transform.rotation = Quaternion.Euler(KeyElevation, KeyBearing + _viewYaw, 0f);
            if (_lamp != null)
                // Above the board, toward the top left of the view: its sheen sits just up-left of centre.
                _lamp.transform.position = Quaternion.Euler(0, _viewYaw, 0) * new Vector3(-0.16f, 1.25f, 0.22f);
        }
    }
}
