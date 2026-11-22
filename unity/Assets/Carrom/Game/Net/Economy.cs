// Coins, room cards, cosmetics, rooms, ads and store receipts over REST. Every
// call is authenticated through the Session (refresh-and-retry on 401).
//
// Money-moving calls take an idempotency key. Make one per player intent (one
// tap of "Buy") and reuse it for retries of that intent: a replayed key
// returns the first result and never charges twice.
using System;
using Carrom.Core;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class Economy
    {
        static Economy _shared;
        public static Economy Shared => _shared ??= new Economy(Session.Shared);

        /// <summary>The last wallet seen, from any answer or a socket wallet_update.</summary>
        public static Wallet LastWallet { get; private set; }

        /// <summary>Raised (main thread) whenever a newer wallet is known.</summary>
        public static event Action<Wallet> WalletChanged;

        readonly Session _session;

        public Economy(Session session) => _session = session;

        public static string NewIdempotencyKey() => Guid.NewGuid().ToString("N");

        /// <summary>Records a wallet from anywhere (a REST answer, the socket) and tells listeners.</summary>
        public static void Publish(Wallet wallet)
        {
            if (wallet == null) return;
            LastWallet = wallet;
            WalletChanged?.Invoke(wallet);
        }

        /// <summary>
        /// The counts from the socket's wallet_update, which carries no next_card_at (the
        /// wire is core-rs's and has only coins and room cards). A refill clock already
        /// running stays known while the player still holds none; spending the last card
        /// starts one, and only GET /wallet says when it ends, so that is asked once.
        /// </summary>
        public static void PublishCounts(long coins, long roomCards)
        {
            var last = LastWallet;
            var wallet = new Wallet { Coins = coins, RoomCards = roomCards };
            if (roomCards <= 0 && last != null && last.RoomCards <= 0) wallet.NextCardAt = last.NextCardAt;
            Publish(wallet);
            if (roomCards <= 0 && wallet.NextCardAt == null) Shared.RefreshWalletQuietly();
        }

        DateTime _lastQuietRefresh;

        /// <summary>
        /// GET /wallet when signed in, at most every 20 seconds, never throwing: for a
        /// refill countdown that has run out, or a clock the socket could not report.
        /// </summary>
        public async void RefreshWalletQuietly(bool force = false)
        {
            if (!_session.HasStoredSession || (!force && DateTime.UtcNow - _lastQuietRefresh < TimeSpan.FromSeconds(20))) return;
            _lastQuietRefresh = DateTime.UtcNow;
            try
            {
                await Wallet();
            }
            catch (Exception e)
            {
                Debug.Log($"[carrom] wallet refresh skipped: {e.Message}");
            }
        }

        /// <summary>GET /app-config: flags, economy numbers, room-card rules, update policy. No sign-in needed.</summary>
        public static async Awaitable<JObject> AppConfig() => (JObject)await Api.Get(
            $"/app-config?platform={Api.Q(ServerConfig.Platform)}&build={ServerConfig.Build}");

        public async Awaitable<Wallet> Wallet()
        {
            var wallet = Net.Wallet.From(await _session.Authed("GET", "/wallet"));
            Publish(wallet);
            return wallet;
        }

        public async Awaitable<Catalog> Catalog() => Net.Catalog.From(await _session.Authed("GET", "/catalog"));

        /// <summary>Buys one cosmetic. 402 insufficient_funds, 409 already_owned.</summary>
        public async Awaitable<Purchase> BuyItem(string itemId, string idempotencyKey)
        {
            var body = new JObject { ["item_id"] = itemId, ["idempotency_key"] = Key(idempotencyKey) };
            return Bought(Purchase.From(await _session.Authed("POST", "/shop/buy", body)));
        }

        /// <summary>Buys room cards with coins. 402 insufficient_funds.</summary>
        public async Awaitable<Purchase> BuyRoomCards(int count, string idempotencyKey)
        {
            var body = new JObject { ["room_cards"] = count, ["idempotency_key"] = Key(idempotencyKey) };
            return Bought(Purchase.From(await _session.Authed("POST", "/shop/buy", body)));
        }

        /// <summary>slot is "striker", "board" or "coins" (see CatalogItem.Slot). 409 not_owned.</summary>
        public async Awaitable<Equipped> Equip(string slot, string itemId)
        {
            var body = new JObject { ["slot"] = slot, ["item_id"] = itemId };
            var equipped = Equipped.From((await _session.Authed("POST", "/shop/equip", body))?["equipped"]);
            if (this == Shared) Cosmetics.Adopt(equipped);
            return equipped;
        }

        /// <summary>The daily bonus. 409 already_claimed once per UTC day.</summary>
        public async Awaitable<DailyClaim> ClaimDaily()
        {
            var claim = DailyClaim.From(await _session.Authed("POST", "/daily/claim", new JObject()));
            Publish(claim.Wallet);
            return claim;
        }

        /// <summary>A private room. Needs a room card (402 no_room_cards); it is charged at the first start.</summary>
        public async Awaitable<RoomInfo> CreateRoom(int seats, Mode mode)
        {
            var body = new JObject { ["seats"] = seats, ["mode"] = CoreJson.ModeName(mode) };
            return RoomInfo.From(await _session.Authed("POST", "/rooms", body));
        }

        /// <summary>
        /// A tournament room for 3 to 8 (docs/api.md, Tournament rooms). Free to make: the host's
        /// one card is taken when the tournament starts. 400 bad_seats, 403 feature_disabled.
        /// A server from before tournaments ignores the kind and makes a friendly room, so the
        /// answer's own kind is what says whether it is one.
        /// </summary>
        public async Awaitable<RoomInfo> CreateTournament(int seats, Mode mode)
        {
            var body = new JObject { ["seats"] = seats, ["mode"] = CoreJson.ModeName(mode), ["kind"] = RoomInfo.Tournament };
            return RoomInfo.From(await _session.Authed("POST", "/rooms", body));
        }

        /// <summary>
        /// 404 no_such_room, 409 room_full, 409 already_playing; for a tournament room also
        /// 409 tournament_started and 403 feature_disabled. The answer's kind says which room it is.
        /// </summary>
        public async Awaitable<RoomInfo> JoinRoom(string code)
        {
            var body = new JObject { ["code"] = (code ?? "").Trim().ToUpperInvariant() };
            return RoomInfo.From(await _session.Authed("POST", "/rooms/join", body));
        }

        /// <summary>The host closes the room; anyone else leaves it.</summary>
        public async Awaitable DeleteRoom(string roomId)
        {
            await _session.Authed("DELETE", "/rooms/" + Uri.EscapeDataString(roomId));
        }

        /// <summary>The host hands the room to a member. 403 not_host.</summary>
        public async Awaitable SetRoomHost(string roomId, string publicId)
        {
            await _session.Authed("POST", "/rooms/" + Uri.EscapeDataString(roomId) + "/host", new JObject { ["public_id"] = publicId });
        }

        /// <summary>
        /// A token for the room's voice. 404 no_such_room (not a member), 403 voice_not_permitted
        /// (under 13), 403 feature_disabled, 503 voice_not_configured.
        /// </summary>
        public async Awaitable<RoomVoiceGrant> RoomVoice(string roomId) =>
            RoomVoiceGrant.From(await _session.Authed("POST", "/rooms/" + Uri.EscapeDataString(roomId) + "/voice", new JObject()));

        /// <summary>A ticket for one rewarded ad: reward is "coins" or "room_card". 429 ad_cap_reached.</summary>
        public async Awaitable<AdTicket> AdTicket(string reward)
        {
            var body = new JObject { ["reward"] = reward };
            return Net.AdTicket.From(await _session.Authed("POST", "/ads/ticket", body));
        }

        /// <summary>Hands a Google Play purchase to the server, which grants it once per order id.</summary>
        public async Awaitable<Purchase> VerifyPlayPurchase(string productId, string purchaseToken, string orderId)
        {
            var body = new JObject { ["product_id"] = productId, ["purchase_token"] = purchaseToken, ["order_id"] = orderId };
            return Bought(Purchase.From(await _session.Authed("POST", "/store/play/verify", body)));
        }

        static string Key(string key) => string.IsNullOrWhiteSpace(key) ? NewIdempotencyKey() : key;

        static Purchase Bought(Purchase p)
        {
            Publish(p.Wallet);
            return p;
        }
    }
}
