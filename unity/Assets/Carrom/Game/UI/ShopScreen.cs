// The shop: wallet, daily reward, free coins or a room card for a watched
// ad, coin and room-card packs, and cosmetic strikers, boards and coin sets.
// Every purchase and reward is granted by the server; this screen only asks.
using System;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services.Online;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ShopScreen
    {
        // Real AdMob / Unity IAP implementations replace these behind the same interfaces.
        static readonly IRewardedAds Ads = new FakeRewardedAds();
        static readonly IStore Store = new FakeStore();

        public static async Awaitable Open(App app)
        {
            app.Ui.Show(Ui.Column(Ui.Text("Opening the shop…", 48)).Grow());
            if (!await OnlineScreens.SignIn(app))
            {
                app.GoHome();
                return;
            }
            await Render(app);
        }

        static async Awaitable Render(App app)
        {
            MeInfo me;
            Catalog catalog;
            try
            {
                me = await Session.Shared.Me();
                catalog = await Economy.Shared.Catalog();
            }
            catch (Exception e)
            {
                app.Ui.Toast(Friendly.Error(e));
                app.GoHome();
                return;
            }

            var sheet = Ui.Sheet();
            sheet.style.top = 0;
            var scroll = new ScrollView(ScrollViewMode.Vertical).Grow();
            sheet.Add(Ui.Text("Shop", 60, bold: true));
            sheet.Add(Ui.Text($"Coins {me.Wallet.Coins:N0}   ·   Room cards {me.Wallet.RoomCards}", 40, Ui.Accent, bold: true));
            sheet.Add(scroll);

            async void Act(Func<Awaitable> action)
            {
                try
                {
                    await action();
                }
                catch (Exception e)
                {
                    app.Ui.Toast(Friendly.Error(e));
                }
                await Render(app);
            }

            scroll.Add(Section("Free"));
            scroll.Add(Ui.Button("Daily reward", () => Act(async () =>
            {
                var claim = await Economy.Shared.ClaimDaily();
                app.Ui.Toast("Daily reward collected!");
            })));
            scroll.Add(Ui.Row(
                Ui.Button("Watch ad: coins", () => Act(async () =>
                {
                    if (!await Ads.Show(AdRewards.Coins)) app.Ui.Toast(Ads.LastError ?? "No ad right now");
                }), primary: false).Grow(),
                Ui.Button("Watch ad: room card", () => Act(async () =>
                {
                    if (!await Ads.Show(AdRewards.RoomCard)) app.Ui.Toast(Ads.LastError ?? "No ad right now");
                }), primary: false).Grow()));

            scroll.Add(Section("Room cards"));
            scroll.Add(Ui.Button($"Buy 1 room card · {catalog.RoomCardPriceCoins} coins", () => Act(async () =>
            {
                await Economy.Shared.BuyRoomCards(1, Guid.NewGuid().ToString("N"));
            }), primary: false));

            if (catalog.IapProducts.Count > 0)
            {
                scroll.Add(Section("Packs"));
                foreach (var p in catalog.IapProducts)
                {
                    var product = p;
                    scroll.Add(Ui.Button(PackLabel(product), () => Act(async () =>
                    {
                        var result = await Store.Buy(product.ProductId);
                        if (!result.Success && !result.Cancelled) app.Ui.Toast(result.Error ?? "Purchase failed");
                    }), primary: false));
                }
            }

            foreach (var group in catalog.Items.GroupBy(i => i.Kind))
            {
                scroll.Add(Section(group.Key switch { "striker" => "Strikers", "board" => "Boards", _ => "Coin sets" }));
                foreach (var item in group)
                {
                    var it = item;
                    bool owned = me.Inventory != null && me.Inventory.Contains(it.Id);
                    bool equipped = IsEquipped(me.Equipped, it);
                    string label = equipped ? $"{it.Name} · equipped" : owned ? $"{it.Name} · equip" : $"{it.Name} · {it.PriceCoins:N0} coins";
                    scroll.Add(Ui.Button(label, () => Act(async () =>
                    {
                        if (!owned) await Economy.Shared.BuyItem(it.Id, Guid.NewGuid().ToString("N"));
                        await Economy.Shared.Equip(it.Slot, it.Id);
                    }), primary: !owned && !equipped));
                }
            }
            sheet.Add(Ui.Button("Back", app.GoHome, primary: false));
            app.Ui.Show(sheet);
        }

        static string PackLabel(IapProduct p)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (p.Coins > 0) parts.Add($"{p.Coins:N0} coins");
            if (p.RoomCards > 0) parts.Add($"{p.RoomCards} room cards");
            if (p.Items != null && p.Items.Count > 0) parts.Add(p.Items.Count == 1 ? "1 item" : $"{p.Items.Count} items");
            return string.Join(" + ", parts);
        }

        static bool IsEquipped(Equipped e, CatalogItem item) => e != null && item.Slot switch
        {
            "striker" => e.Striker == item.Id,
            "board" => e.Board == item.Id,
            _ => e.Coins == item.Id,
        };

        static Label Section(string title)
        {
            var l = Ui.Text(title, 34, Ui.Muted, align: TextAnchor.MiddleLeft);
            l.style.marginTop = 28;
            return l;
        }
    }
}
