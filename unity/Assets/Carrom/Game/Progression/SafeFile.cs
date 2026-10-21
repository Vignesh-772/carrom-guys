// One JSON object kept in a file that a crash can never leave half-written.
// A save writes the whole object to a side file and then renames it over the
// file (File.Replace is a rename on Android and macOS), so the file is always
// one save or the next. A read takes the side file first when it parses: it
// only exists when a save stopped before its rename, and then it is the newest
// whole copy. A side file cut short does not parse, and the file is read.
using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Progression
{
    static class SafeFile
    {
        public static string SidePath(string path) => path + ".tmp";

        /// <summary>The newest whole object saved at <paramref name="path"/>, or null when there is none.</summary>
        public static JObject Read(string path, string tag)
        {
            foreach (var candidate in new[] { SidePath(path), path })
            {
                if (!File.Exists(candidate)) continue;
                try
                {
                    if (JToken.Parse(File.ReadAllText(candidate)) is JObject o) return o;
                    Debug.LogWarning($"[{tag}] {candidate} is not an object; skipping it");
                }
                catch (Exception e)
                {
                    // A cut-short or garbled copy: the other one may still be whole.
                    Debug.LogWarning($"[{tag}] could not read {candidate} ({e.Message})");
                }
            }
            return null;
        }

        public static void Write(string path, JObject o, string tag)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string side = SidePath(path);
                File.WriteAllText(side, o.ToString(Formatting.None));
                if (!File.Exists(path))
                {
                    File.Move(side, path);
                    return;
                }
                try
                {
                    File.Replace(side, path, null);
                }
                catch (PlatformNotSupportedException)
                {
                    // Not atomic, but a crash between the two leaves the whole side file, which Read prefers.
                    File.Delete(path);
                    File.Move(side, path);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[{tag}] could not save {path}: {e.Message}");
                // A full phone, most often: progress the player made is not on disk.
                Crash.Report(e, "save." + tag, ("file", Path.GetFileName(path)));
            }
        }
    }
}
