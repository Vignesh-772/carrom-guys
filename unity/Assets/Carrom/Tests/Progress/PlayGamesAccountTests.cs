// Google Play Games and the account, against an in-memory server. What they
// protect: a reinstall gets its account back, even past a moment when Play
// Games could not be reached; a new player still answers the age gate; a guest
// is linked, never swapped; a profile that already exists is offered, never
// taken; a declined switch stays declined; a server code is never sent twice;
// a refused code is retried once, with a fresh one; a cancel is a gentle note,
// never an error; the button runs one sign-in at a time and a call that never
// answers frees it; every failure is logged with its code; the server's own
// words never reach the player; and a server that knows nothing of Play Games
// leaves a guest that plays exactly as before.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Carrom.Progress.Tests
{
    public class PlayGamesAccountTests
    {
        const string Prefix = "test.play_games.";
        /// <summary>What the server says when it cannot finish with Google: words no player should read.</summary>
        const string GoogleRawWords = "play games could not be reached: token endpoint answered 401 Unauthorized";

        /// <summary>/auth/exchange, /auth/refresh, /auth/link and DELETE /me, as docs/api.md has them, in memory.</summary>
        sealed class FakeAuthServer
        {
            public enum Kind { Current, Old, NotConfigured }

            public Kind Server = Kind.Current;
            /// <summary>The account this Play Games player belongs to, if any.</summary>
            public string PlayGamesOwner;
            /// <summary>Google refuses this many more codes, fresh or not (invalid_grant).</summary>
            public int RefuseCodes;
            /// <summary>The server cannot reach Google at all: 503 provider_unavailable.</summary>
            public bool GoogleUnreachable;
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
                if (GoogleUnreachable) throw new ApiException(503, ErrorCodes.ProviderUnavailable, GoogleRawWords);
                Spend(token, ErrorCodes.BadIdentity);
                if (PlayGamesOwner != null) return SessionFor(PlayGamesOwner);
                if (!aged) throw new ApiException(400, ErrorCodes.AgeBracketRequired, "how old?");
                PlayGamesOwner = "pg-" + ++_next;
                return SessionFor(PlayGamesOwner);
            }

            JToken Link(JObject b, string bearer)
            {
                string me = Caller(bearer);
                if (Server != Kind.Current) throw new ApiException(501, ErrorCodes.ProviderNotConfigured, "not set up");
                if (GoogleUnreachable) throw new ApiException(503, ErrorCodes.ProviderUnavailable, GoogleRawWords);
                Spend((string)b["token"], ErrorCodes.BadIdentityToken);
                if (PlayGamesOwner != null && PlayGamesOwner != me) throw new ApiException(409, ErrorCodes.IdentityTaken, "taken");
                PlayGamesOwner = me;
                return new JObject { ["user"] = UserJson(me) };
            }

            /// <param name="refused">The endpoint's code for a code Google refused: bad_identity on exchange, bad_identity_token on link.</param>
            void Spend(string code, string refused)
            {
                // Google honours a server auth code once.
                if (string.IsNullOrEmpty(code) || !_spent.Add(code))
                    throw new ApiException(401, refused, "google refused the server auth code: {\"error\": \"invalid_grant\"}");
                if (RefuseCodes > 0)
                {
                    RefuseCodes--;
                    throw new ApiException(401, refused, "google refused the server auth code: {\"error\": \"invalid_grant\"}");
                }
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

        /// <summary>
        /// Play Games on a phone: signed in or not, handing out a new code every time unless
        /// told otherwise. Its answers are already classified, as AndroidPlayGames hands them on.
        /// </summary>
        sealed class FakePlayGames : IPlayGames
        {
            public bool SignedIn = true;
            /// <summary>Google Play services is ready; when not, <see cref="Outdated"/> says whether an update would fix it.</summary>
            public bool Ready = true;
            public bool Outdated;
            public PlayGamesResult SignInAnswer = new PlayGamesResult(PlayGamesStatus.Ok);
            /// <summary>When set, every code request fails with this.</summary>
            public PlayGamesResult? CodeFailure;
            /// <summary>Hands back the same code every time, as a Play Games holding on to a stale one would, until forced.</summary>
            public bool StaleCode;
            /// <summary>Hands back the stale code even when forced.</summary>
            public bool StaleEvenWhenForced;
            /// <summary>When set, SignIn waits for the test to answer it (or never answers).</summary>
            public AwaitableCompletionSource<PlayGamesResult> PendingSignIn;
            /// <summary>When set, IsAuthenticated waits for the test to answer it.</summary>
            public AwaitableCompletionSource<PlayGamesResult> PendingCheck;
            /// <summary>When set, the next code request waits for the test to answer it.</summary>
            public AwaitableCompletionSource<PlayGamesResult> PendingCode;
            /// <summary>When set, a code asked for with OPEN_ID answers this instead.</summary>
            public PlayGamesResult? OpenIdFailure;
            /// <summary>For every code asked for, in order: whether it asked for OPEN_ID.</summary>
            public readonly List<bool> OpenId = new List<bool>();
            public int Checks, SignIns, Codes, Forced, Updates;

            public bool Available => Ready;
            public bool PlayServicesNeedUpdate => !Ready && Outdated;

#pragma warning disable CS1998
            public Awaitable<PlayGamesResult> IsAuthenticated()
            {
                Checks++;
                return PendingCheck != null ? PendingCheck.Awaitable : Check();
            }

            async Awaitable<PlayGamesResult> Check() => new PlayGamesResult(SignedIn ? PlayGamesStatus.Ok : PlayGamesStatus.NotSignedIn);

            public Awaitable<PlayGamesResult> SignIn()
            {
                SignIns++;
                return PendingSignIn != null ? PendingSignIn.Awaitable : Answer();
            }

            async Awaitable<PlayGamesResult> Answer()
            {
                if (SignInAnswer.Ok) SignedIn = true;
                return SignInAnswer;
            }

            public Awaitable<PlayGamesResult> ServerAuthCode(bool forceRefresh, bool openId)
            {
                if (forceRefresh) Forced++;
                OpenId.Add(openId);
                if (openId && OpenIdFailure.HasValue) return Fail(OpenIdFailure.Value);
                if (PendingCode == null) return Code(forceRefresh);
                var pending = PendingCode;
                PendingCode = null;
                return pending.Awaitable;
            }

            async Awaitable<PlayGamesResult> Fail(PlayGamesResult failure) => failure;

            async Awaitable<PlayGamesResult> Code(bool forceRefresh)
            {
                if (!SignedIn) return new PlayGamesResult(PlayGamesStatus.NotSignedIn, null, "ApiException: 4: ", 4);
                if (CodeFailure.HasValue) return CodeFailure.Value;
                bool stale = StaleCode && (!forceRefresh || StaleEvenWhenForced);
                return new PlayGamesResult(PlayGamesStatus.Ok, stale ? "code-stale" : "code-" + ++Codes);
            }

            public async Awaitable<PlayGamesResult> UpdatePlayServices()
            {
                Updates++;
                return new PlayGamesResult(PlayGamesStatus.Ok);
            }
#pragma warning restore CS1998
        }

        /// <summary>The time limits' clock: they run out only when the test says so.</summary>
        sealed class ManualClock
        {
            /// <summary>Every limit asked for, in seconds, in order.</summary>
            public readonly List<float> Asked = new List<float>();
            readonly List<AwaitableCompletionSource> _running = new List<AwaitableCompletionSource>();

            public Awaitable Delay(float seconds, CancellationToken token)
            {
                Asked.Add(seconds);
                var wait = new AwaitableCompletionSource();
                _running.Add(wait);
                token.Register(() => wait.TrySetCanceled());
                return wait.Awaitable;
            }

            /// <summary>Every limit still running runs out now.</summary>
            public void RunOut()
            {
                var due = _running.ToList();
                _running.Clear();
                foreach (var wait in due) wait.TrySetResult();
            }
        }

        FakeAuthServer _server;
        FakePlayGames _games;
        ManualClock _clock;
        readonly List<Session> _sessions = new List<Session>();
        readonly List<PlayGamesAccount> _accounts = new List<PlayGamesAccount>();
        readonly List<string> _told = new List<string>();
        readonly List<SignInOutcome> _heard = new List<SignInOutcome>();
        int _asked;
        bool _switch;
        string _name;

        [SetUp]
        public void SetUp()
        {
            _server = new FakeAuthServer();
            _games = new FakePlayGames();
            _clock = new ManualClock();
            _told.Clear();
            _heard.Clear();
            _asked = 0;
            _switch = true;
            SignInLog.Reported += Heard;
            // Settings are the editor's own: keep the developer's name, and start from the default.
            _name = Carrom.Game.Services.Settings.PlayerName;
            Carrom.Game.Services.Settings.PlayerName = "You";
        }

        [TearDown]
        public void TearDown()
        {
            SignInLog.Reported -= Heard;
            foreach (var a in _accounts) a.Forget();
            foreach (var s in _sessions) s.ForgetEverything();
            _accounts.Clear();
            _sessions.Clear();
            Carrom.Game.Services.Settings.PlayerName = _name;
        }

        void Heard(SignInOutcome outcome) => _heard.Add(outcome);

        /// <summary>A fresh process on the same phone: a new session and account over the same saved keys.</summary>
        (Session session, PlayGamesAccount account) Launch()
        {
            var session = new Session(_server.Send, Prefix);
            var account = new PlayGamesAccount(session, _games, Prefix, _clock.Delay)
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

        static Regex Logged(string pattern) => new Regex("^" + Regex.Escape(SignInLog.Prefix) + " " + pattern);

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
            Assert.That(_heard.Any(o => o.IsFailure), Is.False, "nobody signed in to Play Games is a state, not a failure to report");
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
            _games.SignInAnswer = new PlayGamesResult(PlayGamesStatus.Misconfigured, null, "ApiException: 10: ", 10);
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_told.Last(), Is.EqualTo(PlayGamesAccount.Says(PlayGamesStatus.Misconfigured)),
                "a build the console does not know says so, rather than calling it a cancel");

            _games.SignInAnswer = new PlayGamesResult(PlayGamesStatus.Ok);
            Done(account.SignInFromButton());
            Assert.That(account.Linked, Is.True, "signing in from the button links the guest");
            Assert.That(_told.Last(), Does.StartWith("Signed in with Play Games"));

            Assert.That(Friendly.PlayGames(new ApiException(401, ErrorCodes.BadIdentityToken, "x")), Is.EqualTo("Play Games couldn't confirm your account. Try again."));
            Assert.That(Friendly.PlayGames(new ApiException(401, ErrorCodes.BadIdentity, "x")), Is.EqualTo("Play Games couldn't confirm your account. Try again."),
                "the server's existing code for a refused token reads the same");
            Assert.That(Friendly.Error(ErrorCodes.IdentityTaken), Is.EqualTo("This Play Games account already has a Carrom profile."));
        }

        [Test]
        public void ACancelledSignInIsOneGentleNoteAndNeverAnError()
        {
            Guest();
            _games.SignedIn = false;
            _games.SignInAnswer = new PlayGamesResult(PlayGamesStatus.Cancelled, null, null, -1, awayMs: 4200);
            var (_, account) = Launch();
            LogAssert.Expect(LogType.Warning, Logged("flow=button step=sign_in outcome=cancelled code=-1 ui=yes "));
            Done(account.SignInFromButton());
            string note = PlayGamesAccount.Says(PlayGamesStatus.Cancelled);
            Assert.That(_told, Is.EqualTo(new[] { note }), "a player who backed out hears one gentle note, and nothing after it");
            Assert.That(note, Does.Not.Contain("Couldn't").And.Not.Contain("cancelled"),
                "it reads as a choice the player made, not an error (and stays true if Google's screen failed by itself)");
            Assert.That(_games.SignIns, Is.EqualTo(1), "a cancel is never retried by itself: the player chose");
            Assert.That(_server.PlayGamesCodes, Is.Empty, "and nothing goes to the server");

            Done(account.SignInFromButton());
            Assert.That(_told, Is.EqualTo(new[] { note, note }), "pressing again shows Google's screen again; backing out again says the same, once");
            Assert.That(_games.SignIns, Is.EqualTo(2));
        }

        [Test]
        public void EveryFailedPlayGamesStepIsLoggedWithItsCodeAndReported()
        {
            Guest();
            _games.CodeFailure = new PlayGamesResult(PlayGamesStatus.Misconfigured, null, "ApiException: 10: ", 10);
            var (_, account) = Launch();
            LogAssert.Expect(LogType.Warning, Logged("flow=launch step=code outcome=misconfigured code=10 ui=no ms=\\d+ detail=ApiException: 10: "));
            Done(account.OnLaunch());
            Assert.That(_told, Is.Empty, "a launch stays quiet: the log and the report carry it");

            var code = _heard.Single(o => o.Step == PlayGamesStep.Code);
            Assert.That((code.Flow, code.Status, code.Code, code.Classification, code.IsFailure),
                Is.EqualTo((SignInLog.Launch, PlayGamesStatus.Misconfigured, 10, "misconfigured", true)),
                "telemetry hears the flow, the step, Google's code and the classification");
            Assert.That(code.ElapsedMs, Is.GreaterThanOrEqualTo(0), "and how long it took");
            Assert.That(_heard.Single(o => o.Step == PlayGamesStep.Check).Status, Is.EqualTo(PlayGamesStatus.Ok), "successes are reported too");

            _games.CodeFailure = null;
            _server.GoogleUnreachable = true;
            LogAssert.Expect(LogType.Warning, Logged("flow=button step=link outcome=provider_unavailable code=503 "));
            Done(account.SignInFromButton());
            var link = _heard.Last(o => o.Step == PlayGamesStep.Link);
            Assert.That((link.Flow, link.ServerCode, link.Code), Is.EqualTo((SignInLog.Button, ErrorCodes.ProviderUnavailable, 503)),
                "a server step reports the server's code and the HTTP status");
        }

        [Test]
        public void AServerThatCannotReachGoogleSaysTryLaterNotItsRawMessage()
        {
            Guest();
            _server.GoogleUnreachable = true;
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_told.Last(), Is.EqualTo("Play Games isn't answering right now. Try again in a minute."));
            Assert.That(_told.Any(t => t.Contains("token endpoint") || t.Contains("401")), Is.False, "the server's own words never reach the player");
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1), "an unavailable Google is not retried at once: the code was not the problem");

            Assert.That(Friendly.PlayGames(new ApiException(500, "some_new_code", "raw words from the server")), Is.EqualTo(Friendly.PlayGamesGeneric),
                "a code this app has never heard of reads as a plain failure, not as the server's text");
        }

        [Test]
        public void ARefusedCodeIsRetriedOnceWithAFreshCodeNeverTheSameAndNeverAThirdTime()
        {
            Guest();
            _server.RefuseCodes = 2;
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(2), "a refused code gets exactly one more try");
            Assert.That(_told.Last(), Is.EqualTo("Play Games couldn't confirm your account. Try again."));
            Assert.That(account.Linked, Is.False);

            _server.RefuseCodes = 1;
            Done(account.SignInFromButton());
            Assert.That(account.Linked, Is.True, "the fresh code after a refusal goes through");
            var codes = _server.PlayGamesCodes;
            Assert.That(codes.Count, Is.EqualTo(4));
            Assert.That(codes.Distinct().Count(), Is.EqualTo(codes.Count), "every try carried a code of its own: a spent code is never sent again");
        }

        [Test]
        public void ACodePlayGamesHandsBackTwiceIsNeverSentTwice()
        {
            Guest();
            _server.PlayGamesOwner = "pg-owner";
            _games.StaleCode = true;
            var (session, account) = Launch();
            LogAssert.Expect(LogType.Warning, Logged("flow=launch step=code outcome=failed .*already sent; asking again, forced"));
            Done(account.OnLaunch());
            Assert.That(_asked, Is.EqualTo(1), "the link found the profile and offered the switch");
            Assert.That(_games.Forced, Is.EqualTo(1), "Play Games handed back the link's code, so it was asked once more, forced");
            Assert.That(_server.PlayGamesCodes, Is.EqualTo(new[] { "code-stale", "code-1" }), "the switch sent the forced new code, never the spent one");
            Assert.That(session.User?.Id, Is.EqualTo("pg-owner"), "so the switch went through");
        }

        [Test]
        public void ACodePlayGamesHandsBackEvenWhenForcedIsNotSentAndThePlayerIsTold()
        {
            string guest = Guest();
            _server.PlayGamesOwner = "pg-owner";
            _games.StaleCode = _games.StaleEvenWhenForced = true;
            var (session, account) = Launch();
            LogAssert.Expect(LogType.Warning, Logged("flow=launch step=code outcome=failed .*already sent; asking again, forced"));
            LogAssert.Expect(LogType.Warning, Logged("flow=launch step=code outcome=failed .*already sent, even when forced"));
            Done(account.OnLaunch());
            Assert.That(_games.Forced, Is.EqualTo(1), "forced once, never more");
            Assert.That(_server.PlayGamesCodes, Is.EqualTo(new[] { "code-stale" }), "the spent code was not sent a second time");
            Assert.That(session.User?.Id, Is.EqualTo(guest), "so the switch did not happen");
            Assert.That(_told.Last(), Is.EqualTo(PlayGamesAccount.Says(PlayGamesStatus.Failed)), "and the player, who asked for it, is told");
        }

        [Test]
        public void TappingTheButtonTwiceRunsOneSignIn()
        {
            Guest();
            _games.SignedIn = false;
            _games.PendingSignIn = new AwaitableCompletionSource<PlayGamesResult>();
            var (_, account) = Launch();
            var first = account.SignInFromButton();
            Assert.That(account.Busy, Is.True, "Google's screen is up: the button is busy");

            Done(account.SignInFromButton());
            Assert.That(_games.SignIns, Is.EqualTo(1), "the second press started nothing");
            Assert.That(_told, Is.EqualTo(new[] { "Signing in with Play Games…" }), "it only says the first is on its way");

            _games.SignedIn = true;
            _games.PendingSignIn.SetResult(new PlayGamesResult(PlayGamesStatus.Ok));
            Done(first);
            Assert.That(account.Linked, Is.True);
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1), "one sign-in, one link");
            Assert.That(account.Busy, Is.False);
        }

        [Test]
        public void ASecondSignInWhileALinkIsRunningSaysSoAndStartsNothing()
        {
            Guest();
            var code = new AwaitableCompletionSource<PlayGamesResult>();
            _games.PendingCode = code;
            var (_, account) = Launch();
            var launch = account.OnLaunch();
            Assert.That(launch.GetAwaiter().IsCompleted, Is.False, "the launch's link waits for Play Games' code");

            Done(account.SignInFromButton());
            Assert.That(_told, Is.EqualTo(new[] { "Signing in with Play Games…" }), "the press says the link is on its way, rather than doing nothing");
            Assert.That(_server.Count("/auth/link"), Is.Zero, "and starts no second link");

            code.SetResult(new PlayGamesResult(PlayGamesStatus.Ok, "code-late"));
            Done(launch);
            Assert.That(_server.Count("/auth/link"), Is.EqualTo(1));
            Assert.That(account.Linked, Is.True);
        }

        [Test]
        public void ABridgeCallThatNeverAnswersTimesOutAndFreesTheButton()
        {
            Guest();
            _games.SignedIn = false;
            _games.PendingSignIn = new AwaitableCompletionSource<PlayGamesResult>();
            var (_, account) = Launch();
            var stuck = account.SignInFromButton();
            Assert.That(_clock.Asked, Has.Member(PlayGamesAccount.SignInSeconds), "the sign-in runs against a time limit");

            LogAssert.Expect(LogType.Warning, Logged("flow=button step=sign_in outcome=timeout "));
            _clock.RunOut();
            Done(stuck);
            Assert.That(_told.Last(), Is.EqualTo(PlayGamesAccount.Says(PlayGamesStatus.Timeout)));
            Assert.That(account.Busy, Is.False, "the button is free again");

            _games.PendingSignIn = null;
            Done(account.SignInFromButton());
            Assert.That(_games.SignIns, Is.EqualTo(2), "and a press starts a new sign-in");
            Assert.That(account.Linked, Is.True);
        }

        [Test]
        public void APlayGamesThatSignsInOnlyAfterTheLaunchsTimeLimitStillBringsTheAccountBack()
        {
            _server.PlayGamesOwner = "pg-owner";
            _games.PendingCheck = new AwaitableCompletionSource<PlayGamesResult>();
            var (session, account) = Launch();
            var launch = account.OnLaunch();
            Assert.That(_clock.Asked, Has.Member(PlayGamesAccount.CallSeconds), "the launch's check runs against a time limit");
            LogAssert.Expect(LogType.Warning, Logged("flow=launch step=check outcome=timeout "));
            _clock.RunOut();
            Done(launch);
            Assert.That(session.PlayGamesCodes, Is.Null, "the launch stopped waiting");

            // A slow first launch: Play Games signs the player in after the limit.
            _games.PendingCheck.SetResult(new PlayGamesResult(PlayGamesStatus.Ok));
            Assert.That(session.PlayGamesCodes, Is.Not.Null, "the late answer is still taken up");
            Assert.That(_heard.Last().Step == PlayGamesStep.Check && _heard.Last().Status == PlayGamesStatus.Ok, Is.True, "and reported, so the log shows it came late");

            var user = Done(session.EnsureSignedIn());
            Assert.That(user.Id, Is.EqualTo("pg-owner"), "so going online brings the account back");
            Assert.That(_server.Exchanges("device"), Is.Empty, "instead of making a guest in its place");
        }

        [Test]
        public void AReinstallWhosePlayGamesFailedForAMomentIsNotMadeAGuest()
        {
            _server.PlayGamesOwner = "pg-owner";
            _games.CodeFailure = new PlayGamesResult(PlayGamesStatus.Network, null, "ApiException: 7: ", 7);
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(_server.Exchanges("device"), Is.Empty, "no guest is made in place of the account Play Games holds");
            Assert.That(session.HasDeviceIdentity, Is.False, "nor a guest identity kept, which would stop Play Games bringing the account back");

            var e = Assert.Throws<ApiException>(() => Done(session.EnsureSignedIn("adult")));
            Assert.That(e.Code, Is.EqualTo(ErrorCodes.PlayGamesUnreachable), "going online asks the player (Try again / Play as guest) instead");
            Assert.That(_server.Exchanges("device"), Is.Empty, "even with an age to hand");

            _games.CodeFailure = null;
            var (later, next) = Launch();
            Done(next.OnLaunch());
            Assert.That(later.User?.Id, Is.EqualTo("pg-owner"), "once Play Games answers, the account comes back");
            Assert.That(_asked, Is.Zero, "with no guest to switch away from");
        }

        [Test]
        public void AServerThatCannotReachGoogleDoesNotMakeAReinstallAGuestEither()
        {
            _server.PlayGamesOwner = "pg-owner";
            _server.GoogleUnreachable = true;
            var (session, account) = Launch();
            Done(account.OnLaunch());
            var e = Assert.Throws<ApiException>(() => Done(session.EnsureSignedIn("adult")));
            Assert.That(e.Code, Is.EqualTo(ErrorCodes.PlayGamesUnreachable));
            Assert.That(_server.Exchanges("device"), Is.Empty, "provider_unavailable is the server's moment, not this phone's lack of an account");
            Assert.That(session.HasDeviceIdentity, Is.False);
        }

        [Test]
        public void PlayingAsAGuestAfterPlayGamesCouldNotBeReachedMakesOne()
        {
            _games.CodeFailure = new PlayGamesResult(PlayGamesStatus.Timeout, null, "no answer in 20 s");
            var (session, account) = Launch();
            Done(account.OnLaunch());
            session.PlayAsGuest();
            var user = Done(session.EnsureSignedIn("adult"));
            Assert.That(user.Guest, Is.True, "the player chose: a guest of this phone");
            Assert.That(session.HasDeviceIdentity, Is.True, "a guest the server has made is this phone's from now on");
        }

        [Test]
        public void ADeviceIdTheServerNeverTookIsNotKept()
        {
            _games.SignedIn = false;
            var (session, _) = Launch();
            var e = Assert.Throws<ApiException>(() => Done(session.EnsureSignedIn()));
            Assert.That(e.Code, Is.EqualTo(ErrorCodes.AgeBracketRequired));
            Assert.That(session.HasDeviceIdentity, Is.False, "a sign-in that stopped at the age gate made no guest, so it keeps no guest identity");

            // Later Play Games signs in by itself: the account it holds comes back, which a kept id would have stopped.
            _server.PlayGamesOwner = "pg-owner";
            _games.SignedIn = true;
            var (later, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(later.User?.Id, Is.EqualTo("pg-owner"));
        }

        [Test]
        public void AnIdAnOlderBuildKeptAtTheAgeGateNoLongerBlocksPlayGames()
        {
            // Older builds saved the device id before the server took it, so a phone that stopped at the age gate kept one.
            PlayerPrefs.SetString(Prefix + "net.device_id", "abcdefghijklmnopqrstuvwxyz012345");
            _server.PlayGamesOwner = "pg-owner";
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.IsSignedIn, Is.False, "a phone with an id of its own signs in when it next plays online");

            var user = Done(session.EnsureSignedIn());
            Assert.That(user.Id, Is.EqualTo("pg-owner"), "the server has no guest for that id, so Play Games brings the account back");
            Assert.That(session.HasDeviceIdentity, Is.False, "and an id that was never anyone's is no longer kept");
            Assert.That(_asked, Is.Zero, "with no guest to offer a switch from");
            Assert.That(_server.Exchanges("device").Count(), Is.EqualTo(1), "one device exchange found out; no guest was made");
        }

        [Test]
        public void ANewPhonePressingSignInWithPlayGamesSignsInToPlayGamesFirst()
        {
            _server.PlayGamesOwner = "pg-owner";
            _games.SignedIn = false;
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(session.IsSignedIn, Is.False, "Play Games had not signed in by itself");
            account.SignInToGame = async () =>
            {
                await session.EnsureSignedIn();
                return true;
            };

            Done(account.SignInFromButton());
            Assert.That(session.User?.Id, Is.EqualTo("pg-owner"), "the returning player is brought straight back");
            Assert.That(_server.Exchanges("device"), Is.Empty, "not made a guest first");
            Assert.That(_asked, Is.Zero, "so there is no guest to offer a switch from");
            Assert.That(_told.Last(), Does.StartWith("Signed in with Play Games"));
            Assert.That(Carrom.Game.Services.Settings.PlayerName, Is.EqualTo("Kavya"));
        }

        [Test]
        public void ALaunchNeverAsksForOpenIdButASwitchThePlayerChoseDoes()
        {
            Guest();
            _server.PlayGamesOwner = "pg-owner";
            var (session, account) = Launch();
            Done(account.OnLaunch());
            Assert.That(_games.OpenId, Is.EqualTo(new[] { false, true }),
                "the launch's link asks without OPEN_ID (Google's consent screen must never show by itself); the switch the player chose asks with it");
            Assert.That(session.User?.Id, Is.EqualTo("pg-owner"));
        }

        [Test]
        public void EveryCodeTheButtonAsksForCarriesOpenId()
        {
            string guest = Guest();
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_games.OpenId, Is.Not.Empty.And.All.True, "the player asked: the server may record their Google identity");
            Assert.That(_server.PlayGamesOwner, Is.EqualTo(guest));
        }

        [Test]
        public void AnOpenIdCodeThatFailsIsAskedForAgainWithoutIt()
        {
            Guest();
            _games.OpenIdFailure = new PlayGamesResult(PlayGamesStatus.Failed, null, "ApiException: 8: ", 8);
            var (_, account) = Launch();
            LogAssert.Expect(LogType.Warning, Logged("flow=button step=code outcome=failed code=8 .*with OPEN_ID.*asking again without it"));
            Done(account.SignInFromButton());
            Assert.That(_games.OpenId, Is.EqualTo(new[] { true, false }), "a Google identity is never worth a failed sign-in: once more as a launch asks");
            Assert.That(account.Linked, Is.True, "and the sign-in goes through");
        }

        [Test]
        public void ADeclinedOrCancelledOpenIdAskIsNotRepeated()
        {
            Guest();
            _games.OpenIdFailure = new PlayGamesResult(PlayGamesStatus.Cancelled, null, "ApiException: 16: ", 16, awayMs: 3000);
            var (_, account) = Launch();
            Done(account.SignInFromButton());
            Assert.That(_games.OpenId, Is.EqualTo(new[] { true }), "the player backed out: nothing is asked behind their back");
            Assert.That(account.Linked, Is.False);
            Assert.That(_told.Last(), Is.EqualTo(PlayGamesAccount.Says(PlayGamesStatus.Cancelled)));
        }

        [Test]
        public void OutdatedPlayServicesOffersTheUpdateInsteadOfHidingTheButton()
        {
            _games.Ready = false;
            _games.Outdated = true;
            var (_, account) = Launch();
            Assert.That(account.Offer, Is.True, "a phone that only needs an update is offered the button");
            Done(account.SignInFromButton());
            Assert.That(_games.Updates, Is.EqualTo(1), "which opens Google's own update prompt");
            Assert.That(_told, Is.EqualTo(new[] { "Update Google Play services to sign in with Play Games." }));
            Assert.That(_server.Requests, Is.Empty);

            _games.Outdated = false;
            Assert.That(account.Offer, Is.False, "a phone without Google Play services is offered nothing");

            // Play services new enough for isGooglePlayServicesAvailable, but a Play Store too old for Play Games.
            _games.Ready = true;
            _games.SignedIn = false;
            _games.SignInAnswer = new PlayGamesResult(PlayGamesStatus.PlayServicesOutdated);
            Done(account.SignInFromButton());
            Assert.That(_games.Updates, Is.EqualTo(2), "a sign-in Play Games refused for an old Play Store offers the update too");
        }
    }
}
