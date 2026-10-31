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
        /// <summary>
        /// The sign-ins the account holds ("apple", "device", "google", "play_games"); null from a
        /// server older than link codes, which does not say.
        /// </summary>
        public List<string> Identities;
        /// <summary>Whether the account has anything a player would miss (docs/api.md, The account); null when the server does not say.</summary>
        public bool? HasProgress;
        /// <summary>Tournament rooms this player has won; 0 from servers before tournaments, which leave it out.</summary>
        public int TournamentTrophies;

        public static MeInfo From(JToken t) => new MeInfo
        {
            User = UserInfo.From(t?["user"]),
            Wallet = Wallet.From(t?["wallet"]),
            Inventory = Models.Strings(t?["inventory"]),
            Equipped = Equipped.From(t?["equipped"]),
            Identities = t?["identities"] is JArray ? Models.Strings(t["identities"]) : null,
            HasProgress = t?["has_progress"]?.Type == JTokenType.Boolean ? (bool)t["has_progress"] : (bool?)null,
            TournamentTrophies = Models.Count(t?["tournament_trophies"]),
        };
    }

    /// <summary>An account as a link code's check describes it: the code's, or the one this phone holds.</summary>
    public sealed class LinkAccount
    {
        public string PublicId;
        public string Name;
        /// <summary>Null when none was chosen.</summary>
        public string Avatar;
        public int Level = 1;
        public long Coins;
        public bool HasProgress;
        public List<string> Identities = new List<string>();

        public static LinkAccount From(JToken t) => t == null || t.Type != JTokenType.Object ? null : new LinkAccount
        {
            PublicId = (string)t["public_id"],
            Name = (string)t["name"],
            Avatar = t["avatar"]?.Type == JTokenType.String ? (string)t["avatar"] : null,
            Level = (int)Math.Max(1, Math.Min(int.MaxValue, RoomCardRules.Num(t["level"]) ?? 1)),
            Coins = RoomCardRules.Num(t["coins"]) ?? 0,
            HasProgress = t["has_progress"]?.Type == JTokenType.Boolean && (bool)t["has_progress"],
            Identities = Models.Strings(t["identities"]),
        };

        public bool Holds(string provider) => Identities.Contains(provider);
    }

    /// <summary>POST /auth/link-code: the code, shown on this phone only.</summary>
    public sealed class LinkCodeIssued
    {
        public string Code;
        public DateTime ExpiresAt;
        /// <summary>Seconds the code lives from the answer. The countdown runs from this, not from the phone's clock.</summary>
        public long ExpiresIn = LinkCode.LifetimeSeconds;

        public static LinkCodeIssued From(JToken t) => new LinkCodeIssued
        {
            Code = (string)t?["code"],
            ExpiresAt = Models.Time(t?["expires_at"]),
            ExpiresIn = RoomCardRules.Num(t?["expires_in"]) ?? LinkCode.LifetimeSeconds,
        };
    }

    /// <summary>GET /auth/link-code: how the newest code this account made is doing.</summary>
    public sealed class LinkCodeState
    {
        public const string None = "none", Live = "live", Used = "used", Expired = "expired", Cancelled = "cancelled", Locked = "locked";

        public string Status = None;
        public DateTime? ExpiresAt;
        public DateTime? UsedAt;
        /// <summary>The redeeming phone's "android" or "ios", or null.</summary>
        public string Platform;

        public static LinkCodeState From(JToken t) => new LinkCodeState
        {
            Status = (string)t?["status"] ?? None,
            ExpiresAt = Models.OptionalTime(t?["expires_at"]),
            UsedAt = Models.OptionalTime(t?["used_at"]),
            Platform = t?["platform"]?.Type == JTokenType.String ? (string)t["platform"] : null,
        };
    }

    /// <summary>POST /auth/link-code/check: whose the code is, and what this phone would leave behind.</summary>
    public sealed class LinkCodeCheck
    {
        /// <summary>The code's account.</summary>
        public LinkAccount Account;
        public DateTime? ExpiresAt;
        /// <summary>The account this phone holds (the Bearer's), or null when it sent none.</summary>
        public LinkAccount Current;
        public bool SameAccount;
        /// <summary>Current is another account with progress: the redeem must name it in leave_behind.</summary>
        public bool LeaveBehindRequired;

        public static LinkCodeCheck From(JToken t) => new LinkCodeCheck
        {
            Account = LinkAccount.From(t?["account"]),
            ExpiresAt = Models.OptionalTime(t?["expires_at"]),
            Current = LinkAccount.From(t?["current"]),
            SameAccount = t?["same_account"]?.Type == JTokenType.Boolean && (bool)t["same_account"],
            LeaveBehindRequired = t?["leave_behind_required"]?.Type == JTokenType.Boolean && (bool)t["leave_behind_required"],
        };
    }

    /// <summary>What a redeem attached to the account, besides the session it issued.</summary>
    public sealed class LinkRedeemed
    {
        /// <summary>The providers this request's identities now give the account, counting any it held already.</summary>
        public List<string> Attached = new List<string>();
        /// <summary>Each identity that was not attached, with the code its own link would have answered.</summary>
        public List<(string Provider, string Reason)> NotAttached = new List<(string, string)>();

        public static LinkRedeemed From(JToken t)
        {
            var r = new LinkRedeemed { Attached = Models.Strings(t?["attached"]) };
            if (t?["not_attached"] is JArray missing)
                foreach (var m in missing)
                    if (m is JObject o && o["provider"]?.Type == JTokenType.String)
                        r.NotAttached.Add(((string)o["provider"], o["reason"]?.Type == JTokenType.String ? (string)o["reason"] : null));
            return r;
        }

        /// <summary>The provider's identity stayed with another account (identity_taken).</summary>
        public bool TakenElsewhere(string provider) => NotAttached.Any(n => n.Provider == provider && n.Reason == ErrorCodes.IdentityTaken);
    }

    /// <summary>A 410 account_deleted: the account a sign-in found waiting to be deleted.</summary>
    public sealed class DeletedAccount
    {
        public string PublicId;
        public string Name;
        /// <summary>When the hourly sweep erases it; default when the server did not say.</summary>
        public DateTime EraseAt;

        public static DeletedAccount From(ApiException e) => e == null || e.Code != ErrorCodes.AccountDeleted ? null : new DeletedAccount
        {
            PublicId = e.Body?["public_id"]?.Type == JTokenType.String ? (string)e.Body["public_id"] : null,
            Name = e.Body?["name"]?.Type == JTokenType.String ? (string)e.Body["name"] : null,
            EraseAt = Models.Time(e.Body?["erase_at"]),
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
        public const string Friendly = "friendly", Tournament = "tournament";

        public string RoomId;
        public string Code;
        public DateTime ExpiresAt;
        /// <summary>"friendly" or "tournament"; null from servers before tournament rooms, whose rooms are all friendly.</summary>
        public string Kind;

        public bool IsTournament => Kind == Tournament;

        public static RoomInfo From(JToken t) => new RoomInfo
        {
            RoomId = (string)t?["room_id"],
            Code = (string)t?["code"],
            ExpiresAt = Models.Time(t?["expires_at"]),
            Kind = t?["kind"]?.Type == JTokenType.String ? (string)t["kind"] : null,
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

        /// <summary>A count: a whole number from 0 up, and 0 for anything else (absent, null, negative, text).</summary>
        public static int Count(JToken t)
        {
            long? n = RoomCardRules.Num(t);
            return n == null || n < 0 ? 0 : (int)Math.Min(int.MaxValue, n.Value);
        }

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
