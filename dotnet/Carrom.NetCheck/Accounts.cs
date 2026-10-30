using System;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Game.Net;
using Newtonsoft.Json.Linq;

/// <summary>
/// Link codes, /me's identities and the deletion rules (docs/api.md, Accounts), read through the
/// client's own models. A server older than link codes has no auth_providers in /app-config: the
/// walk then says so and checks nothing, as the app then offers nothing.
/// </summary>
static class Accounts
{
    public static async Task Run(Action<bool, string> check)
    {
        var (s, j) = await Http.Send("GET", "/app-config?platform=android&build=1");
        var config = AppConfig.From(j);
        if (config.AuthProviders == null)
        {
            Console.WriteLine("INFO /app-config has no auth_providers: this server predates link codes and Sign in with Apple; skipping them");
            return;
        }
        check(config.AuthProviders.Contains("device"), $"auth_providers lists device ({string.Join(",", config.AuthProviders)})");
        check(config.AuthProviders.SequenceEqual(config.AuthProviders.OrderBy(p => p, StringComparer.Ordinal)), "auth_providers is ascending");

        var a = await Http.Guest("NetCheckLinkA");
        var b = await Http.Guest("NetCheckLinkB");
        string ta = (string)a["access_token"], tb = (string)b["access_token"];
        string publicA = (string)a["user"]["public_id"];

        (s, j) = await Http.Send("GET", "/me", null, ta);
        var me = MeInfo.From(j);
        check(s == 200 && me.Identities != null && me.Identities.Contains("device") && me.HasProgress == false,
            $"GET /me carries identities [{string.Join(",", me.Identities ?? new System.Collections.Generic.List<string>())}] and has_progress {me.HasProgress}");

        if (!config.LinkCodes)
        {
            (s, j) = await Http.Send("POST", "/auth/link-code", new JObject(), ta);
            check(s == 403 && (string)j?["error"] == ErrorCodes.FeatureDisabled, $"link_codes off -> {s} {(string)j?["error"]}");
            return;
        }

        (s, j) = await Http.Send("POST", "/auth/link-code", new JObject(), ta);
        var issued = LinkCodeIssued.From(j);
        check(s == 201 && LinkCode.IsComplete(issued.Code) && issued.ExpiresIn > 0 && issued.ExpiresIn <= 600,
            $"POST /auth/link-code -> 201 LinkCodeIssued (6 of the alphabet, expires_in {issued.ExpiresIn})");
        (s, j) = await Http.Send("GET", "/auth/link-code", null, ta);
        check(s == 200 && LinkCodeState.From(j).Status == LinkCodeState.Live, $"GET /auth/link-code -> live ({(string)j?["status"]})");

        (s, j) = await Http.Send("POST", "/auth/link-code/check", new JObject { ["code"] = "0OIL" });
        check(s == 400 && (string)j?["error"] == ErrorCodes.BadLinkCodeFormat, $"check a malformed code -> {s} {(string)j?["error"]}");
        string wrong = Wrong(issued.Code);
        (s, j) = await Http.Send("POST", "/auth/link-code/check", new JObject { ["code"] = wrong });
        check(s == 404 && (string)j?["error"] == ErrorCodes.BadLinkCode, $"check a wrong code -> {s} {(string)j?["error"]}");

        // Spaced and lower-case, as a player might type it: the server reads it all the same.
        string typed = LinkCode.Grouped(issued.Code).ToLowerInvariant();
        (s, j) = await Http.Send("POST", "/auth/link-code/check", new JObject { ["code"] = typed });
        var anon = LinkCodeCheck.From(j);
        check(s == 200 && anon.Account?.PublicId == publicA && anon.Current == null && !anon.SameAccount && !anon.LeaveBehindRequired,
            $"check without a Bearer -> the code's account ({anon.Account?.Name}, level {anon.Account?.Level})");
        (s, j) = await Http.Send("POST", "/auth/link-code/check", new JObject { ["code"] = issued.Code }, tb);
        var asB = LinkCodeCheck.From(j);
        check(s == 200 && asB.Current?.PublicId == (string)b["user"]["public_id"] && !asB.LeaveBehindRequired,
            "check as another guest -> names it in current; a guest with no progress needs no leave_behind");
        (s, j) = await Http.Send("POST", "/auth/link-code/check", new JObject { ["code"] = issued.Code }, ta);
        check(s == 200 && LinkCodeCheck.From(j).SameAccount, "check as the code's own account -> same_account");

        string device = Http.RandomId();
        (s, j) = await Http.Send("POST", "/auth/link-code/redeem", new JObject { ["code"] = issued.Code, ["device"] = device });
        var redeemed = LinkRedeemed.From(j);
        check(s == 200 && (string)j?["access_token"] != null && (string)j?["user"]?["public_id"] == publicA && redeemed.Attached.Contains("device"),
            $"redeem on a new phone -> a session for the code's account, attached [{string.Join(",", redeemed.Attached)}]");
        (s, j) = await Http.Send("POST", "/auth/exchange", new JObject { ["provider"] = "device", ["token"] = device, ["restore"] = false });
        check(s == 200 && (string)j?["user"]?["public_id"] == publicA, "the device id the redeem attached signs in to the same account");
        (s, j) = await Http.Send("GET", "/auth/link-code", null, ta);
        check(s == 200 && LinkCodeState.From(j).Status == LinkCodeState.Used, $"the code reads used ({(string)j?["status"]}, platform {(string)j?["platform"]})");
        (s, j) = await Http.Send("POST", "/auth/link-code/redeem", new JObject { ["code"] = issued.Code, ["device"] = Http.RandomId() });
        check(s == 404 && (string)j?["error"] == ErrorCodes.BadLinkCode, $"a used code is spent -> {s} {(string)j?["error"]}");

        (s, j) = await Http.Send("POST", "/auth/link-code", new JObject(), ta);
        check(s == 201, "a second code");
        (s, _) = await Http.Send("DELETE", "/auth/link-code", null, ta);
        check(s == 204, "DELETE /auth/link-code -> 204");
        (s, j) = await Http.Send("GET", "/auth/link-code", null, ta);
        check(s == 200 && LinkCodeState.From(j).Status == LinkCodeState.Cancelled, $"the cancelled code reads cancelled ({(string)j?["status"]})");

        // Deleting: every phone's session ends, and only a sign-in that asks brings it back.
        var c = await Http.Guest("NetCheckGone");
        string deviceC = await DeviceOf(c);
        (s, _) = await Http.Send("DELETE", "/me", null, (string)c["access_token"]);
        check(s == 204, "DELETE /me -> 204");
        (s, j) = await Http.Send("POST", "/auth/exchange", new JObject { ["provider"] = "device", ["token"] = deviceC, ["restore"] = false });
        var gone = DeletedAccount.From(new ApiException(s, (string)j?["error"], (string)j?["message"], j as JObject));
        check(s == 410 && gone?.PublicId == (string)c["user"]["public_id"] && gone.EraseAt > DateTime.UtcNow,
            $"a launch's exchange (restore false) for a deleted account -> {s} {(string)j?["error"]}, erase_at {gone?.EraseAt:u}");
        (s, j) = await Http.Send("POST", "/auth/exchange", new JObject { ["provider"] = "device", ["token"] = deviceC, ["restore"] = true });
        check(s == 200 && (string)j?["user"]?["public_id"] == (string)c["user"]["public_id"], "Keep my account (restore true) -> signed in again");
    }

    /// <summary>The guest's device id, which Http.Guest does not keep: a new guest made with a known one.</summary>
    static async Task<string> DeviceOf(JToken guest)
    {
        // Http.Guest draws its own ids; re-link a fresh one by redeeming a code of this account.
        var (s, j) = await Http.Send("POST", "/auth/link-code", new JObject(), (string)guest["access_token"]);
        string device = Http.RandomId();
        await Http.Send("POST", "/auth/link-code/redeem", new JObject { ["code"] = (string)j?["code"], ["device"] = device });
        return device;
    }

    /// <summary>The same first three characters and different last three: counts as one wrong try against the live code.</summary>
    static string Wrong(string code)
    {
        char swap(char ch) => LinkCode.Alphabet[(LinkCode.Alphabet.IndexOf(ch) + 1) % LinkCode.Alphabet.Length];
        return code.Substring(0, 3) + string.Concat(code.Substring(3).Select(swap));
    }
}
