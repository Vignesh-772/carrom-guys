// The forced update: online play has moved past this build. Shown for the
// socket's 4001 (below the build floor), a REST 426, and a rules version the
// server no longer plays (4006 or a 409 rules_mismatch with this app behind).
// It says what is wrong, offers the store, and leaves the rest of the game
// open: the computer, pass and play, the Journey and the career need no update.
//
// It sits on the UI's root, above the screens, rather than in the overlay
// every screen change clears: a failed connect goes home straight after the
// refusal, and the reason to update must still be there when it does.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class UpdateScreen
    {
        public const string Title = "UPDATE NEEDED";
        public const string DefaultLine = "This version of Carrom Guys can't play online any more. Update the app to keep playing with friends. Everything else still works.";
        /// <summary>On an iPhone before the App Store link is set (ClientConfig app_store_url), there is no button to give.</summary>
        public const string NoStoreLine = "Update Carrom Guys from the App Store.";
        public const string UpdateButton = "UPDATE";
        public const string LaterButton = "Not now";

        static VisualElement _layer;
        static bool _dismissed;

        /// <summary>The update screen is up.</summary>
        public static bool Showing => _layer != null && _layer.panel != null;

        /// <summary>
        /// Where this build is updated: its Play listing on Android (and in the editor), the
        /// App Store link from ClientConfig on iOS, or null where there is none yet.
        /// </summary>
        public static string StoreUrl(string platform, string packageId, string appStoreUrl) =>
            platform == "ios"
                ? (string.IsNullOrEmpty(appStoreUrl) ? null : appStoreUrl)
                : "https://play.google.com/store/apps/details?id=" + Uri.EscapeDataString(packageId ?? "");

        static string StoreUrl() => StoreUrl(ServerConfig.Platform, Application.identifier, ClientConfig.Current.AppStoreUrl);

        /// <summary>
        /// Shows the update screen (once at a time). <paramref name="line"/> says why; null is
        /// the build floor's. With <paramref name="unlessDismissed"/>, a refusal nobody asked
        /// for (a background request's 426) does not bring it back once the player has said
        /// "Not now"; trying online again always does.
        /// </summary>
        public static void Show(string line = null, bool unlessDismissed = false)
        {
            if (Showing || (unlessDismissed && _dismissed)) return;
            var ui = App.Instance != null ? App.Instance.Ui : null;
            if (ui?.Root == null) return;
            string url = StoreUrl();
            _layer = new VisualElement { name = "update-screen" }.Fill().Bg(Ui.Scrim);
            _layer.style.justifyContent = Justify.Center;
            _layer.style.alignItems = Align.Center;
            var layer = _layer;
            void Close()
            {
                _dismissed = true;
                layer.RemoveFromHierarchy();
                if (_layer == layer) _layer = null;
            }
            layer.Add(Build(line ?? DefaultLine, url, () => Application.OpenURL(url), Close));
            ui.Root.Add(layer);
            Tween.Fade(layer, 0, 1, 160);
        }

        /// <summary>The screen's box: why, then Update (when there is a store to go to) and Not now.</summary>
        public static VisualElement Build(string line, string storeUrl, Action update, Action later)
        {
            var box = Ui.Column();
            box.AddToClassList(UiRoot.NoEntrance);
            box.style.width = 900;
            box.style.alignItems = Align.Center;

            var panel = new Kit.Surface("panel");
            panel.style.width = 860;
            panel.style.paddingTop = 112;
            panel.style.paddingBottom = 50;
            panel.style.paddingLeft = panel.style.paddingRight = 56;
            panel.style.alignItems = Align.Center;
            var ribbon = Widgets.Ribbon(Title, "red", 840, 66);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -74;
            ribbon.style.left = 10;
            panel.hierarchy.Add(ribbon);

            var medal = Ui.Icon("sync", 150, Ui.Gold);
            medal.style.marginBottom = 18;
            panel.Add(medal);
            var body = Ui.Body(line, 32, Ui.Ink);
            body.name = "update-line";
            body.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(body);
            if (storeUrl == null)
            {
                var where = Ui.Body(NoStoreLine, 30, Ui.Muted, semibold: true);
                where.style.whiteSpace = WhiteSpace.Normal;
                where.style.marginTop = 16;
                panel.Add(where);
            }

            if (storeUrl != null)
            {
                var go = Ui.KitButton(UpdateButton, update, Ui.Look.Primary, "open_in_new", 150, 54);
                go.name = "update-store";
                go.style.marginTop = 40;
                go.style.alignSelf = Align.Stretch;
                panel.Add(go);
            }
            var not = Ui.KitButton(LaterButton, later, Ui.Look.Cream, "close", 130, 42);
            not.style.marginTop = storeUrl != null ? 18 : 40;
            not.style.alignSelf = Align.Stretch;
            panel.Add(not);
            box.Add(panel);
            Tween.PopIn(panel, 0);
            return box;
        }
    }
}
