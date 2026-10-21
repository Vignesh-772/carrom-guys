// What Play Games' answers mean, and what the player reads for each. Play Games
// v2 ends most failed sign-ins (a signing key the console does not know, a
// player who is not a tester, an old Play Store) exactly as it ends a player
// backing out, so these rules are what keep a broken setup from being shown,
// and dismissed, as "cancelled".
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class PlayGamesFactsTests
    {
        static PlayGamesStatus SignIn(string raw, int code = -1, long awayMs = 0, int playServices = -1, int playStore = -1) =>
            PlayGamesFacts.Classify(PlayGamesStep.SignIn, raw, code, awayMs, playServices, playStore);

        [Test]
        public void ASignInThatShowedNoGoogleScreenIsNotCalledACancel()
        {
            Assert.That(SignIn("not_authenticated"), Is.EqualTo(PlayGamesStatus.Failed),
                "nothing was shown, so the player cancelled nothing: this is setup, a network or Play Games itself");
            Assert.That(SignIn("not_authenticated", awayMs: 150), Is.EqualTo(PlayGamesStatus.Failed),
                "a screen that opened and shut faster than anyone could press back failed by itself");
            Assert.That(SignIn("not_authenticated", awayMs: 6000), Is.EqualTo(PlayGamesStatus.Cancelled),
                "the player saw Google's screen and came back without signing in");
            Assert.That(SignIn("error", 16, awayMs: 0), Is.EqualTo(PlayGamesStatus.Failed), "CANCELED with no screen is a task Play Games dropped");
            Assert.That(SignIn("error", 16, awayMs: 3000), Is.EqualTo(PlayGamesStatus.Cancelled));
        }

        [Test]
        public void PlayGamesFailuresAreToldApartByGooglesStatusCode()
        {
            var cases = new (int Code, PlayGamesStatus Status)[]
            {
                (7, PlayGamesStatus.Network), (15, PlayGamesStatus.Network), (26504, PlayGamesStatus.Network), (26506, PlayGamesStatus.Network),
                (10, PlayGamesStatus.Misconfigured), (26507, PlayGamesStatus.Misconfigured), (26508, PlayGamesStatus.Misconfigured), (26509, PlayGamesStatus.Misconfigured),
                (2, PlayGamesStatus.PlayServicesOutdated), (3, PlayGamesStatus.PlayServicesOutdated), (18, PlayGamesStatus.PlayServicesOutdated),
                (4, PlayGamesStatus.NotSignedIn),
                (8, PlayGamesStatus.Failed), (13, PlayGamesStatus.Failed), (-1, PlayGamesStatus.Failed),
            };
            foreach (var (code, status) in cases)
            {
                Assert.That(SignIn("error", code), Is.EqualTo(status), $"status code {code}");
                Assert.That(PlayGamesFacts.Classify(PlayGamesStep.Code, "error", code, 0), Is.EqualTo(status), $"status code {code} on a server code request");
            }
            Assert.That(SignIn("ok"), Is.EqualTo(PlayGamesStatus.Ok));
            Assert.That(SignIn("unavailable"), Is.EqualTo(PlayGamesStatus.Unavailable));
            Assert.That(SignIn("empty"), Is.EqualTo(PlayGamesStatus.Failed), "a code request that came back with no code");
            Assert.That(SignIn("something_new"), Is.EqualTo(PlayGamesStatus.Failed), "an answer this build does not know is a failure, not a success");
        }

        [Test]
        public void APlayStoreTooOldForPlayGamesIsCalledOutdatedNotACancel()
        {
            const int oldServices = PlayGamesFacts.PlayServicesForSignIn - 1, oldStore = PlayGamesFacts.PlayStoreForSignIn - 1;
            Assert.That(SignIn("not_authenticated", playServices: oldServices, playStore: oldStore), Is.EqualTo(PlayGamesStatus.PlayServicesOutdated),
                "Play Games skips the sign-in, shows nothing and says nothing: the versions are the only clue");
            Assert.That(SignIn("not_authenticated", playServices: oldServices, playStore: -1), Is.EqualTo(PlayGamesStatus.PlayServicesOutdated), "no Play Store at all");
            Assert.That(SignIn("not_authenticated", playServices: PlayGamesFacts.PlayServicesForSignIn, playStore: oldStore), Is.EqualTo(PlayGamesStatus.Failed),
                "new Play services signs in without the Play Store");
            Assert.That(SignIn("not_authenticated", playServices: oldServices, playStore: PlayGamesFacts.PlayStoreForSignIn), Is.EqualTo(PlayGamesStatus.Failed));
            Assert.That(SignIn("not_authenticated", playServices: -1, playStore: -1), Is.EqualTo(PlayGamesStatus.Failed), "versions unknown: no claim about them");
        }

        [Test]
        public void ALaunchThatFindsNobodySignedInIsAStateNotAFailure()
        {
            var status = PlayGamesFacts.Classify(PlayGamesStep.Check, "not_authenticated", -1, 0);
            Assert.That(status, Is.EqualTo(PlayGamesStatus.NotSignedIn));
            var outcome = new SignInOutcome(SignInLog.Launch, PlayGamesStep.Check, status, -1, null, false, 40, null);
            Assert.That(outcome.IsFailure, Is.False, "most launches find nobody signed in; logging each as a failure would bury the real ones");
            Assert.That(new SignInOutcome(SignInLog.Button, PlayGamesStep.SignIn, PlayGamesStatus.Cancelled, -1, null, true, 4000, null).IsFailure, Is.True,
                "a cancel is logged as a failure: it is how a broken setup usually shows itself");
            Assert.That(new SignInOutcome(SignInLog.Button, PlayGamesStep.Link, PlayGamesStatus.Failed, 409, ErrorCodes.IdentityTaken, false, 90, "taken").IsFailure, Is.False,
                "a Play Games player with a profile already leads to the switch offer");
        }

        [Test]
        public void OnlyPlayServicesThatGooglesPromptCanFixIsOfferedAnUpdate()
        {
            Assert.That(PlayGamesFacts.PlayServices(0), Is.EqualTo(PlayServicesState.Ready));
            foreach (int code in new[] { 2, 3, 18 })
                Assert.That(PlayGamesFacts.PlayServices(code), Is.EqualTo(PlayServicesState.NeedsUpdate), $"ConnectionResult {code}");
            foreach (int code in new[] { 1, 9, -1 })
                Assert.That(PlayGamesFacts.PlayServices(code), Is.EqualTo(PlayServicesState.Missing),
                    $"ConnectionResult {code}: a phone without Google's services has nowhere to send the prompt");
        }

        [Test]
        public void TheSignInLogLineIsStableForLogcat()
        {
            var outcome = new SignInOutcome(SignInLog.Button, PlayGamesStep.Code, PlayGamesStatus.Misconfigured, 10, null, false, 312, "ApiException: 10: ");
            Assert.That(outcome.ToString(), Is.EqualTo("[signin] flow=button step=code outcome=misconfigured code=10 ui=no ms=312 detail=ApiException: 10: "),
                "docs/signin-checklist.md tells the owner to grep for exactly this");
            var server = new SignInOutcome(SignInLog.GameSignIn, PlayGamesStep.Exchange, PlayGamesStatus.Failed, 503, ErrorCodes.ProviderUnavailable, false, 1200, null);
            Assert.That(server.Classification, Is.EqualTo("provider_unavailable"), "a server step is classified by the server's code");
        }

        [Test]
        public void EverySignInOutcomeHasItsOwnShortMessageAndNoneIsTheServers()
        {
            var statuses = new[]
            {
                PlayGamesStatus.Cancelled, PlayGamesStatus.Network, PlayGamesStatus.Timeout, PlayGamesStatus.Misconfigured,
                PlayGamesStatus.PlayServicesOutdated, PlayGamesStatus.Unavailable, PlayGamesStatus.Failed,
            };
            var said = statuses.Select(PlayGamesAccount.Says).ToList();
            for (int i = 0; i < statuses.Length; i++)
            {
                Assert.That(said[i], Is.Not.Null, $"{statuses[i]} says something");
                Assert.That(said[i].Length, Is.LessThan(120), $"{statuses[i]} says it briefly");
            }
            Assert.That(said.Distinct().Count(), Is.EqualTo(said.Count), "and each says something different: the player can act on it");
            Assert.That(PlayGamesAccount.Says(PlayGamesStatus.Ok), Is.Null);
            Assert.That(PlayGamesAccount.Says(PlayGamesStatus.Misconfigured), Does.Contain("isn't available for this version"),
                "a build the console does not know is named as such, not as the player's doing");
            Assert.That(PlayGamesAccount.Says(PlayGamesStatus.PlayServicesOutdated), Does.Contain("Update Google Play services"));

            Assert.That(Friendly.PlayGames(new ApiException(503, ErrorCodes.ProviderUnavailable, "token endpoint answered 401 Unauthorized")),
                Is.EqualTo("Play Games isn't answering right now. Try again in a minute."));
            Assert.That(Friendly.PlayGames(new ApiException(400, "invalid_request", "client_secret is missing.")), Is.EqualTo(Friendly.PlayGamesGeneric),
                "an unknown code never shows the server's text");
            Assert.That(Friendly.PlayGames(new ApiException(0, ErrorCodes.Network, "timeout")), Is.EqualTo(Friendly.Error(ErrorCodes.Network)));
            Assert.That(Friendly.Error(ErrorCodes.PlayGamesUnreachable), Is.EqualTo("Couldn't reach Play Games. Try again."));
        }
    }
}
