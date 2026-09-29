// Starts the game in whatever scene loads first. Keeping the scene empty of
// game objects means there is no scene wiring to break: everything is built
// by App from code.
using UnityEngine;

namespace Carrom.Game
{
    static class Boot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Start()
        {
            if (Object.FindAnyObjectByType<App>() != null) return;
            new GameObject("Carrom").AddComponent<App>();
        }
    }
}
