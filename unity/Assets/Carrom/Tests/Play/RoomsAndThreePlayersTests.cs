// Rooms and three players on screen: a friendly room's result says it was a
// friendly and shows nothing it did not pay.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.UI;
using Carrom.Game.UI.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class RoomsAndThreePlayersTests
    {
        static IEnumerator Boot(System.Action<App> got)
        {
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            got(app);
        }

        static List<string> Labels(App app) => app.Ui.Overlay.Query<Label>().ToList().Select(l => l.text).ToList();

        static SeatInfo[] Duel() => new[]
        {
            new SeatInfo { Name = "Arjun", Kind = SeatKind.Local },
            new SeatInfo { Name = "Divya", Kind = SeatKind.Remote },
        };

        [UnityTest]
        public IEnumerator AFriendlyResultSaysSoAndShowsNoRewardsXpBarOrLevelUp()
        {
            App app = null;
            yield return Boot(a => app = a);
            var savedProgress = Progress.Service;
            try
            {
                // A progression with a level, so a paying game's result would draw the XP bar.
                Progress.Service = new FakeProgression();
                var session = new LocalSession(new GameConfig(Mode.Freestyle, 2), Duel());
                var paid = new List<Grant>
                {
                    new Grant { Source = "match", Title = "Victory", Reward = new Reward { Xp = 140, Coins = 50 } },
                    new Grant { Source = "level_up", Title = "Level 13!", Reward = new Reward { Coins = 180 } },
                };
                var later = ResultScreen.Show(app.Ui, new GameOverInfo { Winners = new[] { 0 }, Reason = "finished", Friendly = true, RewardCoins = 50 },
                    session, paid, () => { }, () => { });
                later(new Grant { Source = "badge", Title = "Online debut", Reward = new Reward { Coins = 20 } });
                for (int i = 0; i < 3; i++) yield return null;
                var labels = Labels(app);
                Assert.That(labels, Does.Contain(ResultScreen.FriendlyTitle), "a room's result says it was a friendly match");
                Assert.That(labels, Does.Contain(ResultScreen.FriendlyLine), "and that it paid nothing, so the empty space reads right");
                Assert.That(labels, Has.None.EqualTo("REWARDS"), "a friendly has no rewards to head");
                Assert.That(labels, Has.None.EqualTo("LEVEL UP!"), "an older server's level-up must not contradict 'no XP'");
                Assert.That(labels.Any(l => l != null && l.Contains("XP to level")), Is.False, "a friendly draws no XP bar");

                // The same grants on a game that pays are shown.
                app.GoHome();
                yield return null;
                ResultScreen.Show(app.Ui, new GameOverInfo { Winners = new[] { 0 }, Reason = "finished" }, session, paid, () => { }, () => { });
                for (int i = 0; i < 3; i++) yield return null;
                labels = Labels(app);
                Assert.That(labels, Does.Contain("REWARDS"), "a paying game heads its rewards");
                Assert.That(labels, Does.Contain("LEVEL UP!"), "and celebrates its level-up");
                Assert.That(labels, Has.None.EqualTo(ResultScreen.FriendlyTitle), "and is not called friendly");
            }
            finally
            {
                Progress.Service = savedProgress;
                app.GoHome();
            }
        }
    }
}
