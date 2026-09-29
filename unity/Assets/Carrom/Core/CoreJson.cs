// JSON for the core types, matching serde's output from core-rs exactly:
// snake_case fields, Queen adjacently tagged ({"state":"pending","by":0}),
// Status internally tagged ({"state":"over","winners":[0]}).
//
// Hand-written rather than attribute-driven so the mapping is visible in one
// place and cannot silently change with a serializer setting.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    public static class CoreJson
    {
        public static string ModeName(Mode m) => m switch
        {
            Mode.Freestyle => "freestyle",
            Mode.Classic => "classic",
            _ => "disc_pool",
        };

        public static Mode ParseMode(string s) => s switch
        {
            "freestyle" => Mode.Freestyle,
            "classic" => Mode.Classic,
            "disc_pool" => Mode.DiscPool,
            _ => throw new FormatException($"unknown mode '{s}'"),
        };

        public static JObject ToJson(ShotInput s) => new JObject
        {
            ["place"] = s.Place,
            ["dir_x"] = s.DirX,
            ["dir_y"] = s.DirY,
            ["power"] = s.Power,
        };

        public static ShotInput ShotFrom(JToken t) => new ShotInput
        {
            Place = (long)t["place"],
            DirX = (long)t["dir_x"],
            DirY = (long)t["dir_y"],
            Power = (int)t["power"],
        };

        public static JObject ToJson(ShotOutcome o) => new JObject
        {
            ["shooter"] = o.Shooter,
            ["pocketed"] = new JArray(o.Pocketed),
            ["returned"] = new JArray(o.Returned),
            ["foul"] = o.Foul,
            ["continues"] = o.Continues,
            ["first_contact"] = o.FirstContact.HasValue ? new JValue(o.FirstContact.Value) : JValue.CreateNull(),
            ["steps"] = o.Steps,
        };

        public static ShotOutcome OutcomeFrom(JToken t) => new ShotOutcome
        {
            Shooter = (int)t["shooter"],
            Pocketed = t["pocketed"].Select(x => (int)x).ToList(),
            Returned = t["returned"].Select(x => (int)x).ToList(),
            Foul = (bool)t["foul"],
            Continues = (bool)t["continues"],
            FirstContact = t["first_contact"].Type == JTokenType.Null ? (int?)null : (int)t["first_contact"],
            Steps = (int)t["steps"],
        };

        public static JObject ToJson(GameState s)
        {
            var queen = new JObject
            {
                ["state"] = s.Queen.State switch
                {
                    QueenState.OnBoard => "on_board",
                    QueenState.Pending => "pending",
                    _ => "covered",
                },
            };
            if (s.Queen.State != QueenState.OnBoard) queen["by"] = s.Queen.By;

            var status = new JObject { ["state"] = s.Status.Over ? "over" : "playing" };
            if (s.Status.Over) status["winners"] = new JArray(s.Status.Winners);

            return new JObject
            {
                ["config"] = new JObject
                {
                    ["mode"] = ModeName(s.Config.Mode),
                    ["players"] = s.Config.Players,
                    ["target_points"] = s.Config.TargetPoints,
                },
                ["pieces"] = new JArray(s.Pieces.Select(p => new JObject
                {
                    ["x"] = p.X,
                    ["y"] = p.Y,
                    ["on_board"] = p.OnBoard,
                })),
                ["turn"] = s.Turn,
                ["shot_number"] = s.ShotNumber,
                ["scores"] = new JArray(s.Scores),
                ["credited_to"] = new JArray(s.CreditedTo),
                ["queen"] = queen,
                ["dues"] = new JArray(s.Dues),
                ["status"] = status,
            };
        }

        public static GameState StateFrom(JToken t)
        {
            var cfg = t["config"];
            var s = new GameState
            {
                Config = new GameConfig
                {
                    Mode = ParseMode((string)cfg["mode"]),
                    Players = (int)cfg["players"],
                    TargetPoints = (int)cfg["target_points"],
                },
                Turn = (int)t["turn"],
                ShotNumber = (long)t["shot_number"],
                Scores = t["scores"].Select(x => (int)x).ToArray(),
                CreditedTo = t["credited_to"].Select(x => (int)x).ToArray(),
                Dues = t["dues"].Select(x => (int)x).ToArray(),
            };
            var pieces = (JArray)t["pieces"];
            for (int i = 0; i < Layout.BodyCount; i++)
                s.Pieces[i] = new Piece { X = (long)pieces[i]["x"], Y = (long)pieces[i]["y"], OnBoard = (bool)pieces[i]["on_board"] };

            var q = t["queen"];
            s.Queen = (string)q["state"] switch
            {
                "on_board" => Queen.OnBoard,
                "pending" => Queen.Pending((int)q["by"]),
                "covered" => Queen.Covered((int)q["by"]),
                var other => throw new FormatException($"unknown queen state '{other}'"),
            };

            var st = t["status"];
            s.Status = (string)st["state"] == "over"
                ? Status.Finished(st["winners"].Select(x => (int)x))
                : Status.Playing();
            return s;
        }

        /// <summary>The tuning constants, shaped like serde's output of core-rs PARAMS.</summary>
        public static JObject ParamsJson() => new JObject
        {
            ["board_half"] = Params.BoardHalf,
            ["coin_radius"] = Params.CoinRadius,
            ["striker_radius"] = Params.StrikerRadius,
            ["coin_mass"] = Params.CoinMass,
            ["striker_mass"] = Params.StrikerMass,
            ["pocket_inset"] = Params.PocketInset,
            ["pocket_capture"] = Params.PocketCapture,
            ["e_piece"] = Params.EPiece,
            ["e_cushion"] = Params.ECushion,
            ["friction"] = Params.Friction,
            ["max_speed"] = Params.MaxSpeed,
            ["max_steps"] = Params.MaxSteps,
            ["baseline_offset"] = Params.BaselineOffset,
            ["baseline_half"] = Params.BaselineHalf,
            ["pitch"] = Params.Pitch,
            ["min_event_speed"] = Params.MinEventSpeed,
        };

        internal static JArray IntArray(IEnumerable<int> xs) => new JArray(xs);
    }
}
