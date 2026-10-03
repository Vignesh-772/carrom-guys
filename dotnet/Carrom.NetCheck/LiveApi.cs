using System;
using System.Collections.Generic;
using System.Net.Http;
using Carrom.Game.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// The ApiCall the game's ProgressApi runs on here: what Session.Authed and
/// Api.Send do, over HttpClient. Same headers, same answers (the parsed body,
/// null for an empty 2xx) and the same failures: ApiException with the
/// server's {error, message}, http_NNN when the body is not that, status 0
/// "network" when nothing answered. Keeps each answer as it came, so a check
/// can compare it with what the client made of it.
/// </summary>
sealed class LiveApi
{
    public string Token;
    /// <summary>False answers every call as a dropped connection, as a phone offline sees it.</summary>
    public bool Online = true;
    public JToken LastBody;
    public int LastStatus;
    public readonly List<string> Sent = new List<string>();
    /// <summary>Requests sent and not yet answered.</summary>
    public int InFlight;
    /// <summary>Grants in every 2xx answer so far.</summary>
    public int GrantsAnswered;

    public LiveApi(string token) => Token = token;

    public ProgressApi Progress => new ProgressApi(Call);

    public async Awaitable<JToken> Call(string method, string path, JObject body)
    {
        if (!Online) throw new ApiException(0, ErrorCodes.Network, "offline for this check");
        Sent.Add(method + " " + path);
        int status;
        string text;
        InFlight++;
        try
        {
            (status, text) = await Http.SendText(method, path, body, Token);
        }
        catch (HttpRequestException e)
        {
            throw new ApiException(0, ErrorCodes.Network, e.Message);
        }
        finally
        {
            InFlight--;
        }
        LastStatus = status;
        LastBody = null;
        if (status >= 200 && status < 300)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                LastBody = JToken.Parse(text);
                if ((LastBody as JObject)?["grants"] is JArray grants) GrantsAnswered += grants.Count;
                return LastBody;
            }
            catch (JsonException e)
            {
                throw new ApiException(status, "bad_response", e.Message);
            }
        }
        try
        {
            LastBody = JToken.Parse(text);
        }
        catch (JsonException)
        {
            // Not JSON: ParseError keeps the status code.
        }
        throw ParseError(status, text, "HTTP " + status);
    }

    /// <summary>Api.ParseError, which this check cannot compile (Api.cs needs UnityWebRequest).</summary>
    public static ApiException ParseError(int status, string body, string fallbackMessage)
    {
        string code = "http_" + status;
        string message = fallbackMessage;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                if (JToken.Parse(body) is JObject o)
                {
                    code = (string)o["error"] ?? code;
                    message = (string)o["message"] ?? message;
                }
            }
            catch (JsonException)
            {
            }
        }
        return new ApiException(status, code, message);
    }
}
