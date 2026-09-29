// A stand-in for Google Play Billing in development: every purchase "succeeds"
// with a purchase token starting "test-", which a server running
// STORE_MODE=fake verifies without asking Google.
//
// TODO(iap): the real implementation uses Unity IAP (com.unity.purchasing,
// Google Play Billing underneath): initialise with the catalog's product ids,
// on ProcessPurchase send the receipt's purchaseToken and orderId to
// Economy.VerifyPlayPurchase, and confirm (ConfirmPendingPurchase) only after
// the server answers, so an unverified purchase is retried on the next launch.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed class FakeStore : IStore
    {
        readonly Economy _economy;

        public FakeStore() : this(Economy.Shared)
        {
        }

        public FakeStore(Economy economy) => _economy = economy;

        public async Awaitable<List<StoreProduct>> Products()
        {
            var catalog = await _economy.Catalog();
            return catalog.IapProducts.Select(p => new StoreProduct
            {
                ProductId = p.ProductId,
                Price = null,
                Coins = p.Coins,
                RoomCards = p.RoomCards,
                Items = p.Items,
            }).ToList();
        }

        public async Awaitable<StoreResult> Buy(string productId)
        {
            string id = Guid.NewGuid().ToString("N");
            string token = "test-" + id;
            string orderId = "GPA.test-" + id;
            try
            {
                var purchase = await _economy.VerifyPlayPurchase(productId, token, orderId);
                return new StoreResult { Success = true, Purchase = purchase };
            }
            catch (Exception e)
            {
                Debug.LogWarning("[store] fake purchase failed: " + e.Message);
                return new StoreResult { Success = false, Error = Friendly.Error(e) };
            }
        }
    }
}
