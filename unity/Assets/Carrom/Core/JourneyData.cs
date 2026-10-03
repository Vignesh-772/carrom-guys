// Journey stage data: unity/Assets/Carrom/Resources/Carrom/Data/journey.json,
// the same file core-rs embeds (challenge.rs). Unity passes the text of
// Resources.Load<TextAsset>("Carrom/Data/journey"); tests read it from disk.
//
// Hand-written mapping, like CoreJson: the field names are visible in one
// place and cannot silently change with a serializer setting. The layout
// rules (pieces on the board, clear of each other and of the baseline) are
// checked by the Rust tests, so a shipped file is already legal.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    public enum GoalType
    {
        /// <summary>Every placed piece of <see cref="StageGoal.Kinds"/> is off the board.</summary>
        PocketAll,
        /// <summary>At least <see cref="StageGoal.Count"/> placed pieces of the kinds are off the board.</summary>
        PocketCount,
        /// <summary>The queen has been covered.</summary>
        QueenCover,
        /// <summary>At least Count coins fell on strikes where the striker met a cushion first.</summary>
        CushionPot,
        /// <summary>At least Count coins (not the queen) fell on one strike.</summary>
        SingleStrike,
        /// <summary>Points reach <see cref="StageGoal.Points"/>: white 20, black 10, a covered queen 50.</summary>
        Score,
    }

    public sealed class StageGoal
    {
        public GoalType Type;
        /// <summary>PocketAll and PocketCount: the kinds that count.</summary>
        public List<Kind> Kinds = new List<Kind>();
        /// <summary>PocketCount, CushionPot and SingleStrike.</summary>
        public int Count;
        /// <summary>Score.</summary>
        public int Points;
    }

    /// <summary>A piece of a stage layout. X and Y are hundredths of a millimetre (fixed = value × 2560).</summary>
    public struct StagePiece
    {
        public Kind Kind;
        public long X;
        public long Y;
    }

    public sealed class JourneyStage
    {
        /// <summary>"chapter-stage", e.g. "1-4".</summary>
        public string Id;
        public string Name;
        public string Brief;
        /// <summary>The chapter's number and this stage's place in it, from 1.</summary>
        public int Chapter;
        public int Number;
        public List<StagePiece> Pieces = new List<StagePiece>();
        public StageGoal Goal = new StageGoal();
        /// <summary>Kinds that fail the stage if one falls on a clean strike.</summary>
        public List<Kind> Forbid = new List<Kind>();
        /// <summary>The strike limit.</summary>
        public int Shots;
        /// <summary>[s3, s2, s1]: the most strikes for 3, 2 and 1 stars.</summary>
        public int[] Stars = new int[3];
        /// <summary>Strikes the stage tool's solution needs.</summary>
        public int Par;
        /// <summary>Percent of the stage tool's wobbly attempts that clear the stage (any stars), recovering once they fall behind the solution. Informational.</summary>
        public int Robustness;
        /// <summary>Percent of plain wobbled replays of the solution that win with three stars: how forgiving the three-star line is. Informational.</summary>
        public int Replay;
        /// <summary>1..100, measured by the stage tool; climbs through each chapter to its finale. Informational.</summary>
        public int Difficulty;
        /// <summary>Strikes that win the stage, found by core-rs/examples/journey_tool.rs.</summary>
        public List<ShotInput> Solution = new List<ShotInput>();

        /// <summary>Stages 4, 8 and 12 of a chapter carry a checkpoint reward.</summary>
        public bool IsCheckpoint => Number > 0 && Number % 4 == 0;
    }

    public sealed class JourneyChapter
    {
        public int Number;
        public string Name;
        /// <summary>Board theme the chapter is played on, e.g. "board.chennai".</summary>
        public string Board;
        public List<JourneyStage> Stages = new List<JourneyStage>();
    }

    public sealed class JourneyData
    {
        public int Version;
        public List<JourneyChapter> Chapters = new List<JourneyChapter>();

        public static JourneyData Parse(string json)
        {
            var t = JObject.Parse(json);
            var data = new JourneyData { Version = (int)t["version"] };
            foreach (var c in t["chapters"])
            {
                var chapter = new JourneyChapter
                {
                    Number = (int)c["number"],
                    Name = (string)c["name"],
                    Board = (string)c["board"],
                };
                int n = 0;
                foreach (var s in c["stages"])
                {
                    var stage = StageFrom(s);
                    stage.Chapter = chapter.Number;
                    stage.Number = ++n;
                    chapter.Stages.Add(stage);
                }
                data.Chapters.Add(chapter);
            }
            return data;
        }

        /// <summary>One stage object, shaped like serde's output of core-rs Stage.</summary>
        public static JourneyStage StageFrom(JToken s)
        {
            var stars = s["stars"].Select(x => (int)x).ToArray();
            if (stars.Length != 3) throw new FormatException($"stage {(string)s["id"]}: stars needs three thresholds");
            return new JourneyStage
            {
                Id = (string)s["id"],
                Name = (string)s["name"],
                Brief = (string)s["brief"],
                Pieces = s["pieces"].Select(p => new StagePiece
                {
                    Kind = ParseKind((string)p["kind"]),
                    X = (long)p["x"],
                    Y = (long)p["y"],
                }).ToList(),
                Goal = GoalFrom(s["goal"]),
                Forbid = Kinds(s["forbid"]),
                Shots = (int)s["shots"],
                Stars = stars,
                Par = s["par"] != null ? (int)s["par"] : 0,
                Robustness = s["robustness"] != null ? (int)s["robustness"] : 0,
                Replay = s["replay"] != null ? (int)s["replay"] : 0,
                Difficulty = s["difficulty"] != null ? (int)s["difficulty"] : 0,
                Solution = s["solution"] != null ? s["solution"].Select(CoreJson.ShotFrom).ToList() : new List<ShotInput>(),
            };
        }

        public JourneyStage Stage(string id) => AllStages().FirstOrDefault(s => s.Id == id);

        public IEnumerable<JourneyStage> AllStages() => Chapters.SelectMany(c => c.Stages);

        static StageGoal GoalFrom(JToken g)
        {
            var goal = new StageGoal
            {
                Type = (string)g["type"] switch
                {
                    "pocket_all" => GoalType.PocketAll,
                    "pocket_count" => GoalType.PocketCount,
                    "queen_cover" => GoalType.QueenCover,
                    "cushion_pot" => GoalType.CushionPot,
                    "single_strike" => GoalType.SingleStrike,
                    "score" => GoalType.Score,
                    var other => throw new FormatException($"unknown goal type '{other}'"),
                },
                Kinds = Kinds(g["kinds"]),
            };
            if (g["count"] != null) goal.Count = (int)g["count"];
            if (g["points"] != null) goal.Points = (int)g["points"];
            return goal;
        }

        static List<Kind> Kinds(JToken list) =>
            list == null ? new List<Kind>() : list.Select(k => ParseKind((string)k)).ToList();

        public static Kind ParseKind(string s) => s switch
        {
            "white" => Kind.White,
            "black" => Kind.Black,
            "queen" => Kind.Queen,
            _ => throw new FormatException($"unknown piece kind '{s}'"),
        };
    }
}
