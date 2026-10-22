// What the progression service keeps on the phone between launches: the last
// Progress the server sent, and the reports it has not yet confirmed, in the
// order they happened. One JSON file under Application.persistentDataPath,
// saved through SafeFile, so a crash mid-save leaves one whole version. A
// file that is odd in places loses only those places: one bad queue entry is
// skipped, never the queue.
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
        /// <summary>
        /// The UTC day it happened on (days since 1970). Only a record: the server
        /// applies a report's missions and computer cap on the day it receives it.
        /// </summary>
        public long Day;
        public DateTime AtUtc;
        public GameReportBody Game;
        public string EventId;
        public string StageId;
        public List<ShotInput> Shots = new List<ShotInput>();
        public int Stars;
        /// <summary>
        /// A Journey claim's rules version: the one the stage was played on, stamped when the
        /// win is queued and kept through an app update, so the server replays it on that
        /// version's core (docs/api.md, Rules versions). A claim saved before versions has
        /// none and was played on 1.
        /// </summary>
        public int Rules = 1;
        /// <summary>Times sending it failed on the phone itself (not for want of a server); see ProgressionService.MaxFaults.</summary>
        public int Faults;

        public JObject ToJson()
        {
            var o = new JObject
            {
                ["type"] = TypeName(Type),
                ["local_id"] = LocalId,
                ["day"] = Day,
                ["at"] = AtUtc.ToString("o"),
            };
            if (Faults > 0) o["faults"] = Faults;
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
                    o["rules"] = Rules;
                    break;
            }
            return o;
        }

        /// <summary>Null for an entry that is not a whole report; never throws on an odd shape.</summary>
        public static QueuedReport From(JToken t)
        {
            if (!(t is JObject o)) return null;
            var type = ParseType(Lenient.Str(o["type"]));
            string localId = Lenient.Str(o["local_id"]);
            if (type == null || localId == null) return null;
            var r = new QueuedReport
            {
                Type = type.Value,
                LocalId = localId,
                Day = Lenient.Long(o["day"]) ?? 0,
                AtUtc = ProgressSnapshot.Time(o["at"]),
                Faults = Lenient.Int(o["faults"]) ?? 0,
            };
            switch (r.Type)
            {
                case ReportType.Game:
                    r.Game = GameReportBody.From(o["report"]);
                    if (r.Game == null || r.Game.Kind == null) return null;
                    r.Game.LocalId = r.LocalId;
                    break;
                case ReportType.Career:
                    r.EventId = Lenient.Str(o["event_id"]);
                    if (r.EventId == null) return null;
                    break;
                default:
                    r.StageId = Lenient.Str(o["stage_id"]);
                    if (r.StageId == null || !(o["shots"] is JArray shots)) return null;
                    r.Shots = shots.Select(CoreJson.ShotFrom).ToList();
                    r.Stars = Lenient.Int(o["stars"]) ?? 0;
                    r.Rules = Lenient.Int(o["rules"]) ?? 1;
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
            var o = SafeFile.Read(_path, "progress");
            if (o == null) return;
            ServerProgress = o["progress"] as JObject;
            SyncedAtUtc = ProgressSnapshot.Time(o["synced_at"]);
            foreach (var q in o["queue"] as JArray ?? new JArray())
            {
                try
                {
                    var r = QueuedReport.From(q);
                    if (r != null) Queue.Add(r);
                    else Debug.LogWarning($"[progress] skipping a queued report that is not whole: {q.ToString(Formatting.None)}");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[progress] skipping a queued report that could not be read ({e.Message})");
                }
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
            SafeFile.Write(_path, o, "progress");
        }
    }
}
