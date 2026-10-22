// Keeps AppConfig.Current up to date: the last served document (kept in
// PlayerPrefs) before the first scene, then GET /app-config once it is up, and
// again from the online screens when the last answer is old. Every failure is
// quiet: the app plays on by what it last knew, else by the compiled defaults,
// and offline play never waits on any of this.
using System;
using Carrom.Game.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public static class AppConfigLoader
    {
        const string CacheKey = "net.app_config";
        static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

        static DateTime _fetchedAt;
        static bool _fetching;

        /// <summary>True once this process has a document from the server (not only the cache or the defaults).</summary>
        public static bool Served => _fetchedAt != default;

        /// <summary>
        /// Adopts the last served document. ProgressionBoot calls it first too: Unity runs
        /// BeforeSceneLoad methods in no set order, and the progression's first flush must know
        /// the rules versions the server plays, or it sends a held Journey claim to a server that
        /// would replay it on another version's physics and refuse it. Reading it twice adopts
        /// the same document twice; a served one is never replaced by the cache.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void LoadCache()
        {
            if (Served) return;
            string raw = PlayerPrefs.GetString(CacheKey, "");
            if (string.IsNullOrEmpty(raw)) return;
            try
            {
                AppConfig.Adopt(AppConfig.From(JToken.Parse(raw)));
            }
            catch (JsonException)
            {
                PlayerPrefs.DeleteKey(CacheKey);
            }
        }

        // Once per process, not per scene load: tests load the scene over and over. After the
        // first frame: nothing on it needs the answer (the cache was adopted before the scene).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FetchAtStart() => AfterFirstFrame.Run("app config", () => Refresh().Forget("app_config.start"));

        /// <summary>Asks again when the last answer is more than half an hour old (or never came).</summary>
        public static void RefreshIfStale()
        {
            if (DateTime.UtcNow - _fetchedAt > MaxAge) Refresh().Forget("app_config.refresh");
        }

        public static async Awaitable Refresh()
        {
            if (_fetching) return;
            _fetching = true;
            try
            {
                var doc = await Economy.AppConfig();
                if (doc == null) throw new ApiException(200, "bad_response", "no document");
                var config = AppConfig.From(doc);
                AppConfig.Adopt(config);
                PlayerPrefs.SetString(CacheKey, doc.ToString(Formatting.None));
                PlayerPrefs.Save();
                _fetchedAt = DateTime.UtcNow;
                Debug.Log($"[carrom] app config v{config.ConfigVersion}: {config.RoomCards.RefillSentence()}");
            }
            catch (Exception e)
            {
                // Not a warning: no connection is a normal way to play.
                Debug.Log($"[carrom] app config not fetched ({e.Message}); playing by {(PlayerPrefs.HasKey(CacheKey) ? "the last one" : "the defaults")}");
            }
            finally
            {
                _fetching = false;
            }
        }
    }
}
