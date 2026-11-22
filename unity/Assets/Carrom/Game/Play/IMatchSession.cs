// The seam between the table and whoever is playing on it. The renderer and
// HUD only ever talk to an IMatchSession; they never know whether a shot came
// from a finger on this phone, the computer, or the server. Like ChessMate's
// EngineAdapter: nothing above this interface may reach past it.
//
// Sessions are driven from the main thread: MatchController calls Tick()
// every frame, and every event is raised from inside Tick() or SubmitShot().
using System;
using Carrom.Core;

namespace Carrom.Game.Play
{
    public enum SeatKind
    {
        /// <summary>Plays on this device, by touch.</summary>
        Local,
        /// <summary>The on-device computer opponent.</summary>
        Computer,
        /// <summary>Another person, over the network.</summary>
        Remote,
    }

    public sealed class SeatInfo
    {
        public string Name;
        public SeatKind Kind;
        /// <summary>Computer strength 1–10 (Computer seats only).</summary>
        public int Level;
        /// <summary>Computer playing style: "aggressive", "defensive", "trickster", "steady" (null = steady).</summary>
        public string Style;
        /// <summary>Career opponent's character id, for the portrait and title; null otherwise.</summary>
        public string CharacterId;
        public string StrikerSkin;
    }

    /// <summary>A shot that has been decided, to be animated. Carries the state it was played from.</summary>
    public sealed class ResolvedShot
    {
        /// <summary>
        /// The After state was not produced by match rules (a Journey stage), so the
        /// renderer's rules replay will not match it — skip the hash comparison and
        /// trust After. Frames are pure physics and are identical either way.
        /// </summary>
        public bool RulesFree;
        public int Player;
        public ShotInput Shot;
        /// <summary>State immediately before the shot (the renderer re-simulates from it for frames).</summary>
        public GameState Before;
        /// <summary>Authoritative state after the shot.</summary>
        public GameState After;
        public ShotOutcome Outcome;
    }

    public interface IMatchSession : IDisposable
    {
        GameState State { get; }
        SeatInfo[] Seats { get; }

        /// <summary>
        /// The player index whose view the camera takes. -1 means pass-and-play:
        /// the camera follows whoever is to move.
        /// </summary>
        int Viewer { get; }

        /// <summary>
        /// A local human's shot. Only valid when State.Turn is a Local seat. True when it is
        /// taken: played, or on its way to the server (or one already is for this turn).
        /// False when it was refused and nothing was played: the table gives the striker
        /// back while it is still a local player's turn (TurnRules.GiveStrikerBack).
        /// </summary>
        bool SubmitShot(ShotInput shot);

        /// <summary>Live aim from the local shooter (online sessions relay it; others ignore it).</summary>
        void ReportAim(ShotInput aim);

        void Resign();

        /// <summary>Pump networking, the computer's thinking, timers. Called every frame.</summary>
        void Tick(float deltaSeconds);

        /// <summary>A shot is decided and should be animated.</summary>
        event Action<ResolvedShot> ShotResolved;

        /// <summary>It is now this player's turn; <c>remainingMs</c> is -1 for untimed games.</summary>
        event Action<int, long> TurnStarted;

        /// <summary>Someone else is aiming (the computer, or a remote player): show their striker and guide.</summary>
        event Action<int, ShotInput> AimChanged;

        /// <summary>A turn passed without a shot (timeout); the state is authoritative.</summary>
        event Action<int, GameState> TurnSkipped;

        /// <summary>The server corrected our state (reconnect, or a replay that disagreed).</summary>
        event Action<GameState> StateReplaced;

        /// <summary>Short text for the HUD ("Opponent reconnecting…", "Shot rejected").</summary>
        event Action<string> Notice;

        /// <summary>The match is over. Winners are player indices; coins is the reward, if any.</summary>
        event Action<GameOverInfo> Ended;
    }

    public sealed class GameOverInfo
    {
        public int[] Winners;
        public string Reason;
        public long? RewardCoins;
        /// <summary>
        /// A friendly room's match: it earns and counts nothing (docs/api.md, Online matches),
        /// so the result says so and shows no rewards, XP or level-up.
        /// </summary>
        public bool Friendly;
        /// <summary>
        /// A tournament room's match, played or watched: it settles like a friendly (no XP, coins
        /// or rating), and the result leads back to the bracket (docs/api.md, Tournament rooms).
        /// </summary>
        public bool Tournament;
        /// <summary>Journey stages only: the stage played and the stars earned (0 when failed).</summary>
        public string StageId;
        public int Stars;
        /// <summary>
        /// Replaces "Rematch" on the result screen's main button (career: "Next round",
        /// "Next board", "Try again"); the button still calls the session's rematch action.
        /// </summary>
        public string ContinueLabel;
        /// <summary>Career only: a line under the banner, e.g. "Royapuram Open won!".</summary>
        public string Headline;
    }

    /// <summary>
    /// A Journey stage: a solo puzzle with a goal and a strike limit. The HUD reads
    /// these to show the brief, strikes left and the star thresholds.
    /// </summary>
    public interface IChallengeSession : IMatchSession
    {
        string StageId { get; }
        string Brief { get; }
        int ShotsUsed { get; }
        int ShotsAllowed { get; }
        /// <summary>Maximum strikes for 3, 2 and 1 stars.</summary>
        int[] StarThresholds { get; }
        /// <summary>Goal progress for the HUD, e.g. "2 / 3 whites".</summary>
        string ProgressText { get; }
    }

    /// <summary>
    /// A career match (docs/design/career.md). The HUD shows the event and
    /// round, and the opponent's portrait comes from CharacterId on their seat.
    /// </summary>
    public interface ICareerSession : IMatchSession
    {
        string EventId { get; }
        /// <summary>e.g. "Royapuram Open · Semi-final".</summary>
        string Headline { get; }
        /// <summary>e.g. "Board 2 of 3 · You lead 1–0"; empty for a single board.</summary>
        string Detail { get; }
    }

    /// <summary>
    /// A match others can watch (a tournament room's): the HUD shows its players how many are.
    /// The count is the server's, from the bracket.
    /// </summary>
    public interface IWatchedMatch
    {
        int Watchers { get; }
        /// <summary>The count changed. Raised on the main thread.</summary>
        event Action<int> WatchersChanged;
    }

    /// <summary>
    /// Someone else's match, watched from this phone (a tournament room's). Every seat is
    /// Remote and Viewer is -1, so the table hands the striker to nobody: watching has no
    /// input at all. The camera stays on the first player's side.
    /// </summary>
    public interface ISpectatorSession : IMatchSession, IWatchedMatch
    {
        string MatchId { get; }
        /// <summary>"Watching Asha vs Bilal".</summary>
        string Headline { get; }
    }
}
