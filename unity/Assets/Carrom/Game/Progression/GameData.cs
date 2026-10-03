// The shared tables the progression and career services read: the same
// progression.json, career.json, characters.json, story.json and journey.json
// the server embeds, from Resources/Carrom/Data. Parsing checks every
// reference, so a broken edit fails at start-up with its name.
using System.IO;
using Carrom.Core;
using UnityEngine;

namespace Carrom.Game.Progression
{
    public sealed class GameData
    {
        public ProgressionTable Progression { get; private set; }
        public CareerTable Career { get; private set; }
        public JourneyData Journey { get; private set; }

        public static GameData Parse(string progression, string career, string characters, string story, string journey)
        {
            var table = ProgressionTable.Parse(progression);
            return new GameData
            {
                Progression = table,
                Career = CareerTable.Parse(career, characters, story, table),
                Journey = JourneyData.Parse(journey),
            };
        }

        static GameData _resources;

        /// <summary>The tables shipped in Resources, parsed once per process.</summary>
        public static GameData FromResources() => _resources ??= Parse(
            Text("progression"), Text("career"), Text("characters"), Text("story"), Text("journey"));

        static string Text(string name)
        {
            var asset = Resources.Load<TextAsset>("Carrom/Data/" + name);
            if (asset == null) throw new FileNotFoundException($"Resources/Carrom/Data/{name}.json is missing");
            return asset.text;
        }
    }
}
