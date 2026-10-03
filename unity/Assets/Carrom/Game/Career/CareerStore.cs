// What the career keeps on the phone and nowhere else: each event's run
// (round reached, boards won and lost), the story beats already shown, and
// the beats earned by a loss that are still to show. Wins themselves are
// progress and live with the progression service's snapshot and queue.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Career
{
    public sealed class CareerStore
    {
        public const string FileName = "career_state.json";
        const int Version = 1;

        public sealed class RunState
        {
            public int Round;
            public int BoardsWon;
            public int BoardsLost;
        }

        readonly string _path;

        public readonly Dictionary<string, RunState> Runs = new Dictionary<string, RunState>(StringComparer.Ordinal);
        public readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Beats a match earned that the state cannot imply (a lost final), oldest first.</summary>
        public readonly List<string> Pending = new List<string>();

        public CareerStore(string directory)
        {
            _path = Path.Combine(directory, FileName);
            Load();
        }

        void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                var o = JObject.Parse(File.ReadAllText(_path));
                if (o["runs"] is JObject runs)
                {
                    foreach (var p in runs.Properties())
                    {
                        Runs[p.Name] = new RunState
                        {
                            Round = (int?)p.Value["round"] ?? 0,
                            BoardsWon = (int?)p.Value["boards_won"] ?? 0,
                            BoardsLost = (int?)p.Value["boards_lost"] ?? 0,
                        };
                    }
                }
                foreach (var s in o["seen"] as JArray ?? new JArray()) Seen.Add((string)s);
                foreach (var s in o["pending"] as JArray ?? new JArray()) Pending.Add((string)s);
            }
            catch (Exception e) when (e is JsonException || e is IOException || e is InvalidCastException)
            {
                Debug.LogWarning($"[career] could not read {_path} ({e.Message}); starting the story afresh");
                Runs.Clear();
                Seen.Clear();
                Pending.Clear();
            }
        }

        public void Save()
        {
            var runs = new JObject();
            foreach (var kv in Runs.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                runs[kv.Key] = new JObject { ["round"] = kv.Value.Round, ["boards_won"] = kv.Value.BoardsWon, ["boards_lost"] = kv.Value.BoardsLost };
            var o = new JObject
            {
                ["version"] = Version,
                ["runs"] = runs,
                ["seen"] = new JArray(Seen.OrderBy(s => s, StringComparer.Ordinal)),
                ["pending"] = new JArray(Pending),
            };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string side = _path + ".tmp";
                File.WriteAllText(side, o.ToString(Formatting.None));
                File.Copy(side, _path, overwrite: true);
                File.Delete(side);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[career] could not save {_path}: {e.Message}");
            }
        }
    }
}
