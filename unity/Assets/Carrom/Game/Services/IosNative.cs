// The iPhone's own APIs the game calls, through Plugins/iOS/CarromNative.mm,
// and the iOS side of room voice that does not need the LiveKit package (so
// the compile harness checks it). Everywhere but an iOS player each call does
// nothing and says so (null, false, true for "may record"). Like haptics and
// sound, the decoration here fails silently.
using System;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class IosNative
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern string CarromBundleVersion();
        [DllImport("__Internal")] static extern void CarromImpact(float strength);
        [DllImport("__Internal")] static extern void CarromShare(string text);
        [DllImport("__Internal")] static extern int CarromTakeBackgrounded();
        [DllImport("__Internal")] static extern void CarromRestoreGameAudio();
        [DllImport("__Internal")] static extern int CarromMicrophonePermission();
        [DllImport("__Internal")] static extern void CarromRequestMicrophonePermission();
#endif

        /// <summary>The app's CFBundleVersion, or null off iOS.</summary>
        public static string BundleVersion()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                return CarromBundleVersion();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] could not read CFBundleVersion: " + e.Message);
            }
#endif
            return null;
        }

        /// <summary>A Taptic Engine tap for an impact of that strength (0–1).</summary>
        public static void Impact(float strength)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                CarromImpact(Mathf.Clamp01(strength));
            }
            catch (Exception)
            {
                // Decoration only.
            }
#endif
        }

        /// <summary>Opens the system share sheet with the text. False when there is none here.</summary>
        public static bool Share(string text)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                CarromShare(text ?? "");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] share sheet failed: " + e.Message);
            }
#endif
            return false;
        }

        /// <summary>True once if the app has been in the background since the last call.</summary>
        public static bool TakeBackgrounded()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                return CarromTakeBackgrounded() != 0;
            }
            catch (Exception)
            {
                return false;
            }
#else
            return false;
#endif
        }

        /// <summary>
        /// Whether room voice may open the microphone, asking iOS the first time. Without
        /// the answer, a refused microphone records silence with no error, and the player
        /// would be told they are talking. Always true off iOS (Android asks in LiveKit).
        /// Asked natively: Unity's own request answers "denied" in a build whose scripts
        /// never use its Microphone class, and this game's never do.
        /// </summary>
#pragma warning disable CS1998 // Off iOS the answer is immediate.
        public static async Awaitable<bool> MayRecord()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                int state = CarromMicrophonePermission();
                if (state < 0)
                {
                    CarromRequestMicrophonePermission();
                    // The game pauses behind iOS's alert; the answer is there when it resumes.
                    while ((state = CarromMicrophonePermission()) < 0) await Awaitable.NextFrameAsync();
                }
                return state > 0;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] microphone permission: " + e.Message);
                return false;
            }
#else
            return true;
#endif
        }
#pragma warning restore CS1998

        static int _calls;

        /// <summary>Room voice takes the audio session (LiveKit's platform audio); pairs with <see cref="AfterCall"/>.</summary>
        public static void BeforeCall() => _calls++;

        /// <summary>
        /// Puts the game's own sound back after a voice call. LiveKit documents that on iOS,
        /// disposing its platform audio stops Unity's audio output, and it leaves the session
        /// in the phone-call category: the session goes back to ambient and Unity's output
        /// thread restarts, once WebRTC has finished letting go of it, and only if no other
        /// call took the session meanwhile (a rejoin).
        /// </summary>
        public static void AfterCall()
        {
            if (_calls > 0) _calls--;
#if UNITY_IOS && !UNITY_EDITOR
            RestoreGameAudioSoon().Forget("voice.restore_audio");
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        static async Awaitable RestoreGameAudioSoon()
        {
            await Awaitable.WaitForSecondsAsync(0.5f);
            if (_calls > 0) return;
            try
            {
                CarromRestoreGameAudio();
                AudioSettings.Mobile.StopAudioOutput();
                AudioSettings.Mobile.StartAudioOutput();
                // The last resort only: the game's sounds are clips it synthesised itself,
                // which a full reset may not bring back.
                if (!AudioSettings.Mobile.audioOutputStarted) AudioSettings.Reset(AudioSettings.GetConfiguration());
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] could not restore game audio: " + e.Message);
            }
        }
#endif
    }
}
