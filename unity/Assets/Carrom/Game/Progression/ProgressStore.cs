// What the progression service keeps on the phone between launches: the last
// Progress the server sent, and the reports it has not yet confirmed, in the
// order they happened. One JSON file under Application.persistentDataPath,
// written whole to a side file and then copied over, so a crash mid-write
// leaves the previous version rather than half of one.
//
// A report's local_id is made once, when the game ends, and saved with it: a
// retry after a lost answer or a relaunch sends the same id, and the server's
// idempotency on it means the game never counts twice.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Progression
{
    public enum ReportType
    {
        /// <summary>POST /games/report.</summary>
        Game,
        /// <summary>POST /career/result.</summary>
        Career,
        /// <summary>POST /journey/verify.</summary>
        Stage,
    }

    /// <summary>One report waiting for the server, in the order it happened.</summary>
    public sealed class QueuedReport
    {
        public ReportType Type;
        public string LocalId;
        /// <summary>The UTC day it happened on (days since 1970), for the day's missions and computer cap.</summary>
        public long Day;
        public DateTime AtUtc;
        public GameReportBody Game;
        public string EventId;
        public string StageId;
        public List<ShotInput> Shots = new List<ShotInput>();
        public int Stars;

        public JObject ToJson()
        {
            var o = new JObject
            {
                ["type"] = TypeName(Type),
                ["local_id"] = LocalId,
                ["day"] = Day,
                ["at"] = AtUtc.ToString("o"),
            };
            switch (Type)
            {
                case ReportType.Game:
                    o["report"] = Game.ToJson();
                    break;
                case ReportType.Career:
                    o["event_id"] = EventId;
                    break;
                default:
                    o["stage_id"] = StageId;
                    o["shots"] = new JArray(Shots.Select(CoreJson.ToJson));
                    o["stars"] = Stars;
                    break;
            }
            return o;
        }

        public static QueuedReport From(JToken t)
        {
            var type = ParseType((string)t["type"]);
            if (type == null || (string)t["local_id"] == null) return null;
            var r = new QueuedReport
            {
                Type = type.Value,
                LocalId = (string)t["local_id"],
                Day = (long?)t["day"] ?? 0,
                AtUtc = ProgressSnapshot.Time(t["at"]),
            };
            switch (r.Type)
            {
                case ReportType.Game:
                    r.Game = GameReportBody.From(t["report"]);
                    r.Game.LocalId = r.LocalId;
                    break;
                case ReportType.Career:
                    r.EventId = (string)t["event_id"];
                    break;
                default:
                    r.StageId = (string)t["stage_id"];
                    r.Shots = (t["shots"] as JArray ?? new JArray()).Select(CoreJson.ShotFrom).ToList();
                    r.Stars = (int?)t["stars"] ?? 0;
                    break;
            }
            return r;
        }

        static string TypeName(ReportType t) => t switch
        {
            ReportType.Game => "game",
            ReportType.Career => "career",
            _ => "stage",
        };

        static ReportType? ParseType(string s) => s switch
        {
            "game" => ReportType.Game,
            "career" => ReportType.Career,
            "stage" => ReportType.Stage,
            _ => (ReportType?)null,
        };
    }

    public sealed class ProgressStore
    {
        public const string FileName = "progress_state.json";
        const int Version = 1;

        readonly string _path;

        /// <summary>The last Progress the server sent, as sent; null before the first answer.</summary>
        public JObject ServerProgress;
        public DateTime SyncedAtUtc;
        public readonly List<QueuedReport> Queue = new List<QueuedReport>();

        public ProgressStore(string directory)
        {
            _path = Path.Combine(directory, FileName);
            Load();
        }

        public static string NewLocalId() => Guid.NewGuid().ToString("N");

        void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                var o = JObject.Parse(File.ReadAllText(_path));
                ServerProgress = o["progress"] as JObject;
                SyncedAtUtc = ProgressSnapshot.Time(o["synced_at"]);
                foreach (var q in o["queue"] as JArray ?? new JArray())
                {
                    var r = QueuedReport.From(q);
                    if (r != null) Queue.Add(r);
                }
            }
            catch (Exception e) when (e is JsonException || e is IOException || e is InvalidCastException || e is FormatException)
            {
                // Better a fresh start than no progression at all; the server still has the truth.
                Debug.LogWarning($"[progress] could not read {_path} ({e.Message}); starting from the server's copy");
                ServerProgress = null;
                Queue.Clear();
            }
        }

        public void Save()
        {
            var o = new JObject
            {
                ["version"] = Version,
                ["progress"] = ServerProgress == null ? JValue.CreateNull() : (JToken)ServerProgress,
                ["synced_at"] = SyncedAtUtc == default ? JValue.CreateNull() : new JValue(SyncedAtUtc.ToString("o")),
                ["queue"] = new JArray(Queue.Select(q => q.ToJson())),
            };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string side = _path + ".tmp";
                File.WriteAllText(side, o.ToString(Formatting.None));
                File.Copy(side, _path, overwrite: true);
                File.Delete(side);
            }
            catch (IOException e)
            {
                Debug.LogWarning($"[progress] could not save {_path}: {e.Message}");
            }
            catch (UnauthorizedAccessException e)
            {
                Debug.LogWarning($"[progress] could not save {_path}: {e.Message}");
            }
        }
    }
}
