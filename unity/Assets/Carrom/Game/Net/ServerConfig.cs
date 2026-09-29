// Where the server is, and who this build says it is. The server's version
// gate reads Platform and Build on every request and on the socket, so both
// must be right: a wrong Build decides whether this client is "too old", and a
// wrong Platform compares it against the other store's floor.
using System;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public static class ServerConfig
    {
        public const string ProductionHost = "https://api.vickyapp.in";
        public const string EditorHost = "http://localhost:8080";
        public const string AppPrefix = "/carrom/v1";

        /// <summary>
        /// This build's number, compared against the server's
        /// <c>min_supported_build</c>. Keep it equal to PlayerSettings'
        /// Android bundle version code (and the iOS build number).
        /// </summary>
        public const int BuildNumber = 1;

        public static int Build => BuildNumber;

        /// <summary>"android", "ios" or "editor". The server gates only the first two.</summary>
        public static string Platform
        {
            get
            {
#if UNITY_EDITOR
                return "editor";
#else
                return Application.platform switch
                {
                    RuntimePlatform.Android => "android",
                    RuntimePlatform.IPhonePlayer => "ios",
                    _ => "editor",
                };
#endif
            }
        }

        /// <summary>Scheme and host, no trailing slash: Settings.ServerOverride, else the build's default.</summary>
        public static string Host
        {
            get
            {
                string over = Settings.ServerOverride?.Trim();
                if (!string.IsNullOrEmpty(over))
                {
                    over = over.TrimEnd('/');
                    // Tolerate an override pasted with the app prefix already on it.
                    if (over.EndsWith(AppPrefix, StringComparison.OrdinalIgnoreCase))
                        over = over.Substring(0, over.Length - AppPrefix.Length);
                    if (!over.Contains("://")) over = "http://" + over;
                    return over;
                }
#if UNITY_EDITOR
                return EditorHost;
#else
                return ProductionHost;
#endif
            }
        }

        /// <summary>The REST root, e.g. <c>https://api.vickyapp.in/carrom/v1</c>.</summary>
        public static string ApiRoot => Host + AppPrefix;

        /// <summary>The socket root: the API root with ws:// or wss://.</summary>
        public static string WsRoot => ToWs(ApiRoot);

        /// <summary>The full socket URL for an access token.</summary>
        public static string SocketUrl(string accessToken) =>
            $"{WsRoot}/ws?token={Uri.EscapeDataString(accessToken ?? "")}" +
            $"&platform={Uri.EscapeDataString(Platform)}&build={Build}";

        public static string ToWs(string httpUrl)
        {
            if (httpUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "wss://" + httpUrl.Substring(8);
            if (httpUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return "ws://" + httpUrl.Substring(7);
            return httpUrl;
        }
    }
}
