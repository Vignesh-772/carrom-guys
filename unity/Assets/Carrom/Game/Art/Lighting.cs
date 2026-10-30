// The table's lighting: a warm key light about 55° up with soft shadows, a
// weak shadowless fill from the opposite side, a warm trilight ambient, and
// a CC0 interior HDRI (Poly Haven wooden_lounge) as the reflection the
// lacquer and acrylic mirror. Owned by the art side, called once by App.
//
// There is no lamp over the board any more: the arena's glow is painted
// (Art/Arena), and a light over the board reflected in its lacquer as a
// white blot on the centre design.
//
// The glint lights only the pieces, from the key light's side but steeper:
// on a piece's pillowed top it lays the small highlight on the upper-left
// shoulder that makes a coin read as a glossy puck. Straight overhead it put
// a white blob on the middle of every striker, over its printed design.
//
// The pocket rims' turned bead is painted (ProceduralTextures.PocketBead),
// as the rails are: it used to be lit by two rail lights of its own, and in
// URP every extra directional light sits in every lit pixel's light loop, so
// a 3 px ring cost the whole board two light evaluations a pixel. Low turns
// the fill and the glint off too, and lights the table with the key alone.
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

        static Light _key, _fill, _glint;
        static float _viewYaw;

        /// <summary>The view's yaw in degrees (as CameraRig sets it): which way is up the screen.</summary>
        public static float ViewYaw => _viewYaw;

        /// <summary>Up the screen, in world XZ (unit length): effects fall the other way.</summary>
        public static Vector3 ScreenUp => Quaternion.Euler(0, _viewYaw, 0) * Vector3.forward;

        /// <summary>Right on the screen, in world XZ (unit length).</summary>
        public static Vector3 ScreenRight => Quaternion.Euler(0, _viewYaw, 0) * Vector3.right;

        /// <summary>Where the key light comes from (unit, world), for effects that shade themselves.</summary>
        public static Vector3 KeyDirection => _key != null ? -_key.transform.forward : Quaternion.Euler(KeyElevation, KeyBearing + _viewYaw, 0f) * Vector3.back;

        /// <summary>Rendering layer of the coins and the striker: the glint lights them.</summary>
        public const uint PieceLayer = 1u << 2;

        /// <summary>
        /// The lights limited to some rendering layers, with their layers: the
        /// rendering setup (which can reach URP's light data) applies them.
        /// </summary>
        public static (Light light, uint layers)[] Layered => new[]
        {
            (_key, 1u | PieceLayer), (_fill, 1u), (_glint, PieceLayer),
        };

        /// <summary>Where shadows fall, in world XZ, for the current view (unit length).</summary>
        public static Vector2 ShadowDirection
        {
            get
            {
                var f = Quaternion.Euler(0, KeyBearing + _viewYaw, 0) * Vector3.forward;
                return new Vector2(f.x, f.z).normalized;
            }
        }

        public static void SetUp(TierLook look)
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

            _key.renderingLayerMask = (int)(1u | PieceLayer);

            // The fill lifts the table's shadows but leaves the pieces alone: on their
            // glossy tops it laid a second glint at the lower right, which flattened
            // the bright-top, dark-lip shading that makes a coin read as a button.
            _fill = new GameObject("Fill light").AddComponent<Light>();
            _fill.type = LightType.Directional;
            _fill.color = new Color(0.86f, 0.9f, 1f);
            _fill.shadows = LightShadows.None;
            _fill.renderingLayerMask = (int)1u;

            // From the key light's side, steeper: the pieces' highlights only.
            _glint = new GameObject("Glint").AddComponent<Light>();
            _glint.type = LightType.Directional;
            _glint.color = new Color(1f, 0.95f, 0.88f);
            _glint.shadows = LightShadows.None;
            _glint.renderingLayerMask = (int)PieceLayer;


            RenderSettings.ambientMode = AmbientMode.Trilight;
            var env = Resources.Load<Cubemap>(Environment);
            if (env != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = env;
            }
            ApplyQuality(look);
            Aim();
        }

        /// <summary>
        /// Without real-time shadows the pieces keep their contact shadows.
        /// Without post-processing there is no tonemapping to roll the
        /// highlights off and pull the warm tones back, so the light is lower
        /// and a little whiter, or the maple burns out to flat orange and the
        /// table glows. Without the extra lights the key takes over the fill's
        /// share of the board, so the surface keeps its brightness.
        /// </summary>
        public static void ApplyQuality(TierLook look)
        {
            bool plain = !look.Post;
            float k = plain ? 0.74f : 1f;
            if (_key != null)
            {
                _key.shadows = look.RealShadows ? LightShadows.Soft : LightShadows.None;
                // The fill reaches the flat board at sin 38°, the key at sin 55°: 0.15 of key is the fill's 0.2.
                _key.intensity = (1.22f + (look.ExtraLights ? 0f : 0.15f)) * k;
                _key.color = plain ? new Color(1f, 0.95f, 0.88f) : new Color(1f, 0.92f, 0.8f);
            }
            if (_fill != null)
            {
                _fill.intensity = 0.2f * k;
                _fill.enabled = look.ExtraLights;
            }
            if (_glint != null)
            {
                _glint.intensity = 0.55f * k;
                _glint.enabled = look.ExtraLights;
            }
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
            if (_glint != null) _glint.transform.rotation = Quaternion.Euler(62f, KeyBearing + _viewYaw, 0f);
        }
    }
}
