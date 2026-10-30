// One "Coming soon" popup for everything that is built but not open yet (the store,
// buying room cards, online quick match, tournament rooms). A dead button or a toast
// reads as broken; a designed popup reads as a promise.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ComingSoon
    {
        /// <summary>Show the popup over the current screen. <paramref name="what"/> names the feature.</summary>
        public static void Show(string what, string line = null, string icon = "schedule")
        {
            var ui = App.Instance != null ? App.Instance.Ui : null;
            if (ui == null) return;
            Action close = null;
            close = ui.Push(Build(what, line, icon, () => close?.Invoke()), "coming_soon");
            // Each tap is a vote for the feature: the demand count for what to open next.
            Analytics.Event(EventNames.ComingSoonView, ("feature", GameEvents.Slug(what)));
        }

        public static VisualElement Build(string what, string line, string icon, Action dismiss)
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
            var ribbon = Widgets.Ribbon("COMING SOON", "blue", 840, 66);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -74;
            ribbon.style.left = 10;
            panel.hierarchy.Add(ribbon);

            var medal = Ui.Icon(icon, 150, Ui.Gold);
            medal.style.marginBottom = 18;
            panel.Add(medal);
            var title = Ui.Title(what, 54, Ui.Ink);
            title.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(title);
            var body = Ui.Body(line ?? "We're putting the finishing touches on it. It opens in an update soon.", 32, Ui.Muted);
            body.style.whiteSpace = WhiteSpace.Normal;
            body.style.marginTop = 16;
            panel.Add(body);

            var ok = Ui.KitButton("GOT IT", dismiss, Ui.Look.Primary, "check", 150, 54);
            ok.style.marginTop = 40;
            panel.Add(ok);
            box.Add(panel);
            Tween.PopIn(panel, 0);
            return box;
        }
    }
}
