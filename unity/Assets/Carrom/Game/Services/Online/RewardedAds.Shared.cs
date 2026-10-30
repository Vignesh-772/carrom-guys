// Which rewarded ads this build has, wired to the game. Android: AdMob, when
// the build carries an AdMob app id (else none). The editor, in development:
// the fake. Anywhere else, iOS included this release: none, and no offer is
// shown. A development build loads Google's test ads; against a developer's
// server it plays AdMob's callback itself, and against the live server it asks
// for no ticket at all, since nothing would ever redeem it.
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public sealed partial class RewardedAds
    {
        /// <summary>The game's rewarded ads. Tests put their own in.</summary>
        public static IRewardedAds Shared { get; set; } = Create(Debug.isDebugBuild);

        static IRewardedAds Create(bool development)
        {
            var network = NetworkFor(Application.platform, development);
            return new RewardedAds(new Wiring
            {
                Network = network,
                Unit = () => AdMobIds.RewardedUnit(development, network.AppId, ClientConfig.Current.AdMobRewardedUnitAndroid, AppConfig.Current.Ads),
                User = () => Session.Shared.User,
                Ticket = reward => Economy.Shared.AdTicket(reward),
                Wallet = () => Economy.Shared.Wallet(),
                Latest = () => Economy.LastWallet,
                Sleep = seconds => Awaitable.WaitForSecondsAsync(seconds),
                TestAds = () => development,
                ServerTakesTestAds = () => ServerConfig.Host != ServerConfig.ProductionHost,
                PlaySsv = DevSsv.Play,
            });
        }

        /// <summary>
        /// The ad SDK for a platform. Only the editor gets the fake, and only in development; a
        /// player build gets AdMob on Android and nothing anywhere else.
        /// </summary>
        public static IAdNetwork NetworkFor(RuntimePlatform platform, bool development)
        {
            switch (platform)
            {
                case RuntimePlatform.Android:
                    return new AndroidAdNetwork();
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.LinuxEditor:
                    return development ? new FakeAdNetwork() : (IAdNetwork)new UnavailableAdNetwork();
                default:
                    return new UnavailableAdNetwork();
            }
        }
    }
}
