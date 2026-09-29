using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

static class Http
{
    public static readonly string Root = (Environment.GetEnvironmentVariable("NETCHECK_HOST") ?? "http://localhost:8080") + "/carrom/v1";
    public static string Ws => Root.Replace("http://", "ws://").Replace("https://", "wss://");
    static readonly HttpClient Client = new HttpClient();

    public static async Task<(int Status, JToken Body)> Send(string method, string path, JObject body = null, string bearer = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(method), Root + path);
        req.Headers.Add("x-client-platform", "android");
        req.Headers.Add("x-client-build", "1");
        if (bearer != null) req.Headers.Add("Authorization", "Bearer " + bearer);
        if (body != null) req.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
        var res = await Client.SendAsync(req);
        string text = await res.Content.ReadAsStringAsync();
        return ((int)res.StatusCode, string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text));
    }

    public static string RandomId() => Guid.NewGuid().ToString("N");

    public static async Task<JToken> Guest(string name)
    {
        var (s, b) = await Send("POST", "/auth/exchange", new JObject { ["provider"] = "device", ["token"] = RandomId() });
        if (s != 400 || (string)b["error"] != "age_bracket_required") throw new Exception($"expected age_bracket_required, got {s} {b}");
        (s, b) = await Send("POST", "/auth/exchange", new JObject { ["provider"] = "device", ["token"] = RandomId(), ["age_bracket"] = "adult", ["display_name"] = name });
        if (s != 200) throw new Exception($"exchange {s} {b}");
        return b;
    }
}
