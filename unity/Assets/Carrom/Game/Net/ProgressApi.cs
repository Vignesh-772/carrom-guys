// Progression, Journey, career and ranked over REST (docs/api.md, "Progression,
// Journey, career and ranked"). Calls go through the Session as Economy's do
// (a fresh token, refresh-and-retry on 401, ApiException on failure), or
// through any ApiCall a test hands in, so the logic above runs without a
// network.
//
// The client never sends an amount. Reports say what happened; the server
// replays or bounds them and decides what they are worth. Every mutating
// answer carries {grants, progress, wallet}; the wallet goes to Economy so the
// coin counters follow, and the rest goes back to the progression service.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    /// <summary>One authenticated request: method, path under the API root, body (null for GET).</summary>
    public delegate Awaitable<JToken> ApiCall(string method, string path, JObject body);

    /// <summary>A mutating progression answer: what was granted, the new Progress, and the wallet.</summary>
    public sealed class ProgressAnswer
    {
        public List<WireGrant> Grants = new List<WireGrant>();
        /// <summary>The server's Progress snapshot as sent; null when the answer had none.</summary>
        public JObject Progress;
        /// <summary>Null when the answer had no wallet.</summary>
        public Wallet Wallet;
        /// <summary>journey/verify only: the stars the server's replay earned.</summary>
        public int Stars;

        /// <summary>
        /// Never throws: a field of the wrong shape reads as missing. A report
        /// whose answer could not be read would otherwise be sent again and again,
        /// and the same local_id brings back the same answer every time.
        /// </summary>
        public static ProgressAnswer From(JToken t)
        {
            var o = t as JObject;
            var answer = new ProgressAnswer
            {
                Progress = o?["progress"] as JObject,
                Stars = Lenient.Int(o?["stars"]) ?? 0,
            };
            if (o?["grants"] is JArray grants) answer.Grants = grants.Select(GrantFrom).Where(g => g != null).ToList();
            if (o?["wallet"] is JObject w)
            {
                answer.Wallet = new Wallet
                {
                    Coins = Lenient.Long(w["coins"]) ?? 0,
                    RoomCards = Lenient.Long(w["room_cards"]) ?? 0,
                    NextCardAt = Models.OptionalTime(w["next_card_at"]),
                };
            }
            return answer;
        }

        /// <summary>
        /// The REST Grant shape, read leniently (a missing or odd amount is 0), unlike
        /// the socket's strict Wire.ParseGrant: an older server may leave fields out.
        /// </summary>
        public static WireGrant GrantFrom(JToken t)
        {
            if (!(t is JObject o)) return null;
            var r = o["reward"] as JObject;
            return new WireGrant
            {
                Source = Lenient.Str(o["source"]),
                Title = Lenient.Str(o["title"]),
                Coins = Lenient.Long(r?["coins"]) ?? 0,
                RoomCards = Lenient.Long(r?["room_cards"]) ?? 0,
                Xp = Lenient.Long(r?["xp"]) ?? 0,
                Items = Lenient.Strings(r?["items"]),
                Badge = o["badge"]?.Type == JTokenType.String ? (string)o["badge"] : null,
            };
        }
    }

    /// <summary>
    /// POST /games/report: one offline game. The server clamps the counts to one
    /// game's worth (pieces ≤ 19, queens ≤ 1, shots ≤ 500, cushion pots no more
    /// than the pieces, a multi-pot two pieces each, a clean sweep only in a won
    /// game); they are clamped here the same way, so a projection on the phone
    /// matches what the server will credit.
    /// </summary>
    public sealed class GameReportBody
    {
        public const int MaxPieces = 19;
        public const int MaxQueens = 1;
        public const int MaxShots = 500;

        /// <summary>Stable per game: a replay with the same id returns the first answer.</summary>
        public string LocalId;
        /// <summary>"computer" or "pass_and_play".</summary>
        public string Kind;
        public bool Won;
        public int Pieces;
        public int Queens;
        public int CushionPots;
        public int MultiPots;
        public bool CleanSweep;
        /// <summary>The player fouled during the game; without it the server cannot count a clean win.</summary>
        public bool Fouled;
        public int Shots;
        public int ComputerLevel;

        public static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

        // What the server credits of each count.
        public int CreditedPieces => Clamp(Pieces, MaxPieces);
        public int CreditedQueens => Clamp(Queens, MaxQueens);
        public int CreditedCushionPots => Clamp(CushionPots, CreditedPieces);
        public int CreditedMultiPots => Clamp(MultiPots, CreditedPieces / 2);
        public bool CreditedCleanSweep => CleanSweep && Won;
        public int CreditedShots => Clamp(Shots, MaxShots);

        public JObject ToJson() => new JObject
        {
            ["local_id"] = LocalId,
            ["kind"] = Kind,
            ["won"] = Won,
            ["pieces"] = CreditedPieces,
            ["queens"] = CreditedQueens,
            ["cushion_pots"] = CreditedCushionPots,
            ["multi_pots"] = CreditedMultiPots,
            ["clean_sweep"] = CreditedCleanSweep,
            ["fouled"] = Fouled,
            ["shots"] = CreditedShots,
            ["computer_level"] = ComputerLevel,
        };

        /// <summary>Null when the token is not a report at all; odd fields read as missing.</summary>
        public static GameReportBody From(JToken t)
        {
            if (!(t is JObject o)) return null;
            return new GameReportBody
            {
                LocalId = Lenient.Str(o["local_id"]),
                Kind = Lenient.Str(o["kind"]),
                Won = Lenient.Bool(o["won"]) ?? false,
                Pieces = Lenient.Int(o["pieces"]) ?? 0,
                Queens = Lenient.Int(o["queens"]) ?? 0,
                CushionPots = Lenient.Int(o["cushion_pots"]) ?? 0,
                MultiPots = Lenient.Int(o["multi_pots"]) ?? 0,
                CleanSweep = Lenient.Bool(o["clean_sweep"]) ?? false,
                Fouled = Lenient.Bool(o["fouled"]) ?? false,
                Shots = Lenient.Int(o["shots"]) ?? 0,
                ComputerLevel = Lenient.Int(o["computer_level"]) ?? 0,
            };
        }
    }

    /// <summary>
    /// Reads one JSON field without throwing on the wrong shape: a value of another
    /// type reads as missing. A saved file from another build or an odd answer must
    /// never stop the progression starting, nor jam its queue.
    /// </summary>
    public static class Lenient
    {
        public static long? Long(JToken t)
        {
            if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float)) return null;
            try
            {
                return (long)t;
            }
            catch (Exception e) when (IsShapeError(e))
            {
                return null;
            }
        }

        public static int? Int(JToken t)
        {
            long? v = Long(t);
            return v == null || v < int.MinValue || v > int.MaxValue ? (int?)null : (int)v.Value;
        }

        public static bool? Bool(JToken t) => t != null && t.Type == JTokenType.Boolean ? (bool)t : (bool?)null;

        /// <summary>A string, or a date Newtonsoft read out of one; anything else is missing.</summary>
        public static string Str(JToken t)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.String) return (string)t;
            if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime().ToString("o");
            return null;
        }

        public static List<string> Strings(JToken t) =>
            t is JArray a ? a.Select(x => x.Type == JTokenType.String ? (string)x : null).Where(x => x != null).ToList() : new List<string>();

        /// <summary>What Newtonsoft throws when a token is not the shape asked for.</summary>
        public static bool IsShapeError(Exception e) =>
            e is FormatException || e is InvalidCastException || e is ArgumentException || e is OverflowException || e is InvalidOperationException;
    }

    public sealed class ProgressApi
    {
        static ProgressApi _shared;
        public static ProgressApi Shared => _shared ??= new ProgressApi(Session.Shared.Authed);

        readonly ApiCall _call;

        public ProgressApi(ApiCall call) => _call = call ?? throw new ArgumentNullException(nameof(call));

        /// <summary>
        /// Answers every call as a dropped connection, so the progression runs as it
        /// does offline and nothing reaches an account: the play-mode tests use it.
        /// </summary>
        public static ProgressApi Unreachable => new ProgressApi(NoConnection);

#pragma warning disable CS1998 // Fails at once on purpose.
        static async Awaitable<JToken> NoConnection(string method, string path, JObject body) =>
            throw new ApiException(0, ErrorCodes.Network, "no server for this run");
#pragma warning restore CS1998

        /// <summary>GET /progress: the whole Progress snapshot.</summary>
        public async Awaitable<JObject> Progress()
        {
            var t = await _call("GET", "/progress", null);
            return t as JObject ?? throw new ApiException(200, "bad_response", "no progress in the answer");
        }

        /// <summary>POST /daily/claim: the next day of the 7-day loop. 409 already_claimed.</summary>
        public Awaitable<ProgressAnswer> ClaimDaily() => Mutate("POST", "/daily/claim", new JObject());

        /// <summary>POST /chest/free/open: one banked chest. 409 nothing_banked.</summary>
        public Awaitable<ProgressAnswer> OpenFreeChest() => Mutate("POST", "/chest/free/open", new JObject());

        /// <summary>POST /missions/claim. 404 no_such_mission, 409 not_complete, 409 already_claimed.</summary>
        public Awaitable<ProgressAnswer> ClaimMission(string id) =>
            Mutate("POST", "/missions/claim", new JObject { ["id"] = id });

        /// <summary>
        /// POST /journey/verify: the exact strikes of a won stage, replayed by the server
        /// on the core of <paramref name="rules"/>, the version the stage was played on,
        /// before it grants each star tier not yet held. 404 no_such_stage,
        /// 422 not_won, 422 bad_shot, 409 rules_mismatch.
        /// </summary>
        public Awaitable<ProgressAnswer> VerifyStage(string stageId, IEnumerable<ShotInput> shots, int rules) =>
            Mutate("POST", "/journey/verify", new JObject
            {
                ["stage_id"] = stageId,
                ["shots"] = new JArray(shots.Select(CoreJson.ToJson)),
                ["rules"] = rules,
            });

        /// <summary>POST /journey/checkpoint. 404 not_a_checkpoint, 409 not_cleared, 409 already_claimed.</summary>
        public Awaitable<ProgressAnswer> ClaimCheckpoint(string stageId) =>
            Mutate("POST", "/journey/checkpoint", new JObject { ["stage_id"] = stageId });

        /// <summary>POST /games/report: an offline game. Idempotent on its local_id.</summary>
        public Awaitable<ProgressAnswer> ReportGame(GameReportBody report) => Mutate("POST", "/games/report", report.ToJson());

        /// <summary>
        /// POST /career/result: a Street match, a whole tournament or a championship
        /// was won. Idempotent on local_id; 409 locked {needs} when the event is not open.
        /// </summary>
        public Awaitable<ProgressAnswer> CareerResult(string localId, string eventId) =>
            Mutate("POST", "/career/result", new JObject { ["local_id"] = localId, ["event_id"] = eventId });

        async Awaitable<ProgressAnswer> Mutate(string method, string path, JObject body)
        {
            var answer = ProgressAnswer.From(await _call(method, path, body));
            try
            {
                Economy.Publish(answer.Wallet);
            }
            catch (Exception e)
            {
                // A coin counter that throws must not turn an answer the server gave into a failed report.
                Debug.LogException(e);
            }
            return answer;
        }
    }
}
