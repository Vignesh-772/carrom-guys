// The server's accounts as docs/api.md ("Accounts") has them, in memory, for
// the account tests: identities that belong to one account at most, sign-ins
// (device, Play Games, Apple with its nonce), links, link codes with their
// check and redeem, deletion with its grace and restore. Plus Play Games and
// Apple as the phone sees them. Every answer is immediate.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public sealed class FakeAccountServer
    {
        public sealed class Account
        {
            public string Id, PublicId, Name;
            public bool Guest;
            public int Level = 1;
            public long Coins;
            public bool Progress;
            public DateTime? EraseAt;
        }

        public readonly Dictionary<string, Account> Accounts = new Dictionary<string, Account>();
        /// <summary>(provider, subject) → account id.</summary>
        public readonly Dictionary<(string, string), string> Identities = new Dictionary<(string, string), string>();
        public readonly List<(string Method, string Path, JObject Body, string Bearer)> Requests = new List<(string, string, JObject, string)>();
        public bool Online = true;
        public bool AppleConfigured = true;
        /// <summary>The Play Games player behind every code the phone sends.</summary>
        public string PlayGamesPlayer = "pg-player";
        /// <summary>The next codes POST /auth/link-code hands out, in order; then generated ones.</summary>
        public readonly Queue<string> NextCodes = new Queue<string>();
        /// <summary>Answers to throw once per path, before anything else.</summary>
        public readonly Dictionary<string, Exception> FailOnce = new Dictionary<string, Exception>();

        // The live link code, as the server keeps it.
        public string Code;
        public string CodeOwner;
        public string CodeStatus = LinkCodeState.None;
        public string RedeemedOn;

        readonly Dictionary<string, string> _access = new Dictionary<string, string>();
        readonly Dictionary<string, string> _refresh = new Dictionary<string, string>();
        readonly HashSet<string> _spentCodes = new HashSet<string>();
        readonly HashSet<string> _spentNonces = new HashSet<string>();
        int _next;

        public IEnumerable<JObject> Bodies(string path) => Requests.Where(r => r.Path == path).Select(r => r.Body);
        public IEnumerable<JObject> Exchanges(string provider) => Bodies("/auth/exchange").Where(b => (string)b["provider"] == provider);
        public int Count(string path, string method = null) => Requests.Count(r => r.Path == path && (method == null || r.Method == method));
        public string Holder(string provider, string subject) => Identities.TryGetValue((provider, subject), out var id) ? id : null;

        /// <summary>An account made directly, as another phone made it.</summary>
        public Account Make(string name, bool guest = true, bool progress = false, int level = 1, long coins = 0)
        {
            string id = "acct-" + ++_next;
            var a = new Account { Id = id, PublicId = "P" + _next.ToString("00000"), Name = name, Guest = guest, Progress = progress, Level = level, Coins = coins };
            Accounts[id] = a;
            return a;
        }

        public void Give(Account a, string provider, string subject) => Identities[(provider, subject)] = a.Id;

        /// <summary>A session for the account, as a sign-in on another phone would have.</summary>
        public JObject SessionFor(string id)
        {
            string access = "a" + ++_next, refresh = "r" + ++_next;
            _access[access] = id;
            _refresh[refresh] = id;
            return new JObject { ["access_token"] = access, ["refresh_token"] = refresh, ["expires_in"] = 900, ["user"] = UserJson(id) };
        }

        public JObject UserJson(string id)
        {
            var a = Accounts[id];
            return new JObject { ["id"] = a.Id, ["public_id"] = a.PublicId, ["name"] = a.Name, ["age_bracket"] = "adult", ["guest"] = a.Guest };
        }

        JObject AccountJson(Account a) => new JObject
        {
            ["public_id"] = a.PublicId,
            ["name"] = a.Name,
            ["avatar"] = null,
            ["level"] = a.Level,
            ["coins"] = a.Coins,
            ["has_progress"] = a.Progress,
            ["identities"] = new JArray(Identities.Where(i => i.Value == a.Id).Select(i => i.Key.Item1).Distinct().OrderBy(p => p, StringComparer.Ordinal)),
        };

#pragma warning disable CS1998 // Answers are immediate on purpose.
        public async Awaitable<JToken> Send(string method, string path, JObject body, string bearer)
        {
            Requests.Add((method, path, body == null ? null : (JObject)body.DeepClone(), bearer));
            if (!Online) throw new ApiException(0, ErrorCodes.Network, "no connection");
            if (FailOnce.TryGetValue(path, out var fail))
            {
                FailOnce.Remove(path);
                throw fail;
            }
            switch (path)
            {
                case "/auth/exchange": return Exchange(body);
                case "/auth/refresh":
                    string old = (string)body["refresh_token"];
                    if (!_refresh.TryGetValue(old, out var who)) throw new ApiException(401, ErrorCodes.InvalidRefreshToken, "no");
                    _refresh.Remove(old);
                    return SessionFor(who);
                case "/auth/link": return Link(body, Caller(bearer));
                case "/me" when method == "GET":
                {
                    var a = Accounts[Caller(bearer)];
                    var me = AccountJson(a);
                    return new JObject { ["user"] = UserJson(a.Id), ["wallet"] = new JObject { ["coins"] = a.Coins, ["room_cards"] = 1 }, ["identities"] = me["identities"], ["has_progress"] = a.Progress };
                }
                case "/me" when method == "DELETE":
                {
                    var a = Accounts[Caller(bearer)];
                    a.EraseAt = DateTime.UtcNow.AddHours(24);
                    foreach (var r in _refresh.Where(r => r.Value == a.Id).Select(r => r.Key).ToList()) _refresh.Remove(r);
                    foreach (var t in _access.Where(t => t.Value == a.Id).Select(t => t.Key).ToList()) _access.Remove(t);
                    if (CodeOwner == a.Id && CodeStatus == LinkCodeState.Live) CodeStatus = LinkCodeState.Cancelled;
                    return null;
                }
                case "/auth/link-code" when method == "POST":
                {
                    string id = Caller(bearer);
                    Code = NextCodes.Count > 0 ? NextCodes.Dequeue() : "7KQ2M" + LinkCode.Alphabet[_next++ % LinkCode.Alphabet.Length];
                    CodeOwner = id;
                    CodeStatus = LinkCodeState.Live;
                    return new JObject { ["code"] = Code, ["expires_at"] = DateTime.UtcNow.AddMinutes(10).ToString("o"), ["expires_in"] = 600 };
                }
                case "/auth/link-code" when method == "GET":
                    Caller(bearer);
                    return new JObject { ["status"] = CodeStatus, ["platform"] = RedeemedOn };
                case "/auth/link-code" when method == "DELETE":
                    Caller(bearer);
                    if (CodeStatus == LinkCodeState.Live) CodeStatus = LinkCodeState.Cancelled;
                    return null;
                case "/auth/link-code/check": return Check(body, bearer);
                case "/auth/link-code/redeem": return Redeem(body, bearer);
            }
            throw new ApiException(404, "not_found", path);
        }
#pragma warning restore CS1998

        JToken Exchange(JObject b)
        {
            string provider = (string)b["provider"], token = (string)b["token"];
            bool aged = b["age_bracket"] != null;
            string subject;
            switch (provider)
            {
                case "device":
                    subject = token;
                    break;
                case "play_games":
                    Spend(token, ErrorCodes.BadIdentity);
                    subject = PlayGamesPlayer;
                    break;
                case "apple":
                    if (!AppleConfigured) throw new ApiException(400, ErrorCodes.UnknownProvider, "no verifier for `apple`");
                    subject = Apple(b, ErrorCodes.BadIdentity);
                    break;
                default:
                    throw new ApiException(400, ErrorCodes.UnknownProvider, "no verifier for `" + provider + "`");
            }
            string id = Holder(provider, subject);
            if (id == null)
            {
                if (!aged) throw new ApiException(400, ErrorCodes.AgeBracketRequired, "how old?");
                var a = Make(provider == "device" ? "Guest " + _next : "Player " + _next, guest: provider == "device");
                Give(a, provider, subject);
                id = a.Id;
            }
            var account = Accounts[id];
            if (account.EraseAt != null)
            {
                // Absent means false for device and true for the rest (builds from before the field).
                bool restore = b["restore"]?.Type == JTokenType.Boolean ? (bool)b["restore"] : provider != "device";
                if (!restore)
                    throw new ApiException(410, ErrorCodes.AccountDeleted, "being deleted", new JObject
                    {
                        ["error"] = ErrorCodes.AccountDeleted,
                        ["erase_at"] = account.EraseAt.Value.ToString("o"),
                        ["public_id"] = account.PublicId,
                        ["name"] = account.Name,
                    });
                account.EraseAt = null;
            }
            SpendNonce(b);
            return SessionFor(id);
        }

        JToken Link(JObject b, string me)
        {
            string provider = (string)b["provider"];
            string subject;
            if (provider == "play_games")
            {
                Spend((string)b["token"], ErrorCodes.BadIdentityToken);
                subject = PlayGamesPlayer;
            }
            else if (provider == "apple")
            {
                if (!AppleConfigured) throw new ApiException(501, ErrorCodes.ProviderNotConfigured, "not set up");
                subject = Apple(b, ErrorCodes.BadIdentityToken);
            }
            else throw new ApiException(501, ErrorCodes.ProviderNotConfigured, "not set up");
            string holder = Holder(provider, subject);
            if (holder != null && holder != me) throw new ApiException(409, ErrorCodes.IdentityTaken, "taken");
            Identities[(provider, subject)] = me;
            SpendNonce(b);
            return new JObject { ["user"] = UserJson(me) };
        }

        JToken Check(JObject b, string bearer)
        {
            var (owner, current) = Found(b, bearer);
            return new JObject
            {
                ["account"] = AccountJson(owner),
                ["expires_at"] = DateTime.UtcNow.AddMinutes(9).ToString("o"),
                ["current"] = current == null ? null : AccountJson(current),
                ["same_account"] = current?.Id == owner.Id,
                ["leave_behind_required"] = current != null && current.Id != owner.Id && current.Progress,
            };
        }

        JToken Redeem(JObject b, string bearer)
        {
            var (owner, current) = Found(b, bearer);
            if (current?.Id == owner.Id) throw new ApiException(409, ErrorCodes.SameAccount, "same");
            if (current != null && current.Progress && (string)b["leave_behind"] != current.PublicId)
                throw new ApiException(409, ErrorCodes.LeaveBehindRequired, "name it",
                    new JObject { ["error"] = ErrorCodes.LeaveBehindRequired, ["current"] = AccountJson(current) });
            var attached = new JArray();
            var missing = new JArray();
            string device = (string)b["device"];
            if (Holder("device", device) == null) Identities[("device", device)] = owner.Id;
            if (Holder("device", device) == owner.Id) attached.Add("device");
            if (b["identity"] is JObject identity)
            {
                string provider = (string)identity["provider"];
                string subject = null;
                try
                {
                    if (provider == "play_games")
                    {
                        Spend((string)identity["token"], ErrorCodes.BadIdentityToken);
                        subject = PlayGamesPlayer;
                    }
                    else if (provider == "apple") subject = Apple(identity, ErrorCodes.BadIdentityToken);
                }
                catch (ApiException e)
                {
                    missing.Add(new JObject { ["provider"] = provider, ["reason"] = e.Code });
                }
                if (subject != null)
                {
                    string holder = Holder(provider, subject);
                    if (holder == null || holder == owner.Id || !Accounts[holder].Progress)
                    {
                        Identities[(provider, subject)] = owner.Id;
                        attached.Add(provider);
                        if (provider == "apple") SpendNonce(identity);
                    }
                    else missing.Add(new JObject { ["provider"] = provider, ["reason"] = ErrorCodes.IdentityTaken });
                }
            }
            CodeStatus = LinkCodeState.Used;
            var session = SessionFor(owner.Id);
            session["attached"] = attached;
            session["not_attached"] = missing;
            return session;
        }

        /// <summary>The live code's account, and the caller's when it sent a Bearer.</summary>
        (Account owner, Account current) Found(JObject b, string bearer)
        {
            string code = LinkCode.Clean(((string)b["code"] ?? "").Replace(" ", "").Replace("-", ""));
            if (!LinkCode.IsComplete(code) || code.Length != ((string)b["code"] ?? "").Replace(" ", "").Replace("-", "").Length)
                throw new ApiException(400, ErrorCodes.BadLinkCodeFormat, "not a code");
            if (code != Code || CodeStatus != LinkCodeState.Live) throw new ApiException(404, ErrorCodes.BadLinkCode, "no such code");
            var current = bearer == null ? null : Accounts[Caller(bearer)];
            return (Accounts[CodeOwner], current);
        }

        /// <param name="refused">bad_identity on exchange, bad_identity_token elsewhere.</param>
        void Spend(string code, string refused)
        {
            if (string.IsNullOrEmpty(code) || !_spentCodes.Add(code)) throw new ApiException(401, refused, "google refused the server auth code");
        }

        /// <summary>Apple's checks: the token is "apple|sub|hash", and its hash must be the hex SHA-256 of the body's raw nonce, unspent.</summary>
        string Apple(JObject b, string refused)
        {
            var parts = ((string)b["token"] ?? "").Split('|');
            string nonce = (string)b["nonce"];
            if (parts.Length != 3 || parts[0] != "apple" || nonce == null || Hex(nonce) != parts[2] || _spentNonces.Contains(nonce))
                throw new ApiException(401, refused, "the token failed a check");
            return parts[1];
        }

        void SpendNonce(JObject b)
        {
            if ((string)b["provider"] == "apple" && b["nonce"] != null) _spentNonces.Add((string)b["nonce"]);
        }

        public static string Hex(string raw)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(raw)).Select(x => x.ToString("x2")));
        }

        string Caller(string bearer) =>
            bearer != null && _access.TryGetValue(bearer, out var id) && Accounts[id].EraseAt == null ? id : throw new ApiException(401, ErrorCodes.InvalidToken, "who?");
    }

    /// <summary>Play Games on a phone, signed in, handing out a new code every time; it remembers which asked for OPEN_ID.</summary>
    public sealed class FakeCodes : IPlayGames
    {
        public bool SignedIn = true;
        public bool Ready = true;
        /// <summary>A code asked for with OPEN_ID fails with this, when set.</summary>
        public PlayGamesResult? OpenIdFailure;
        /// <summary>For every code asked for, in order: whether it asked for OPEN_ID.</summary>
        public readonly List<bool> OpenId = new List<bool>();
        int _codes;

        public bool Available => Ready;
        public bool PlayServicesNeedUpdate => false;

#pragma warning disable CS1998
        public async Awaitable<PlayGamesResult> IsAuthenticated() => new PlayGamesResult(SignedIn ? PlayGamesStatus.Ok : PlayGamesStatus.NotSignedIn);

        public async Awaitable<PlayGamesResult> SignIn()
        {
            SignedIn = true;
            return new PlayGamesResult(PlayGamesStatus.Ok);
        }

        public async Awaitable<PlayGamesResult> ServerAuthCode(bool forceRefresh, bool openId)
        {
            OpenId.Add(openId);
            if (!SignedIn) return new PlayGamesResult(PlayGamesStatus.NotSignedIn, null, "ApiException: 4: ", 4);
            if (openId && OpenIdFailure.HasValue) return OpenIdFailure.Value;
            return new PlayGamesResult(PlayGamesStatus.Ok, "code-" + ++_codes);
        }

        public async Awaitable<PlayGamesResult> UpdatePlayServices() => new PlayGamesResult(PlayGamesStatus.Ok);
#pragma warning restore CS1998
    }

    /// <summary>Apple's sheet: answers with a token for <see cref="Subject"/> that carries the hash it was given, or as told.</summary>
    public sealed class FakeApple : IAppleSignIn
    {
        public bool Available { get; set; } = true;
        public string Subject = "apple-sub-1";
        /// <summary>When set, the sheet answers this instead of a credential.</summary>
        public AppleSignInResult? Answer;
        /// <summary>Every hashed nonce Apple was given, in order.</summary>
        public readonly List<string> Hashes = new List<string>();

#pragma warning disable CS1998
        public async Awaitable<AppleSignInResult> SignIn(string hashedNonce)
        {
            Hashes.Add(hashedNonce);
            if (Answer.HasValue) return Answer.Value;
            return new AppleSignInResult(AppleSignInStatus.Ok, new AppleCredential($"apple|{Subject}|{hashedNonce}", null, "auth-code-" + Hashes.Count, 0));
        }
#pragma warning restore CS1998
    }
}
