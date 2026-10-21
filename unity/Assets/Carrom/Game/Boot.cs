// Starts the game in whatever scene loads. Keeping the scene empty of game
// objects means there is no scene wiring to break: everything is built by
// App from code. App belongs to its scene, so every scene load that lacks
// one gets a fresh one (tests load the scene repeatedly).
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Carrom.Game
{
    static class Boot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Start()
        {
            StartupTimings.Mark("after_scene", checkpoint: true);
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Ensure();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Ensure();

        static void Ensure()
        {
            if (Object.FindAnyObjectByType<App>() != null) return;
            new GameObject("Carrom").AddComponent<App>();
        }
    }
}
