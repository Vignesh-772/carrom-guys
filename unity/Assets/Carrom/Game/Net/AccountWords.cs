// The sentences the account's popups say about what happens to an account:
// whom a link code signs in as, what a switch leaves behind and whether it can
// come back, what deleting erases. Built here from plain data, so tests read
// them without a screen. Play Games is named only on Android and Apple only on
// an iPhone (App Store guideline 2.3.10).
using System;
using System.Globalization;

namespace Carrom.Game.Net
{
    public static class AccountWords
    {
        /// <summary>What Account > Delete says before it deletes (App Store guideline 5.1.1(v)).</summary>
        public const string DeleteWarning =
            "Your coins, room cards, items, progress and friends are erased after 24 hours, and the account leaves every phone it's on. " +
            "Sign in again before then to keep it.";

        /// <summary>"Sign in as Vicky, level 12?": the confirmation's question.</summary>
        public static string SignInAs(LinkAccount account) => $"Sign in as {account?.Name ?? "that player"}, level {account?.Level ?? 1}?";

        /// <summary>
        /// What stays behind when this phone switches, and whether it can come back: "Arjun, level 4,
        /// 1,200 coins, will no longer be on this phone. You can get it back with Play Games." Play Games
        /// is named only on Android and Apple only on an iPhone, and only when that account has it.
        /// </summary>
        public static string LeaveBehind(LinkAccount current, bool ios)
        {
            if (current == null) return "";
            string coins = current.Coins == 1 ? "1 coin" : current.Coins.ToString("N0", CultureInfo.InvariantCulture) + " coins";
            string line = $"{current.Name ?? "This phone's account"}, level {current.Level}, {coins}, will no longer be on this phone.";
            if (!ios && current.Holds(Session.PlayGamesProvider)) return line + " You can get it back with Play Games.";
            if (ios && current.Holds(Session.AppleProvider)) return line + " You can get it back with Sign in with Apple.";
            return line + " It can't be recovered.";
        }

        /// <summary>"Vicky is being deleted and will be erased in about 20 hours."</summary>
        public static string Deleted(DeletedAccount account, DateTime nowUtc)
        {
            string who = string.IsNullOrWhiteSpace(account?.Name) ? "This account" : account.Name;
            if (account == null || account.EraseAt == default) return $"{who} is being deleted.";
            double hours = (account.EraseAt - nowUtc).TotalHours;
            if (hours <= 1) return $"{who} is being deleted and will be erased within the hour.";
            return $"{who} is being deleted and will be erased in about {Math.Ceiling(hours):0} hours.";
        }
    }
}
