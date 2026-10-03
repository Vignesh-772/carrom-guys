// The lobby's bottom navigation: Home, Career, Training (the Journey), Shop
// and Profile. The current tab rises out of the bar on an orange-gold tile.
// Tabs open whatever screen is registered on App's hooks, so this bar never
// depends on the screens behind it.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class BottomNav
    {
        public enum Tab
        {
            Home,
            Career,
            Training,
            Shop,
            Profile,
        }

        public const float Height = 200;

        static readonly (Tab tab, string icon, string label)[] Tabs =
        {
            (Tab.Home, "home", "Home"),
            (Tab.Career, "emoji_events", "Career"),
            (Tab.Training, "school", "Training"),
            (Tab.Shop, "storefront", "Shop"),
            (Tab.Profile, "person", "Profile"),
        };

        public static VisualElement Build(Tab active)
        {
            var bar = Ui.Row();
            bar.style.height = Height;
            bar.style.flexShrink = 0;
            bar.style.alignItems = Align.FlexEnd;
            bar.style.paddingLeft = bar.style.paddingRight = 16;
            bar.style.paddingBottom = 18;
            bar.Skin("navbar");
            bar.AddToClassList(UiRoot.ChromeClass);
            foreach (var (tab, icon, label) in Tabs) bar.Add(Item(tab, icon, label, tab == active));
            return bar;
        }

        static VisualElement Item(Tab tab, string icon, string label, bool on)
        {
            var item = new Button(() =>
            {
                Feedback.Tap();
                Go(tab);
            }) { text = "" };
            item.style.backgroundColor = Color.clear;
            item.style.borderLeftWidth = item.style.borderRightWidth = item.style.borderTopWidth = item.style.borderBottomWidth = 0;
            item.style.marginLeft = item.style.marginRight = item.style.marginTop = item.style.marginBottom = 0;
            item.style.flexGrow = 1;
            item.style.flexBasis = 0;
            item.style.height = on ? 196 : 150;
            item.style.alignItems = Align.Center;
            item.style.justifyContent = Justify.Center;
            if (on)
            {
                var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                tile.style.position = Position.Absolute;
                tile.style.left = 6;
                tile.style.right = 6;
                tile.style.top = 0;
                tile.style.bottom = 6;
                tile.Skin("nav_active", 0.95f);
                item.Add(tile);
            }
            var glyph = Icons.Icon(icon, on ? 84 : 66, on ? Color.white : Ui.Dim);
            if (on) glyph.style.textShadow = new TextShadow { offset = new Vector2(0, 4), color = Ui.Hex("#8a3a00", 0.9f) };
            var text = Ui.Body(label, on ? 30 : 28, on ? Color.white : Ui.Dim, semibold: true);
            text.style.marginBottom = on ? 18 : 0;
            if (on) text.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = Ui.Hex("#8a3a00", 0.9f) };
            item.Add(glyph);
            item.Add(text);
            Tween.Pressable(item, 0.92f);
            return item;
        }

        public static void Go(Tab tab)
        {
            var app = App.Instance;
            if (app == null) return;
            switch (tab)
            {
                case Tab.Home:
                    app.GoHome();
                    break;
                case Tab.Career:
                    app.Open(App.OpenCareer, "Career");
                    break;
                case Tab.Training:
                    app.Open(App.OpenJourney, "Training");
                    break;
                case Tab.Shop:
                    app.Open(App.OpenShop, "The shop");
                    break;
                case Tab.Profile:
                    app.Open(App.OpenProfile, "Your profile");
                    break;
            }
        }
    }
}
