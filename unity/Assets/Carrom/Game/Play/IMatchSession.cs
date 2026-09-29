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
        /// <summary>Computer strength 1–5 (Computer seats only).</summary>
        public int Level;
        public string StrikerSkin;
    }

    /// <summary>A shot that has been decided, to be animated. Carries the state it was played from.</summary>
    public sealed class ResolvedShot
    {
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

        /// <summary>A local human's shot. Only valid when State.Turn is a Local seat.</summary>
        void SubmitShot(ShotInput shot);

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
    }
}
