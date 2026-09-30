// The table's lighting: a warm key light with soft shadows, a trilight
// ambient, and a lamp for highlights on lacquer and acrylic. Owned by the
// art side, called once by App.
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.Rendering;

namespace Carrom.Game.Art
{
    public static class Lighting
    {
        public static void SetUp(Quality quality)
        {
            Light sun = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) sun = l;
            if (sun == null) sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(58f, -32f, 0f);
            sun.intensity = 1.15f;
            sun.color = new Color(1f, 0.95f, 0.86f);
            sun.shadows = quality == Quality.Low ? LightShadows.None : LightShadows.Soft;
            sun.shadowStrength = 0.7f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.56f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.32f, 0.25f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.1f, 0.07f);

            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.transform.position = new Vector3(0.1f, 0.85f, -0.25f);
            lamp.range = 2.2f;
            lamp.intensity = 0.45f;
            lamp.color = new Color(1f, 0.86f, 0.66f);
            lamp.shadows = LightShadows.None;
        }
    }
}
