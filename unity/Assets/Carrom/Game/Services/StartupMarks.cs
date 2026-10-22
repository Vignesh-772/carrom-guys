// Where a launch spends its time, phase by phase: App marks each step of the
// staged start-up here, and the launch ends with one log line,
//
//   [carrom] launch: app_awake 812 ms, first_frame 1020 ms, ... ready 2410 ms
//
// so `adb logcat | grep -E "Fully drawn|\[carrom\] launch"` gives numbers on
// any phone, with no analytics attached.
//
// Deliberately free of every other part of the game (analytics included):
// anything that wants the marks listens to Marked, which is how the
// telemetry's startup event can carry them without this file knowing it.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class StartupMarks
    {
        /// <summary>A launch has a handful of phases; anything past this is not a launch any more.</summary>
        public const int MaxMarks = 24;

        static readonly List<KeyValuePair<string, long>> Marks = new List<KeyValuePair<string, long>>();
        static bool _logged;

        /// <summary>Milliseconds since the process's engine started. Replaced by tests.</summary>
        public static Func<double> Clock = () => Time.realtimeSinceStartupAsDouble * 1000.0;

        /// <summary>Raised for each new mark, with its phase and time (ms): the hook for anything that reports launches.</summary>
        public static event Action<string, long> Marked;

        /// <summary>The marks so far, in the order they were reached.</summary>
        public static IReadOnlyList<KeyValuePair<string, long>> Recorded => Marks;

        /// <summary>
        /// <paramref name="phase"/> (snake_case) was reached now. Only its first time counts: a
        /// scene that loads again (the tests load it for every test) is not a second launch.
        /// Main thread.
        /// </summary>
        public static void Mark(string phase)
        {
            if (string.IsNullOrEmpty(phase) || Marks.Count >= MaxMarks) return;
            foreach (var m in Marks)
                if (m.Key == phase) return;
            long ms = (long)Clock();
            Marks.Add(new KeyValuePair<string, long>(phase, ms));
            try
            {
                Marked?.Invoke(phase, ms);
            }
            catch (Exception e)
            {
                // A listener's failure must never stop a launch.
                Debug.LogWarning($"[carrom] a start-up mark listener failed: {e.Message}");
            }
        }

        /// <summary>The time of <paramref name="phase"/>, or -1 if it was never reached.</summary>
        public static long At(string phase)
        {
            foreach (var m in Marks)
                if (m.Key == phase) return m.Value;
            return -1;
        }

        /// <summary>The marks as one line: "launch: app_awake 812 ms, first_frame 1020 ms".</summary>
        public static string Summary()
        {
            var b = new StringBuilder("launch:");
            for (int i = 0; i < Marks.Count; i++)
                b.Append(i == 0 ? " " : ", ").Append(Marks[i].Key).Append(' ').Append(Marks[i].Value).Append(" ms");
            return b.ToString();
        }

        /// <summary>Log <see cref="Summary"/> once per process: the launch is over.</summary>
        public static void LogOnce(string note = null)
        {
            if (_logged) return;
            _logged = true;
            Debug.Log("[carrom] " + Summary() + (string.IsNullOrEmpty(note) ? "" : " (" + note + ")"));
        }

        /// <summary>Forget every mark (tests only).</summary>
        public static void Reset()
        {
            Marks.Clear();
            _logged = false;
        }
    }
}
