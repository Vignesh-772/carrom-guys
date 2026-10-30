// Sign in with Apple through Plugins/iOS/CarromNative.mm (docs/api.md, Sign in
// with Apple). The plugin runs ASAuthorizationAppleIDProvider's request with no
// scopes (no name, no email: the game never needs them) and the nonce the
// server checks; this file is the whole C# side. Anywhere but an iPhone the
// sign-in is unavailable and every call says so instead of failing.
//
// The nonce: 32 random bytes, base64url, made fresh for every request to Apple.
// Apple gets its SHA-256 (lowercase hex) and writes that into the identity
// token; the server gets the raw one and checks the two agree, so a token
// lifted from another app's sign-in cannot be replayed here.
//
// Apple has no silent sign-in: its sheet shows every time. So this is only
// ever asked for by a player's tap, and its answer is kept briefly (Fresh) for
// the requests the same tap leads to: the age gate's retry and a switch send
// the same token and nonce, which the server spends only on success.
using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Carrom.Game.Services
{
    public enum AppleSignInStatus
    {
        Ok,
        /// <summary>The player closed Apple's sheet (ASAuthorizationError.canceled, 1001).</summary>
        Cancelled,
        /// <summary>Anything else; the code (ASAuthorizationError) and message say what, for the log.</summary>
        Failed,
        /// <summary>Not an iPhone.</summary>
        Unavailable,
        /// <summary>No answer in time (the plugin's callback never came).</summary>
        Timeout,
    }

    /// <summary>What Apple's sheet hands back, as the server takes it.</summary>
    public readonly struct AppleCredential
    {
        /// <summary>The identity token (a JWT) the server verifies. Never logged.</summary>
        public readonly string IdentityToken;
        /// <summary>The raw nonce, whose SHA-256 Apple put in the token.</summary>
        public readonly string Nonce;
        /// <summary>The authorization code, which lets the server revoke Apple's tokens when the account is deleted; may be null.</summary>
        public readonly string AuthorizationCode;
        /// <summary>When Apple answered, on Unity's real-time clock: the token lives 10 minutes.</summary>
        public readonly float At;

        public AppleCredential(string identityToken, string nonce, string authorizationCode, float at)
        {
            IdentityToken = identityToken;
            Nonce = nonce;
            AuthorizationCode = authorizationCode;
            At = at;
        }

        public bool Usable => !string.IsNullOrEmpty(IdentityToken) && !string.IsNullOrEmpty(Nonce);
    }

    public readonly struct AppleSignInResult
    {
        public readonly AppleSignInStatus Status;
        public readonly AppleCredential Credential;
        /// <summary>ASAuthorizationError's code, -1 for none.</summary>
        public readonly int Code;
        /// <summary>Apple's own words on a failure, for the log.</summary>
        public readonly string Message;

        public AppleSignInResult(AppleSignInStatus status, AppleCredential credential = default, int code = -1, string message = null)
        {
            Status = status;
            Credential = credential;
            Code = code;
            Message = message;
        }

        public bool Ok => Status == AppleSignInStatus.Ok;

        public override string ToString() => Status + (Code != -1 ? $" code={Code}" : "") + (Message == null ? "" : $" ({Message})");
    }

    /// <summary>What the account needs from Apple. Tests hand in a stand-in.</summary>
    public interface IAppleSignIn
    {
        /// <summary>This phone can show Apple's sheet.</summary>
        bool Available { get; }
        /// <summary>Shows Apple's sheet; Apple writes <paramref name="hashedNonce"/> into the token.</summary>
        Awaitable<AppleSignInResult> SignIn(string hashedNonce);
    }

    public static class AppleSignIn
    {
        /// <summary>ASAuthorizationError.canceled: the player closed the sheet.</summary>
        public const int CanceledCode = 1001;
        /// <summary>The identity token's life; a credential older than this, less a margin, is not sent.</summary>
        public const float TokenSeconds = 600;
        /// <summary>How long a credential may still be sent: the token's life less a minute for the request itself.</summary>
        public const float FreshSeconds = TokenSeconds - 60;

        public static IAppleSignIn Shared { get; set; } = Create();

        static IAppleSignIn Create()
        {
#if UNITY_IOS && !UNITY_EDITOR
            return new IosAppleSignIn();
#else
            return new UnavailableAppleSignIn();
#endif
        }

        /// <summary>A new nonce: the raw one for the server, and its hash for Apple.</summary>
        public static (string Raw, string Hashed) NewNonce()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            string raw = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return (raw, Hash(raw));
        }

        /// <summary>The lowercase hex SHA-256 of the raw nonce's UTF-8 bytes: what Apple and the server compare.</summary>
        public static string Hash(string raw)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw ?? ""));
                var sb = new StringBuilder(64);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>What an ASAuthorizationError code means here.</summary>
        public static AppleSignInStatus FromCode(int code) => code == CanceledCode ? AppleSignInStatus.Cancelled : AppleSignInStatus.Failed;
    }

    /// <summary>Everywhere but an iPhone.</summary>
    public sealed class UnavailableAppleSignIn : IAppleSignIn
    {
        public bool Available => false;

#pragma warning disable CS1998 // Answers at once.
        public async Awaitable<AppleSignInResult> SignIn(string hashedNonce) =>
            new AppleSignInResult(AppleSignInStatus.Unavailable, default, -1, "Sign in with Apple needs an iPhone");
#pragma warning restore CS1998
    }

#if UNITY_IOS && !UNITY_EDITOR
    /// <summary>
    /// The plugin's request. Its delegate answers on UIKit's main thread, which on iOS is
    /// Unity's too, so the answer is read by polling once a frame, as the microphone
    /// permission is: no callback crosses into managed code.
    /// </summary>
    sealed class IosAppleSignIn : IAppleSignIn
    {
        [DllImport("__Internal")] static extern void CarromAppleSignInStart(string hashedNonce);
        [DllImport("__Internal")] static extern int CarromAppleSignInState();
        [DllImport("__Internal")] static extern string CarromAppleSignInToken();
        [DllImport("__Internal")] static extern string CarromAppleSignInCode();
        [DllImport("__Internal")] static extern int CarromAppleSignInError();
        [DllImport("__Internal")] static extern string CarromAppleSignInMessage();
        [DllImport("__Internal")] static extern void CarromAppleSignInReset();

        const int Running = 1, Done = 2, Failed = 3;
        /// <summary>
        /// Only for a delegate that never answers. Apple's sheet is up all that time, so a player
        /// who leaves it open longer simply starts again.
        /// </summary>
        const float LimitSeconds = 300;

        public bool Available => true;

        public async Awaitable<AppleSignInResult> SignIn(string hashedNonce)
        {
            try
            {
                if (CarromAppleSignInState() == Running)
                    return new AppleSignInResult(AppleSignInStatus.Failed, default, -1, "a sign-in is already showing");
                CarromAppleSignInStart(hashedNonce);
                float started = Time.realtimeSinceStartup;
                int state;
                while ((state = CarromAppleSignInState()) == Running)
                {
                    if (Time.realtimeSinceStartup - started > LimitSeconds)
                    {
                        CarromAppleSignInReset();
                        return new AppleSignInResult(AppleSignInStatus.Timeout, default, -1, $"no answer in {LimitSeconds:0} s");
                    }
                    await Awaitable.NextFrameAsync();
                }
                try
                {
                    if (state == Done)
                        return new AppleSignInResult(AppleSignInStatus.Ok,
                            new AppleCredential(CarromAppleSignInToken(), null, CarromAppleSignInCode(), Time.realtimeSinceStartup));
                    int code = CarromAppleSignInError();
                    return new AppleSignInResult(AppleSignIn.FromCode(code), default, code, CarromAppleSignInMessage());
                }
                finally
                {
                    CarromAppleSignInReset();
                }
            }
            catch (Exception e)
            {
                return new AppleSignInResult(AppleSignInStatus.Failed, default, -1, e.GetType().Name + ": " + e.Message);
            }
        }
    }
#endif
}
