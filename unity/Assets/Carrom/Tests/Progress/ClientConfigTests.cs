// The app's own settings from Remote Config (ClientConfig). The template in
// remoteconfig/ is what the console shows and the phone fetches; the compiled
// defaults are what a phone plays by before its first fetch. They must be the
// same, and one bad value typed in the console must cost only itself.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class ClientConfigTests
    {
        static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relative));

        /// <summary>Every parameter of the template with its default value, groups flattened.</summary>
        static Dictionary<string, string> TemplateDefaults()
        {
            var template = JObject.Parse(File.ReadAllText(RepoPath("remoteconfig/remoteconfig.template.json")));
            var parameters = new List<JProperty>();
            if (template["parameters"] is JObject top) parameters.AddRange(top.Properties());
            if (template["parameterGroups"] is JObject groups)
                foreach (var g in groups.Properties())
                    parameters.AddRange(((JObject)g.Value["parameters"]).Properties());
            return parameters.ToDictionary(p => p.Name, p => (string)p.Value["defaultValue"]["value"]);
        }

        [Test]
        public void TheTemplateHoldsExactlyTheParametersTheAppReadsAtTheirCompiledDefaults()
        {
            var template = TemplateDefaults();
            CollectionAssert.AreEquivalent(ClientConfig.Keys, template.Keys,
                "a parameter the app reads must be in the template (or the console cannot show it), and one it does not read is a setting that does nothing");
            Assert.That(ClientConfig.From(template).SameAs(ClientConfig.Defaults), Is.True,
                "publishing the template must change nothing: a phone that never fetched plays as one that has");
            var refused = new List<string>();
            ClientConfig.From(template, refused);
            Assert.That(refused, Is.Empty, "every template value must be one the app accepts, not one it quietly swaps for its default");
        }

        [Test]
        public void ABadValueInTheConsoleCostsOnlyThatSetting()
        {
            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string>
            {
                ["target_frame_rate"] = "fast",
                ["computer_levels"] = "[{\"strength\":11,\"name\":\"Godlike\"}]",
                ["matchmaking_tips"] = "not json",
                ["matchmaking_tip_seconds"] = "9",
                ["computer_names"] = "[\"Raju\"]",
            }, refused);
            CollectionAssert.AreEquivalent(new[] { "target_frame_rate", "computer_levels", "matchmaking_tips" }, refused, "the log names each refused value");
            Assert.That(c.TargetFrameRate, Is.EqualTo(60), "a frame rate that is not a number keeps the default");
            Assert.That(c.ComputerLevels, Is.EqualTo(ClientConfig.Defaults.ComputerLevels), "a strength past 10 throws out the ladder, not the planner");
            Assert.That(c.MatchmakingTips, Is.EqualTo(ClientConfig.Defaults.MatchmakingTips), "tips that are not a JSON list keep the default tips");
            Assert.That(c.MatchmakingTipSeconds, Is.EqualTo(9), "the good values beside the bad ones still apply");
            Assert.That(c.ComputerNames, Is.EqualTo(new[] { "Raju" }));
        }

        [TestCase("http://carrom-guys.web.app/privacy")]
        [TestCase("intent://scan/#Intent;scheme=zxing;end")]
        [TestCase("javascript:alert(1)")]
        [TestCase("carrom-guys.web.app/privacy")]
        public void OnlyAnHttpsLinkIsOpened(string url)
        {
            var c = ClientConfig.From(new Dictionary<string, string> { ["privacy_url"] = url, ["terms_url"] = "https://example.com/terms" });
            Assert.That(c.PrivacyUrl, Is.EqualTo(ClientConfig.Defaults.PrivacyUrl), $"{url} would be handed to the system to open; only https is");
            Assert.That(c.TermsUrl, Is.EqualTo("https://example.com/terms"));
        }

        [Test]
        public void IosRoomVoiceIsOnUnlessTheConsoleSwitchesItOffAndAndroidIgnoresTheSwitch()
        {
            bool savedIos = PlatformRules.Ios;
            var saved = ClientConfig.Current;
            try
            {
                Assert.That(ClientConfig.Defaults.VoiceOnIos, Is.True, "room voice ships on iOS (owner): a phone that never fetched offers it");
                var refused = new List<string>();
                Assert.That(ClientConfig.From(new Dictionary<string, string> { ["voice_ios"] = "sometimes" }, refused).VoiceOnIos, Is.True,
                    "a typo in the console keeps voice on rather than taking it away");
                Assert.That(refused, Is.EqualTo(new[] { "voice_ios" }));

                ClientConfig.Adopt(ClientConfig.From(new Dictionary<string, string> { ["voice_ios"] = "false" }));
                PlatformRules.Ios = true;
                Assert.That(PlatformRules.Voice, Is.False, "voice_ios=false withdraws voice from the iPhone app");
                PlatformRules.Ios = false;
                Assert.That(PlatformRules.Voice, Is.True, "and only from the iPhone app: Android follows the server's flag alone");
            }
            finally
            {
                PlatformRules.Ios = savedIos;
                ClientConfig.Adopt(saved);
            }
        }

        [Test]
        public void AnInviteWithoutTheRoomCodeIsNotSent()
        {
            var c = ClientConfig.From(new Dictionary<string, string> { ["invite_message"] = "Play Carrom Guys with me!" });
            Assert.That(c.Invite("K7Q2P"), Does.Contain("K7Q2P"), "an invite nobody can join with is worse than the default one");
            c = ClientConfig.From(new Dictionary<string, string> { ["invite_message"] = "Room {code}: come and play" });
            Assert.That(c.Invite("K7Q2P"), Is.EqualTo("Room K7Q2P: come and play"));
        }

        [Test]
        public void TheLadderRisesAndFitsTheSheet()
        {
            string Levels(params int[] strengths) => new JArray(strengths.Select(s => new JObject { ["strength"] = s, ["name"] = "L" + s })).ToString();
            ClientConfig With(string levels) => ClientConfig.From(new Dictionary<string, string> { ["computer_levels"] = levels });
            var defaults = ClientConfig.Defaults.ComputerLevels;

            Assert.That(With(Levels(2, 4, 6)).ComputerLevels.Select(l => l.Strength), Is.EqualTo(new[] { 2, 4, 6 }));
            Assert.That(With(Levels(5, 3)).ComputerLevels, Is.EqualTo(defaults), "out of order, 'nearest step' and left-to-right reading both break");
            Assert.That(With(Levels(1, 2, 3, 4, 5, 6)).ComputerLevels, Is.EqualTo(defaults), "six cards do not fit the setup sheet's row");
            Assert.That(With("[]").ComputerLevels, Is.EqualTo(defaults), "an empty ladder would leave nothing to pick");
        }

        [Test]
        public void TheCacheAndTheBridgeReadTheSameJsonAndShrugOffGarbage()
        {
            Assert.That(ClientConfig.FromJson("{\"target_frame_rate\":\"30\",\"low_tier_ram_mb\":4096}").TargetFrameRate, Is.EqualTo(30));
            Assert.That(ClientConfig.FromJson("{\"low_tier_ram_mb\":4096}").LowTierRamMb, Is.EqualTo(3500),
                "Remote Config values are strings; a number where a string belongs is not one the bridge sent");
            Assert.That(ClientConfig.FromJson("<html>").SameAs(ClientConfig.Defaults), Is.True);
            Assert.That(ClientConfig.FromJson(null).SameAs(ClientConfig.Defaults), Is.True);
        }

        [Test]
        public void ATierCutOffTheAppCannotUseCostsOnlyItself()
        {
            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string>
            {
                ["low_tier_gpus"] = "Mali-G52",
                ["low_tier_render_width"] = "100",
                ["medium_tier_render_width"] = "0",
                ["idle_frame_rate"] = "5",
                ["low_tier_ram_mb"] = "3000",
            }, refused);
            CollectionAssert.AreEquivalent(new[] { "low_tier_gpus", "low_tier_render_width", "idle_frame_rate" }, refused, "the log names each refused value");
            Assert.That(c.LowTierGpus, Is.EqualTo(ClientConfig.Defaults.LowTierGpus), "a GPU list that is not a JSON list keeps the default list");
            Assert.That(c.LowTierRenderWidth, Is.EqualTo(720), "a render width that would blur everything keeps the default");
            Assert.That(c.MediumTierRenderWidth, Is.EqualTo(0), "0 is allowed: it turns the cap off");
            Assert.That(c.IdleFrameRate, Is.EqualTo(30), "an idle rate below 10 would make the first touch feel dead");
            Assert.That(c.LowTierRamMb, Is.EqualTo(3000), "the good values beside the bad ones still apply");
            Assert.That(ClientConfig.From(new Dictionary<string, string> { ["low_tier_gpus"] = "[]" }).LowTierGpus, Is.Empty, "an empty list singles out no GPU");
        }

        [Test]
        public void TheFirebaseResourcesAreTheOnesGoogleServicesJsonGives()
        {
            // FirebaseApp starts from these strings; the Google services plugin, which would make
            // them from google-services.json, is not in this build.
            var services = JObject.Parse(File.ReadAllText(RepoPath("unity/Assets/google-services.json")));
            var client = services["client"][0];
            var expected = new Dictionary<string, string>
            {
                ["google_app_id"] = (string)client["client_info"]["mobilesdk_app_id"],
                ["google_api_key"] = (string)client["api_key"][0]["current_key"],
                ["gcm_defaultSenderId"] = (string)services["project_info"]["project_number"],
                ["project_id"] = (string)services["project_info"]["project_id"],
                ["google_storage_bucket"] = (string)services["project_info"]["storage_bucket"],
            };
            var xml = XDocument.Load(RepoPath("unity/Assets/Plugins/Android/RemoteConfig.androidlib/res/values/firebase-ids.xml"));
            var actual = xml.Root.Elements("string").ToDictionary(e => (string)e.Attribute("name"), e => e.Value);
            CollectionAssert.AreEquivalent(expected, actual, "firebase-ids.xml must say what google-services.json says");
            Assert.That(ClientConfig.Defaults.PrivacyUrl, Does.StartWith("https://" + expected["project_id"] + ".web.app/"),
                "the default links are the carrom-guys site's");
        }
    }
}
