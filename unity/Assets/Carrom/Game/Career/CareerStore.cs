// What the career keeps on the phone and nowhere else: each event's run
// (round reached, boards won and lost), the story beats already shown, and
// the beats earned by a loss that are still to show. Wins themselves are
// progress and live with the progression service's snapshot and queue.
// Saved through SafeFile, like the progression's, so a crash mid-save keeps
// one whole version.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Progression;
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

        /// <summary>Never throws: what cannot be read is left out, one entry at a time.</summary>
        void Load()
        {
            var o = SafeFile.Read(_path, "career");
            if (o == null) return;
            if (o["runs"] is JObject runs)
            {
                foreach (var p in runs.Properties())
                {
                    if (!(p.Value is JObject run))
                    {
                        Debug.LogWarning($"[career] skipping the run for {p.Name}: not an object");
                        continue;
                    }
                    Runs[p.Name] = new RunState
                    {
                        Round = Lenient.Int(run["round"]) ?? 0,
                        BoardsWon = Lenient.Int(run["boards_won"]) ?? 0,
                        BoardsLost = Lenient.Int(run["boards_lost"]) ?? 0,
                    };
                }
            }
            foreach (var s in Lenient.Strings(o["seen"])) Seen.Add(s);
            foreach (var s in Lenient.Strings(o["pending"])) Pending.Add(s);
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
            SafeFile.Write(_path, o, "career");
        }
    }
}
