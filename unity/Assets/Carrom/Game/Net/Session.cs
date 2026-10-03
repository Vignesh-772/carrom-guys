// Who this device is signed in as. A guest account is keyed by a random
// device id kept in PlayerPrefs; the access token (15 minutes) lives only in
// memory, the rotating refresh token in PlayerPrefs.
//
// Refresh is single-flight on purpose: refresh tokens rotate, and presenting
// an already-rotated one makes the server revoke the whole session chain
// (refresh_token_reused). Two screens refreshing at once must share one call.
//
// Main thread only, like everything that touches UnityWebRequest.
using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class Session
    {
        const string DeviceKey = "net.device_id";
        const string RefreshKey = "net.refresh_token";
        /// <summary>Refresh this long before the access token expires.</summary>
        static readonly TimeSpan Margin = TimeSpan.FromSeconds(60);

        public static Session Shared { get; } = new Session();

        public string AccessToken { get; private set; }
        public UserInfo User { get; private set; }
        public bool IsSignedIn => AccessToken != null;
        public bool HasStoredSession => !string.IsNullOrEmpty(PlayerPrefs.GetString(RefreshKey, ""));

        /// <summary>A session was established or refreshed.</summary>
        public event Action<UserInfo> SignedIn;
        /// <summary>The session ended: signed out, deleted, or refused by the server.</summary>
        public event Action SignedOut;

        DateTime _expiresAt;
        Task _refreshing;
        Task<UserInfo> _signingIn;

        /// <summary>This install's guest identity: 32 random characters, made once.</summary>
        public static string DeviceId
        {
            get
            {
                string id = PlayerPrefs.GetString(DeviceKey, "");
                if (id.Length == 32) return id;
                id = RandomId(32);
                PlayerPrefs.SetString(DeviceKey, id);
                PlayerPrefs.Save();
                return id;
            }
        }

        /// <summary>
        /// Signs in however it can: the token in memory, else the stored refresh
        /// token, else the device id. A first sign-in with no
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
                    // The stored session is dead; the device id can still sign in.
                }
            }
            var body = new JObject { ["provider"] = "device", ["token"] = DeviceId };
            if (!string.IsNullOrEmpty(ageBracket)) body["age_bracket"] = ageBracket;
            string fingerprint = DeviceFingerprint();
            if (fingerprint != null) body["device_fingerprint"] = fingerprint;
            displayName = string.IsNullOrWhiteSpace(displayName) ? PreferredName() : displayName.Trim();
            if (displayName != null) body["display_name"] = displayName;
            Adopt(await Api.Post("/auth/exchange", body));
            return User;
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
            string stored = PlayerPrefs.GetString(RefreshKey, "");
            if (string.IsNullOrEmpty(stored)) throw new ApiException(401, ErrorCodes.SignedOut, "not signed in");
            try
            {
                Adopt(await Api.Post("/auth/refresh", new JObject { ["refresh_token"] = stored }));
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
                return await Api.Send(method, path, body, token);
            }
            catch (ApiException e) when (e.Status == 401 && e.Code != ErrorCodes.WrongApp && HasStoredSession)
            {
                await Refresh();
                return await Api.Send(method, path, body, AccessToken);
            }
        }

        public async Awaitable<MeInfo> Me()
        {
            var me = MeInfo.From(await Authed("GET", "/me"));
            if (me.User != null) User = me.User;
            return me;
        }

        /// <summary>
        /// Asks the server to delete the account (24 h grace), then forgets this
        /// device's identity too, so the next launch does not sign straight back
        /// in and cancel the deletion.
        /// </summary>
        public async Awaitable DeleteAccount()
        {
            await Authed("DELETE", "/me");
            Forget(clearDevice: true);
        }

        /// <summary>Forgets the tokens. A guest keeps its device id, so signing in again finds the same account.</summary>
        public void SignOut() => Forget(clearDevice: false);

        void Adopt(JToken answer)
        {
            AccessToken = (string)answer?["access_token"];
            string refresh = (string)answer?["refresh_token"];
            if (AccessToken == null || refresh == null) throw new ApiException(200, "bad_response", "no tokens in the answer");
            long expiresIn = (long?)answer["expires_in"] ?? 900;
            _expiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
            PlayerPrefs.SetString(RefreshKey, refresh);
            PlayerPrefs.Save();
            User = UserInfo.From(answer["user"]) ?? User;
            SignedIn?.Invoke(User);
        }

        void Forget(bool clearDevice)
        {
            bool had = AccessToken != null || HasStoredSession;
            AccessToken = null;
            User = null;
            _expiresAt = default;
            PlayerPrefs.DeleteKey(RefreshKey);
            if (clearDevice) PlayerPrefs.DeleteKey(DeviceKey);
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
