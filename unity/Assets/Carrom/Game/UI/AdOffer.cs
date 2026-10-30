// The watch-an-ad offers on screen, for the shop and the online lobby alike:
// whether they show, the popup that says what is happening while an ad loads
// and while its reward is on its way, and how it ended, in words. The amounts
// come from the served config, never a copy: the server is what pays them.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class AdOffer
    {
        /// <summary>
        /// Whether the offers show: a store that allows them (PlatformRules: not iOS), ads that can
        /// pay out on this phone, and the server's flag on.
        /// </summary>
        public static bool Shown => PlatformRules.RewardedAds && ShouldShow(RewardedAds.Shared, AppConfig.Current);

        public static bool ShouldShow(IRewardedAds ads, AppConfig config) => ads != null && ads.Available && config.Flag("rewarded_ads");

        /// <summary>"+50 coins" or "+1 room card", as the server pays it.</summary>
        public static string CreditLine(string reward, EconomyNumbers economy) => reward == AdRewards.RoomCard
            ? economy.AdRoomCards == 1 ? "+1 room card" : $"+{economy.AdRoomCards:N0} room cards"
            : $"+{economy.AdCoins:N0} coins";

        /// <summary>
        /// Shows an ad for <paramref name="reward"/> and says how it went. A tap while another ad
        /// is under way does nothing.
        /// </summary>
        public static async Awaitable<AdOutcome> Watch(App app, string reward, string placement)
        {
            var ads = RewardedAds.Shared;
            if (ads.Busy) return AdOutcome.Busy;
            Action close = null;
            Label line = null;
            void Progress(string text)
            {
                if (line == null) (close, line) = OpenProgress(text);
                else line.text = text;
            }
            AdOutcome outcome;
            try
            {
                outcome = await ads.Show(reward, placement, Progress);
            }
            finally
            {
                close?.Invoke();
            }
            if (outcome == AdOutcome.Credited) app.Ui.Toast(CreditLine(reward, AppConfig.Current.Economy) + "!");
            else if (outcome != AdOutcome.Busy && ads.LastError != null) app.Ui.Toast(ads.LastError, 2.6f);
            return outcome;
        }

        /// <summary>A popup with a turning striker and a line of text; nothing to tap, so nothing is pressed twice.</summary>
        static (Action close, Label line) OpenProgress(string text)
        {
            var box = PopupPanel.Build("FREE REWARD", out var content, "blue", 820, closeButton: false);
            var striker = Kit.ImageWidth("striker", 160);
            striker.style.alignSelf = Align.Center;
            Tween.Spin(striker, 240);
            content.Add(striker);
            var line = Ui.Title(text, 46, Ui.Ink);
            line.style.marginTop = 26;
            line.style.whiteSpace = WhiteSpace.Normal;
            content.Add(line);
            return (PopupPanel.Open(box, tapOutsideCloses: false), line);
        }
    }
}
