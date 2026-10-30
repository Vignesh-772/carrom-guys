// Every play test starts the game the way a phone does: load the scene, then
// wait for the staged launch to reveal the home screen (App.Ready). Never a
// count of frames: the launch takes as many as the machine needs, and a test
// that looked at the table after five frames would find it half built behind
// the loading view.
using System.Collections;
using Carrom.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Carrom.Play.Tests
{
    public static class TestBoot
    {
        /// <summary>Load the game's scene and wait until its launch is over (at most <paramref name="timeoutSeconds"/>).</summary>
        public static IEnumerator Main(float timeoutSeconds = 60f)
        {
            var before = App.Instance;
            SceneManager.LoadScene("Main");
            float waited = 0f;
            while (waited < timeoutSeconds)
            {
                var app = App.Instance;
                // A new App: the one from before the load (or the test runner's scene) is on its way out.
                if (app != null && app != before && app.Ready) yield break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.Fail($"the game must reach its home screen within {timeoutSeconds} s of loading its scene (App.Ready never came)");
        }
    }
}
