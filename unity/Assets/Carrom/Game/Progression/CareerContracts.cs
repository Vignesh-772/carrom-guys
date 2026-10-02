// The contract between the career ("From the Harbour"), online records and
// the screens that show them. Like IProgression, screens never compute a
// reward or an unlock themselves: they show what the service says.
//
// The ladder, the cast and the story text are data (career.json,
// characters.json, story.json under Resources/Carrom/Data), so the story can
// be rewritten without touching code. docs/design/career.md is the spec.
//
// Everything here is raised and called on the main thread.
using System;
using System.Collections.Generic;

namespace Carrom.Game.Progression
{
    /// <summary>Someone in the story: an opponent, the mentor or the rival.</summary>
    public sealed class Character
    {
        public string Id;
        public string Name;
        /// <summary>Short role line, e.g. "District champion".</summary>
        public string Title;
        public string Home;
        /// <summary>"aggressive", "defensive", "trickster", "steady", or empty for non-players.</summary>
        public string Style;
        /// <summary>The computer's strength 1–10 when this character plays.</summary>
        public int Strength;
        /// <summary>Seed for the generated portrait.</summary>
        public string PortraitSeed;
        public string Bio;
    }

    /// <summary>One dialogue card of a story beat.</summary>
    public sealed class StoryCard
    {
        /// <summary>A character id, or "you" for the player.</summary>
        public string Speaker;
        public string Text;
    }

    public enum CareerEventKind
    {
        /// <summary>A single Street match.</summary>
        Match,
        /// <summary>A knockout tournament (quarter-final, semi-final, final).</summary>
        Tournament,
        /// <summary>A tier's championship, unlocked by enough titles.</summary>
        Championship,
    }

    public sealed class CareerRound
    {
        /// <summary>"Quarter-final", "Semi-final", "Final", or the match name for Street.</summary>
        public string Name;
        public string OpponentId;
        public int Strength;
        /// <summary>Boards in the match: 1, or 3 for a best of 3.</summary>
        public int Boards = 1;
        /// <summary>Story beat shown before this round starts, or null.</summary>
        public string BeatBefore;
    }

    public sealed class CareerEvent
    {
        public string Id;
        public string Name;
        public string Venue;
        public CareerEventKind Kind;
        /// <summary>"classic" or "freestyle".</summary>
        public string Mode;
        public List<CareerRound> Rounds = new List<CareerRound>();
        public bool Boss;
        public bool Unlocked;
        /// <summary>The title (or Street win) is held. Replays never grant it twice.</summary>
        public bool Won;
        /// <summary>The round the current run is up to (0-based); 0 when no run is in progress.</summary>
        public int NextRound;
        /// <summary>What the first title pays.</summary>
        public Reward Reward = new Reward();
    }

    public sealed class CareerTier
    {
        /// <summary>"street", "district", "state", "national".</summary>
        public string Id;
        public string Name;
        /// <summary>Where it is played, e.g. "Chennai".</summary>
        public string Place;
        /// <summary>Street matches, or the tier's tournaments.</summary>
        public List<CareerEvent> Events = new List<CareerEvent>();
        /// <summary>Null for Street, which promotes by beating its boss.</summary>
        public CareerEvent Championship;
        public int TitlesWon;
        /// <summary>Titles that unlock the championship (5).</summary>
        public int TitlesNeeded;
        public bool Unlocked;
        public bool Completed;
    }

    public sealed class Trophy
    {
        public string EventId;
        public string Name;
        public string TierId;
        public bool Championship;
        public DateTime WonAtUtc;
    }

    public sealed class Badge
    {
        public string Id;
        public string Name;
        /// <summary>"career", "online", "skill", "training", "level".</summary>
        public string Group;
        public string Text;
        public bool Earned;
        public int Progress;
        public int Target;
    }

    /// <summary>Online ranked standing.</summary>
    public sealed class RankedInfo
    {
        public int Rating;
        /// <summary>Division id, e.g. "gold".</summary>
        public string Division;
        public string DivisionName;
        /// <summary>Rating at which the next division starts; 0 at the top.</summary>
        public int NextDivisionAt;
        /// <summary>Still in placement games.</summary>
        public bool Provisional;
    }

    public interface ICareer
    {
        IReadOnlyList<CareerTier> Tiers { get; }
        /// <summary>The highest unlocked tier: where the career map opens.</summary>
        CareerTier Current { get; }
        IReadOnlyList<Trophy> Trophies { get; }
        IReadOnlyList<Badge> Badges { get; }
        RankedInfo Ranked { get; }

        /// <summary>The character with this id, or null.</summary>
        Character Character(string id);

        /// <summary>The cards of a story beat; empty when the beat has none.</summary>
        IReadOnlyList<StoryCard> Story(string beatId);

        /// <summary>
        /// A beat the player has earned but not yet seen (the intro on first
        /// open, a boss's "after" beat, a promotion). Returns it once and marks
        /// it seen; null when there is none. Screens call this whenever the
        /// career map opens and show the beat before anything else.
        /// </summary>
        string TakePendingBeat();

        /// <summary>
        /// Start the next round of an event: builds the match against the
        /// round's opponent and hands it to App.StartSession. Any BeatBefore is
        /// the screen's job, shown before calling this.
        /// </summary>
        void Play(string eventId);

        /// <summary>The snapshot changed (a result, a sync): refresh what is on screen.</summary>
        event Action Changed;

        /// <summary>Fetch the server snapshot if online; harmless to call often.</summary>
        void Refresh();
    }

    /// <summary>Where screens find the career service. Set once at start-up.</summary>
    public static class CareerMode
    {
        public static ICareer Service { get; set; }
    }
}
