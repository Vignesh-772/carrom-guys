// Telemetry's hooks into what other parts of the game announce on their own:
// every Play Games step (SignInLog), every link-code and Sign in with Apple
// step (AccountLog), every rewarded-ad step (AdFunnel). Each
// reaches analytics without that code knowing telemetry exists. Unity's
// runner only: the hooks and GameEvents need the engine.
using System.Linq;
using Carrom.Game;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using NUnit.Framework;

namespace Carrom.Telemetry.Tests
{
    public class IntegrationHooksTests
    {
        RecordingSink _sink;

        [SetUp]
        public void SetUp()
        {
            _sink = new RecordingSink();
            Carrom.Game.Telemetry.Install(_sink);
            Carrom.Game.Telemetry.Consent(new TelemetryConsent(true, true, null));
            Crash.Reset();
            Analytics.Reset();
            TelemetryHooks.Listen();
        }

        [TearDown]
        public void TearDown()
        {
            Carrom.Game.Telemetry.Install(null);
            Crash.Reset();
            Analytics.Reset();
        }

        [Test]
        public void EveryPlayGamesStepIsOneSignInResultAndOnlyAFaultIsANonFatal()
        {
            SignInLog.Report(new SignInOutcome(SignInLog.Button, PlayGamesStep.SignIn, PlayGamesStatus.Cancelled, 16, null, true, 900, "backed out"));
            SignInLog.Report(new SignInOutcome(SignInLog.Launch, PlayGamesStep.Exchange, PlayGamesStatus.Failed, 503, ErrorCodes.ProviderUnavailable,
                false, 1200, "the server could not finish with Google"));
            Carrom.Game.Telemetry.Drain();

            var results = _sink.Events.Where(e => e.name == EventNames.SignInResult).ToList();
            Assert.That(results.Count, Is.EqualTo(2), "each step SignInLog reports is one sign_in_result: the sign-in track's log and the dashboards tell one story");
            object Param(int i, string key) => results[i].parameters.First(p => p.Key == key).Value;
            Assert.That(Param(0, "method"), Is.EqualTo("play_games"));
            Assert.That(Param(0, "flow"), Is.EqualTo("button"));
            Assert.That(Param(0, "step"), Is.EqualTo("sign_in"));
            Assert.That(Param(0, "status"), Is.EqualTo("cancelled"));
            Assert.That(Param(1, "status"), Is.EqualTo(ErrorCodes.ProviderUnavailable), "a server step is named by the server's own code");
            Assert.That(Param(1, "code"), Is.EqualTo("503"));
            Assert.That(_sink.NonFatals.Select(r => r.Type), Is.EqualTo(new[] { "PlayGamesSignIn" }),
                "a player backing out is no fault; Google or the server refusing is, and Crashlytics hears of it once");
            Assert.That(_sink.NonFatals[0].Keys["where"], Is.EqualTo("sign_in.exchange"));
        }

        [Test]
        public void EveryAccountStepIsOneEventOfItsOwnNameWithItsParameters()
        {
            AccountLog.Report(AccountLog.LinkCodeShown, ("expires_in", 600));
            AccountLog.Report(AccountLog.LinkCodeFailed, ("step", "redeem"), ("reason", ErrorCodes.BadLinkCode), ("status", 404));
            AccountLog.Report(AccountLog.AppleSignIn, ("step", "exchange"), ("outcome", "ok"));
            Carrom.Game.Telemetry.Drain();

            Assert.That(_sink.Events.Select(e => e.name).Where(AccountLog.Names.Contains),
                Is.EqualTo(new[] { EventNames.LinkCodeShown, EventNames.LinkCodeFailed, EventNames.AppleSignIn }),
                "each step AccountLog reports reaches analytics once, under the name docs/analytics.md lists");
            Assert.That(_sink.Param(EventNames.LinkCodeFailed, "step"), Is.EqualTo("redeem"));
            Assert.That(_sink.Param(EventNames.LinkCodeFailed, "reason"), Is.EqualTo(ErrorCodes.BadLinkCode), "why a code failed is what the event is for");
            Assert.That(_sink.Param(EventNames.AppleSignIn, "outcome"), Is.EqualTo("ok"));
        }

        [Test]
        public void EveryRewardedAdStepIsOneRewardedAdEvent()
        {
            AdFunnel.Report(AdFunnel.Started, AdRewards.Coins, AdPlacements.Shop);
            AdFunnel.Report(AdFunnel.Failed, AdRewards.RoomCard, AdPlacements.Rooms, AdFunnel.Detail(AdOutcome.NoFill));
            Carrom.Game.Telemetry.Drain();

            var steps = _sink.Events.Where(e => e.name == EventNames.RewardedAd).ToList();
            Assert.That(steps.Count, Is.EqualTo(2), "the ads funnel (docs/analytics.md) counts every step AdFunnel reports");
            Assert.That(_sink.Param(EventNames.RewardedAd, "step"), Is.EqualTo(AdFunnel.Failed));
            Assert.That(_sink.Param(EventNames.RewardedAd, "reward"), Is.EqualTo(AdRewards.RoomCard));
            Assert.That(_sink.Param(EventNames.RewardedAd, "placement"), Is.EqualTo(AdPlacements.Rooms));
            Assert.That(_sink.Param(EventNames.RewardedAd, "detail"), Is.EqualTo("no_fill"), "why an ad fell through is what the funnel is for");
        }
    }
}
