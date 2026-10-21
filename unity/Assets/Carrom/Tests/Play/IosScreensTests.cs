// The screens as the iPhone app shows them: the online lobby offers only what
// can be played (no quick match or tournament teaser).
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class IosScreensTests
    {
        static Button ButtonLabelled(VisualElement root, string text) =>
            root.Query<Button>().ToList().FirstOrDefault(b => b.Query<Label>().ToList().Any(l => l.text.ToUpperInvariant() == text));

        static void Press(Button b)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator OnIosTheLobbyShowsOnlyWhatCanBePlayed()
        {
            SceneManager.LoadScene("Main");
            yield return Frames(5);
            var app = Object.FindAnyObjectByType<App>();
            bool saved = PlatformRules.Ios;
            try
            {
                PlatformRules.Ios = true;
                app.Ui.Show(OnlineScreens.Lobby(new OnlineScreens.LobbyView { PlayerName = "Arjun", Mode = Mode.Classic, Players = 2, Back = app.GoHome }));
                yield return Frames(3);
                var labels = app.Ui.Overlay.Query<Label>().ToList().Select(l => l.text ?? "").ToList();
                Assert.That(ButtonLabelled(app.Ui.Overlay, "QUICK MATCH"), Is.Null, "quick match is not open: on iOS its button would only say Coming soon (guideline 2.1)");
                Assert.That(labels.Any(l => l.IndexOf("quick match", System.StringComparison.OrdinalIgnoreCase) >= 0), Is.False,
                    "nor does any line promise quick matches");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "TOURNAMENT ROOM"), Is.Null, "tournament rooms are not open either");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "CREATE ROOM"), Is.Not.Null, "rooms with friends are the iPhone's online play");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "JOIN ROOM"), Is.Not.Null);

                PlatformRules.Ios = false;
                app.Ui.Show(OnlineScreens.Lobby(new OnlineScreens.LobbyView { PlayerName = "Arjun", Mode = Mode.Classic, Players = 2, Back = app.GoHome }));
                yield return Frames(3);
                Assert.That(ButtonLabelled(app.Ui.Overlay, "QUICK MATCH"), Is.Not.Null, "Android keeps its teaser");
            }
            finally
            {
                PlatformRules.Ios = saved;
                app.GoHome();
            }
        }
    }
}