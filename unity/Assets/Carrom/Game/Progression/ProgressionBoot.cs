// Puts the real progression and career services in place before the first
// scene loads, so every screen finds them (and any stand-in a screen would
// install for want of a service never is). Also hands App the way to start a
// Journey stage, and listens for what the server says outside REST answers:
// a sign-in (time to sync) and an online game's game_over (its grants).
using System;
using Carrom.Game.Career;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Progression
{
    public static class ProgressionBoot
    {
        static ProgressionService _progress;
        static CareerService _career;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void InstallAtStart()
        {
            // Install's first flush holds Journey claims by the rules versions the cached
            // /app-config lists; Unity may run AppConfigLoader's own BeforeSceneLoad after this.
            // A cache that cannot be read must not keep the progression from starting.
            try
            {
                AppConfigLoader.LoadCache();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            Install(ProgressApi.Shared, Application.persistentDataPath);
        }

        /// <summary>
        /// Installs services that keep their files in <paramref name="directory"/> and
        /// talk to the server through <paramref name="api"/>, in place of any before.
        /// The play-mode tests hand in a scratch directory and a server that is never
        /// reached, so nothing they play touches the developer's progress or account.
        /// </summary>
        public static void Install(ProgressApi api, string directory)
        {
            // An editor without domain reloads keeps statics between plays: let go of the last ones.
            Uninstall();
            try
            {
                var data = GameData.FromResources();
                _progress = new ProgressionService(data, api, directory);
                _career = new CareerService(_progress, directory);
            }
            catch (Exception e)
            {
                Debug.LogError($"[carrom] progression could not start: {e}");
                _progress = null;
                _career = null;
                return;
            }
            Progress.Service = _progress;
            CareerMode.Service = _career;
            App.StartStage = ChallengeSession.Start;
            OnlineSession.Settled += OnSettled;
            Session.Shared.SignedIn += OnSignedIn;
            Session.Shared.AccountChanged += OnAccountChanged;
            AppConfig.Changed += OnAppConfig;
            _progress.Told += OnTold;
            _progress.Refresh();
        }

        static void Uninstall()
        {
            OnlineSession.Settled -= OnSettled;
            Session.Shared.SignedIn -= OnSignedIn;
            Session.Shared.AccountChanged -= OnAccountChanged;
            AppConfig.Changed -= OnAppConfig;
            if (_progress != null) _progress.Told -= OnTold;
            _career?.Dispose();
            _progress?.Dispose();
            _career = null;
            _progress = null;
        }

        static void OnSettled(Carrom.Core.ServerMsg.GameOver g) => _progress?.OnGameOver(g);

        // A server that now lists a held Journey claim's rules version can be sent it.
        static void OnAppConfig(AppConfig config) => _progress?.OnServerConfig();

        static void OnTold(string text) => App.Instance?.Ui.Toast(text, 5f);

        static void OnSignedIn(UserInfo user)
        {
            _progress?.OnSignedIn();
            // The top bar's counts and the room-card refill clock come with the wallet, which progress answers alone do not bring.
            Economy.Shared.RefreshWalletQuietly();
        }

        /// <summary>Another account took over (a switch to a Play Games profile): its progress and wallet replace the last one's.</summary>
        static void OnAccountChanged(UserInfo user)
        {
            _progress?.Refresh();
            Economy.Shared.RefreshWalletQuietly(force: true);
        }
    }
}
