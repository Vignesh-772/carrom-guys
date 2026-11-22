// Telemetry's once-a-frame work, as a system in Unity's player loop rather
// than a MonoBehaviour: it needs no GameObject, lives across scene loads and
// runs after everything else in the frame. It times the frame, tells the
// watchdog the main thread is alive, and drains the queue: the one place
// where queued telemetry reaches JNI.
//
// Installed only where telemetry is (an Android or iPhone player); insertion is
// idempotent, so a second install replaces the first.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Carrom.Game
{
    public static class TelemetryLoop
    {
        /// <summary>The player loop system's own type, so it can be found again.</summary>
        struct Marker
        {
        }

        static long _frame;

        public static void Install()
        {
            try
            {
                var root = PlayerLoop.GetCurrentPlayerLoop();
                var systems = root.subSystemList;
                if (systems == null) return;
                for (int i = 0; i < systems.Length; i++)
                {
                    if (systems[i].type != typeof(PostLateUpdate)) continue;
                    var list = new List<PlayerLoopSystem>(systems[i].subSystemList ?? Array.Empty<PlayerLoopSystem>());
                    list.RemoveAll(s => s.type == typeof(Marker));
                    list.Add(new PlayerLoopSystem { type = typeof(Marker), updateDelegate = Tick });
                    systems[i].subSystemList = list.ToArray();
                    root.subSystemList = systems;
                    PlayerLoop.SetPlayerLoop(root);
                    return;
                }
            }
            catch (Exception)
            {
                // Without the loop nothing drains: telemetry goes quiet, the game plays on.
            }
        }

        static void Tick()
        {
            try
            {
                _frame++;
                StartupTimings.FrameDone(_frame);
                // The first frames carry the start-up itself, which StartupTimings reports.
                if (_frame > 3) PerfStats.Frame(Time.unscaledDeltaTime * 1000f);
                MainThreadWatchdog.Beat();
                Telemetry.Drain();
            }
            catch (Exception)
            {
                // Decoration.
            }
        }
    }
}
