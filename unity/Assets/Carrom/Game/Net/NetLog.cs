// Logging for the networking layer. The socket and the online session reach
// Unity only through here, which keeps them plain C# (and lets a console
// harness swap this file for a Console-backed one). Safe from any thread.
using UnityEngine;

namespace Carrom.Game.Net
{
    static class NetLog
    {
        /// <summary>Chatty per-message logging; off in players.</summary>
#if UNITY_EDITOR
        public static bool Verbose = true;
#else
        public static bool Verbose = false;
#endif

        public static void Info(string message)
        {
            if (Verbose) Debug.Log("[net] " + message);
        }

        public static void Warn(string message) => Debug.LogWarning("[net] " + message);
    }
}
