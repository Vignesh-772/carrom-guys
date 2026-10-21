// Short vibrations scaled to impact strength. Android's VibrationEffect
// (API 26+, our minSdk) supports amplitude; on iOS the Taptic Engine's impact
// intensity does the same (IosNative); elsewhere this is a no-op.
// Like sound, haptics are decoration and fail silently.
using System;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class Haptics
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject _vibrator;
        static bool _failed;

        static AndroidJavaObject Vibrator()
        {
            if (_vibrator != null || _failed) return _vibrator;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                _vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
            }
            catch (Exception)
            {
                _failed = true;
            }
            return _vibrator;
        }
#endif

        /// <param name="strength">0–1.</param>
        public static void Pulse(float strength)
        {
            if (!Settings.Haptics || strength < 0.05f) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var v = Vibrator();
                if (v == null) return;
                long ms = (long)Mathf.Lerp(8, 28, strength);
                int amplitude = (int)Mathf.Lerp(40, 255, strength);
                using var effectClass = new AndroidJavaClass("android.os.VibrationEffect");
                using var effect = effectClass.CallStatic<AndroidJavaObject>("createOneShot", ms, amplitude);
                v.Call("vibrate", effect);
            }
            catch (Exception)
            {
                // Decoration only.
            }
#elif UNITY_IOS && !UNITY_EDITOR
            IosNative.Impact(strength);
#endif
        }
    }
}
