// Google Play Games and the account, against an in-memory server. What they
// protect: a reinstall gets its account back; a new player still answers the
// age gate; a guest is linked, never swapped; a profile that already exists is
// offered, never taken; a declined switch stays declined; a server code is never
// sent twice; and a server that knows nothing of Play Games leaves a guest that
// plays exactly as before.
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
    public class PlayGamesAccountTests
    {
        const string Prefix = "test.play_games.";

        /// <summary>/auth/exchange, /auth/refresh, /auth/link and DELETE /me, as docs/api.md has them, in memory.</summary>
        sealed class FakeAuthServer
        {
            public enum Kind { Current, Old, NotConfigured }

            public Kind Server = Kind.Current;
            /// <summary>The account this Play Games player belongs to, if any.</summary>
            public string PlayGamesOwner;
            public readonly List<(string Method, string Path, JObject Body, string Bearer)> Requests = new List<(string, string, JObject, string)>();
            readonly HashSet<string> _spent = new HashSet<string>();
            readonly HashSet<string> _guests = new HashSet<string>();
            readonly Dictionary<string, string> _devices = new Dictionary<string, string>();
            readonly Dictionary<string, string> _refresh = new Dictionary<string, string>();
            readonly Dictionary<string, string> _access = new Dictionary<string, string>();
            int _next;

            public IEnumerable<JObject> Exchanges(string provider) =>
                Requests.Where(r => r.Path == "/auth/exchange" && (string)r.Body["provider"] == provider).Select(r => r.Body);

            public int Count(string path) => Requests.Count(r => r.Path == path);

            /// <summary>Every token sent with provider play_games, in order.</summary>
            public List<string> PlayGamesCodes => Requests.Where(r => (string)r.Body?["provider"] == "play_games").Select(r => (string)r.Body["token"]).ToList();

#pragma warning disable CS1998 // Answers are immediate on purpose.
            public async Awaitable<JToken> Send(string method, string path, JObject body, string bearer)
            {
                Requests.Add((method, path, body == null ? null : (JObject)body.DeepClone(), bearer));
                switch (path)
                {
                    case "/auth/exchange": return Exchange(body);
                    case "/auth/refresh":
                        string old = (string)body["refresh_token"];
                        if (!_refresh.TryGetValue(old, out var who)) throw new ApiException(401, ErrorCodes.InvalidRefreshToken, "no");
                        _refresh.Remove(old);
                        return SessionFor(who);
                    case "/auth/link": return Link(body, bearer);
                    case "/me" when method == "DELETE":
                        Caller(bearer);
                        return null;
                }
                throw new ApiException(404, "not_found", path);
            }
#pragma warning restore CS1998

            JToken Exchange(JObject b)
            {
                string provider = (string)b["provider"], token = (string)b["token"];
                bool aged = b["age_bracket"] != null;
                if (provider == "device")
                {
                    if (_devices.TryGetValue(token, out var id)) return SessionFor(id);
                    if (!aged) throw new ApiException(400, ErrorCodes.AgeBracketRequired, "how old?");
                    id = "guest-" + ++_next;
                    _devices[token] = id;
                    _guests.Add(id);
                    return SessionFor(id);
                }
                if (provider != "play_games" || Server == Kind.Old) throw new ApiException(400, ErrorCodes.UnknownProvider, "no verifier for `" + provider + "`");
                if (Server == Kind.NotConfigured) throw new ApiException(503, ErrorCodes.ProviderNotConfigured, "not set up");
                Spend(token);
                if (PlayGamesOwner != null) return SessionFor(PlayGamesOwner);
                if (!aged) throw new ApiException(400, ErrorCodes.AgeBracketRequired, "how old?");
                PlayGamesOwner = "pg-" + ++_next;
                return SessionFor(PlayGamesOwner);
            }

            JToken Link(JObject b, string bearer)
            {
                string me = Caller(bearer);
                if (Server != Kind.Current) throw new ApiException(501, ErrorCodes.ProviderNotConfigured, "not set up");
                Spend((string)b["token"]);
                if (PlayGamesOwner != null && PlayGamesOwner != me) throw new ApiException(409, ErrorCodes.IdentityTaken, "taken");
                PlayGamesOwner = me;
                return new JObject { ["user"] = UserJson(me) };
            }

            void Spend(string code)
            {
                // Google honours a server auth code once.
                if (string.IsNullOrEmpty(code) || !_spent.Add(code)) throw new ApiException(400, ErrorCodes.BadIdentityToken, "code already used");
            }

            string Caller(string bearer) =>
                bearer != null && _access.TryGetValue(bearer, out var id) ? id : throw new ApiException(401, ErrorCodes.InvalidToken, "who?");

            JObject SessionFor(string id)
            {
                string access = "a" + ++_next, refresh = "r" + ++_next;
                _access[access] = id;
                _refresh[refresh] = id;
                return new JObject { ["access_token"] = access, ["refresh_token"] = refresh, ["expires_in"] = 900, ["user"] = UserJson(id) };
            }

            JObject UserJson(string id) => new JObject
            {
                ["id"] = id,
                ["public_id"] = "P" + id,
                ["name"] = id.StartsWith("pg") ? "Kavya" : "Guest 7",
                ["age_bracket"] = "adult",
                ["guest"] = _guests.Contains(id),
            };
        }

        /// <summary>Play Games on a phone: signed in or not, handing out a new code every time.</summary>
        sealed class FakePlayGames : IPlayGames
        {
            public bool SignedIn = true;
            public PlayGamesStatus SignInAnswer = PlayGamesStatus.Ok;
            public int Codes;

            public bool Available => true;

#pragma warning disable CS1998
            public async Awaitable<PlayGamesResult> IsAuthenticated() => new PlayGamesResult(SignedIn ? PlayGamesStatus.Ok : PlayGamesStatus.NotSignedIn);

            public async Awaitable<PlayGamesResult> SignIn()
            {
                if (SignInAnswer == PlayGamesStatus.Ok) SignedIn = true;
                return new PlayGamesResult(SignInAnswer);
            }

            public async Awaitable<PlayGamesResult> ServerAuthCode() =>
                SignedIn ? new PlayGamesResult(PlayGamesStatus.Ok, "code-" + ++Codes) : new PlayGamesResult(PlayGamesStatus.NotSignedIn);
#pragma warning restore CS1998
        }

        FakeAuthServer _server;
        FakePlayGames _games;
        readonly List<Session> _sessions = new List<Session>();
        readonly List<PlayGamesAccount> _accounts = new List<PlayGamesAccount>();
        readonly List<string> _told = new List<string>();
        int _asked;
        bool _switch;
        string _name;

        [SetUp]
        public void SetUp()
        {
            _server = new FakeAuthServer();
            _games = new FakePlayGames();
            _told.Clear();
            _asked = 0;
            _switch = true;
            // Settings are the editor's own: keep the developer's name, and start from the default.
            _name = Carrom.Game.Services.Settings.PlayerName;
            Carrom.Game.Services.Settings.PlayerName = "You";
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var a in _accounts) a.Forget();
            foreach (var s in _sessions) s.ForgetEverything();
            _accounts.Clear();
            _sessions.Clear();
            Carrom.Game.Services.Settings.PlayerName = _name;
        }

        /// <summary>A fresh process on the same phone: a new session and account over the same saved keys.</summary>
        (Session session, PlayGamesAccount account) Launch()
        {
            var session = new Session(_server.Send, Prefix);
            var account = new PlayGamesAccount(session, _games, Prefix)
            {
                AskSwitch = Ask,
                Tell = _told.Add,
            };
            _sessions.Add(session);
            _accounts.Add(account);
            return (session, account);
        }

#pragma warning disable CS1998
        async Awaitable<bool> Ask()
        {
            _asked++;
            return _switch;
        }
#pragma warning restore CS1998

        /// <summary>Every answer here is immediate, so whatever was started has finished.</summary>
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

        /// <summary>A guest made the ordinary way, before Play Games is in the picture.</summary>
        string Guest()
        {
            var (session, _) = Launch();
            session.PlayGamesCodes = null;
            var user = Done(session.EnsureSignedIn("adult"));
            Assert.That(user.Guest, Is.True);
            return user.Id;
        }

        [Test]
        public void AReinstalledPhoneGetsItsAccountBackThroughPlayGames()
        {
            _server.PlayGamesOwner = "pg-owner";
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.User?.Id, Is.EqualTo("pg-owner"), "no session and no guest of its own: the launch signs in with Play Games");
            Assert.That(_server.Exchanges("device"), Is.Empty, "no guest account is made on the way");
            Assert.That(session.HasDeviceIdentity, Is.False, "nor a guest identity");
            Assert.That(account.Linked, Is.True, "the account carries this phone's Play Games player");
            Assert.That(Carrom.Game.Services.Settings.PlayerName, Is.EqualTo("Kavya"), "the profile comes back with its name");
            Assert.That(_asked, Is.Zero, "nothing to ask");
        }

        [Test]
        public void ANewPlayerAnswersTheAgeGateThenSignsInWithAFreshCode()
        {
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.IsSignedIn, Is.False, "a player Play Games has never brought here needs an age first");
            Assert.That(_server.Exchanges("device"), Is.Empty, "and is not made a guest while waiting for it");
            Assert.That(session.HasDeviceIdentity, Is.False, "nor given a guest identity, which would stop Play Games signing in later");

            // The age gate, as OnlineScreens.SignIn asks it.
            var user = Done(session.EnsureSignedIn("adult"));
            var exchanges = _server.Exchanges("play_games").ToList();
            Assert.That(exchanges.Count, Is.EqualTo(2), "the launch's try and the age gate's");
            Assert.That((string)exchanges[1]["age_bracket"], Is.EqualTo("adult"), "the second carries the age");
            Assert.That(_server.PlayGamesCodes.Distinct().Count(), Is.EqualTo(_server.PlayGamesCodes.Count), "each request has its own code: a code is single-use");
            Assert.That(user.Id, Is.EqualTo(_server.PlayGamesOwner), "the new account is the Play Games one");
            Assert.That(exchanges[1]["display_name"], Is.Null, "with no name chosen here, the server names it after Play Games");
            Assert.That(account.Linked, Is.True);
        }

        [Test]
        public void AGuestNotYetLinkedIsLinkedAtLaunch()
        {
            string guest = Guest();
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.User?.Id, Is.EqualTo(guest), "the guest stays the account: Play Games is linked to it, not swapped in");
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1), "linked once, though the refresh at launch also announced a sign-in");
            Assert.That(_server.PlayGamesOwner, Is.EqualTo(guest), "the server has the Play Games player on the guest");
            Assert.That(account.Linked, Is.True);

            var (_, again) = Launch();
            Done(again.OnLaunch());
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1), "a linked account is not linked again at the next launch");
        }

        [Test]
        public void AProfileThatAlreadyExistsIsOfferedAndSwitchingUsesAFreshCode()
        {
            string guest = Guest();
            _server.PlayGamesOwner = "pg-owner";
            var (session, account) = Launch();
            UserInfo changedTo = null;
            session.AccountChanged += u => changedTo = u;
            Done(account.OnLaunch());
            Assert.That(_asked, Is.EqualTo(1), "identity_taken: the player is asked whether to switch");
            Assert.That(session.User?.Id, Is.EqualTo("pg-owner"), "yes switches to the Play Games profile");
            Assert.That(changedTo?.Id, Is.EqualTo("pg-owner"), "and says the account changed, so progress and wallet reload");
            var codes = _server.PlayGamesCodes;
            Assert.That(codes.Count, Is.EqualTo(2), "one code for the link, one for the exchange");
            Assert.That(codes[0], Is.Not.EqualTo(codes[1]), "the link spent its code; the switch asked Play Games for another");
            Assert.That(_server.PlayGamesOwner, Is.EqualTo("pg-owner"), "nothing was moved: the profile stays where it was");
            Assert.That(guest, Is.Not.EqualTo(session.User.Id));
        }

        [Test]
        public void DecliningTheSwitchKeepsTheGuestAndLaunchesStopAsking()
        {
            string guest = Guest();
            _server.PlayGamesOwner = "pg-owner";
            _switch = false;
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.User?.Id, Is.EqualTo(guest), "no keeps the guest");
            Assert.That(_asked, Is.EqualTo(1));

            var (_, next) = Launch();
            Done(next.OnLaunch());
            Assert.That(_asked, Is.EqualTo(1), "the next launch does not ask again");
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1), "nor try to link again");

            Done(next.SignInFromButton());
            Assert.That(_asked, Is.EqualTo(2), "the account screen's button asks again: the player asked");
        }

        [Test]
        public void AServerThatKnowsNothingOfPlayGamesLeavesAGuestThatPlaysAsBefore()
        {
            _server.Server = FakeAuthServer.Kind.Old;
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.IsSignedIn, Is.False, "a new player still waits for the age gate");
            var user = Done(session.EnsureSignedIn("adult"));
            Assert.That(user.Guest, Is.True, "the age gate's sign-in falls back to a guest");
            Assert.That(_server.Exchanges("play_games").Count(), Is.EqualTo(1), "once refused, Play Games is not offered to this server again");
            Assert.That(_server.Count("/auth/link"), Is.Zero, "nor linked");

            Done(account.SignInFromButton());
            Assert.That(_told.Last(), Is.EqualTo("Play Games sign-in isn't switched on yet. You can keep playing as a guest."),
                "the button says plainly that the server cannot take Play Games yet");
        }

        [Test]
        public void NothingHappensWhilePlayGamesHasNotSignedThePlayerIn()
        {
            _games.SignedIn = false;
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(_server.Requests, Is.Empty, "no Play Games, no requests: the launch is as it was");
            Assert.That(session.PlayGamesCodes, Is.Null, "and the session never asks Play Games for codes");
        }

        [Test]
        public void AfterDeletingTheAccountALaunchDoesNotSignBackInThroughPlayGames()
        {
            _server.PlayGamesOwner = "pg-owner";
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Done(session.DeleteAccount());
            int before = _server.Exchanges("play_games").Count();

            var (fresh, next) = Launch();
            Done(next.OnLaunch());
            Assert.That(_server.Exchanges("play_games").Count(), Is.EqualTo(before), "signing straight back in would cancel the deletion");
            Assert.That(fresh.IsSignedIn, Is.False);
        }

        [Test]
        public void TheButtonSaysWhyPlayGamesSignInDidNotHappen()
        {
            Guest();
            _games.SignedIn = false;
            _games.SignInAnswer = PlayGamesStatus.Cancelled;
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_told.Last(), Is.EqualTo("Play Games sign-in cancelled."), "closing Play Games' screen is a cancel, said as one");

            _games.SignInAnswer = PlayGamesStatus.Ok;
            Done(account.SignInFromButton());
            Assert.That(account.Linked, Is.True, "signing in from the button links the guest");
            Assert.That(_told.Last(), Does.StartWith("Signed in with Play Games"));

            Assert.That(Friendly.PlayGames(new ApiException(400, ErrorCodes.BadIdentityToken, "x")), Is.EqualTo("Play Games couldn't confirm your account. Try again."));
            Assert.That(Friendly.PlayGames(new ApiException(401, ErrorCodes.BadIdentity, "x")), Is.EqualTo("Play Games couldn't confirm your account. Try again."),
                "the server's existing code for a refused token reads the same");
            Assert.That(Friendly.Error(ErrorCodes.IdentityTaken), Is.EqualTo("This Play Games account already has a Carrom profile."));
        }
    }
}
