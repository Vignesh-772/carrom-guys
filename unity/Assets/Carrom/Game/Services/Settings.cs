// Player preferences. Local only: nothing here needs an account.
using UnityEngine;

namespace Carrom.Game.Services
{
    public enum Quality
    {
        Auto = 0,
        Low = 1,
        Medium = 2,
        High = 3,
    }

    public static class Settings
    {
        static bool Bool(string key, bool fallback) => PlayerPrefs.GetInt(key, fallback ? 1 : 0) == 1;

        static void SetBool(string key, bool value)
        {
            bool changed = !PlayerPrefs.HasKey(key) || Bool(key, !value) != value;
            PlayerPrefs.SetInt(key, value ? 1 : 0);
            PlayerPrefs.Save();
            if (changed) Analytics.Event(EventNames.SettingsChange, ("setting", key), ("value", value ? "on" : "off"));
        }

        public static bool Sound { get => Bool("sound", true); set => SetBool("sound", value); }
        public static bool Haptics { get => Bool("haptics", true); set => SetBool("haptics", value); }
        public static bool LeftHanded { get => Bool("left_handed", false); set => SetBool("left_handed", value); }
        public static bool AimGuide { get => Bool("aim_guide", true); set => SetBool("aim_guide", value); }
        /// <summary>The room-voice microphone. Off until the player turns it on, and remembered after.</summary>
        public static bool MicOn { get => Bool("mic_on", false); set => SetBool("mic_on", value); }
        /// <summary>
        /// Usage analytics and crash reports go to Firebase (owner, 21 October 2026: on unless
        /// the player turns it off). Off sends nothing at all; TelemetryHooks.ApplyConsent
        /// applies a change.
        /// </summary>
        public static bool ShareUsage { get => Bool("share_usage", true); set => SetBool("share_usage", value); }
        /// <summary>A development build's analytics, off unless a developer turns them on (crash reports are sent either way).</summary>
        public static bool DevAnalytics { get => Bool("dev_analytics", false); set => SetBool("dev_analytics", value); }

        /// <summary>The graphics tier the player picked (Auto: QualityTier decides). QualityTier.Current is the one in force.</summary>
        public static Quality Quality
        {
            get => (Quality)PlayerPrefs.GetInt("quality", 0);
            set
            {
                if (value == Quality) return;
                PlayerPrefs.SetInt("quality", (int)value);
                PlayerPrefs.Save();
                Analytics.Event(EventNames.SettingsChange, ("setting", "quality"), ("value", value));
                QualityChanged?.Invoke();
            }
        }

        /// <summary>Raised when the player picks another graphics tier.</summary>
        public static event System.Action QualityChanged;

        public static string PlayerName
        {
            get => PlayerPrefs.GetString("player_name", "You");
            set { PlayerPrefs.SetString("player_name", value); PlayerPrefs.Save(); }
        }

        /// <summary>The avatar the player picked ("avatar_01".."avatar_24"), or empty for the default face.</summary>
        public static string Avatar
        {
            get => PlayerPrefs.GetString("avatar", "");
            set { PlayerPrefs.SetString("avatar", value ?? ""); PlayerPrefs.Save(); }
        }

        public static int LastLevel
        {
            get => PlayerPrefs.GetInt("last_level", 2);
            set { PlayerPrefs.SetInt("last_level", value); PlayerPrefs.Save(); }
        }

        /// <summary>
        /// Server base URL. Empty means the build's default. Developers point a
        /// device at a laptop here (Android emulator: http://10.0.2.2:8080).
        /// </summary>
        public static string ServerOverride
        {
            get => PlayerPrefs.GetString("server_override", "");
            set { PlayerPrefs.SetString("server_override", value ?? ""); PlayerPrefs.Save(); }
        }
    }
}
