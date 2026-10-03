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
    static class ProgressionBoot
    {
        static ProgressionService _progress;
        static CareerService _career;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            // An editor without domain reloads keeps statics between plays: let go of the last ones.
            Uninstall();
            try
            {
                var data = GameData.FromResources();
                string dir = Application.persistentDataPath;
                _progress = new ProgressionService(data, ProgressApi.Shared, dir);
                _career = new CareerService(_progress, dir);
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
            _progress.Refresh();
        }

        static void Uninstall()
        {
            OnlineSession.Settled -= OnSettled;
            Session.Shared.SignedIn -= OnSignedIn;
            _career?.Dispose();
            _progress?.Dispose();
            _career = null;
            _progress = null;
        }

        static void OnSettled(Carrom.Core.ServerMsg.GameOver g) => _progress?.OnGameOver(g);

        static void OnSignedIn(UserInfo user) => _progress?.Refresh();
    }
}
