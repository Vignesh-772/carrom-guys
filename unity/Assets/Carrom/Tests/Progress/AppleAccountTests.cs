// Sign in with Apple and the account (docs/api.md, Sign in with Apple), against
// an in-memory server and a stand-in for Apple's sheet. What they protect: the
// nonce Apple signs is the hash of the one the server is sent; a new Apple ID
// answers the age gate and its retry sends the same token and nonce; a phone
// with an account links Apple to it, and an Apple ID with another profile is
// offered as a switch with the same token, never moved; a closed sheet says
// nothing; a refused token is never sent again; a server without Apple hides
// the button; and nothing the player reads names Play Games or Google.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class AppleAccountTests
    {
        const string Prefix = "test.apple.";

        FakeAccountServer _server;
        FakeApple _apple;
        Session _session;
        AppleAccount _account;
        AppConfig _savedConfig;
        string _savedName;
        readonly List<string> _told = new List<string>();
        readonly List<AccountEvent> _heard = new List<AccountEvent>();
        int _ages, _switches;
        bool _switch;

        [SetUp]
        public void SetUp()
        {
            _server = new FakeAccountServer();
            _apple = new FakeApple();
            _told.Clear();
            _heard.Clear();
            _ages = _switches = 0;
            _switch = true;
            _savedConfig = AppConfig.Current;
            _savedName = Settings.PlayerName;
            Settings.PlayerName = "You";
            AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"auth_providers\": [\"apple\", \"device\"]}")));
            _session = new Session(_server.Send, Prefix);
            _account = new AppleAccount(_session, _apple, () => 0)
            {
                AskAge = Age,
                AskSwitch = Switch,
                Tell = _told.Add,
            };
            AccountLog.Reported += Heard;
        }

        [TearDown]
        public void TearDown()
        {
            AccountLog.Reported -= Heard;
            _session.ForgetEverything();
            AppConfig.Adopt(_savedConfig);
            Settings.PlayerName = _savedName;
        }

        void Heard(AccountEvent e) => _heard.Add(e);

#pragma warning disable CS1998
        async Awaitable<string> Age()
        {
            _ages++;
            return "adult";
        }

        async Awaitable<bool> Switch()
        {
            _switches++;
            return _switch;
        }
#pragma warning restore CS1998

        static T Done<T>(Awaitable<T> work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            return awaiter.GetResult();
        }

        IEnumerable<JObject> AppleRequests => _server.Requests.Where(r => (string)r.Body?["provider"] == "apple").Select(r => r.Body);

        [Test]
        public void TheNonceAppleSignsIsTheHexSha256OfTheRawOneTheServerGets()
        {
            var (raw, hashed) = AppleSignIn.NewNonce();
            Assert.That(raw, Does.Match("^[A-Za-z0-9_-]{43}$"), "32 random bytes, base64url without padding");
            Assert.That(hashed, Does.Match("^[0-9a-f]{64}$"), "lowercase hex SHA-256");
            Assert.That(hashed, Is.EqualTo(FakeAccountServer.Hex(raw)));
            Assert.That(AppleSignIn.Hash("abc"), Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"), "SHA-256 of \"abc\"");
            Assert.That(AppleSignIn.NewNonce().Raw, Is.Not.EqualTo(raw), "a new nonce for every request to Apple");
        }

        [Test]
        public void ANewAppleIdAnswersTheAgeGateAndItsRetrySendsTheSameTokenAndNonce()
        {
            Assert.That(Done(_account.SignInFromButton()), Is.True);
            Assert.That(_ages, Is.EqualTo(1), "a new Apple ID is asked its age, as every new player is");
            var exchanges = AppleRequests.ToList();
            Assert.That(exchanges.Count, Is.EqualTo(2), "the first try and the age gate's");
            Assert.That((string)exchanges[1]["token"], Is.EqualTo((string)exchanges[0]["token"]), "the retry sends the same token");
            Assert.That((string)exchanges[1]["nonce"], Is.EqualTo((string)exchanges[0]["nonce"]), "and nonce: the server spends it only on success");
            Assert.That((string)exchanges[1]["age_bracket"], Is.EqualTo("adult"));
            Assert.That(exchanges.All(e => (bool)e["restore"] == false), Is.True, "a sign-in never restores a deleted account unasked");
            Assert.That((string)exchanges[0]["authorization_code"], Is.Not.Empty, "the authorization code goes along, so the server can revoke Apple's tokens later");
            Assert.That(exchanges[0]["display_name"], Is.Null, "the name is the player's own choice or the server's, never Apple's");
            Assert.That(_apple.Hashes.Count, Is.EqualTo(1), "Apple's sheet showed once");
            Assert.That(_session.AppleLinked, Is.True);
            Assert.That(_account.Offer, Is.False, "an account Apple reaches is not offered Apple again");
            Assert.That(_account.Fresh, Is.Null, "the token, spent, is never sent again");
        }

        [Test]
        public void APhoneWithAnAccountLinksAppleToIt()
        {
            var guest = Done(_session.EnsureSignedIn("adult"));
            Assert.That(Done(_account.SignInFromButton()), Is.True);
            Assert.That(_session.User.Id, Is.EqualTo(guest.Id), "the guest stays the account: Apple is linked to it");
            Assert.That(_server.Holder("apple", _apple.Subject), Is.EqualTo(guest.Id));
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1));
            Assert.That(_session.AppleLinked, Is.True);
        }

        [Test]
        public void AnAppleIdWithAnotherProfileIsOfferedAsASwitchWithTheSameToken()
        {
            var other = _server.Make("Divya", guest: false, progress: true);
            _server.Give(other, "apple", _apple.Subject);
            var guest = Done(_session.EnsureSignedIn("adult"));
            Assert.That(Done(_account.SignInFromButton()), Is.True);
            Assert.That(_switches, Is.EqualTo(1), "identity_taken: the player is asked");
            Assert.That(_session.User.Id, Is.EqualTo(other.Id), "yes switches to that profile");
            Assert.That(_server.Holder("apple", _apple.Subject), Is.EqualTo(other.Id), "nothing was moved");
            var sent = AppleRequests.ToList();
            Assert.That(sent.Select(s => (string)s["nonce"]).Distinct().Count(), Is.EqualTo(1), "the link and the switch send the same token and nonce");
            Assert.That((bool)sent.Last()["restore"], Is.False, "\"Switch profiles?\" says nothing of a deletion, so the switch never restores one unasked");
            Assert.That(Settings.PlayerName, Is.EqualTo("Divya"), "the profile comes with its name");
            Assert.That(guest.Id, Is.Not.EqualTo(other.Id));
        }

        [Test]
        public void DecliningTheSwitchKeepsTheAccountAndTheTokenForThisTapOnly()
        {
            var other = _server.Make("Divya", guest: false, progress: true);
            _server.Give(other, "apple", _apple.Subject);
            var guest = Done(_session.EnsureSignedIn("adult"));
            _switch = false;
            Assert.That(Done(_account.SignInFromButton()), Is.False);
            Assert.That(_session.User.Id, Is.EqualTo(guest.Id), "no keeps this phone's account");
            Assert.That(_session.AppleLinked, Is.False);
        }

        [Test]
        public void AClosedAppleSheetSaysNothingAndSendsNothing()
        {
            _apple.Answer = new AppleSignInResult(AppleSignInStatus.Cancelled, default, AppleSignIn.CanceledCode, "The user canceled");
            Assert.That(Done(_account.SignInFromButton()), Is.False);
            Assert.That(_told, Is.Empty, "a player who closed Apple's sheet changed their mind: nothing to say");
            Assert.That(_server.Requests, Is.Empty);
            Assert.That(_heard.Single()["outcome"], Is.EqualTo("cancelled"), "but it is reported");
            Assert.That(AppleSignIn.FromCode(1001), Is.EqualTo(AppleSignInStatus.Cancelled));
            Assert.That(AppleSignIn.FromCode(1000), Is.EqualTo(AppleSignInStatus.Failed), "any other error is a failure, said as one");
        }

        [Test]
        public void ARefusedAppleTokenIsNeverSentAgainAndTheNextTapAsksAppleAfresh()
        {
            _apple.Subject = "apple-sub-2";
            _server.FailOnce["/auth/exchange"] = new ApiException(401, ErrorCodes.BadIdentity, "nonce mismatch: expected 9f… got 1c…");
            Assert.That(Done(_account.SignInFromButton()), Is.False);
            Assert.That(_told.Last(), Is.EqualTo(AppleAccount.Generic), "the player reads the game's words, never the server's");
            Assert.That(_account.Fresh, Is.Null, "a refused token is never sent again");
            Assert.That(Done(_account.SignInFromButton()), Is.True, "trying again asks Apple again");
            Assert.That(_apple.Hashes.Distinct().Count(), Is.EqualTo(2), "with a new nonce");
        }

        [Test]
        public void AServerWithoutAppleHidesTheButtonForTheProcess()
        {
            Assert.That(_account.Offer, Is.True);
            _server.AppleConfigured = false;
            Assert.That(Done(_account.SignInFromButton()), Is.False);
            Assert.That(_told.Last(), Does.Contain("isn't switched on"));
            Assert.That(_account.Offer, Is.False, "the server said it takes no Apple tokens: the button goes");

            // A new process on another phone: nothing refused yet.
            var elsewhere = new Session(_server.Send, Prefix + "fresh.");
            AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"auth_providers\": [\"device\"]}")));
            Assert.That(new AppleAccount(elsewhere, _apple).Offer, Is.False, "a server that does not list apple never shows it");
            AppConfig.Adopt(AppConfig.From(JToken.Parse("{\"auth_providers\": [\"apple\", \"device\"]}")));
            Assert.That(new AppleAccount(elsewhere, _apple).Offer, Is.True, "one that lists it does");
            _apple.Available = false;
            Assert.That(new AppleAccount(elsewhere, _apple).Offer, Is.False, "but never on a phone that is not an iPhone");
        }

        [Test]
        public void AppleWordsNeverNamePlayGamesGoogleOrTheServersOwnText()
        {
            const string raw = "apple keys: fetch failed (reqwest error)";
            foreach (var code in new[] { ErrorCodes.BadIdentity, ErrorCodes.BadIdentityToken, ErrorCodes.UnknownProvider, ErrorCodes.ProviderNotConfigured,
                         ErrorCodes.ProviderUnavailable, ErrorCodes.IdentityTaken, ErrorCodes.Network, "internal", "http_502" })
            {
                string says = AppleAccount.Says(new ApiException(503, code, raw));
                Assert.That(says, Does.Not.Contain("Play Games").And.Not.Contain("Google").And.Not.Contain("Android").And.Not.Contain(raw),
                    $"{code}: {says}");
            }
            Assert.That(AppleAccount.Says(new ApiException(503, ErrorCodes.ProviderUnavailable, raw)), Is.EqualTo("Sign in with Apple isn't answering right now. Try again in a minute."));
        }

        [Test]
        public void ADeletedAccountAppleFindsIsKeptOnlyWhenThePlayerSaysSo()
        {
            var mine = _server.Make("Vicky", guest: false, progress: true);
            _server.Give(mine, "apple", _apple.Subject);
            mine.EraseAt = DateTime.UtcNow.AddHours(5);
            DeletedAccount asked = null;
            _account.AskKeep = async d =>
            {
                asked = d;
                return await Keep();
            };
            Assert.That(Done(_account.SignInFromButton()), Is.True);
            Assert.That(asked?.PublicId, Is.EqualTo(mine.PublicId), "the player is asked about that account");
            Assert.That(mine.EraseAt, Is.Null, "Keep restores it");
            var sent = AppleRequests.ToList();
            Assert.That((bool)sent[0]["restore"], Is.False);
            Assert.That((bool)sent[1]["restore"], Is.True, "only the answer's retry restores");
            Assert.That((string)sent[1]["nonce"], Is.EqualTo((string)sent[0]["nonce"]), "with the same token and nonce, which a 410 left unspent");
        }

        [Test]
        public void ASwitchToAProfileBeingDeletedAsksAndLettingGoStaysOnThisPhonesOwn()
        {
            var other = _server.Make("Divya", guest: false, progress: true);
            _server.Give(other, "apple", _apple.Subject);
            other.EraseAt = DateTime.UtcNow.AddHours(5);
            var guest = Done(_session.EnsureSignedIn("adult"));
            bool? answer = false;
            var asked = new List<DeletedAccount>();
            _account.AskKeep = d =>
            {
                asked.Add(d);
                return Answer(answer);
            };
            Assert.That(Done(_account.SignInFromButton()), Is.False);
            Assert.That(asked.Single().PublicId, Is.EqualTo(other.PublicId),
                "a switch that finds the profile being deleted (perhaps from another phone) asks before bringing it back");
            Assert.That(_session.User.Id, Is.EqualTo(guest.Id), "letting it go stays on this phone's own profile");
            Assert.That(_session.HasDeviceIdentity, Is.True, "and forgets nothing of it");
            Assert.That(other.EraseAt, Is.Not.Null, "the deletion stands");
            Assert.That(_server.Exchanges("apple").All(x => (bool)x["restore"] == false), Is.True, "nothing restored it unasked");

            answer = true;
            Assert.That(Done(_account.SignInFromButton()), Is.True);
            Assert.That(_session.User.Id, Is.EqualTo(other.Id), "keeping it switches to it");
            Assert.That(other.EraseAt, Is.Null, "and cancels the deletion");
            Assert.That((bool)_server.Exchanges("apple").Last()["restore"], Is.True, "only the player's Keep restores");
        }

#pragma warning disable CS1998
        static async Awaitable<bool?> Keep() => true;
        static async Awaitable<bool?> Answer(bool? answer) => answer;
#pragma warning restore CS1998
    }
}
