// Stand-in progression and career services for building and capturing the
// screens before the real ones exist. They are installed only in editor and
// development builds, only when nothing else has set the service, and only
// at the last moment (the first home screen), so a real service registered
// at start-up always takes over. A release build never shows invented data:
// screens there simply hide what they cannot fill.
using System;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using UnityEngine;

namespace Carrom.Game.UI.Dev
{
    public static class DevServices
    {
        /// <summary>True once a fake has been installed (so screens may also show a fake wallet).</summary>
        public static bool Active { get; private set; }

        /// <summary>The coins and room cards shown when no server wallet has been seen (dev only).</summary>
        public static long Coins = 12450, RoomCards = 3;

        public static void Ensure()
        {
            if (!Debug.isDebugBuild) return;
            try
            {
                if (Progress.Service == null)
                {
                    Progress.Service = new FakeProgression();
                    Active = true;
                    Debug.Log("[carrom] dev: FakeProgression installed (no progression service was set)");
                }
                if (CareerMode.Service == null)
                {
                    CareerMode.Service = new FakeCareer();
                    Active = true;
                    Debug.Log("[carrom] dev: FakeCareer installed (no career service was set)");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[carrom] dev services failed to start: {e.Message}");
            }
        }
    }

    /// <summary>
    /// What the top bar shows for coins and room cards: the last wallet the server sent,
    /// or the dev wallet while fakes are active. -1 means unknown (shown as a dash).
    /// </summary>
    public static class WalletView
    {
        public static long Coins => Economy.LastWallet?.Coins ?? (DevServices.Active ? DevServices.Coins : -1);
        public static long RoomCards => Economy.LastWallet?.RoomCards ?? (DevServices.Active ? DevServices.RoomCards : -1);

        /// <summary>Call refresh whenever the wallet changes while owner is on screen.</summary>
        public static void Bind(UnityEngine.UIElements.VisualElement owner, Action refresh)
        {
            Action<Wallet> handler = _ => refresh();
            owner.RegisterCallback<UnityEngine.UIElements.AttachToPanelEvent>(_ => Economy.WalletChanged += handler);
            owner.RegisterCallback<UnityEngine.UIElements.DetachFromPanelEvent>(_ => Economy.WalletChanged -= handler);
        }
    }
}
