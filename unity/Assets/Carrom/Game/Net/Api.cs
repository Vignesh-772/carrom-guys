// JSON over HTTP to the carrom server. One method, Send, and everything else
// builds on it. Main thread only: UnityWebRequest must be created there.
//
// Every request carries x-client-platform / x-client-build so the server's
// version gate can answer 426 update_required, and x-client-rules, the rules
// version this app plays, which a room takes and joining one must match
// (docs/api.md, Rules versions). Failures always surface as an
// ApiException: the server's {error, message}, or code "network" (status 0)
// when no answer arrived at all.
using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace Carrom.Game.Net
{
    public static class Api
    {
        /// <summary>Seconds before a request gives up as a network failure.</summary>
        public static int TimeoutSeconds = 15;

        /// <summary>Raised (main thread) whenever the server answers 426: this build is too old.</summary>
        public static event Action UpdateRequired;

        /// <summary>Raised (main thread) on 503 maintenance.</summary>
        public static event Action<string> Maintenance;

        public static Awaitable<JToken> Get(string path, string bearer = null) => Send("GET", path, null, bearer);
        public static Awaitable<JToken> Post(string path, JObject body, string bearer = null) => Send("POST", path, body ?? new JObject(), bearer);
        public static Awaitable<JToken> Delete(string path, string bearer = null) => Send("DELETE", path, null, bearer);

        /// <summary>
        /// Sends one request. <paramref name="path"/> is relative to the API root
        /// ("/wallet") or absolute ("http://…"). Returns the parsed body, or null
        /// for an empty one (204).
        /// </summary>
        public static async Awaitable<JToken> Send(string method, string path, JObject body = null, string bearer = null)
        {
            string url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : ServerConfig.ApiRoot + path;
            using var request = new UnityWebRequest(url, method);
            request.downloadHandler = new DownloadHandlerBuffer();
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
                request.uploadHandler = new UploadHandlerRaw(bytes) { contentType = "application/json" };
                request.SetRequestHeader("Content-Type", "application/json");
            }
            request.SetRequestHeader("Accept", "application/json");
            foreach (var (name, value) in ClientHeaders()) request.SetRequestHeader(name, value);
            if (!string.IsNullOrEmpty(bearer)) request.SetRequestHeader("Authorization", "Bearer " + bearer);
            request.timeout = TimeoutSeconds;

            try
            {
                await request.SendWebRequest();
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // Awaiting the operation does not throw for HTTP errors; anything
                // thrown here is the transport itself failing.
                throw new ApiException(0, ErrorCodes.Network, e.Message);
            }

            long status = request.responseCode;
            if (request.result == UnityWebRequest.Result.ConnectionError || status == 0)
                throw new ApiException(0, ErrorCodes.Network, request.error ?? "no connection");

            string text = request.downloadHandler?.text;
            if (status >= 200 && status < 300)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                try
                {
                    return JToken.Parse(text);
                }
                catch (JsonException e)
                {
                    throw new ApiException((int)status, "bad_response", e.Message);
                }
            }

            var error = ParseError((int)status, text, request.error);
            if (error.Code == ErrorCodes.UpdateRequired || status == 426) UpdateRequired?.Invoke();
            else if (error.Code == ErrorCodes.Maintenance) Maintenance?.Invoke(error.Message);
            throw error;
        }

        /// <summary>
        /// Who this build is, on every request: what the server's gates read. x-client-features
        /// names the screens this build has beyond what every build understood; without
        /// `tournaments` the server refuses to seat it in a tournament room (409 room_needs_update).
        /// </summary>
        public static (string Name, string Value)[] ClientHeaders() => new[]
        {
            ("x-client-platform", ServerConfig.Platform),
            ("x-client-build", ServerConfig.Build.ToString()),
            ("x-client-rules", RulesVersions.Mine.ToString()),
            ("x-client-features", ServerConfig.Features),
        };

        /// <summary>{"error": code, "message": text}, or an http_NNN code when the body is not that.</summary>
        public static ApiException ParseError(int status, string body, string fallbackMessage)
        {
            string code = "http_" + status;
            string message = fallbackMessage;
            JObject fields = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    if (JToken.Parse(body) is JObject o)
                    {
                        code = (string)o["error"] ?? code;
                        message = (string)o["message"] ?? message;
                        fields = o;
                    }
                }
                catch (JsonException)
                {
                    // A proxy's HTML error page, say: keep the status-derived code.
                }
            }
            return new ApiException(status, code, message, fields);
        }

        /// <summary>Percent-encodes a query value.</summary>
        public static string Q(string value) => Uri.EscapeDataString(value ?? "");
    }
}
