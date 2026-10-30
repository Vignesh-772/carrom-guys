// Small turn rules the table keeps, pure so they are tested without a device
// (Tests/Progress, also run by dotnet/Carrom.Game.Tests): how much of a turn's
// clock is left when it is finally shown, and when a striker whose shot was
// not taken goes back to the player. Engine-free, like AimGesture.
using System;
using Carrom.Core;

namespace Carrom.Game.Play
{
    public static class TurnRules
    {
        /// <summary>
        /// Taken off an online turn's clock for the trip to the server: the ring the
        /// player watches must run out before the server's deadline does, not a round
        /// trip after it, or a shot played at the last moment arrives too late.
        /// </summary>
        public const long LatencyMarginMs = 300;

        /// <summary>
        /// A turn clock of <paramref name="remainingMs"/> read <paramref name="elapsedMs"/>
        /// ago: what is left of it now. Untimed (negative) stays untimed. The server's
        /// remaining_ms already counts the shot's animation, and its `turn` waits in the
        /// socket's inbox and in the table's queue while that animation (or the start
        /// countdown) plays, so the wait must come off or the ring ends seconds late.
        /// </summary>
        public static long ClockLeft(long remainingMs, long elapsedMs) =>
            remainingMs < 0 ? remainingMs : Math.Max(0, remainingMs - Math.Max(0, elapsedMs));

        /// <summary>The seat to move is a local person's and the game is still on.</summary>
        public static bool LocalToMove(GameState state, SeatInfo[] seats) =>
            state != null && !state.Status.Over && seats != null && state.Turn >= 0 && state.Turn < seats.Length
            && seats[state.Turn].Kind == SeatKind.Local;

        /// <summary>
        /// A shot the session did not take (refused, or not this player's to play) gives the
        /// striker back while it is still a local player's turn: before, the striker stayed
        /// dead until the 20 s clock skipped the turn.
        /// </summary>
        public static bool GiveStrikerBack(bool taken, GameState state, SeatInfo[] seats) => !taken && LocalToMove(state, seats);

        /// <summary>
        /// Where the striker starts a local turn: the spot the player last shot from on this
        /// same turn when the shot was given back and the spot is still legal, otherwise the
        /// legal spot nearest the middle.
        /// </summary>
        public static long StartPlace(GameState state, long keptTurn, long keptPlace) =>
            keptTurn == state.ShotNumber && !state.CheckPlacement(keptPlace).HasValue ? keptPlace : AimGesture.DefaultPlace(state);
    }
}
