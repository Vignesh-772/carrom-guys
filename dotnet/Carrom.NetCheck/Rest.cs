using System;
using System.Threading.Tasks;
using Carrom.Game.Net;
using Newtonsoft.Json.Linq;

static class Rest
{
    public static async Task Run(JToken a, JToken b, Action<bool, string> check)
    {
        string ta = (string)a["access_token"], tb = (string)b["access_token"];
        var user = UserInfo.From(a["user"]);
        check(user?.PublicId != null && user.Name == "NetCheckA" && user.Guest && user.AgeBracket == "adult", "exchange -> UserInfo");
        check(((long?)a["expires_in"] ?? 0) > 0, "exchange carries expires_in (not in api.md)");

        var (s, j) = await Http.Send("GET", "/me", null, ta);
        var me = MeInfo.From(j);
        check(s == 200 && me.User.PublicId == user.PublicId && me.Inventory.Count > 0 && me.Equipped.Striker != null,
            $"GET /me -> MeInfo (inventory {me.Inventory.Count}, striker {me.Equipped.Striker}, coins {me.Wallet.Coins}, cards {me.Wallet.RoomCards})");

        (s, j) = await Http.Send("GET", "/catalog", null, ta);
        var cat = Catalog.From(j);
        check(s == 200 && cat.Items.Count > 0 && cat.IapProducts.Count > 0 && cat.RoomCardPriceCoins > 0, $"GET /catalog -> Catalog ({cat.Items.Count} items, {cat.IapProducts.Count} iap)");

        (s, j) = await Http.Send("POST", "/daily/claim", new JObject(), ta);
        var claim = DailyClaim.From(j);
        check(s == 200 && claim.Wallet.RoomCards >= 1 && claim.NextClaimAt > DateTime.UtcNow, $"POST /daily/claim -> DailyClaim (+{claim.GrantedCoins} coins, +{claim.GrantedRoomCards} cards, next {claim.NextClaimAt:u})");
        (s, j) = await Http.Send("POST", "/daily/claim", new JObject(), ta);
        check(s == 409 && (string)j["error"] == "already_claimed", "daily claim twice -> 409 already_claimed");

        (s, j) = await Http.Send("GET", "/wallet", null, ta);
        var w = Wallet.From(j);
        check(s == 200 && w.Coins == claim.Wallet.Coins && w.Recent.Count > 0 && w.Recent[0].At > DateTime.MinValue, $"GET /wallet -> Wallet ({w.Coins} coins, {w.Recent.Count} ledger lines, first '{w.Recent[0].Reason}')");

        (s, j) = await Http.Send("POST", "/shop/buy", new JObject { ["item_id"] = "striker.royal", ["idempotency_key"] = Http.RandomId() }, ta);
        check(s == 402 && (string)j["error"] == "insufficient_funds", $"buy too dear -> {s} {(string)j?["error"]}");

        (s, j) = await Http.Send("POST", "/shop/equip", new JObject { ["slot"] = "striker", ["item_id"] = "striker.classic" }, ta);
        check(s == 200 && Equipped.From(j["equipped"]).Striker == "striker.classic", "POST /shop/equip -> Equipped");

        (s, j) = await Http.Send("POST", "/rooms", new JObject { ["seats"] = 2, ["mode"] = "classic" }, ta);
        var room = RoomInfo.From(j);
        check(s == 200 && room.RoomId != null && room.Code?.Length == 5 && room.ExpiresAt > DateTime.UtcNow, $"POST /rooms -> RoomInfo ({room.Code})");
        (s, j) = await Http.Send("POST", "/rooms/join", new JObject { ["code"] = room.Code.ToLowerInvariant() }, tb);
        check(s == 200 && (string)j["room_id"] == room.RoomId, "POST /rooms/join (lower-case code) -> same room");
        (s, j) = await Http.Send("POST", "/rooms/join", new JObject { ["code"] = "ZZZZZ" }, tb);
        check(s == 404 && (string)j["error"] == "no_such_room", "join a bad code -> 404 no_such_room");
        (s, _) = await Http.Send("DELETE", "/rooms/" + room.RoomId, null, ta);
        check(s == 204, "DELETE /rooms/{id} (host) -> 204");
        (s, j) = await Http.Send("POST", "/rooms", new JObject { ["seats"] = 2, ["mode"] = "freestyle" }, tb);
        // Opening a room is free; the card is spent when a match starts (api.md, Private rooms).
        check(s == 200 && RoomInfo.From(j).RoomId != null, $"opening a room needs no card -> {s} {(string)j?["error"]}");

        // A rules version that is not a whole number is refused where a room takes it (docs/api.md, Rules versions).
        (s, j) = await Http.Send("POST", "/rooms?rules=two", new JObject { ["seats"] = 2, ["mode"] = "freestyle" }, ta);
        check(s == 400 && (string)j?["error"] == "bad_rules", $"open a room on rules 'two' -> {s} {(string)j?["error"]}");

        // health: what production plays, for anyone to see.
        (s, j) = await Http.Send("GET", "/health");
        var healthShape = Shapes.Health(j);
        check(s == 200 && healthShape.Count == 0, $"GET /health -> status and the rules versions played ({(healthShape.Count == 0 ? j?["rules"]?.ToString(Newtonsoft.Json.Formatting.None) : string.Join("; ", healthShape))})");

        // app-config: what the client reads, strictly, and what it makes of it (docs/api.md, Config).
        (s, j) = await Http.Send("GET", "/app-config?platform=android&build=1");
        var shape = Shapes.AppConfig(j);
        var config = Carrom.Game.Net.AppConfig.From(j);
        check(s == 200 && shape.Count == 0, $"GET /app-config -> AppConfig ({(shape.Count == 0 ? config.RoomCards.RefillSentence() : string.Join("; ", shape))})");
        check(config.RoomCards.PriceCoins == cat.RoomCardPriceCoins, $"room_cards.price_coins {config.RoomCards.PriceCoins} = catalog's room_card_price_coins {cat.RoomCardPriceCoins}");

        // Play Games: a code Google never issued is refused as a bad token, or the provider is not set up here.
        (s, j) = await Http.Send("POST", "/auth/exchange", new JObject { ["provider"] = "play_games", ["token"] = "not-a-code" });
        string pgx = (string)j?["error"];
        // A server with no Play Games client answers the exchange 400 unknown_provider and the link 501
        // provider_not_configured (docs/api.md, Google Play Games); one with it refuses the code.
        check(pgx == ErrorCodes.BadIdentityToken || pgx == ErrorCodes.BadIdentity || pgx == ErrorCodes.UnknownProvider,
            $"exchange play_games with a bad code -> {s} {pgx}");
        (s, j) = await Http.Send("POST", "/auth/link", new JObject { ["provider"] = "play_games", ["token"] = "not-a-code" }, ta);
        string pgl = (string)j?["error"];
        check(pgl == ErrorCodes.BadIdentityToken || pgl == ErrorCodes.ProviderNotConfigured, $"link play_games with a bad code -> {s} {pgl}");

        (s, j) = await Http.Send("GET", "/me", null, "garbage");
        check(s == 401 && (string)j["error"] == "invalid_token", "bad bearer -> 401 invalid_token");

        // refresh rotation, on a throwaway account (reuse revokes the chain)
        var c = await Http.Guest("NetCheckC");
        string r1 = (string)c["refresh_token"];
        (s, j) = await Http.Send("POST", "/auth/refresh", new JObject { ["refresh_token"] = r1 });
        check(s == 200 && (string)j["refresh_token"] != r1, "POST /auth/refresh rotates");
        (s, j) = await Http.Send("POST", "/auth/refresh", new JObject { ["refresh_token"] = r1 });
        check(s == 401 && ErrorCodes.EndsSession((string)j["error"]), $"reusing a refresh token -> 401 {(string)j?["error"]}");

        // store (fake: test- tokens) and ads (dev SSV) - printed, since they depend on the server's env
        string order = "GPA.test-" + Http.RandomId();
        var verify = new JObject { ["product_id"] = "coins_1000", ["purchase_token"] = "test-" + Http.RandomId(), ["order_id"] = order };
        (s, j) = await Http.Send("POST", "/store/play/verify", verify, ta);
        var bought = Purchase.From(j);
        Console.WriteLine($"INFO POST /store/play/verify -> {s} {j?.ToString(Newtonsoft.Json.Formatting.None)}");
        if (s == 200)
        {
            check(bought.GrantedCoins == 1000 && bought.Wallet.Coins >= 1000, $"store verify -> Purchase (+{bought.GrantedCoins}, wallet {bought.Wallet.Coins})");
            (s, j) = await Http.Send("POST", "/store/play/verify", verify, ta);
            check(s == 200 && Purchase.From(j).Wallet.Coins == bought.Wallet.Coins, "store verify replay grants nothing twice");
            (s, j) = await Http.Send("POST", "/shop/buy", new JObject { ["item_id"] = "striker.ember", ["idempotency_key"] = "k1" }, ta);
            var p1 = Purchase.From(j);
            (s, j) = await Http.Send("POST", "/shop/buy", new JObject { ["item_id"] = "striker.ember", ["idempotency_key"] = "k1" }, ta);
            check(s == 200 && Purchase.From(j).Wallet.Coins == p1.Wallet.Coins && p1.Inventory.Contains("striker.ember"), $"shop buy + replayed key -> charged once ({p1.Wallet.Coins} left)");
        }
        (s, j) = await Http.Send("POST", "/ads/ticket", new JObject { ["reward"] = "coins" }, ta);
        Console.WriteLine($"INFO POST /ads/ticket -> {s} {j?.ToString(Newtonsoft.Json.Formatting.None)}");
        if (s == 200)
        {
            var t = AdTicket.From(j);
            string q = SsvQuery(t.Ticket, "coins", user.PublicId);
            (s, j) = await Http.Send("GET", "/ads/ssv?" + q);
            Console.WriteLine($"INFO GET /ads/ssv -> {s} {j?.ToString(Newtonsoft.Json.Formatting.None)} (200 credited needs ADS_SSV_MODE=insecure-dev)");
        }
    }

    // Same as DevSsv.Query (FakeAdNetwork.cs, which needs UnityEngine).
    static string SsvQuery(string ticket, string reward, string userId) =>
        "ad_network=5450213213286189855&ad_unit=fake-rewarded&custom_data=" + Uri.EscapeDataString(ticket) +
        "&reward_amount=1&reward_item=" + reward + "&timestamp=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() +
        "&transaction_id=" + Http.RandomId() + "&user_id=" + Uri.EscapeDataString(userId) + "&signature=fake&key_id=0";
}
