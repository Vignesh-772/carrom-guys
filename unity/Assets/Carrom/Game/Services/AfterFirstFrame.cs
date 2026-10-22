// Start-up work that must not hold up the first frame: the Remote Config and
// Play Games bridges (synchronous JNI and binder calls into Google Play
// services) and the app-config request. Everything the first frames draw
// comes from the cached copies adopted before the scene loaded, so these can
// wait until the loading view is on screen, then start one frame apart.
//
// Self-contained on purpose: it counts frames itself rather than waiting for
// App, so a launch that fails to build the table still gets its services.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class AfterFirstFrame
    {
        static readonly Queue<(string what, Action run)> Waiting = new Queue<(string, Action)>();
        static Host _host;
        static bool _passed;

        /// <summary>
        /// Run <paramref name="run"/> once the first frame has been drawn (the next frame if it
        /// already has), one queued action per frame. <paramref name="what"/> names it in a
        /// failure's log line.
        /// Main thread.
        /// </summary>
        public static void Run(string what, Action run)
        {
            if (run == null) return;
            Waiting.Enqueue((what, run));
            if (_host == null)
            {
                var go = new GameObject("AfterFirstFrame") { hideFlags = HideFlags.HideInHierarchy };
                UnityEngine.Object.DontDestroyOnLoad(go);
                _host = go.AddComponent<Host>();
            }
        }

        static void Next()
        {
            if (Waiting.Count == 0) return;
            var (what, run) = Waiting.Dequeue();
            try
            {
                run();
            }
            catch (Exception e)
            {
                // A service that never started is a launch that half worked: Crashlytics hears of it.
                Crash.Report(e, "startup.service", ("service", what));
                Debug.LogWarning($"[carrom] {what} failed to start: {e.Message}");
            }
        }

        sealed class Host : MonoBehaviour
        {
            int _frames;

            void Update()
            {
                // Update runs before its frame is drawn: in the second frame's, the first is on screen.
                if (!_passed && ++_frames < 2) return;
                _passed = true;
                Next();
                if (Waiting.Count > 0) return;
                _host = null;
                Destroy(gameObject);
            }
        }
    }
}
