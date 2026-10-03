// The contract between progression logic and the screens that show it.
//
// Screens (home top bar, Journey map, Rewards, Profile, popups) are written
// against IProgression; the implementation keeps a local snapshot that works
// offline and syncs with the server, which owns every grant (coins, room
// cards, items) through its ledger. A screen never computes a reward itself —
// it shows what the service says was granted.
//
// Everything here is raised and called on the main thread.
using System;
using System.Collections.Generic;

namespace Carrom.Game.Progression
{
    /// <summary>What a reward contains. Amounts are always decided by the server (or its shared table offline).</summary>
    public sealed class Reward
    {
        public long Coins;
        public long RoomCards;
        public long Xp;
        /// <summary>Cosmetic item ids (e.g. "striker.flame", "board.chennai").</summary>
        public List<string> Items = new List<string>();

        public bool IsEmpty => Coins == 0 && RoomCards == 0 && Xp == 0 && Items.Count == 0;
    }

    /// <summary>Something the player just received, to celebrate on screen.</summary>
    public sealed class Grant
    {
        /// <summary>Why: "level_up", "daily", "free_chest", "stage", "checkpoint", "mission", "match".</summary>
        public string Source;
        /// <summary>Human title, e.g. "Level 7!", "Day 3 reward", "Chapter 1 complete".</summary>
        public string Title;
        public Reward Reward = new Reward();
    }

    public sealed class LevelInfo
    {
        public int Level;
        /// <summary>XP earned inside the current level.</summary>
        public long XpIntoLevel;
        /// <summary>XP needed to go from this level to the next.</summary>
        public long XpForNext;
        /// <summary>Rank title for the level band, e.g. "Striker".</summary>
        public string Rank;
        public float Fraction => XpForNext <= 0 ? 1f : Math.Min(1f, XpIntoLevel / (float)XpForNext);
    }

    public enum StageStatus
    {
        Locked,
        Open,
        Cleared,
    }

    public sealed class StageInfo
    {
        /// <summary>Stable id, "chapter-stage", e.g. "1-4".</summary>
        public string Id;
        public int Chapter;
        public int Number;
        public string Name;
        /// <summary>One line the player reads before playing, e.g. "Pot all 3 whites in 4 strikes".</summary>
        public string Goal;
        public int Shots;
        public int Par;
        public int Stars;
        public StageStatus Status;
        /// <summary>Stages 4, 8 and 12 of a chapter carry a checkpoint reward.</summary>
        public bool IsCheckpoint;
        public Reward CheckpointReward;
        public bool CheckpointClaimed;
    }

    public sealed class ChapterInfo
    {
        public int Number;
        public string Name;
        /// <summary>Board theme the chapter is played on, and unlocks when finished.</summary>
        public string Board;
        public List<StageInfo> Stages = new List<StageInfo>();
        public bool Unlocked;
        public int StarsEarned;
        public int StarsTotal => Stages.Count * 3;
    }

    public sealed class DailyCalendar
    {
        /// <summary>The seven rewards of the loop, day 1..7.</summary>
        public List<Reward> Days = new List<Reward>();
        /// <summary>0-based index of the day that is claimable (or will be next).</summary>
        public int NextDay;
        public bool ClaimableNow;
        /// <summary>UTC time the next claim opens, when not claimable now.</summary>
        public DateTime NextAtUtc;
        public int TotalClaimed;
    }

    public sealed class FreeChest
    {
        /// <summary>Chests waiting to be opened (at most 2 bank up).</summary>
        public int Banked;
        public int MaxBanked;
        /// <summary>UTC time the next chest arrives (meaningless when Banked == MaxBanked).</summary>
        public DateTime NextAtUtc;
        /// <summary>Fixed, shown-before-opening contents.</summary>
        public Reward Contents = new Reward();
    }

    public sealed class Mission
    {
        public string Id;
        public string Text;
        public int Progress;
        public int Target;
        public Reward Reward = new Reward();
        public bool Claimed;
        public bool Complete => Progress >= Target;
    }

    public sealed class PlayerStats
    {
        public int Games;
        public int Wins;
        public int PiecesPocketed;
        public int QueensCovered;
        public int BestStreak;
        public int JourneyStars;
    }

    /// <summary>A finished game, reported so XP, missions and stats can follow from it.</summary>
    public sealed class GameReport
    {
        /// <summary>"computer", "pass_and_play", "online".</summary>
        public string Kind;
        public bool Won;
        public int PiecesPocketed;
        public int QueensCovered;
        public int ShotsTaken;
        public bool Fouled;
        public int ComputerLevel;
        /// <summary>Strikes that met a cushion before any piece and pocketed one of the player's coins.</summary>
        public int CushionPots;
        /// <summary>Strikes that pocketed two or more of the player's coins.</summary>
        public int MultiPots;
        /// <summary>Won without the opponent pocketing a coin.</summary>
        public bool CleanSweep;
    }

    /// <summary>A completed Journey stage: the exact inputs, so the server can replay and verify them.</summary>
    public sealed class StageResult
    {
        public string StageId;
        public List<Carrom.Core.ShotInput> Shots = new List<Carrom.Core.ShotInput>();
        /// <summary>Stars the device computed (the server recomputes before granting anything).</summary>
        public int Stars;
    }

    public interface IProgression
    {
        LevelInfo Level { get; }
        IReadOnlyList<ChapterInfo> Chapters { get; }
        DailyCalendar Daily { get; }
        FreeChest Chest { get; }
        IReadOnlyList<Mission> Missions { get; }
        PlayerStats Stats { get; }

        /// <summary>The snapshot changed (sync, claim, game report): refresh what is on screen.</summary>
        event Action Changed;

        /// <summary>Something was granted: show it (level-up popup, reward toast…).</summary>
        event Action<Grant> Granted;

        /// <summary>Fetch the server snapshot if online; harmless to call often.</summary>
        void Refresh();

        void ClaimDaily(Action<Grant> done, Action<string> failed);
        void OpenFreeChest(Action<Grant> done, Action<string> failed);
        void ClaimMission(string missionId, Action<Grant> done, Action<string> failed);
        void ClaimCheckpoint(string stageId, Action<Grant> done, Action<string> failed);

        /// <summary>After any non-Journey game. XP and mission progress follow; grants arrive via Granted.</summary>
        void ReportGame(GameReport report);

        /// <summary>After a Journey stage is won. Stars show at once; the server verifies and grants.</summary>
        void ReportStage(StageResult result);
    }

    /// <summary>Where screens find the progression service. Set once at start-up.</summary>
    public static class Progress
    {
        public static IProgression Service { get; set; }
    }
}
