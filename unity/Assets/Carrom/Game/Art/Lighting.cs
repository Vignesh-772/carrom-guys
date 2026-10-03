// The table's lighting: a warm key light about 55° up with soft shadows, a
// weak shadowless fill from the opposite side (so the far rails keep their
// grain instead of falling to black), a lamp straight over the board, a warm
// trilight ambient, and a CC0 interior HDRI (Poly Haven wooden_lounge) as
// the reflection the lacquer and acrylic mirror. Owned by the art side,
// called once by App.
//
// The lamp lights only the table, by rendering layers: the camera looks
// straight down past it, so on the board's lacquer a light over the board
// reflects as a white blot over the centre design. On the table it makes
// the pool of light the board sits in, and a soft sheen on the lacquered
// planks round the board.
//
// The glint lights only the pieces, from the key light's side but steeper:
// on a piece's pillowed top it lays the small highlight on the upper-left
// shoulder that makes a coin read as a glossy puck. Straight overhead it put
// a white blob on the middle of every striker, over its printed design.
//
// Two rail lights light only the frame (and the pocket rims), one from the
// top of the screen and one from the left, each square to a pair of rails.
// The key light comes in across the corner, and a lacquered rail, rounded
// only across its width, cannot mirror a light from the diagonal: the rails
// stayed matte. Square on, each rail mirrors one of them as a stripe along
// its crown (on the outer slope of the top and left rails, the inner slope
// of the bottom and right ones, as one window to the upper left would) and
// a fine bright line on the round-over at an edge.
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

        static Light _key, _fill, _lamp, _glint, _railTop, _railLeft;
        static float _viewYaw;

        /// <summary>The view's yaw in degrees (as CameraRig sets it): which way is up the screen.</summary>
        public static float ViewYaw => _viewYaw;

        /// <summary>Up the screen, in world XZ (unit length): effects fall the other way.</summary>
        public static Vector3 ScreenUp => Quaternion.Euler(0, _viewYaw, 0) * Vector3.forward;

        /// <summary>Right on the screen, in world XZ (unit length).</summary>
        public static Vector3 ScreenRight => Quaternion.Euler(0, _viewYaw, 0) * Vector3.right;

        /// <summary>Where the key light comes from (unit, world), for effects that shade themselves.</summary>
        public static Vector3 KeyDirection => _key != null ? -_key.transform.forward : Quaternion.Euler(KeyElevation, KeyBearing + _viewYaw, 0f) * Vector3.back;

        /// <summary>Rendering layer of the table top: the lamp lights it.</summary>
        public const uint TableLayer = 1u << 1;
        /// <summary>Rendering layer of the coins and the striker: the glint lights them.</summary>
        public const uint PieceLayer = 1u << 2;
        /// <summary>Rendering layer of the rails and the pocket rims: the rail lights light them.</summary>
        public const uint FrameLayer = 1u << 3;

        /// <summary>How far from straight down the rail lights come in: each rail's crown mirrors them where it leans half that.</summary>
        public const float RailLightTilt = 30f;

        /// <summary>
        /// The lights limited to some rendering layers, with their layers: the
        /// rendering setup (which can reach URP's light data) applies them.
        /// </summary>
        public static (Light light, uint layers)[] Layered => new[] { (_lamp, TableLayer), (_glint, PieceLayer), (_railTop, FrameLayer), (_railLeft, FrameLayer) };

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
            _key.shadowStrength = 0.78f;
            // Two directional lights now: say which one is the sun, or URP may cast
            // shadows from the brighter-looking one.
            RenderSettings.sun = _key;

            _fill = new GameObject("Fill light").AddComponent<Light>();
            _fill.type = LightType.Directional;
            _fill.color = new Color(0.86f, 0.9f, 1f);
            _fill.shadows = LightShadows.None;

            // Straight over the board: on the table, full round the frame and fading
            // toward the screen's edges.
            _lamp = new GameObject("Lamp").AddComponent<Light>();
            _lamp.type = LightType.Spot;
            _lamp.range = 5f;
            _lamp.spotAngle = 110f;
            _lamp.innerSpotAngle = 45f;
            _lamp.color = new Color(1f, 0.86f, 0.66f);
            _lamp.shadows = LightShadows.None;
            _lamp.renderingLayerMask = (int)TableLayer;

            // From the key light's side, steeper: the pieces' highlights only.
            _glint = new GameObject("Glint").AddComponent<Light>();
            _glint.type = LightType.Directional;
            _glint.color = new Color(1f, 0.95f, 0.88f);
            _glint.shadows = LightShadows.None;
            _glint.renderingLayerMask = (int)PieceLayer;

            _railTop = RailLight("Rail light (top)");
            _railLeft = RailLight("Rail light (left)");

            RenderSettings.ambientMode = AmbientMode.Trilight;
            var env = Resources.Load<Cubemap>(Environment);
            if (env != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = env;
            }
            ApplyQuality(quality);
            Aim();
        }

        /// <summary>
        /// Low turns real-time shadows off (the pieces keep their contact
        /// shadows). It also has no tonemapping to roll the highlights off and
        /// pull the warm tones back, so its light is lower and a little whiter,
        /// or the maple burns out to flat orange and the table glows.
        /// </summary>
        public static void ApplyQuality(Quality quality)
        {
            bool low = quality == Quality.Low;
            float k = low ? 0.74f : 1f;
            if (_key != null)
            {
                _key.shadows = low ? LightShadows.None : LightShadows.Soft;
                _key.intensity = 1.22f * k;
                _key.color = low ? new Color(1f, 0.95f, 0.88f) : new Color(1f, 0.92f, 0.8f);
            }
            if (_fill != null) _fill.intensity = 0.2f * k;
            if (_lamp != null) _lamp.intensity = 2.9f * (low ? 0.42f : 1f);
            if (_glint != null) _glint.intensity = 0.55f * k;
            // Mostly seen as their reflection: their light on the wood itself is a
            // few percent of the key's. Low has no tonemapper to roll the stripe off.
            if (_railTop != null) _railTop.intensity = 0.17f * (low ? 0.75f : 1f);
            if (_railLeft != null) _railLeft.intensity = 0.15f * (low ? 0.75f : 1f);
            RenderSettings.ambientSkyColor = new Color(0.5f, 0.46f, 0.42f) * k;
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.33f, 0.27f) * k;
            RenderSettings.ambientGroundColor = new Color(0.16f, 0.12f, 0.09f) * k;
            RenderSettings.reflectionIntensity = 0.95f * k;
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
            if (_fill != null) _fill.transform.rotation = Quaternion.Euler(38f, KeyBearing + 180f + _viewYaw, 0f);
            if (_lamp != null) _lamp.transform.SetPositionAndRotation(new Vector3(0f, 2.2f, 0f), Quaternion.Euler(90f, _viewYaw, 0f));
            if (_glint != null) _glint.transform.rotation = Quaternion.Euler(62f, KeyBearing + _viewYaw, 0f);
            // From the top of the screen and from its left, square to the rails.
            if (_railTop != null) _railTop.transform.rotation = Quaternion.Euler(90f - RailLightTilt, 180f + _viewYaw, 0f);
            if (_railLeft != null) _railLeft.transform.rotation = Quaternion.Euler(90f - RailLightTilt, 90f + _viewYaw, 0f);
        }

        static Light RailLight(string name)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(1f, 0.95f, 0.86f);
            l.shadows = LightShadows.None;
            l.renderingLayerMask = (int)FrameLayer;
            return l;
        }
    }
}
