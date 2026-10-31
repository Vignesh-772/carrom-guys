// The shop: the wallet, the free things (daily bonus, coins or a room card
// for a watched ad), room cards, coin packs, and cosmetic strikers, boards
// and coin sets to buy or equip. Every purchase and reward is granted by the
// server; this screen only asks. Build() draws from data alone, so the look
// can be rendered without a network.
//
// It opened for coins on 6 October 2026: coin packs show only with the
// server's `iap` flag on. The watch-an-ad offers show where an ad can pay out
// (AdOffer.Shown): an AdMob build with a rewarded unit to load, and the
// server's `rewarded_ads` flag on; a reward is the server's, after AdMob's
// verified callback (ADR 0005). Ads show on the iPhone too (from build 10);
// coin packs do not (PlatformRules): no App Store purchase is behind them.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ShopScreen
    {
        // A real Play Billing implementation replaces this behind the same interface.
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
            AppConfigLoader.RefreshIfStale();
            app.Ui.Show(Loading("SHOP", "Opening the shop…", app.GoHome));
            if (!await OnlineScreens.SignIn(app))
            {
                app.GoHome();
                return;
            }
            await Render(app);
        }

        /// <summary>A buy or equip button pressed (the server's answer comes after): what players reach for.</summary>
        static void Intent(string kind, string itemId, bool owned) =>
            Analytics.Event(EventNames.PurchaseIntent, ("kind", kind), ("item_id", itemId), ("action", owned ? "equip" : "buy"));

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
            var prices = new Dictionary<string, string>();
            try
            {
                me = await Session.Shared.Me();
                catalog = await Economy.Shared.Catalog();
                // The store's own localised prices (Play Billing); a pack without one just says BUY.
                foreach (var p in await Store.Products())
                    if (!string.IsNullOrEmpty(p.Price)) prices[p.ProductId] = p.Price;
            }
            catch (Exception e)
            {
                app.Ui.Toast(Friendly.Error(e, "shop.load"));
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
                    app.Ui.Toast(Friendly.Error(e, "shop.action"));
                }
                await Render(app);
            }

            void WatchAd(string reward)
            {
                // A second tap while an ad loads, plays or is being credited does nothing.
                if (RewardedAds.Shared.Busy) return;
                Act(async () => { await AdOffer.Watch(app, reward, AdPlacements.Shop); });
            }

            var actions = new Actions
            {
                Back = app.GoHome,
                Daily = () => Act(async () =>
                {
                    await Economy.Shared.ClaimDaily();
                    app.Ui.Toast("Daily reward collected!");
                }),
                AdCoins = () => WatchAd(AdRewards.Coins),
                AdCard = () => WatchAd(AdRewards.RoomCard),
                BuyCard = () => Act(async () =>
                {
                    Intent("room_card", "room_card", owned: false);
                    await Economy.Shared.BuyRoomCards(1, Guid.NewGuid().ToString("N"));
                }),
                BuyPack = product => Act(async () =>
                {
                    Intent("coin_pack", product.ProductId, owned: false);
                    var result = await Store.Buy(product.ProductId);
                    if (!result.Success && !result.Cancelled) app.Ui.Toast(result.Error ?? "Purchase failed");
                }),
                Item = (it, owned) => Act(async () =>
                {
                    Intent(it.Slot, it.Id, owned);
                    if (!owned) await Economy.Shared.BuyItem(it.Id, Guid.NewGuid().ToString("N"));
                    await Economy.Shared.Equip(it.Slot, it.Id);
                }),
            };
            // AdOffer.Shown also asks PlatformRules.RewardedAds, where a store's rule would close them.
            bool showAds = AdOffer.Shown;
            app.Ui.Show(Build(me, catalog, actions, prices, showAds: showAds,
                showPacks: AppConfig.Current.Flag("iap") && PlatformRules.CoinPacks), "shop");
            if (showAds)
            {
                AdFunnel.Report(AdFunnel.OfferShown, AdRewards.Coins, AdPlacements.Shop);
                AdFunnel.Report(AdFunnel.OfferShown, AdRewards.RoomCard, AdPlacements.Shop);
                // So WATCH plays at once; the shop is a menu, never a match.
                RewardedAds.Shared.Preload();
            }
        }

        /// <summary>
        /// The whole shop from a wallet, an inventory and the catalog; <paramref name="prices"/> are
        /// the store's localised prices by product id (a pack without one shows BUY).
        /// </summary>
        public static VisualElement Build(MeInfo me, Catalog catalog, Actions act, IReadOnlyDictionary<string, string> prices = null,
            bool showAds = true, bool showPacks = true)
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
            RoomCardClock.HangUnder(cards);
            wallet.Add(cards);
            body.Add(wallet);

            body.Add(Page.Section("FREE", "redeem"));
            var free = Ui.Row();
            free.style.alignItems = Align.Stretch;
            free.style.justifyContent = Justify.SpaceBetween;
            free.Add(Offer("chest_ready", null, "Daily bonus", "Once a day", "CLAIM", Ui.Look.Claim, act.Daily));
            if (showAds)
            {
                free.Add(Offer("icon_coin", "videocam", "Free coins", "Watch an ad", "WATCH", Ui.Look.Secondary, act.AdCoins));
                free.Add(Offer("icon_card", "videocam", "Room card", "Watch an ad", "WATCH", Ui.Look.Secondary, act.AdCard));
            }
            else free.style.justifyContent = Justify.Center;
            body.Add(free);

            body.Add(Page.Section("ROOM CARDS", "confirmation_number"));
            // The catalog's price is the one charged; the served config says the same, and stands in when an older catalog leaves it out.
            body.Add(RoomCard(catalog.RoomCardPriceCoins > 0 ? catalog.RoomCardPriceCoins : AppConfig.Current.RoomCards.PriceCoins, act.BuyCard));

            if (showPacks && catalog.IapProducts.Count > 0)
            {
                body.Add(Page.Section("COIN PACKS", "savings"));
                var packs = Ui.Row();
                packs.style.flexWrap = Wrap.Wrap;
                packs.style.justifyContent = Justify.SpaceBetween;
                var sorted = catalog.IapProducts.OrderBy(p => p.Coins).ToList();
                var rates = sorted.Select(p => Rate(p, prices)).ToList();
                double baseRate = rates.FirstOrDefault(r => r > 0);
                int best = -1;
                if (rates.Count(r => r > 0) >= 2)
                    for (int i = 0; i < rates.Count; i++)
                        if (rates[i] > 0 && (best < 0 || rates[i] > rates[best])) best = i;
                for (int i = 0; i < sorted.Count; i++)
                {
                    var p = sorted[i];
                    string price = prices != null && prices.TryGetValue(p.ProductId, out var pr) ? pr : null;
                    int bonus = baseRate > 0 && rates[i] > 0 ? (int)Math.Round((rates[i] / baseRate - 1) * 100) : 0;
                    string tag = i == best ? "BEST VALUE" : Popular.Contains(p.ProductId) ? "POPULAR" : null;
                    packs.Add(Pack(p, i, price, bonus, tag, act.BuyPack));
                }
                body.Add(packs);
            }

            foreach (var kind in new[] { "striker", "board", "coin_set" })
            {
                var sold = catalog.Items.Where(i => i.Kind == kind).ToList();
                var earned = EarnedOnly(kind, sold, me.Inventory);
                if (sold.Count == 0 && earned.Count == 0) continue;
                string title = kind switch { "striker" => "STRIKERS", "board" => "BOARDS", _ => "COIN SETS" };
                string icon = kind switch { "striker" => "adjust", "board" => "grid_view", _ => "toll" };
                body.Add(Page.Section(title, icon));
                // A shelf that scrolls sideways: no half-empty rows, and the next card peeks in.
                var shelf = new HScroll();
                shelf.style.marginLeft = shelf.style.marginRight = -32;
                shelf.Content.style.paddingLeft = shelf.Content.style.paddingRight = 32;
                shelf.Content.style.paddingTop = 6;
                shelf.Content.style.paddingBottom = 20;
                foreach (var item in sold)
                {
                    bool owned = me.Inventory != null && me.Inventory.Contains(item.Id);
                    shelf.Add(ItemCard(item.Id, item.Name, owned, IsEquipped(me.Equipped, item), item.PriceCoins, null, () => act.Item?.Invoke(item, owned)));
                }
                // Things the player has won rather than bought sit on the shelf too, to equip.
                var won = (me.Inventory ?? new List<string>()).Where(id => Items.Kind(id) == kind && sold.All(s => s.Id != id)).ToList();
                foreach (var id in won)
                {
                    var item = new CatalogItem { Id = id, Kind = kind, Name = Items.Name(id), PriceCoins = 0 };
                    shelf.Add(ItemCard(id, item.Name, true, IsEquipped(me.Equipped, item), 0, null, () => act.Item?.Invoke(item, true)));
                }
                foreach (var (id, how) in earned) shelf.Add(ItemCard(id, null, false, false, 0, how, null));
                // Three or fewer fill the row between them rather than leave a hole.
                int count = sold.Count + won.Count + earned.Count;
                if (count <= 3)
                {
                    float w = (1016 - 24 * (count - 1)) / (float)count;
                    foreach (var card in shelf.Content.Children()) card.style.width = w;
                    if (shelf.Content.childCount > 0) shelf.Content[shelf.Content.childCount - 1].style.marginRight = 0;
                }
                body.Add(shelf);
            }
            Page.Enter(view);
            return view.Screen;
        }

        // Merchandising: the packs the store leads with. "Best value" is worked out from the prices.
        static readonly HashSet<string> Popular = new HashSet<string> { "coins_5000" };

        /// <summary>Coins per unit of money, from the store's localised price ("₹1,299.00" → 1299).</summary>
        static double Rate(IapProduct p, IReadOnlyDictionary<string, string> prices)
        {
            if (prices == null || !prices.TryGetValue(p.ProductId, out var price) || p.Coins <= 0) return 0;
            var digits = new string((price ?? "").Where(ch => char.IsDigit(ch) || ch == '.').ToArray());
            return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount) && amount > 0
                ? p.Coins / amount
                : 0;
        }

        /// <summary>
        /// Items of a kind that are never sold (a level reward or a career prize), with how they are
        /// won, so a shelf shows the whole set.
        /// </summary>
        static List<(string id, string how)> EarnedOnly(string kind, List<CatalogItem> sold, List<string> inventory)
        {
            var list = new List<(string, string)>();
            var soldIds = new HashSet<string>(sold.Select(i => i.Id));
            foreach (var (level, id) in Items.LevelUnlocks())
                if (Items.Kind(id) == kind && !soldIds.Contains(id) && (inventory == null || !inventory.Contains(id))) list.Add((id, $"Level {level}"));
            var career = Carrom.Game.Progression.CareerMode.Service;
            if (career != null)
                foreach (var t in career.Tiers)
                {
                    if (t.Championship == null) continue;
                    foreach (var id in t.Championship.Reward.Items)
                        if (Items.Kind(id) == kind && !soldIds.Contains(id) && (inventory == null || !inventory.Contains(id))) list.Add((id, $"{t.Name} champion"));
                }
            if (kind == "striker" && !soldIds.Contains("striker.champion") && (inventory == null || !inventory.Contains("striker.champion")) && Items.Name("striker.champion") != "Champion")
                list.Add(("striker.champion", "Champion division"));
            return list;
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
            pic.Size(170, 150);
            pic.style.alignItems = Align.Center;
            pic.style.justifyContent = Justify.Center;
            pic.Add(Kit.ImageWidth(art, art.StartsWith("chest") ? 190 : 116));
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
            card.Add(Ui.Title(title, 38, Ui.Brown, shadow: new Color(1, 1, 1, 0.6f)));
            var s = Ui.Body(sub, 28, Ui.BrownMuted, semibold: true);
            s.style.marginTop = -6;
            card.Add(s);
            var go = Ui.KitButton(button, onClick, look, null, 120, 40);
            go.style.marginTop = 16;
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
            text.Add(Ui.Title("1 room card", 50, Ui.Ink, TextAnchor.MiddleLeft));
            text.Add(Ui.Body(Ui.NoOrphan("Host a private room for friends. Charged only when the game starts."), 30, Ui.Muted, align: TextAnchor.MiddleLeft));
            card.Add(text);
            var b = Ui.SpriteButton(price.ToString("N0"), "icon_coin", buy, Ui.Look.Primary, 120, 42);
            b.style.minWidth = 230;
            b.style.marginLeft = 20;
            card.Add(b);
            return card;
        }

        static readonly string[] PackArt = { "pack_stack", "pack_pile", "pack_sack", "pack_chest" };

        static VisualElement Pack(IapProduct p, int index, string price, int bonus, string tag, Action<IapProduct> buy)
        {
            // One premium frame for every pack (gold round velvet): the art and its light grow with the value.
            var card = new Kit.Surface("panel_velvet");
            card.style.width = new Length(48.5f, LengthUnit.Percent);
            card.style.marginBottom = 30;
            card.style.paddingTop = 34;
            card.style.paddingBottom = 38;
            card.style.paddingLeft = card.style.paddingRight = 34;
            card.Content.style.alignItems = Align.Center;
            // Bigger packs, bigger piles: a stack, a heap, a sack, a chest.
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.Size(330, 250);
            art.style.alignItems = Align.Center;
            art.style.justifyContent = Justify.Center;
            float shine = 0.25f + 0.12f * Math.Min(index, 3);
            var glow = Widgets.Glow(380 + 40 * Math.Min(index, 3), Ui.Hex("#ffcf6a", shine));
            glow.style.position = Position.Absolute;
            glow.style.left = -25 - 20 * Math.Min(index, 3);
            glow.style.top = -65 - 20 * Math.Min(index, 3);
            art.Add(glow);
            string sprite = PackArt[Math.Min(index, PackArt.Length - 1)];
            art.Add(Kit.ImageWidth(sprite, sprite == "pack_chest" ? 250 : 290));
            card.Add(art);
            // Every pack reads the same way: "N coins", then what comes with it on a line of its own.
            var amount = Ui.Row().NoPick();
            amount.style.justifyContent = Justify.Center;
            amount.style.alignItems = Align.FlexEnd;
            amount.Add(Ui.Title(p.Coins.ToString("N0"), 64, Ui.Gold, shadow: Ui.Hex("#000000", 0.45f)));
            var unit = Ui.Title("coins", 36, Ui.Ink, shadow: Ui.Hex("#000000", 0.45f));
            unit.style.marginLeft = 10;
            unit.style.marginBottom = 8;
            amount.Add(unit);
            card.Add(amount);
            var extras = new List<string>();
            if (p.RoomCards > 0) extras.Add(p.RoomCards == 1 ? "+1 room card" : $"+{p.RoomCards} room cards");
            if (p.Items != null)
                foreach (var item in p.Items) extras.Add("+ " + Items.Name(item));
            var sub = Ui.Body(extras.Count > 0 ? string.Join("\n", extras) : "", 30, Ui.Ink, semibold: true);
            sub.style.marginTop = -6;
            sub.style.minHeight = 84;
            sub.style.unityTextAlign = TextAnchor.UpperCenter;
            sub.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.35f) };
            card.Add(sub);
            // Real money is green and says what it costs.
            var b = Ui.KitButton(price ?? "BUY", () => buy?.Invoke(p), Ui.Look.Claim, null, 124, 48);
            b.style.marginTop = 12;
            b.style.alignSelf = Align.Stretch;
            card.Add(b);
            if (bonus >= 5)
            {
                var burst = Kit.ImageWidth("burst", 130);
                burst.style.position = Position.Absolute;
                burst.style.left = -10;
                burst.style.top = -10;
                burst.style.alignItems = Align.Center;
                burst.style.justifyContent = Justify.Center;
                burst.style.rotate = new Rotate(new Angle(-12));
                var pct = Ui.Title($"+{bonus}%", 40, Color.white, shadow: Ui.Hex("#5a0606", 0.8f));
                pct.style.marginBottom = 6;
                burst.Add(pct);
                card.hierarchy.Add(burst);
                Tween.Pulse(burst, 0.05f, 1400);
            }
            if (tag != null) card.hierarchy.Add(CareerMap.Sash(tag, tag == "BEST VALUE" ? "gold" : "red", 230));
            return card;
        }

        /// <summary>
        /// A shelf card: the item painted from its own theme, its name, and Buy, Equip, Equipped,
        /// or (for a prize that is never sold) a lock with how it is won.
        /// </summary>
        static VisualElement ItemCard(string id, string name, bool owned, bool equipped, long price, string lockedHow, Action act)
        {
            bool locked = lockedHow != null;
            var card = new Kit.Surface(equipped ? "panel" : "card");
            card.style.width = 300;
            card.style.flexShrink = 0;
            card.style.marginRight = 24;
            card.style.paddingTop = 18;
            card.style.paddingBottom = 26;
            card.style.paddingLeft = card.style.paddingRight = 16;
            card.Content.style.alignItems = Align.Center;
            var art = Items.Art(id, 280);
            if (locked) art.style.opacity = 0.55f;
            card.Add(art);
            if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 80);
                l.style.position = Position.Absolute;
                l.style.right = 14;
                l.style.top = 196;
                card.Add(l);
            }
            var label = Ui.Body(ShortName(id, name), 30, locked ? Ui.Dim : Ui.Ink, semibold: true);
            label.style.height = 84;
            label.style.marginTop = 4;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            card.Add(label);
            VisualElement b;
            if (locked)
            {
                var chip = Ui.Row().NoPick();
                chip.style.height = 120;
                chip.style.alignSelf = Align.Stretch;
                chip.style.justifyContent = Justify.Center;
                chip.Skin("well");
                chip.Add(Ui.Icon("lock", 34, Ui.Gold));
                var how = Ui.Body(lockedHow, 28, Ui.Gold, semibold: true);
                how.style.marginLeft = 8;
                how.style.flexShrink = 1;
                chip.Add(how);
                b = chip;
            }
            else if (equipped) b = Ui.KitButton("EQUIPPED", null, Ui.Look.Disabled, "check", 120, 32);
            else if (owned) b = Ui.KitButton("EQUIP", act, Ui.Look.Cream, null, 120, 36);
            else b = Ui.SpriteButton(price.ToString("N0"), "icon_coin", act, Ui.Look.Primary, 120, 38);
            b.style.alignSelf = Align.Stretch;
            b.style.paddingLeft = b.style.paddingRight = 8;
            b.style.marginTop = 8;
            card.Add(b);
            return card;
        }

        /// <summary>"Copper" on the strikers shelf rather than "Copper Striker".</summary>
        static string ShortName(string id, string name)
        {
            string n = string.IsNullOrEmpty(name) ? Items.Name(id) : name;
            foreach (var suffix in new[] { " Striker", " Board", " Coins" })
                if (n.EndsWith(suffix) && n.Length > suffix.Length) return n.Substring(0, n.Length - suffix.Length);
            return n;
        }

        static bool IsEquipped(Equipped e, CatalogItem item) => e != null && item.Slot switch
        {
            "striker" => e.Striker == item.Id,
            "board" => e.Board == item.Id,
            _ => e.Coins == item.Id,
        };
    }
}
