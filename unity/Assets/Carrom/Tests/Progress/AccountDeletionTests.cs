// Deleting an account once it can be on several phones (docs/api.md, Deleting
// an account). What they protect: every sign-in says whether it may bring back
// an account waiting to be deleted, and only the player's "Keep my account"
// says yes, so a linked phone's ordinary launch never undoes a deletion made on
// another phone; a Play Games launch that finds such an account makes no guest
// in its place; "Let it go" forgets the phone's session and device id, and a
// later sign-in for that account starts a new player without asking again.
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
    public class AccountDeletionTests
    {
        const string Prefix = "test.account_deletion.";

        FakeAccountServer _server;
        FakeCodes _games;
        readonly List<Session> _sessions = new List<Session>();
        readonly List<PlayGamesAccount> _accounts = new List<PlayGamesAccount>();

        [SetUp]
        public void SetUp()
        {
            _server = new FakeAccountServer();
            _games = new FakeCodes();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var a in _accounts) a.Forget();
            foreach (var s in _sessions) s.ForgetEverything();
            _accounts.Clear();
            _sessions.Clear();
        }

        Session Phone(string prefix)
        {
            var session = new Session(_server.Send, prefix);
            _sessions.Add(session);
            return session;
        }

        PlayGamesAccount PlayGames(Session session, string prefix)
        {
            var account = new PlayGamesAccount(session, _games, prefix, (s, t) => new AwaitableCompletionSource().Awaitable);
            _accounts.Add(account);
            return account;
        }

        static T Done<T>(Awaitable<T> work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            return awaiter.GetResult();
        }

        static void Done(Awaitable work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            awaiter.GetResult();
        }

        static ApiException Refused<T>(Awaitable<T> work)
        {
            try
            {
                Done(work);
            }
            catch (ApiException e)
            {
                return e;
            }
            Assert.Fail("expected the sign-in to stop");
            return null;
        }

        /// <summary>One account on two phones: A made it, B joined with a link code. A deletes it.</summary>
        (Session a, Session b, string id) DeletedOnA()
        {
            var a = Phone(Prefix + "a.");
            var user = Done(a.EnsureSignedIn("adult"));
            _server.NextCodes.Enqueue("7KQ2MX");
            var aLink = new AccountLink(a, PlayGames(a, Prefix + "a."), new AppleAccount(a, new UnavailableAppleSignIn()));
            Done(aLink.Create());
            var b = Phone(Prefix + "b.");
            var bLink = new AccountLink(b, PlayGames(b, Prefix + "b."), new AppleAccount(b, new UnavailableAppleSignIn()));
            Done(bLink.Check("7KQ2MX"));
            Done(bLink.Redeem("7KQ2MX"));
            Assert.That(b.User.Id, Is.EqualTo(user.Id), "both phones hold the account");
            Done(a.DeleteAccount());
            return (a, b, user.Id);
        }

        [Test]
        public void ALinkedPhonesLaunchNeverRestoresAnAccountDeletedOnAnotherPhone()
        {
            var (_, _, id) = DeletedOnA();
            // B's next launch: its refresh token died with the deletion, so it falls back to its device id.
            var b = Phone(Prefix + "b.");
            var stopped = Refused(b.EnsureSignedIn());
            Assert.That(stopped.Code, Is.EqualTo(ErrorCodes.AccountDeleted), "the server says the account is being deleted");
            Assert.That(Session.AccountDeleted(stopped), Is.True);
            var said = DeletedAccount.From(stopped);
            Assert.That(said.PublicId, Is.EqualTo(_server.Accounts[id].PublicId), "and which account, for the question");
            Assert.That(said.EraseAt, Is.GreaterThan(DateTime.UtcNow), "and when it is erased");
            Assert.That(_server.Accounts[id].EraseAt, Is.Not.Null, "the deletion still stands");
            foreach (var body in _server.Bodies("/auth/exchange"))
                Assert.That(body["restore"]?.Type, Is.EqualTo(JTokenType.Boolean), "every exchange says whether it restores: absent means yes for most providers");
            Assert.That(_server.Exchanges("device").All(x => (bool)x["restore"] == false), Is.True, "and nothing the player did not ask for restores");
        }

        [Test]
        public void KeepMyAccountRestoresItAndSignsIn()
        {
            var (_, _, id) = DeletedOnA();
            var b = Phone(Prefix + "b.");
            Refused(b.EnsureSignedIn());
            var user = Done(b.EnsureSignedIn(restore: true));
            Assert.That(user.Id, Is.EqualTo(id), "the player's Keep brings the account back");
            Assert.That(_server.Accounts[id].EraseAt, Is.Null, "and cancels the deletion");
            Assert.That((bool)_server.Exchanges("device").Last()["restore"], Is.True);
        }

        [Test]
        public void LettingGoForgetsThePhonesWayInAndALaterSignInStartsANewPlayer()
        {
            var (_, _, id) = DeletedOnA();
            var b = Phone(Prefix + "b.");
            var stopped = Refused(b.EnsureSignedIn());
            b.LetGo(DeletedAccount.From(stopped));
            Assert.That(b.HasDeviceIdentity, Is.False, "the device id that reaches the deleted account is forgotten");
            Assert.That(b.HasStoredSession, Is.False);
            Assert.That(b.LettingGo, Is.True, "the account is remembered until it is erased");

            var fresh = Refused(b.EnsureSignedIn());
            Assert.That(fresh.Code, Is.EqualTo(ErrorCodes.AgeBracketRequired), "the next sign-in is a new player's");
            var user = Done(b.EnsureSignedIn("adult"));
            Assert.That(user.Id, Is.Not.EqualTo(id), "a new account, not the one let go");
            Assert.That(_server.Accounts[id].EraseAt, Is.Not.Null, "which goes on being deleted");
        }

        [Test]
        public void APlayGamesLaunchThatFindsADeletedAccountMakesNoGuestAndDoesNotRestoreIt()
        {
            var owner = _server.Make("Kavya", guest: false, progress: true);
            _server.Give(owner, "play_games", _server.PlayGamesPlayer);
            owner.EraseAt = DateTime.UtcNow.AddHours(20);
            var session = Phone(Prefix + "pg.");
            var playGames = PlayGames(session, Prefix + "pg.");
            Done(playGames.OnLaunch());
            Assert.That(session.IsSignedIn, Is.False, "a launch never brings back an account waiting to be deleted");
            Assert.That(owner.EraseAt, Is.Not.Null);
            Assert.That(_server.Exchanges("device"), Is.Empty, "nor makes a guest in its place: the player decides when they next sign in");
            Assert.That((bool)_server.Exchanges("play_games").Single()["restore"], Is.False);

            // Let go, the same Play Games player starts a new player on this phone rather than being asked again.
            var stopped = Refused(session.EnsureSignedIn());
            Assert.That(stopped.Code, Is.EqualTo(ErrorCodes.AccountDeleted));
            session.LetGo(DeletedAccount.From(stopped));
            var again = Refused(session.EnsureSignedIn());
            Assert.That(again.Code, Is.EqualTo(ErrorCodes.AgeBracketRequired), "a 410 for the account let go falls through to a new player");
            Assert.That(_server.Exchanges("device").Count(), Is.EqualTo(1), "through this phone's own new device id");
        }

        [Test]
        public void ASwitchALaunchOffersNeverRestoresADeletedProfileUnlessThePlayerKeepsIt()
        {
            var owner = _server.Make("Kavya", guest: false, progress: true);
            _server.Give(owner, "play_games", _server.PlayGamesPlayer);
            owner.EraseAt = DateTime.UtcNow.AddHours(20);
            var session = Phone(Prefix + "switch.");
            var guest = Done(session.EnsureSignedIn("adult"));
            var playGames = PlayGames(session, Prefix + "switch.");
            bool? keep = false;
            var asked = new List<DeletedAccount>();
            playGames.AskSwitch = Yes;
            playGames.AskKeep = d =>
            {
                asked.Add(d);
                return Answer(keep);
            };

            // The launch links the guest, finds the Play Games profile on another account and offers a switch.
            Done(playGames.OnLaunch());
            Assert.That(asked.Single().PublicId, Is.EqualTo(owner.PublicId),
                "\"Switch profiles?\" says nothing of a deletion: a switch that finds one asks before bringing it back");
            Assert.That(session.User.Id, Is.EqualTo(guest.Id), "letting it go stays on this phone's own profile");
            Assert.That(session.HasDeviceIdentity, Is.True);
            Assert.That(owner.EraseAt, Is.Not.Null, "a launch's switch never undoes a deletion made on another phone");
            Assert.That(_server.Exchanges("play_games").All(x => (bool)x["restore"] == false), Is.True);

            keep = true;
            Done(playGames.SignInFromButton());
            Assert.That(asked.Count, Is.EqualTo(2));
            Assert.That(session.User.Id, Is.EqualTo(owner.Id), "keeping it switches to it");
            Assert.That(owner.EraseAt, Is.Null, "and cancels the deletion");
            Assert.That((bool)_server.Exchanges("play_games").Last()["restore"], Is.True, "only the player's Keep restores");
        }

#pragma warning disable CS1998
        static async Awaitable<bool> Yes() => true;
        static async Awaitable<bool?> Answer(bool? answer) => answer;
#pragma warning restore CS1998

        [Test]
        public void TheDeletingPhoneForgetsItsWayInAndWaitsForThePlayer()
        {
            var (a, _, _) = DeletedOnA();
            Assert.That(a.HasStoredSession, Is.False);
            Assert.That(a.HasDeviceIdentity, Is.False, "so its next launch does not sign straight back in");
            Assert.That(a.MaySignInUnasked, Is.False, "and Play Games waits for the player too");
            Assert.That(_server.CodeStatus, Is.Not.EqualTo(LinkCodeState.Live), "a live link code dies with the deletion");
        }

        [Test]
        public void TheDeleteWarningSaysWhatGoesAndThatEveryPhoneLosesIt()
        {
            string warning = AccountWords.DeleteWarning;
            foreach (var what in new[] { "coins", "room cards", "items", "progress", "friends", "24 hours", "every phone" })
                Assert.That(warning, Does.Contain(what), $"Account > Delete says it erases {what} (App Store guideline 5.1.1(v))");
            var line = AccountWords.Deleted(new DeletedAccount { Name = "Vicky", EraseAt = DateTime.UtcNow.AddHours(19.5) }, DateTime.UtcNow);
            Assert.That(line, Is.EqualTo("Vicky is being deleted and will be erased in about 20 hours."));
        }
    }
}
