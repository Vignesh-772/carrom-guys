// The forced update: its store button goes to this platform's store, the App
// Store link comes only from Remote Config and only as an App Store page, and
// the refusals that need an update say so where those that need patience do not.
using System.Collections.Generic;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class UpdateScreenTests
    {
        [Test]
        public void TheStoreButtonOpensPlayOnAndroidAndTheConfiguredAppStorePageOnAnIphone()
        {
            Assert.That(UpdateScreen.StoreUrl("android", "in.vickyapp.carromguys", ""),
                Is.EqualTo("https://play.google.com/store/apps/details?id=in.vickyapp.carromguys"),
                "Android updates from its Play listing (the Play app opens it, a browser without Play)");
            Assert.That(UpdateScreen.StoreUrl("ios", "in.vickyapp.carromguys", "https://apps.apple.com/app/id1234567890"),
                Is.EqualTo("https://apps.apple.com/app/id1234567890"), "an iPhone updates from the App Store page Remote Config names");
            Assert.That(UpdateScreen.StoreUrl("ios", "in.vickyapp.carromguys", ""), Is.Null,
                "before the app is listed there is no App Store page, and no button to a wrong one");
        }

        [TestCase("https://apps.apple.com/in/app/carrom-guys/id1234567890", true)]
        [TestCase("https://itunes.apple.com/app/id1234567890", true)]
        [TestCase("http://apps.apple.com/app/id1234567890", false)]
        [TestCase("https://apps.apple.com.evil.example/app/id1", false)]
        [TestCase("itms-apps://apps.apple.com/app/id1234567890", false)]
        [TestCase("https://play.google.com/store/apps/details?id=x", false)]
        public void TheAppStoreLinkIsAnHttpsAppStorePageOrNothing(string url, bool taken)
        {
            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string> { ["app_store_url"] = url }, refused);
            Assert.That(c.AppStoreUrl, Is.EqualTo(taken ? url : ""),
                $"{url}: every outdated iPhone is sent there, so only an https App Store page is taken");
            Assert.That(refused.Contains("app_store_url"), Is.EqualTo(!taken), "a link refused is logged by name");

            refused.Clear();
            Assert.That(ClientConfig.From(new Dictionary<string, string> { ["app_store_url"] = "" }, refused).AppStoreUrl, Is.EqualTo(""),
                "empty is the template's default, the app not yet listed");
            Assert.That(refused, Is.Empty, "and is a value the app accepts, not a refusal");
        }

        [Test]
        public void AServerAheadOfTheAppAsksForAnUpdateAndOneBehindItAsksForPatience()
        {
            var behind = new RulesRefusal(3, 2);
            Assert.That(RulesVersions.UpdateLine(behind), Does.Contain("version 3").And.Contain("version 2").And.Contain("Update the app"),
                "the update screen names both versions");
            Assert.That(RulesVersions.ServerBehind, Does.Not.Contain("Update the app"),
                "a server still being deployed must not send players to the store for nothing");
            Assert.That(Friendly.Error(RulesVersions.MismatchCode), Is.EqualTo(RulesVersions.OtherVersionHere),
                "the socket's rules_mismatch, which names no versions, still reads as a version problem");
            const string inProgress = "Your game in progress is on another version of Carrom Guys, so this app cannot play it.";
            Assert.That(Friendly.Error(RulesVersions.MismatchCode, inProgress), Is.EqualTo(inProgress),
                "the server's message says which game or room it is about (a quick match after an update has no room), so it is shown as it comes");
        }
    }
}
