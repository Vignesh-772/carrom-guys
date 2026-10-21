// The game's most recent log lines, kept in memory so "Report a problem" can attach
// them. Nothing is written to disk and nothing leaves the phone unless the player
// sends a report with the box ticked.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class LogTail
    {
        const int Lines = 200;
        static readonly Queue<string> Recent = new Queue<string>();
        static readonly object Gate = new object();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Install()
        {
            Application.logMessageReceivedThreaded -= Add;
            Application.logMessageReceivedThreaded += Add;
        }

        static void Add(string message, string stack, LogType type)
        {
            string line = type == LogType.Exception || type == LogType.Error
                ? $"{type}: {message}\n{stack}"
                : $"{type}: {message}";
            lock (Gate)
            {
                Recent.Enqueue(line);
                while (Recent.Count > Lines) Recent.Dequeue();
            }
        }

        /// <summary>The recent lines, oldest first, with tokens, codes and emails taken out (they leave the phone).</summary>
        public static string Text()
        {
            var sb = new StringBuilder();
            lock (Gate)
            {
                foreach (var line in Recent) sb.AppendLine(line);
            }
            return TelemetryScrub.Text(sb.ToString());
        }
    }
}
