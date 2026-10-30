// Link codes (docs/api.md, Link codes; ADR 0008), against an in-memory server.
// What they protect: a code is typed as it is shown, from its own alphabet; the
// phone that redeems signs in to its own account first but never makes one, and
// names what it leaves behind when that has progress; it keeps the fresh device
// id the redeem attached, or none, never its old one (a failed refresh would sign
// it back in to the account it left); it attaches Play Games with a fresh OPEN_ID
// code and Apple only from a token a tap already holds; a Play Games player left
// on another account is not offered as a switch afterwards; the code on screen
// counts down from the server's life, is polled, and dies when the popup closes
// unused; the player reads short words of the game's own, never the server's;
// and analytics hear every step without ever hearing a code.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class AccountLinkTests
    {
        const string Prefix = "test.account_link.";

        FakeAccountServer _server;
        FakeCodes _games;
        FakeApple _apple;
        float _clock;
        AppConfig _savedConfig;
        bool _savedIos;
        string _savedName;
        readonly List<Session> _sessions = new List<Session>();
        readonly List<PlayGamesAccount> _accounts = new List<PlayGamesAccount>();
        readonly List<AccountEvent> _heard = new List<AccountEvent>();

        [SetUp]
        public void SetUp()
        {
            _server = new FakeAccountServer();
            _games = new FakeCodes();
            _apple = new FakeApple();
            _clock = 100;
            _heard.Clear();
            _savedConfig = AppConfig.Current;
            _savedIos = PlatformRules.Ios;
            _savedName = Settings.PlayerName;
            Settings.PlayerName = "You";
            AppConfig.Adopt(Config("[\"apple\", \"device\", \"play_games\"]"));
            AccountLog.Reported += Heard;
        }

        [TearDown]
        public void TearDown()
        {
            AccountLog.Reported -= Heard;
            foreach (var a in _accounts) a.Forget();
            foreach (var s in _sessions) s.ForgetEverything();
            _accounts.Clear();
            _sessions.Clear();
            AppConfig.Adopt(_savedConfig);
            PlatformRules.Ios = _savedIos;
            Settings.PlayerName = _savedName;
        }

        void Heard(AccountEvent e) => _heard.Add(e);

        static AppConfig Config(string providers, string flags = "{}") =>
            AppConfig.From(JToken.Parse($"{{\"auth_providers\": {providers}, \"flags\": {flags}}}"));

        /// <summary>A phone: its session, Play Games, Apple and the link-code flow, over the same saved keys each launch.</summary>
        (Session session, PlayGamesAccount playGames, AppleAccount apple, AccountLink link) Phone(string prefix = Prefix)
        {
            var session = new Session(_server.Send, prefix);
            var playGames = new PlayGamesAccount(session, _games, prefix, (s, t) => new AwaitableCompletionSource().Awaitable);
            var apple = new AppleAccount(session, _apple, () => _clock);
            _sessions.Add(session);
            _accounts.Add(playGames);
            return (session, playGames, apple, new AccountLink(session, playGames, apple));
        }

        static void Done(Awaitable work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            awaiter.GetResult();
        }

        static T Done<T>(Awaitable<T> work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            return awaiter.GetResult();
        }

        static ApiException Throws<T>(Func<Awaitable<T>> work)
        {
            try
            {
                Done(work());
            }
            catch (ApiException e)
            {
                return e;
            }
            Assert.Fail("expected the server to refuse");
            return null;
        }

        /// <summary>The account on the other phone, with a live code made for it.</summary>
        FakeAccountServer.Account Owner(string name = "Vicky", int level = 12, long coins = 3400, string code = "7KQ2MX")
        {
            var owner = _server.Make(name, guest: true, progress: true, level: level, coins: coins);
            _server.Give(owner, "device", "owner-phone");
            _server.NextCodes.Enqueue(code);
            var other = new Session((m, p, b, bearer) => _server.Send(m, p, b, bearer), Prefix + "other.");
            _sessions.Add(other);
            // The other phone signs in with its own device id, then makes a code.
            _server.Identities[("device", other.DeviceIdentity)] = owner.Id;
            Done(other.EnsureSignedIn());
            Done(new AccountLink(other, new PlayGamesAccount(other, new UnavailablePlayGames(), Prefix + "other."), new AppleAccount(other, new UnavailableAppleSignIn())).Create());
            return owner;
        }

        // ---- the code as people read and type it ----------------------------------------------

        [Test]
        public void ALinkCodeKeepsOnlyItsAlphabetUpperCasedAndSixLong()
        {
            Assert.That(LinkCode.Clean("7kq 2mx"), Is.EqualTo("7KQ2MX"), "spaces go and letters are upper-cased");
            Assert.That(LinkCode.Clean("7KQ-2MX-9"), Is.EqualTo("7KQ2MX"), "hyphens go, and nothing past six is kept");
            Assert.That(LinkCode.Clean("0O1IL"), Is.Empty, "0, O, 1, I and L are not in the alphabet, so they can never be part of a code");
            Assert.That(LinkCode.IsComplete("7KQ2MX"), Is.True);
            Assert.That(LinkCode.IsComplete("7KQ2M"), Is.False, "five characters are not a code");
            Assert.That(LinkCode.IsComplete("7KQ2M0"), Is.False, "nor is anything with a character outside the alphabet");
            Assert.That(LinkCode.Alphabet.Length, Is.EqualTo(31), "the alphabet of public ids and room codes");
        }

        [Test]
        public void ALinkCodeIsShownAsTwoGroupsOfThreeAndItsCountdownNeverGoesNegative()
        {
            Assert.That(LinkCode.Grouped("7KQ2MX"), Is.EqualTo("7KQ 2MX"));
            Assert.That(LinkCode.Grouped("7KQ2"), Is.EqualTo("7KQ 2"), "a code being typed is grouped as far as it goes");
            Assert.That(LinkCode.Countdown(600), Is.EqualTo("10:00"));
            Assert.That(LinkCode.Countdown(4.2), Is.EqualTo("0:05"), "a second partly left still shows");
            Assert.That(LinkCode.Countdown(-3), Is.EqualTo("0:00"));
            Assert.That(LinkCode.RetryIn(61), Is.EqualTo("Try again in 2 minutes."), "a wait is rounded up to whole minutes");
            Assert.That(LinkCode.RetryIn(null), Is.EqualTo("Try again in a minute."));
        }

        // ---- what the server's config allows ---------------------------------------------------

        [Test]
        public void AServerWithoutAuthProvidersOffersNeitherLinkCodesNorApple()
        {
            AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"flags\": {}}")));
            Assert.That(AccountLink.Offered, Is.False, "a server older than link codes lists no auth_providers: no code is offered");
            var (_, _, apple, _) = Phone();
            Assert.That(apple.Offered, Is.False, "and no Sign in with Apple");

            AppConfig.Adopt(Config("[\"device\"]"));
            Assert.That(AccountLink.Offered, Is.True, "a server with link codes lists auth_providers, and an unknown flag counts as on");
            Assert.That(apple.Offered, Is.False, "Apple only when the server lists it");

            AppConfig.Adopt(Config("[\"apple\", \"device\"]", "{\"link_codes\": false}"));
            Assert.That(AccountLink.Offered, Is.False, "flags.link_codes false switches link codes off");
            Assert.That(apple.Offered, Is.True);
        }

        // ---- the phone that redeems ------------------------------------------------------------

        [Test]
        public void ARedeemingPhoneNeverKeepsItsOldDeviceId()
        {
            var owner = Owner();
            var (session, _, _, link) = Phone();
            _games.SignedIn = false;
            Done(session.EnsureSignedIn("adult"));
            string oldDevice = session.DeviceIdentity;
            Assert.That(session.HasDeviceIdentity, Is.True, "a guest of this phone");

            var check = Done(link.Check("7kq 2mx"));
            Assert.That(check.Account.PublicId, Is.EqualTo(owner.PublicId), "the check names the code's account");
            Done(link.Redeem("7KQ2MX"));

            Assert.That(session.User.Id, Is.EqualTo(owner.Id), "the phone is on the code's account");
            Assert.That(session.HasDeviceIdentity, Is.True, "with the device id the redeem attached");
            Assert.That(session.DeviceIdentity, Is.Not.EqualTo(oldDevice),
                "never its old one: a failed refresh would sign it back in to the account it left");
            string sent = (string)_server.Bodies("/auth/link-code/redeem").Single()["device"];
            Assert.That(session.DeviceIdentity, Is.EqualTo(sent), "the one kept is the fresh one the redeem sent");
            Assert.That(_server.Holder("device", sent), Is.EqualTo(owner.Id));

            // A refresh that fails now falls back to that device id: the same account, not the one left.
            var relaunched = new Session(_server.Send, Prefix);
            _sessions.Add(relaunched);
            PlayerPrefs.SetString(Prefix + "net.refresh_token", "dead");
            Assert.That(Done(relaunched.EnsureSignedIn()).Id, Is.EqualTo(owner.Id), "the fallback finds the account this phone joined");
        }

        [Test]
        public void ARedeemThatCouldNotAttachTheDeviceLeavesNoDeviceIdAtAll()
        {
            Owner();
            var holder = _server.Make("Someone");
            // Another account already holds whatever device id this phone sends with the redeem.
            var session = new Session((m, p, b, bearer) =>
            {
                if (p == "/auth/link-code/redeem") _server.Give(holder, "device", (string)b["device"]);
                return _server.Send(m, p, b, bearer);
            }, Prefix);
            _sessions.Add(session);
            Done(session.EnsureSignedIn("adult"));
            Assert.That(session.HasDeviceIdentity, Is.True, "a guest of this phone, with its device id");

            var result = Done(session.RedeemLinkCode("7KQ2MX"));
            Assert.That(result.Attached, Does.Not.Contain("device"), "the server left that device id where it was");
            Assert.That(session.HasDeviceIdentity, Is.False,
                "no device id is kept rather than the old one, which reaches the account this phone left");
            Assert.That(session.IsSignedIn, Is.True, "the phone is signed in by the session the redeem issued");
        }

        [Test]
        public void ThePhoneSignsInToItsOwnAccountForTheCheckButNeverMakesOne()
        {
            Owner();
            var (session, _, _, link) = Phone();
            _games.SignedIn = false;
            var check = Done(link.Check("7KQ2MX"));
            Assert.That(_server.Exchanges("device").Any(b => b["age_bracket"] != null), Is.False,
                "a new install never makes an account just to type a code");
            Assert.That(_server.Requests.Single(r => r.Path == "/auth/link-code/check").Bearer, Is.Null, "with no account, the check carries no Bearer");
            Assert.That(check.Current, Is.Null);
            Assert.That(session.HasDeviceIdentity, Is.False, "nor keeps a device id for one");

            var redeemed = Done(link.Redeem("7KQ2MX"));
            Assert.That(redeemed.Attached, Does.Contain("device"), "the redeem gives this phone its own way back in");
            Assert.That(session.IsSignedIn, Is.True);
        }

        [Test]
        public void LeavingAnAccountWithProgressMustBeNamedAndThePlayerIsToldWhatStays()
        {
            Owner();
            var (session, _, _, link) = Phone();
            _games.SignedIn = false;
            Done(session.EnsureSignedIn("adult"));
            var mine = _server.Accounts[session.User.Id];
            mine.Progress = true;
            mine.Name = "Arjun";
            mine.Level = 4;
            mine.Coins = 1200;

            var check = Done(link.Check("7KQ2MX"));
            Assert.That(_server.Requests.Last().Bearer, Is.Not.Null, "the phone's own account is named by its Bearer");
            Assert.That(check.LeaveBehindRequired, Is.True);
            Assert.That(check.Current.PublicId, Is.EqualTo(mine.PublicId));
            Assert.That(AccountWords.LeaveBehind(check.Current, ios: false),
                Is.EqualTo("Arjun, level 4, 1,200 coins, will no longer be on this phone. It can't be recovered."),
                "the confirmation names exactly what stays behind, and says it is gone for good when nothing reaches it");

            var refused = Throws(() => link.Redeem("7KQ2MX"));
            Assert.That(refused.Code, Is.EqualTo(ErrorCodes.LeaveBehindRequired), "a redeem that does not name it is refused");
            Assert.That(LinkAccount.From(refused.Body?["current"])?.PublicId, Is.EqualTo(mine.PublicId), "and says which account, for the confirmation");
            Assert.That(session.User.Id, Is.EqualTo(mine.Id), "nothing changed on the phone");

            Done(link.Redeem("7KQ2MX", check.Current));
            Assert.That((string)_server.Bodies("/auth/link-code/redeem").Last()["leave_behind"], Is.EqualTo(mine.PublicId));
            Assert.That(session.User.Id, Is.Not.EqualTo(mine.Id), "named and confirmed, the phone switches");
        }

        [Test]
        public void TheLeaveBehindLineNamesTheWayBackOnlyOnItsOwnPlatform()
        {
            var both = new LinkAccount { Name = "Arjun", Level = 4, Coins = 1, Identities = new List<string> { "apple", "device", "play_games" } };
            Assert.That(AccountWords.LeaveBehind(both, ios: false), Does.EndWith("You can get it back with Play Games."));
            Assert.That(AccountWords.LeaveBehind(both, ios: true), Does.EndWith("You can get it back with Sign in with Apple."));
            Assert.That(AccountWords.LeaveBehind(both, ios: true), Does.Not.Contain("Play Games").And.Not.Contain("Google"),
                "an iPhone never names Play Games, even when the account holds it");
            var playGamesOnly = new LinkAccount { Name = "Arjun", Level = 4, Coins = 1, Identities = new List<string> { "device", "play_games" } };
            Assert.That(AccountWords.LeaveBehind(playGamesOnly, ios: true), Does.EndWith("It can't be recovered."),
                "on an iPhone, Play Games is no way back");
            Assert.That(AccountWords.LeaveBehind(both, ios: false), Does.Contain("1 coin,"));
            Assert.That(AccountWords.SignInAs(new LinkAccount { Name = "Vicky", Level = 12 }), Is.EqualTo("Sign in as Vicky, level 12?"));
        }

        [Test]
        public void ARedeemAttachesAFreshPlayGamesCodeAskedWithOpenId()
        {
            Owner();
            var (session, playGames, _, link) = Phone();
            Done(playGames.OnLaunch());
            Assert.That(_games.OpenId, Is.All.False, "the launch never asks for OPEN_ID: it would show Google's consent screen");
            int before = _games.OpenId.Count;

            Done(link.Check("7KQ2MX"));
            Done(link.Redeem("7KQ2MX"));
            var identity = (JObject)_server.Bodies("/auth/link-code/redeem").Single()["identity"];
            Assert.That((string)identity["provider"], Is.EqualTo("play_games"));
            Assert.That(_games.OpenId.Skip(before).Last(), Is.True, "a code the player asked for, through the redeem, asks for OPEN_ID");
            var sent = _server.Requests.Where(r => r.Body?["token"] != null && ((string)r.Body["token"]).StartsWith("code-")).Select(r => (string)r.Body["token"])
                .Concat(_server.Bodies("/auth/link-code/redeem").Select(b => (string)b["identity"]?["token"])).Where(t => t != null).ToList();
            Assert.That(sent.Distinct().Count(), Is.EqualTo(sent.Count), "a Play Games code is never sent twice");
            Assert.That(session.PlayGamesLinked, Is.True, "Play Games, attached, marks the account linked on this phone");
        }

        [Test]
        public void APlayGamesPlayerLeftOnAnotherAccountIsNotOfferedAsASwitchAfterwards()
        {
            Owner();
            var holder = _server.Make("Kavya", guest: false, progress: true);
            _server.Give(holder, "play_games", _server.PlayGamesPlayer);
            var (session, playGames, _, link) = Phone();
            int asked = 0;
            playGames.AskSwitch = () =>
            {
                asked++;
                return Answer(true);
            };
            // Play Games is connected, but this phone has no account of its own yet (no session, no guest).
            Done(playGames.OnLaunch());
            Assert.That(session.IsSignedIn, Is.True, "Play Games brought its own account here at launch");
            Done(link.Check("7KQ2MX"));
            var result = Done(link.Redeem("7KQ2MX", Done(link.Check("7KQ2MX")).Current));
            Assert.That(result.TakenElsewhere("play_games"), Is.True, "the Play Games player stays with the account that has progress");
            Assert.That(asked, Is.Zero, "no switch prompt opens in the middle of the redeem");

            var (_, next, _, _) = Phone();
            next.AskSwitch = () =>
            {
                asked++;
                return Answer(true);
            };
            Done(next.OnLaunch());
            Assert.That(asked, Is.Zero, "and launches do not offer to switch back to it: the player chose this account");
        }

        [Test]
        public void ARedeemNeverShowsApplesSheetByItself()
        {
            PlatformRules.Ios = true;
            Owner();
            _games.Ready = false;
            var (_, _, _, link) = Phone();
            Done(link.Check("7KQ2MX"));
            Done(link.Redeem("7KQ2MX"));
            Assert.That(_apple.Hashes, Is.Empty, "the redeem never asks Apple: its sheet would show just for this");
            Assert.That(_server.Bodies("/auth/link-code/redeem").Single()["identity"], Is.Null, "so no identity goes with it");
        }

        [Test]
        public void AFreshAppleTokenFromATapGoesWithTheRedeemOnce()
        {
            Owner();
            _games.Ready = false;
            var (session, _, apple, link) = Phone();
            apple.AskAge = AwaitNull;
            Assert.That(Done(apple.SignInFromButton()), Is.False, "a new Apple ID whose age gate was closed signs nothing in");
            Assert.That(apple.Fresh, Is.Not.Null, "but the phone holds Apple's token for the requests that tap leads to");

            Done(link.Check("7KQ2MX"));
            Done(link.Redeem("7KQ2MX"));
            var identity = (JObject)_server.Bodies("/auth/link-code/redeem").Single()["identity"];
            Assert.That((string)identity?["provider"], Is.EqualTo("apple"), "that token goes with the redeem");
            Assert.That(FakeAccountServer.Hex((string)identity["nonce"]), Is.EqualTo(_apple.Hashes.Single()),
                "with the raw nonce whose hash Apple was given");
            Assert.That(apple.Fresh, Is.Null, "and is never sent again");
            Assert.That(session.AppleLinked, Is.True, "attached, Apple reaches this account from any iPhone with that Apple ID");
            Assert.That(_apple.Hashes.Count, Is.EqualTo(1), "Apple's sheet showed once, for the player's tap");
        }

        [Test]
        public void AnAppleTokenTooOldToSendIsNotAttached()
        {
            Owner();
            _games.Ready = false;
            var (_, _, apple, link) = Phone();
            apple.AskAge = AwaitNull;
            Done(apple.SignInFromButton());
            _clock += AppleSignIn.FreshSeconds;
            Assert.That(apple.Fresh, Is.Null, "Apple's token lives ten minutes: one near its end would fail at the server");
            Done(link.Check("7KQ2MX"));
            Done(link.Redeem("7KQ2MX"));
            Assert.That(_server.Bodies("/auth/link-code/redeem").Single()["identity"], Is.Null);
        }

#pragma warning disable CS1998
        static async Awaitable<string> AwaitNull() => null;

        static async Awaitable<bool> Answer(bool yes) => yes;
#pragma warning restore CS1998

        // ---- words ----------------------------------------------------------------------------

        [Test]
        public void LinkCodeErrorsReadAsThePlayerShouldNeverTheServersWords()
        {
            const string raw = "internal: hmac mismatch for prefix";
            Assert.That(AccountLink.Says(new ApiException(404, ErrorCodes.BadLinkCode, raw)), Is.EqualTo(Friendly.BadLinkCode));
            Assert.That(Friendly.BadLinkCode, Does.Contain("10 minutes"), "a wrong, used, expired or locked code reads alike, and says how long codes last");
            var limited = new ApiException(429, ErrorCodes.TooManyAttempts, raw, new JObject { ["retry_after"] = 540 });
            Assert.That(AccountLink.Says(limited), Is.EqualTo("Too many tries. Try again in 9 minutes."), "the wait comes from the server's retry_after");
            Assert.That(AccountLink.Says(new ApiException(403, ErrorCodes.FeatureDisabled, raw)), Does.Contain("switched off"));
            Assert.That(AccountLink.Says(new ApiException(0, ErrorCodes.Network, raw)), Is.EqualTo(Friendly.Error(ErrorCodes.Network)));
            foreach (var code in new[] { "link_code_storage_failed", ErrorCodes.LinkCodesBusy, ErrorCodes.SameAccount, "http_500" })
                Assert.That(AccountLink.Says(new ApiException(500, code, raw)), Does.Not.Contain(raw).And.Not.Contain("_"),
                    $"{code}: never the server's message, nor a raw code");
        }

        // ---- the phone that shows the code -----------------------------------------------------

        (LinkCodeShow show, Session session) Showing()
        {
            var (session, _, _, link) = Phone();
            _games.SignedIn = false;
            Done(session.EnsureSignedIn("adult"));
            _server.NextCodes.Enqueue("7KQ2MX");
            var show = new LinkCodeShow(link);
            Done(show.Start(1000));
            return (show, session);
        }

        [Test]
        public void ACodeCountsDownFromTheServersLifeNotThePhonesClock()
        {
            var (show, _) = Showing();
            Assert.That(show.State, Is.EqualTo(LinkCodeShow.Phase.Live));
            Assert.That(show.Code, Is.EqualTo("7KQ2MX"));
            Assert.That(show.SecondsLeft, Is.EqualTo(600), "expires_in, as the server says it");
            show.Tick(1000 + 61);
            Assert.That(show.SecondsLeft, Is.EqualTo(539).Within(0.001), "counted on the screen's own clock from the answer");
            show.Tick(1000 + 600);
            Assert.That(show.State, Is.EqualTo(LinkCodeShow.Phase.Ended), "at zero the code has ended");
            Assert.That(show.Message, Does.Contain("expired"));
            Assert.That(_heard.Any(e => e.Name == AccountLog.LinkCodeShown), Is.True, "showing a code is reported");
        }

        [Test]
        public void ACodeOnScreenIsPolledEveryFiveSecondsAndSaysWhenItWasUsed()
        {
            var (show, _) = Showing();
            show.Tick(1003);
            Assert.That(_server.Count("/auth/link-code", "GET"), Is.Zero, "not before five seconds");
            show.Tick(1005);
            Assert.That(_server.Count("/auth/link-code", "GET"), Is.EqualTo(1));
            show.Tick(1006);
            Assert.That(_server.Count("/auth/link-code", "GET"), Is.EqualTo(1), "one poll per five seconds");
            _server.CodeStatus = LinkCodeState.Used;
            show.Tick(1010);
            Assert.That(show.State, Is.EqualTo(LinkCodeShow.Phase.Used));
            Assert.That(show.Message, Is.EqualTo("Your account is on your other phone too."));
            Done(show.Close());
            Assert.That(_server.Count("/auth/link-code", "DELETE"), Is.Zero, "a used code is not cancelled on close");
        }

        [Test]
        public void ClosingTheCodeCancelsItUnlessItWasUsed()
        {
            var (show, _) = Showing();
            Done(show.Close());
            Assert.That(_server.Count("/auth/link-code", "DELETE"), Is.EqualTo(1), "a code nobody used stops working when the popup closes");
            Assert.That(_server.CodeStatus, Is.EqualTo(LinkCodeState.Cancelled));
        }

        [Test]
        public void ALockedOrExpiredCodeOffersANewOne()
        {
            var (show, _) = Showing();
            _server.CodeStatus = LinkCodeState.Locked;
            show.Tick(1005);
            Assert.That(show.State, Is.EqualTo(LinkCodeShow.Phase.Ended));
            Assert.That(show.Message, Does.Contain("locked").And.Contain("new one"));
            Assert.That(show.Code, Is.Null, "a dead code is not left on screen");
            _server.NextCodes.Enqueue("ABCDEF");
            Done(show.Start(2000));
            Assert.That(show.State, Is.EqualTo(LinkCodeShow.Phase.Live));
            Assert.That(show.Code, Is.EqualTo("ABCDEF"));
        }

        // ---- telemetry ------------------------------------------------------------------------

        [Test]
        public void AccountEventsAreNamedForAnalyticsAndNeverCarryACodeOrToken()
        {
            foreach (var name in AccountLog.Names)
                Assert.That(name, Does.Match("^[a-z][a-z0-9_]{0,39}$"), $"{name}: a name Firebase Analytics accepts");
            var owner = Owner();
            var (session, _, _, link) = Phone();
            _games.SignedIn = false;
            Assert.Throws<ApiException>(() => Done(link.Check("ABCDEF")), "a wrong code");
            Done(link.Check("7KQ2MX"));
            Done(link.Redeem("7KQ2MX"));
            Assert.That(_heard.Select(e => e.Name), Does.Contain(AccountLog.LinkCodeFailed).And.Contain(AccountLog.LinkCodeRedeemed));
            var failed = _heard.First(e => e.Name == AccountLog.LinkCodeFailed);
            Assert.That(failed["step"], Is.EqualTo("check"));
            Assert.That(failed["reason"], Is.EqualTo(ErrorCodes.BadLinkCode));
            foreach (var e in _heard)
            foreach (var (key, value) in e.Parameters)
            {
                string text = value?.ToString() ?? "";
                Assert.That(text, Does.Not.Contain("7KQ2MX").And.Not.Contain("ABCDEF").And.Not.Contain("code-").And.Not.Contain(session.DeviceIdentity),
                    $"{e.Name}.{key}: no code, token or device id in analytics");
            }
            Assert.That(owner, Is.Not.Null);
        }
    }
}
