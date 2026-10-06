// Small typed views of the server's REST answers, for the UI. Parsing is
// lenient: a field the server has not sent yet reads as its default, and
// fields this build does not know are ignored.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Carrom.Game.Net
{
    public sealed class UserInfo
    {
        public string Id;
        public string PublicId;
        public string Name;
        public string AgeBracket;
        public bool Guest;

        public static UserInfo From(JToken t) => t == null || t.Type != JTokenType.Object ? null : new UserInfo
        {
            Id = (string)t["id"],
            PublicId = (string)t["public_id"],
            Name = (string)t["name"],
            AgeBracket = (string)t["age_bracket"],
            Guest = (bool?)t["guest"] ?? true,
        };
    }

    public sealed class Wallet
    {
        public long Coins;
        public long RoomCards;
        /// <summary>
        /// When the next free room-card credit arrives; null while no refill is running
        /// (the server leaves next_card_at out then). With the default rules that is the
        /// top-up of a player who has run out.
        /// </summary>
        public DateTime? NextCardAt;
        /// <summary>Most recent ledger lines (GET /wallet only; empty elsewhere).</summary>
        public List<LedgerLine> Recent = new List<LedgerLine>();

        public static Wallet From(JToken t)
        {
            if (t == null || t.Type != JTokenType.Object) return new Wallet();
            var w = new Wallet { Coins = (long?)t["coins"] ?? 0, RoomCards = (long?)t["room_cards"] ?? 0, NextCardAt = Models.OptionalTime(t["next_card_at"]) };
            if (t["recent"] is JArray recent) w.Recent = recent.Select(LedgerLine.From).ToList();
            return w;
        }
    }

    public sealed class LedgerLine
    {
        public long DeltaCoins;
        public long DeltaRoomCards;
        public string Reason;
        public DateTime At;

        public static LedgerLine From(JToken t) => new LedgerLine
        {
            DeltaCoins = (long?)t["delta_coins"] ?? 0,
            DeltaRoomCards = (long?)t["delta_room_cards"] ?? 0,
            Reason = (string)t["reason"],
            At = Models.Time(t["at"]),
        };
    }

    public sealed class Equipped
    {
        public string Striker;
        public string Board;
        public string Coins;

        public static Equipped From(JToken t) => t == null || t.Type != JTokenType.Object ? new Equipped() : new Equipped
        {
            Striker = (string)t["striker"],
            Board = (string)t["board"],
            Coins = (string)t["coins"],
        };
    }

    public sealed class MeInfo
    {
        public UserInfo User;
        public Wallet Wallet;
        public List<string> Inventory;
        public Equipped Equipped;

        public static MeInfo From(JToken t) => new MeInfo
        {
            User = UserInfo.From(t?["user"]),
            Wallet = Wallet.From(t?["wallet"]),
            Inventory = Models.Strings(t?["inventory"]),
            Equipped = Equipped.From(t?["equipped"]),
        };
    }

    public sealed class CatalogItem
    {
        public string Id;
        /// <summary>"striker", "board" or "coin_set".</summary>
        public string Kind;
        public string Name;
        public long PriceCoins;

        /// <summary>The equip slot for this kind: "striker", "board" or "coins".</summary>
        public string Slot => Kind == "coin_set" ? "coins" : Kind;
    }

    public sealed class IapProduct
    {
        public string ProductId;
        public long Coins;
        public long RoomCards;
        public List<string> Items;
    }

    public sealed class Catalog
    {
        public List<CatalogItem> Items = new List<CatalogItem>();
        public long RoomCardPriceCoins;
        public List<IapProduct> IapProducts = new List<IapProduct>();

        public static Catalog From(JToken t) => new Catalog
        {
            Items = (t?["items"] as JArray)?.Select(i => new CatalogItem
            {
                Id = (string)i["id"],
                Kind = (string)i["kind"],
                Name = (string)i["name"],
                PriceCoins = (long?)i["price_coins"] ?? 0,
            }).ToList() ?? new List<CatalogItem>(),
            RoomCardPriceCoins = (long?)t?["room_card_price_coins"] ?? 0,
            IapProducts = (t?["iap_products"] as JArray)?.Select(p => new IapProduct
            {
                ProductId = (string)p["product_id"],
                Coins = (long?)p["grants"]?["coins"] ?? 0,
                RoomCards = (long?)p["grants"]?["room_cards"] ?? 0,
                Items = Models.Strings(p["grants"]?["items"]),
            }).ToList() ?? new List<IapProduct>(),
        };
    }

    /// <summary>POST /shop/buy, and the wallet/inventory part of a verified purchase.</summary>
    public sealed class Purchase
    {
        public Wallet Wallet;
        public List<string> Inventory;
        /// <summary>What was granted (store purchases only).</summary>
        public long GrantedCoins;
        public long GrantedRoomCards;
        public List<string> GrantedItems = new List<string>();

        public static Purchase From(JToken t) => new Purchase
        {
            Wallet = Wallet.From(t?["wallet"]),
            Inventory = Models.Strings(t?["inventory"]),
            GrantedCoins = (long?)t?["granted"]?["coins"] ?? 0,
            GrantedRoomCards = (long?)t?["granted"]?["room_cards"] ?? 0,
            GrantedItems = Models.Strings(t?["granted"]?["items"]),
        };
    }

    public sealed class DailyClaim
    {
        public Wallet Wallet;
        public long GrantedCoins;
        public long GrantedRoomCards;
        public DateTime NextClaimAt;

        public static DailyClaim From(JToken t) => new DailyClaim
        {
            Wallet = Wallet.From(t?["wallet"]),
            GrantedCoins = (long?)t?["granted"]?["coins"] ?? 0,
            GrantedRoomCards = (long?)t?["granted"]?["room_cards"] ?? 0,
            NextClaimAt = Models.Time(t?["next_claim_at"]),
        };
    }

    /// <summary>POST /rooms and POST /rooms/join. ExpiresAt is only set on create.</summary>
    public sealed class RoomInfo
    {
        public string RoomId;
        public string Code;
        public DateTime ExpiresAt;

        public static RoomInfo From(JToken t) => new RoomInfo
        {
            RoomId = (string)t?["room_id"],
            Code = (string)t?["code"],
            ExpiresAt = Models.Time(t?["expires_at"]),
        };
    }

    /// <summary>POST /rooms/{id}/voice: a short-lived LiveKit token for one member of that room.</summary>
    public sealed class RoomVoiceGrant
    {
        public string Url;
        public string Token;
        public string Room;

        public static RoomVoiceGrant From(JToken t) => new RoomVoiceGrant
        {
            Url = (string)t?["url"],
            Token = (string)t?["token"],
            Room = (string)t?["room"],
        };

        public bool Usable => !string.IsNullOrEmpty(Url) && !string.IsNullOrEmpty(Token);
    }

    public sealed class AdTicket
    {
        public string Ticket;
        public DateTime ExpiresAt;

        public static AdTicket From(JToken t) => new AdTicket
        {
            Ticket = (string)t?["ticket"],
            ExpiresAt = Models.Time(t?["expires_at"]),
        };
    }

    static class Models
    {
        public static List<string> Strings(JToken t) =>
            t is JArray a ? a.Select(x => (string)x).Where(x => x != null).ToList() : new List<string>();

        /// <summary>Time, or null when the field is absent, null or of any other shape. Never throws.</summary>
        public static DateTime? OptionalTime(JToken t)
        {
            if (t == null || (t.Type != JTokenType.Date && t.Type != JTokenType.String)) return null;
            var at = Time(t);
            return at == default ? (DateTime?)null : at;
        }

        /// <summary>RFC 3339 → UTC. Newtonsoft may already have parsed it as a date.</summary>
        public static DateTime Time(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return default;
            if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            return DateTimeOffset.TryParse((string)t, out var at) ? at.UtcDateTime : default;
        }
    }
}
