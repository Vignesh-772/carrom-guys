// Who this device is signed in as. A guest account is keyed by a random
// device id kept in PlayerPrefs; the access token (15 minutes) lives only in
// memory, the rotating refresh token in PlayerPrefs.
//
// Refresh is single-flight on purpose: refresh tokens rotate, and presenting
// an already-rotated one makes the server revoke the whole session chain
// (refresh_token_reused). Two screens refreshing at once must share one call.
//
// Google Play Games rides beside the device id. While the phone is signed in
// to Play Games, PlayGamesCodes hands out server auth codes, and every request
// asks for its own: the server spends a code on the one request that carries
// it, so a retry with the same code can only fail. A phone with neither a
// stored session nor a guest of its own signs in through Play Games first,
// which is what brings an account back after a reinstall.
//
// Main thread only, like everything that touches UnityWebRequest.
using System;
using System.Threading.Tasks;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    /// <summary>One request: method, path under the API root, body, bearer token (null for none).</summary>
    public delegate Awaitable<JToken> SendCall(string method, string path, JObject body, string bearer);

    public sealed class Session
    {
        public const string PlayGamesProvider = "play_games";

        const string DeviceKey = "net.device_id";
        const string RefreshKey = "net.refresh_token";
        const string UserKey = "net.user_id";
        const string PlayGamesUserKey = "net.play_games_user";
        const string QuietKey = "net.no_auto_sign_in";
        /// <summary>Refresh this long before the access token expires.</summary>
        static readonly TimeSpan Margin = TimeSpan.FromSeconds(60);

        public static Session Shared { get; } = new Session();

        public string AccessToken { get; private set; }
        public UserInfo User { get; private set; }
        public bool IsSignedIn => AccessToken != null;
        public bool HasStoredSession => !string.IsNullOrEmpty(PlayerPrefs.GetString(_prefix + RefreshKey, ""));

        /// <summary>True once this install has made its guest identity (the device id).</summary>
        public bool HasDeviceIdentity => PlayerPrefs.GetString(_prefix + DeviceKey, "").Length == 32;

        /// <summary>True when the signed-in account carries this phone's Play Games player (linked, or signed in with it).</summary>
        public bool PlayGamesLinked => User?.Id != null && PlayerPrefs.GetString(_prefix + PlayGamesUserKey, "") == User.Id;

        /// <summary>
        /// False after the account was deleted, until the player signs in again themselves:
        /// a launch that signed straight back in through Play Games would cancel the deletion.
        /// </summary>
        public bool MaySignInUnasked => PlayerPrefs.GetInt(_prefix + QuietKey, 0) == 0;

        /// <summary>
        /// A fresh Play Games server auth code per call, or null when there is none to be had.
        /// Set while the phone is signed in to Play Games (PlayGamesAccount does it); null otherwise.
        /// </summary>
        public Func<Awaitable<string>> PlayGamesCodes { get; set; }

        /// <summary>A session was established or refreshed.</summary>
        public event Action<UserInfo> SignedIn;
        /// <summary>The session ended: signed out, deleted, or refused by the server.</summary>
        public event Action SignedOut;
        /// <summary>A session for another account replaced the last one (switching to a Play Games profile).</summary>
        public event Action<UserInfo> AccountChanged;

        readonly SendCall _send;
        readonly string _prefix;
        DateTime _expiresAt;
        Task _refreshing;
        Task<UserInfo> _signingIn;
        /// <summary>This server cannot take Play Games codes (an older server, or no client secret): stop asking for this process.</summary>
        bool _playGamesRefused;

        /// <param name="send">The transport. The game's is Api.Send; tests hand in a fake server.</param>
        /// <param name="prefsPrefix">Goes in front of every PlayerPrefs key, so a test never touches the real session.</param>
        public Session(SendCall send = null, string prefsPrefix = "")
        {
            _send = send ?? ((method, path, body, bearer) => Api.Send(method, path, body, bearer));
            _prefix = prefsPrefix ?? "";
        }

        /// <summary>The shared session's guest identity (see <see cref="DeviceIdentity"/>).</summary>
        public static string DeviceId => Shared.DeviceIdentity;

        /// <summary>This install's guest identity: 32 random characters, made once.</summary>
        public string DeviceIdentity
        {
            get
            {
                string id = PlayerPrefs.GetString(_prefix + DeviceKey, "");
                if (id.Length == 32) return id;
                id = RandomId(32);
                PlayerPrefs.SetString(_prefix + DeviceKey, id);
                PlayerPrefs.Save();
                return id;
            }
        }

        /// <summary>True when this server has said it cannot take Play Games codes (this process).</summary>
        public bool PlayGamesRefused => _playGamesRefused;

        /// <summary>
        /// Signs in however it can: the token in memory, else the stored refresh
        /// token, else Play Games (when the phone has it and no guest of its own),
        /// else the device id. A first sign-in with no
        /// <paramref name="ageBracket"/> ("under_13", "under_18", "adult") throws
        /// ApiException code age_bracket_required: ask the age gate, then call again.
        /// The display name (else Settings.PlayerName) only names a new account.
        /// </summary>
        public async Awaitable<UserInfo> EnsureSignedIn(string ageBracket = null, string displayName = null)
        {
            if (_signingIn == null || _signingIn.IsCompleted) _signingIn = SignInCore(ageBracket, displayName);
            return await _signingIn;
        }

        public static bool NeedsAgeBracket(Exception e) => e is ApiException a && a.Code == ErrorCodes.AgeBracketRequired;

        async Task<UserInfo> SignInCore(string ageBracket, string displayName)
        {
            if (AccessToken != null && DateTime.UtcNow < _expiresAt - Margin && User != null) return User;
            if (HasStoredSession)
            {
                try
                {
                    await Refresh();
                    return User;
                }
                catch (ApiException e) when (!e.IsNetwork && (e.Status == 400 || e.Status == 401))
                {
                    // The stored session is dead; Play Games or the device id can still sign in.
                }
            }
            // A guest made on this install stays this install's account: Play Games is linked to it, not swapped in.
            if (!HasDeviceIdentity && !_playGamesRefused && PlayGamesCodes != null)
            {
                string code = await NextPlayGamesCode();
                if (code != null)
                {
                    try
                    {
                        return await SignInWithPlayGames(code, ageBracket, displayName);
                    }
                    catch (ApiException e) when (!e.IsNetwork && e.Code != ErrorCodes.AgeBracketRequired && e.Code != ErrorCodes.UpdateRequired
                                                 && e.Code != ErrorCodes.Maintenance)
                    {
                        // A code Google refused, or a server that cannot take one: a guest still plays.
                        Debug.Log($"[carrom] Play Games sign-in refused ({e.Code}); signing in as a guest");
                    }
                }
            }
            var body = new JObject { ["provider"] = "device", ["token"] = DeviceIdentity };
            if (!string.IsNullOrEmpty(ageBracket)) body["age_bracket"] = ageBracket;
            string fingerprint = DeviceFingerprint();
            if (fingerprint != null) body["device_fingerprint"] = fingerprint;
            displayName = string.IsNullOrWhiteSpace(displayName) ? PreferredName() : displayName.Trim();
            if (displayName != null) body["display_name"] = displayName;
            Adopt(await _send("POST", "/auth/exchange", body, null));
            return User;
        }

        /// <summary>
        /// POST /auth/exchange with a Play Games server auth code: the account that
        /// player already has, or a new one (which needs <paramref name="ageBracket"/>,
        /// else 400 age_bracket_required, and is named after the Play Games name unless
        /// the player chose one here). Replaces any session this phone had.
        /// </summary>
        public async Awaitable<UserInfo> SignInWithPlayGames(string code, string ageBracket = null, string displayName = null)
        {
            var body = new JObject { ["provider"] = PlayGamesProvider, ["token"] = code ?? "" };
            if (!string.IsNullOrEmpty(ageBracket)) body["age_bracket"] = ageBracket;
            string fingerprint = DeviceFingerprint();
            if (fingerprint != null) body["device_fingerprint"] = fingerprint;
            // The default "You" is no choice at all: let Play Games name the account.
            string name = displayName?.Trim();
            if (string.IsNullOrEmpty(name) || name == "You") name = PreferredName();
            if (name != null) body["display_name"] = name;
            try
            {
                Adopt(await _send("POST", "/auth/exchange", body, null), playGames: true);
            }
            catch (ApiException e) when (RefusesPlayGames(e))
            {
                _playGamesRefused = true;
                throw;
            }
            return User;
        }

        /// <summary>
        /// POST /auth/link: attaches this phone's Play Games player to the signed-in
        /// account. 409 identity_taken when another account has it. Sent once, never
        /// retried: the first try spends the code, so a second could only fail.
        /// </summary>
        public async Awaitable<UserInfo> LinkPlayGames(string code)
        {
            string token = await FreshAccessToken();
            var body = new JObject { ["provider"] = PlayGamesProvider, ["token"] = code ?? "" };
            JToken answer;
            try
            {
                answer = await _send("POST", "/auth/link", body, token);
            }
            catch (ApiException e) when (RefusesPlayGames(e))
            {
                _playGamesRefused = true;
                throw;
            }
            User = UserInfo.From(answer?["user"]) ?? User;
            MarkPlayGames();
            return User;
        }

        /// <summary>A server that cannot take Play Games codes at all, as opposed to one refusing this code.</summary>
        public static bool RefusesPlayGames(ApiException e) =>
            e.Code == ErrorCodes.ProviderNotConfigured || e.Code == ErrorCodes.UnknownProvider;

        /// <summary>The next Play Games code, or null (logged) when Play Games has none to give.</summary>
        public async Awaitable<string> NextPlayGamesCode()
        {
            var codes = PlayGamesCodes;
            if (codes == null) return null;
            try
            {
                string code = await codes();
                return string.IsNullOrEmpty(code) ? null : code;
            }
            catch (Exception e)
            {
                Debug.Log($"[carrom] no Play Games code: {e.Message}");
                return null;
            }
        }

        void MarkPlayGames()
        {
            if (User?.Id == null) return;
            PlayerPrefs.SetString(_prefix + PlayGamesUserKey, User.Id);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// A salted SHA-256 of the phone's device identifier, for device binding (the
        /// welcome reward is paid once per phone). Unlike DeviceId it survives a
        /// reinstall. The identifier itself never leaves the phone. Null where the
        /// platform has none.
        /// </summary>
        public static string DeviceFingerprint()
        {
            string id = SystemInfo.deviceUniqueIdentifier;
            if (string.IsNullOrEmpty(id) || id == SystemInfo.unsupportedIdentifier) return null;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("carrom-guys/device:" + id));
                var sb = new System.Text.StringBuilder(64);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Rotates the refresh token. Concurrent callers share one request.</summary>
        public Task Refresh()
        {
            if (_refreshing == null || _refreshing.IsCompleted) _refreshing = RefreshCore();
            return _refreshing;
        }

        async Task RefreshCore()
        {
            string stored = PlayerPrefs.GetString(_prefix + RefreshKey, "");
            if (string.IsNullOrEmpty(stored)) throw new ApiException(401, ErrorCodes.SignedOut, "not signed in");
            try
            {
                Adopt(await _send("POST", "/auth/refresh", new JObject { ["refresh_token"] = stored }, null));
            }
            catch (ApiException e) when (!e.IsNetwork && (e.Status == 401 || ErrorCodes.EndsSession(e.Code)))
            {
                Forget(clearDevice: false);
                throw;
            }
        }

        /// <summary>A usable access token: refreshed if missing or about to expire.</summary>
        public async Awaitable<string> FreshAccessToken()
        {
            if (AccessToken == null || DateTime.UtcNow >= _expiresAt - Margin)
            {
                if (HasStoredSession) await Refresh();
                else throw new ApiException(401, ErrorCodes.SignedOut, "not signed in");
            }
            return AccessToken;
        }

        /// <summary>An authenticated request, retried once after a refresh if the server says 401.</summary>
        public async Awaitable<JToken> Authed(string method, string path, JObject body = null)
        {
            string token = await FreshAccessToken();
            try
            {
                return await _send(method, path, body, token);
            }
            catch (ApiException e) when (e.Status == 401 && e.Code != ErrorCodes.WrongApp && HasStoredSession)
            {
                await Refresh();
                return await _send(method, path, body, AccessToken);
            }
        }

        public async Awaitable<MeInfo> Me()
        {
            var me = MeInfo.From(await Authed("GET", "/me"));
            if (me.User != null) User = me.User;
            if (this == Shared)
            {
                Economy.Publish(me.Wallet);
                Cosmetics.Adopt(me.Equipped);
            }
            return me;
        }

        /// <summary>
        /// Asks the server to delete the account (24 h grace), then forgets this
        /// device's identity too, so the next launch does not sign straight back
        /// in and cancel the deletion; Play Games waits to be asked, for the same reason.
        /// </summary>
        public async Awaitable DeleteAccount()
        {
            await Authed("DELETE", "/me");
            Forget(clearDevice: true);
            PlayerPrefs.SetInt(_prefix + QuietKey, 1);
            PlayerPrefs.Save();
        }

        /// <summary>Forgets the tokens. A guest keeps its device id, so signing in again finds the same account.</summary>
        public void SignOut() => Forget(clearDevice: false);

        /// <summary>Removes every key this session keeps (tests clean up with it).</summary>
        public void ForgetEverything()
        {
            Forget(clearDevice: true);
            PlayerPrefs.DeleteKey(_prefix + QuietKey);
            PlayerPrefs.Save();
        }

        /// <param name="playGames">The session came from a Play Games code: marked so before anyone hears of it.</param>
        void Adopt(JToken answer, bool playGames = false)
        {
            string access = (string)answer?["access_token"];
            string refresh = (string)answer?["refresh_token"];
            if (access == null || refresh == null) throw new ApiException(200, "bad_response", "no tokens in the answer");
            AccessToken = access;
            long expiresIn = (long?)answer["expires_in"] ?? 900;
            _expiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
            PlayerPrefs.SetString(_prefix + RefreshKey, refresh);
            User = UserInfo.From(answer["user"]) ?? User;
            string before = PlayerPrefs.GetString(_prefix + UserKey, "");
            if (User?.Id != null) PlayerPrefs.SetString(_prefix + UserKey, User.Id);
            if (playGames && User?.Id != null) PlayerPrefs.SetString(_prefix + PlayGamesUserKey, User.Id);
            PlayerPrefs.DeleteKey(_prefix + QuietKey);
            PlayerPrefs.Save();
            SignedIn?.Invoke(User);
            if (User?.Id != null && before.Length > 0 && before != User.Id)
            {
                // Another account's look must not carry over; its own arrives with its /me.
                if (this == Shared) Cosmetics.Reset();
                AccountChanged?.Invoke(User);
            }
        }

        void Forget(bool clearDevice)
        {
            bool had = AccessToken != null || HasStoredSession;
            AccessToken = null;
            User = null;
            _expiresAt = default;
            PlayerPrefs.DeleteKey(_prefix + RefreshKey);
            if (clearDevice)
            {
                if (this == Shared) Cosmetics.Reset();
                PlayerPrefs.DeleteKey(_prefix + DeviceKey);
                PlayerPrefs.DeleteKey(_prefix + UserKey);
                PlayerPrefs.DeleteKey(_prefix + PlayGamesUserKey);
            }
            PlayerPrefs.Save();
            if (had) SignedOut?.Invoke();
        }

        /// <summary>The player's chosen name, if they chose one; otherwise the server generates a name.</summary>
        static string PreferredName()
        {
            string name = Services.Settings.PlayerName?.Trim();
            return string.IsNullOrEmpty(name) || name == "You" ? null : name;
        }

        static string RandomId(int length)
        {
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            var bytes = new byte[length];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var chars = new char[length];
            // 256 % 62 leaves a slight bias; irrelevant for an opaque id.
            for (int i = 0; i < length; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
            return new string(chars);
        }
    }
}
