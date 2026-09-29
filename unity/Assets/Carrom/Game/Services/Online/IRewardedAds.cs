// Rewarded ads. The server, not the client, grants the reward: the client
// asks for a ticket, passes it to the ad network as server-side-verification
// custom data, and the network calls the server back when the ad was watched.
// The client learns of the credit from a wallet_update on the socket (or by
// reading the wallet), never from the ad SDK's own "rewarded" callback.
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    public static class AdRewards
    {
        public const string Coins = "coins";
        public const string RoomCard = "room_card";
    }

    public interface IRewardedAds
    {
        /// <summary>An ad can be shown now (loaded, and ads are switched on).</summary>
        bool IsReady { get; }

        /// <summary>
        /// Gets a ticket for <paramref name="reward"/> (AdRewards.Coins or
        /// AdRewards.RoomCard), shows an ad, and waits for the reward to be
        /// credited. True when the player earned it. Main thread.
        /// </summary>
        Awaitable<bool> Show(string reward);

        /// <summary>Why the last Show returned false (friendly text), or null.</summary>
        string LastError { get; }
    }
}
