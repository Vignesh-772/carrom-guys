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

        public static ProgressAnswer From(JToken t) => new ProgressAnswer
        {
            Grants = (t?["grants"] as JArray)?.Select(GrantFrom).Where(g => g != null).ToList() ?? new List<WireGrant>(),
            Progress = t?["progress"] as JObject,
            Wallet = t?["wallet"] is JObject w ? Wallet.From(w) : null,
            Stars = (int?)t?["stars"] ?? 0,
        };

        /// <summary>
        /// The REST Grant shape, read leniently (a missing amount is 0), unlike the
        /// socket's strict Wire.ParseGrant: an older server may leave fields out.
        /// </summary>
        public static WireGrant GrantFrom(JToken t)
        {
            if (!(t is JObject o)) return null;
            var r = o["reward"] as JObject;
            return new WireGrant
            {
                Source = (string)o["source"],
                Title = (string)o["title"],
                Coins = (long?)r?["coins"] ?? 0,
                RoomCards = (long?)r?["room_cards"] ?? 0,
                Xp = (long?)r?["xp"] ?? 0,
                Items = Models.Strings(r?["items"]),
                Badge = o["badge"]?.Type == JTokenType.String ? (string)o["badge"] : null,
            };
        }
    }

    /// <summary>
    /// POST /games/report: one offline game. The server clamps the counts
    /// (pieces ≤ 19, queens ≤ 1, shots ≤ 500); they are clamped here too, so a
    /// projection on the phone matches what the server will credit.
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
        public int Shots;
        public int ComputerLevel;

        public static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

        public JObject ToJson() => new JObject
        {
            ["local_id"] = LocalId,
            ["kind"] = Kind,
            ["won"] = Won,
            ["pieces"] = Clamp(Pieces, MaxPieces),
            ["queens"] = Clamp(Queens, MaxQueens),
            ["cushion_pots"] = Clamp(CushionPots, MaxShots),
            ["multi_pots"] = Clamp(MultiPots, MaxShots),
            ["clean_sweep"] = CleanSweep,
            ["shots"] = Clamp(Shots, MaxShots),
            ["computer_level"] = ComputerLevel,
        };

        public static GameReportBody From(JToken t) => new GameReportBody
        {
            LocalId = (string)t?["local_id"],
            Kind = (string)t?["kind"],
            Won = (bool?)t?["won"] ?? false,
            Pieces = (int?)t?["pieces"] ?? 0,
            Queens = (int?)t?["queens"] ?? 0,
            CushionPots = (int?)t?["cushion_pots"] ?? 0,
            MultiPots = (int?)t?["multi_pots"] ?? 0,
            CleanSweep = (bool?)t?["clean_sweep"] ?? false,
            Shots = (int?)t?["shots"] ?? 0,
            ComputerLevel = (int?)t?["computer_level"] ?? 0,
        };
    }

    public sealed class ProgressApi
    {
        static ProgressApi _shared;
        public static ProgressApi Shared => _shared ??= new ProgressApi(Session.Shared.Authed);

        readonly ApiCall _call;

        public ProgressApi(ApiCall call) => _call = call ?? throw new System.ArgumentNullException(nameof(call));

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
        /// before it grants each star tier not yet held. 404 no_such_stage,
        /// 422 not_won, 422 bad_shot.
        /// </summary>
        public Awaitable<ProgressAnswer> VerifyStage(string stageId, IEnumerable<ShotInput> shots) =>
            Mutate("POST", "/journey/verify", new JObject
            {
                ["stage_id"] = stageId,
                ["shots"] = new JArray(shots.Select(CoreJson.ToJson)),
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
            Economy.Publish(answer.Wallet);
            return answer;
        }
    }
}
