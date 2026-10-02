// The shop: the wallet, the free things (daily bonus, coins or a room card
// for a watched ad), room cards, coin packs, and cosmetic strikers, boards
// and coin sets to buy or equip. Every purchase and reward is granted by the
// server; this screen only asks. Build() draws from data alone, so the look
// can be rendered without a network.
using System;
using System.Collections.Generic;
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

        /// <summary>What the shop's buttons do (Render wires them to the economy).</summary>
        public sealed class Actions
        {
            public Action Back, Daily, AdCoins, AdCard, BuyCard;
            public Action<IapProduct> BuyPack;
            /// <summary>Buy (when not owned) and equip.</summary>
            public Action<CatalogItem, bool> Item;
        }

        public static async Awaitable Open(App app)
        {
            app.Ui.Show(Loading("SHOP", "Opening the shop…", app.GoHome));
            if (!await OnlineScreens.SignIn(app))
            {
                app.GoHome();
                return;
            }
            await Render(app);
        }

        /// <summary>A page with a turning striker while something loads.</summary>
        public static VisualElement Loading(string title, string text, Action back)
        {
            var view = Page.Build(title, back, null, null, scroll: false);
            view.Body.style.justifyContent = Justify.Center;
            view.Body.style.alignItems = Align.Center;
            var striker = Kit.ImageWidth("striker", 220);
            Tween.Spin(striker, 240);
            view.Body.Add(striker);
            var label = Ui.Title(text, 50, Ui.Ink);
            label.style.marginTop = 30;
            view.Body.Add(label);
            view.Body.style.paddingBottom = Page.HeaderHeight;
            return view.Screen;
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

            var actions = new Actions
            {
                Back = app.GoHome,
                Daily = () => Act(async () =>
                {
                    await Economy.Shared.ClaimDaily();
                    app.Ui.Toast("Daily reward collected!");
                }),
                AdCoins = () => Act(async () =>
                {
                    if (!await Ads.Show(AdRewards.Coins)) app.Ui.Toast(Ads.LastError ?? "No ad right now");
                }),
                AdCard = () => Act(async () =>
                {
                    if (!await Ads.Show(AdRewards.RoomCard)) app.Ui.Toast(Ads.LastError ?? "No ad right now");
                }),
                BuyCard = () => Act(async () => { await Economy.Shared.BuyRoomCards(1, Guid.NewGuid().ToString("N")); }),
                BuyPack = product => Act(async () =>
                {
                    var result = await Store.Buy(product.ProductId);
                    if (!result.Success && !result.Cancelled) app.Ui.Toast(result.Error ?? "Purchase failed");
                }),
                Item = (it, owned) => Act(async () =>
                {
                    if (!owned) await Economy.Shared.BuyItem(it.Id, Guid.NewGuid().ToString("N"));
                    await Economy.Shared.Equip(it.Slot, it.Id);
                }),
            };
            app.Ui.Show(Build(me, catalog, actions));
        }

        /// <summary>The whole shop from a wallet, an inventory and the catalog.</summary>
        public static VisualElement Build(MeInfo me, Catalog catalog, Actions act)
        {
            var view = Page.Build("SHOP", act.Back, BottomNav.Tab.Shop);
            var body = view.Body;

            var wallet = Ui.Row().NoPick();
            wallet.style.justifyContent = Justify.Center;
            wallet.style.marginBottom = 6;
            var coins = Widgets.CurrencyPill("coin", me.Wallet?.Coins ?? 0, null, out _, 330);
            wallet.Add(coins);
            var cards = Widgets.CurrencyPill("card", me.Wallet?.RoomCards ?? 0, null, out _, 220);
            cards.style.marginLeft = 70;
            wallet.Add(cards);
            body.Add(wallet);

            body.Add(Page.Section("FREE", "redeem"));
            var free = Ui.Row();
            free.style.alignItems = Align.Stretch;
            free.style.justifyContent = Justify.SpaceBetween;
            free.Add(Offer("chest", null, "Daily bonus", "Once a day", "CLAIM", Ui.Look.Claim, act.Daily));
            free.Add(Offer("icon_coin", "videocam", "Free coins", "Watch a short ad", "WATCH", Ui.Look.Secondary, act.AdCoins));
            free.Add(Offer("icon_card", "videocam", "Room card", "Watch a short ad", "WATCH", Ui.Look.Secondary, act.AdCard));
            body.Add(free);

            body.Add(Page.Section("ROOM CARDS", "confirmation_number"));
            body.Add(RoomCard(catalog.RoomCardPriceCoins, act.BuyCard));

            if (catalog.IapProducts.Count > 0)
            {
                body.Add(Page.Section("COIN PACKS", "savings"));
                var packs = Ui.Row();
                packs.style.flexWrap = Wrap.Wrap;
                packs.style.justifyContent = Justify.SpaceBetween;
                int i = 0;
                foreach (var p in catalog.IapProducts) packs.Add(Pack(p, i++, act.BuyPack));
                body.Add(packs);
            }

            foreach (var group in catalog.Items.GroupBy(i => i.Kind))
            {
                string title = group.Key switch { "striker" => "STRIKERS", "board" => "BOARDS", _ => "COIN SETS" };
                string icon = group.Key switch { "striker" => "adjust", "board" => "grid_view", _ => "toll" };
                body.Add(Page.Section(title, icon));
                var grid = Ui.Row();
                grid.style.flexWrap = Wrap.Wrap;
                grid.style.justifyContent = Justify.FlexStart;
                foreach (var item in group)
                {
                    bool owned = me.Inventory != null && me.Inventory.Contains(item.Id);
                    grid.Add(ItemCard(item, owned, IsEquipped(me.Equipped, item), act.Item));
                }
                body.Add(grid);
            }
            Page.Enter(view);
            return view.Screen;
        }

        static VisualElement Offer(string art, string badge, string title, string sub, string button, Ui.Look look, Action onClick)
        {
            var card = new Kit.Surface("card_cream");
            card.style.width = new Length(32, LengthUnit.Percent);
            card.style.paddingTop = 20;
            card.style.paddingBottom = 30;
            card.style.paddingLeft = card.style.paddingRight = 18;
            card.Content.style.alignItems = Align.Center;
            var pic = new VisualElement { pickingMode = PickingMode.Ignore };
            pic.Size(150, 140);
            pic.style.alignItems = Align.Center;
            pic.style.justifyContent = Justify.Center;
            pic.Add(Kit.ImageWidth(art, art == "chest" ? 150 : 110));
            if (badge != null)
            {
                var b = Ui.IconButton(badge, null, "secondary", 64);
                b.pickingMode = PickingMode.Ignore;
                b.style.position = Position.Absolute;
                b.style.right = -4;
                b.style.bottom = -4;
                pic.Add(b);
            }
            card.Add(pic);
            card.Add(Ui.Title(title, 36, Ui.Brown, shadow: new Color(1, 1, 1, 0.6f)));
            var s = Ui.Body(sub, 22, Ui.BrownMuted, semibold: true);
            s.style.marginTop = -4;
            card.Add(s);
            var go = Ui.KitButton(button, onClick, look, null, 104, 34);
            go.style.marginTop = 18;
            go.style.alignSelf = Align.Stretch;
            go.style.paddingLeft = go.style.paddingRight = 10;
            card.Add(go);
            return card;
        }

        static VisualElement RoomCard(long price, Action buy)
        {
            var card = new Kit.Surface("card");
            card.style.paddingTop = 30;
            card.style.paddingBottom = 38;
            card.style.paddingLeft = 34;
            card.style.paddingRight = 34;
            card.Content.style.flexDirection = FlexDirection.Row;
            card.Content.style.alignItems = Align.Center;
            card.Add(Kit.ImageWidth("icon_card", 150));
            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 30;
            text.Add(Ui.Title("1 room card", 48, Ui.Ink, TextAnchor.MiddleLeft));
            text.Add(Ui.Body("Host a private room for friends. Charged only when the game starts.", 26, Ui.Muted, align: TextAnchor.MiddleLeft));
            card.Add(text);
            var b = Ui.SpriteButton(price.ToString("N0"), "icon_coin", buy, Ui.Look.Primary, 120, 40);
            b.style.minWidth = 230;
            b.style.marginLeft = 20;
            card.Add(b);
            return card;
        }

        static readonly string[] PackTiles = { "tile_teal", "tile_blue", "tile_purple", "tile_orange" };

        static VisualElement Pack(IapProduct p, int index, Action<IapProduct> buy)
        {
            var card = new Kit.Surface(PackTiles[index % PackTiles.Length]);
            card.style.width = new Length(48.5f, LengthUnit.Percent);
            card.style.marginBottom = 26;
            card.style.paddingTop = 24;
            card.style.paddingBottom = 32;
            card.style.paddingLeft = card.style.paddingRight = 26;
            card.Content.style.alignItems = Align.Center;
            var pile = new VisualElement { pickingMode = PickingMode.Ignore };
            pile.Size(220, 150);
            int count = Mathf.Clamp(2 + index, 2, 5);
            for (int i = 0; i < count; i++)
            {
                var c = Kit.ImageWidth("icon_coin", 96);
                c.style.position = Position.Absolute;
                c.style.left = 20 + i * 22 + (i % 2) * 8;
                c.style.top = 40 - i * 10 + (i % 2) * 18;
                pile.Add(c);
            }
            card.Add(pile);
            if (p.Coins > 0) card.Add(Ui.Title(p.Coins.ToString("N0"), 56, Color.white, shadow: Ui.Hex("#000000", 0.35f)));
            var extras = new List<string>();
            if (p.RoomCards > 0) extras.Add(p.RoomCards == 1 ? "+1 room card" : $"+{p.RoomCards} room cards");
            if (p.Items != null && p.Items.Count > 0) extras.Add(p.Items.Count == 1 ? "+1 item" : $"+{p.Items.Count} items");
            var sub = Ui.Body(extras.Count > 0 ? string.Join("  ", extras) : "coins", 24, new Color(1, 1, 1, 0.9f), semibold: true);
            sub.style.marginTop = -6;
            card.Add(sub);
            var b = Ui.KitButton("BUY", () => buy?.Invoke(p), Ui.Look.Primary, null, 110, 40);
            b.style.marginTop = 18;
            b.style.alignSelf = Align.Stretch;
            card.Add(b);
            return card;
        }

        static VisualElement ItemCard(CatalogItem item, bool owned, bool equipped, Action<CatalogItem, bool> act)
        {
            var card = new Kit.Surface(equipped ? "panel" : "card");
            card.style.width = new Length(31.2f, LengthUnit.Percent);
            card.style.marginRight = new Length(1.8f, LengthUnit.Percent);
            card.style.marginBottom = 24;
            card.style.paddingTop = 20;
            card.style.paddingBottom = 28;
            card.style.paddingLeft = card.style.paddingRight = 16;
            card.Content.style.alignItems = Align.Center;
            card.Add(Items.Art(item.Id, 150));
            var name = Ui.Body(string.IsNullOrEmpty(item.Name) ? Items.Name(item.Id) : item.Name, 24, Ui.Ink, semibold: true);
            name.style.height = 66;
            name.style.marginTop = 4;
            name.style.unityTextAlign = TextAnchor.MiddleCenter;
            card.Add(name);
            Button b;
            if (equipped) b = Ui.KitButton("EQUIPPED", null, Ui.Look.Disabled, "check", 96, 28);
            else if (owned) b = Ui.KitButton("EQUIP", () => act?.Invoke(item, true), Ui.Look.Cream, null, 96, 30);
            else b = Ui.SpriteButton(item.PriceCoins.ToString("N0"), "icon_coin", () => act?.Invoke(item, false), Ui.Look.Primary, 96, 32);
            b.style.alignSelf = Align.Stretch;
            b.style.paddingLeft = b.style.paddingRight = 8;
            b.style.marginTop = 8;
            card.Add(b);
            return card;
        }

        static bool IsEquipped(Equipped e, CatalogItem item) => e != null && item.Slot switch
        {
            "striker" => e.Striker == item.Id,
            "board" => e.Board == item.Id,
            _ => e.Coins == item.Id,
        };
    }
}
