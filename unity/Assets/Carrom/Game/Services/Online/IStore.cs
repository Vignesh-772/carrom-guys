// In-app purchases. The store takes the money; the server grants what was
// bought, once per order id, after verifying the purchase itself. The client
// never grants anything on the store's say-so.
using System.Collections.Generic;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed class StoreProduct
    {
        public string ProductId;
        /// <summary>The store's localised price ("₹99.00"), or null when unknown.</summary>
        public string Price;
        public long Coins;
        public long RoomCards;
        public List<string> Items = new List<string>();
    }

    public sealed class StoreResult
    {
        public bool Success;
        /// <summary>The player backed out; not an error to show.</summary>
        public bool Cancelled;
        /// <summary>Friendly text when it failed.</summary>
        public string Error;
        /// <summary>The server's answer when it succeeded.</summary>
        public Purchase Purchase;
    }

    public interface IStore
    {
        /// <summary>The products the server sells (catalog iap_products), with store prices when known.</summary>
        Awaitable<List<StoreProduct>> Products();

        /// <summary>Buys one product and has the server verify and grant it. Main thread.</summary>
        Awaitable<StoreResult> Buy(string productId);
    }
}
