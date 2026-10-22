// Watches an iOS player come back from the background. LiveKit documents that
// on iOS with Unity 6 a trip to the background breaks its platform audio, so
// room voice hangs up and joins again on the way back (the mic follows the
// saved choice, as on any join). Only a real trip counts (CarromNative.mm sets
// it): OnApplicationPause also fires for the notification centre and for the
// microphone permission alert itself, which must not restart the call.
using UnityEngine;

namespace Carrom.Game.Services
{
    public sealed class IosLifecycle : MonoBehaviour
    {
        // Once per process, outliving scene loads; App belongs to its scene, this does not.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartWatching()
        {
            if (!PlatformRules.RunningOnIos) return;
            var go = new GameObject("IosLifecycle") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<IosLifecycle>();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused || !IosNative.TakeBackgrounded()) return;
            RoomVoice.Shared.Rejoin().Forget("voice.rejoin");
        }
    }
}
