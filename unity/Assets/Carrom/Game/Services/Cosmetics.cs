// What this player has equipped (striker, board, coin set), kept on the phone so
// every mode uses it, offline ones included. The server is the record (GET /me,
// POST /shop/equip); this is its last answer, taken whenever either replies, so
// a player who equips in the shop and then plays the computer on a train sees
// the striker they chose.
//
// Opponents see only the striker: online, the server sends each player's
// striker with the match. The board and coin set are drawn on this phone alone.
//
// Pure managed code apart from PlayerPrefs; the rule for whose striker a turn
// shows is StrikerFor, so it can be tested without a table.
using System;
using Carrom.Game.Art;
using Carrom.Game.Net;
using Carrom.Game.Play;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class Cosmetics
    {
        const string StrikerKey = "cosmetics.striker", BoardKey = "cosmetics.board", CoinsKey = "cosmetics.coins";

        public static string Striker => PlayerPrefs.GetString(StrikerKey, Skins.DefaultStriker);
        public static string Board => PlayerPrefs.GetString(BoardKey, BoardThemes.Default);
        public static string Coins => PlayerPrefs.GetString(CoinsKey, Skins.DefaultCoins);

        /// <summary>Raised when what is equipped changes.</summary>
        public static event Action Changed;

        /// <summary>Takes the server's answer. A slot it left out keeps what the phone had.</summary>
        public static void Adopt(Equipped equipped)
        {
            if (equipped == null) return;
            bool changed = Set(StrikerKey, equipped.Striker, Striker) | Set(BoardKey, equipped.Board, Board) | Set(CoinsKey, equipped.Coins, Coins);
            if (!changed) return;
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Back to the classic set (the account is gone, or another one signed in).</summary>
        public static void Reset()
        {
            PlayerPrefs.DeleteKey(StrikerKey);
            PlayerPrefs.DeleteKey(BoardKey);
            PlayerPrefs.DeleteKey(CoinsKey);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        static bool Set(string key, string value, string current)
        {
            if (string.IsNullOrEmpty(value) || value == current) return false;
            PlayerPrefs.SetString(key, value);
            return true;
        }

        /// <summary>
        /// The striker a turn is played with. Online the server says, for everyone. Otherwise
        /// the phone's owner plays theirs: the viewer, or in pass-and-play (no viewer) the
        /// first seat. The computer and the other people at the phone play the classic one.
        /// </summary>
        public static string StrikerFor(SeatInfo seat, int player, int viewer, string equipped)
        {
            if (!string.IsNullOrEmpty(seat?.StrikerSkin)) return seat.StrikerSkin;
            if (seat == null || seat.Kind != SeatKind.Local) return Skins.DefaultStriker;
            bool owner = viewer >= 0 ? player == viewer : player == 0;
            return owner && !string.IsNullOrEmpty(equipped) ? equipped : Skins.DefaultStriker;
        }
    }
}
