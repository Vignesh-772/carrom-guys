// The table's turn rules (TurnRules): the online turn ring ends at the
// server's deadline, not seconds after it, and a shot the session did not take
// gives the striker back. Engine-free: also run by dotnet/Carrom.Game.Tests.
using Carrom.Core;
using Carrom.Game.Play;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class TurnRulesTests
    {
        static SeatInfo[] Seats(SeatKind first, SeatKind second) => new[]
        {
            new SeatInfo { Name = "A", Kind = first },
            new SeatInfo { Name = "B", Kind = second },
        };

        [Test]
        public void ATurnShownAfterTheAnimationHasTheAnimationTakenOffItsClock()
        {
            Assert.That(TurnRules.ClockLeft(21_000, 1_500), Is.EqualTo(19_500), "a turn read 1.5 s late has 1.5 s less");
            Assert.That(TurnRules.ClockLeft(1_000, 4_000), Is.EqualTo(0), "a clock never runs below zero");
            Assert.That(TurnRules.ClockLeft(-1, 4_000), Is.EqualTo(-1), "an untimed turn stays untimed");
            Assert.That(TurnRules.ClockLeft(5_000, -30), Is.EqualTo(5_000), "a clock never gains time");
        }

        [Test]
        public void TheTurnRingEndsAtTheServersDeadline()
        {
            // The server sends remaining_ms = the shot's animation allowance + 20 s. The
            // message reaches the phone after the trip, waits in the socket's inbox while the
            // shot animates, then in the table's queue until the animation is done.
            const long turnMs = 20_000, allowance = 1_068, trip = 120;
            foreach (long inbox in new long[] { 0, 900, 1_500, 3_200 })
            foreach (long queue in new long[] { 0, 400, 1_300 })
            {
                long sent = 50_000, deadline = sent + allowance + turnMs;
                long received = sent + trip, handled = received + inbox, shown = handled + queue;
                long atSession = TurnRules.ClockLeft(allowance + turnMs, handled - received + TurnRules.LatencyMarginMs);
                long atTable = TurnRules.ClockLeft(atSession, shown - handled);
                long ringEnds = shown + atTable;
                Assert.That(ringEnds, Is.LessThanOrEqualTo(deadline),
                    $"after {inbox} ms in the inbox and {queue} ms in the queue the ring ends by the server's deadline (it ran 0.7-3 s past it)");
                Assert.That(ringEnds, Is.GreaterThan(deadline - TurnRules.LatencyMarginMs),
                    "and gives away no more than the margin for the trip");
            }
        }

        [Test]
        public void ARefusedShotHandsTheStrikerBack()
        {
            var state = new GameState(new GameConfig(Mode.Freestyle, 2));
            Assert.That(TurnRules.GiveStrikerBack(false, state, Seats(SeatKind.Local, SeatKind.Computer)), Is.True,
                "a shot the session refused on the player's own turn gives the striker back (it stayed dead until the clock skipped the turn)");
            Assert.That(TurnRules.GiveStrikerBack(true, state, Seats(SeatKind.Local, SeatKind.Computer)), Is.False,
                "a shot that was taken does not");
            Assert.That(TurnRules.GiveStrikerBack(false, state, Seats(SeatKind.Remote, SeatKind.Local)), Is.False,
                "nor one refused because the turn is someone else's");
            state.Status = Status.Finished(new[] { 0 });
            Assert.That(TurnRules.GiveStrikerBack(false, state, Seats(SeatKind.Local, SeatKind.Computer)), Is.False,
                "nor once the game is over");
        }

        [Test]
        public void AStrikerGivenBackStartsWhereThePlayerHadIt()
        {
            var state = new GameState(new GameConfig(Mode.Freestyle, 2));
            long spot = Fixed.Mm(120);
            Assert.That(TurnRules.StartPlace(state, state.ShotNumber, spot), Is.EqualTo(spot), "the same turn, given back: where the player shot from");
            Assert.That(TurnRules.StartPlace(state, state.ShotNumber - 1, spot), Is.EqualTo(AimGesture.DefaultPlace(state)), "a new turn starts in the middle");
            Assert.That(TurnRules.StartPlace(state, state.ShotNumber, Params.BaselineHalf * 4), Is.EqualTo(AimGesture.DefaultPlace(state)),
                "a spot that is no longer legal is not kept");
        }
    }
}
