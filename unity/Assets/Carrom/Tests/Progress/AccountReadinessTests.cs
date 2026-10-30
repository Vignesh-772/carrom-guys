// What the iPhone build needs for Sign in with Apple, and what every phone says
// about keeping an account (ADR 0008; App Store guidelines 4.8, 2.3.10 and
// 5.1.1(v)). What they protect: the Xcode project gets the Sign in with Apple
// entitlement and AuthenticationServices, without which Apple's sheet fails on
// every phone; the iPhone's words never name Play Games or Google, and offer
// Apple only where it works; Help explains link codes only where the server has
// them; Apple's logo is drawn from its whole outline.
using System.Linq;
using Carrom.Editor;
using Carrom.Game.Net;
using Carrom.Game.UI;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class AccountReadinessTests
    {
        [Test]
        public void TheXcodeProjectGetsTheSignInWithAppleEntitlementAndFramework()
        {
            Assert.That(IosBuild.SignInWithAppleEntitlement, Is.EqualTo("com.apple.developer.applesignin"),
                "without this entitlement Apple's sheet fails at once (ASAuthorizationError 1000) on every iPhone");
            Assert.That(IosBuild.SignInWithAppleValues, Is.EqualTo(new[] { "Default" }));
            Assert.That(IosBuild.PluginFrameworks, Does.Contain("AuthenticationServices"), "the plugin's ASAuthorizationController lives there");
            Assert.That(IosBuild.EntitlementsFile, Does.EndWith(".entitlements"));
        }

        [Test]
        public void TheIphonesAccountWordsNeverNamePlayGamesOrGoogle()
        {
            foreach (bool guest in new[] { true, false })
            foreach (bool appleLinked in new[] { true, false })
            {
                string note = OnlineScreens.AccountNote(playGamesHere: false, linked: false, guest: guest, appleHere: true, appleLinked: appleLinked);
                Assert.That(note, Does.Not.Contain("Play Games").And.Not.Contain("Google").And.Not.Contain("Android"), note);
            }
            Assert.That(OnlineScreens.AccountNote(false, false, guest: true, appleHere: true, appleLinked: false), Does.Contain("Sign in with Apple"),
                "where Apple works, a guest is told how to keep their account");
            Assert.That(OnlineScreens.AccountNote(false, false, guest: true, appleHere: false, appleLinked: false), Does.Not.Contain("Apple"),
                "and where it does not, Apple is not promised");
            var config = AppConfig.From(JToken.Parse("{\"auth_providers\": [\"apple\", \"device\"]}"));
            foreach (var (q, a) in HelpScreen.Faq(config, playGamesHere: false, appleHere: true))
                Assert.That(q + " " + a, Does.Not.Contain("Play Games").And.Not.Contain("Google").And.Not.Contain("Android"), q);
            Assert.That(HelpScreen.Faq(config, false, true).Any(f => f.a.Contains("Sign in with Apple")), Is.True);
        }

        [Test]
        public void HelpExplainsLinkCodesOnlyWhereTheServerHasThem()
        {
            var with = AppConfig.From(JToken.Parse("{\"auth_providers\": [\"device\"]}"));
            var without = AppConfig.From(JToken.Parse("{\"flags\": {}}"));
            var off = AppConfig.From(JToken.Parse("{\"auth_providers\": [\"device\"], \"flags\": {\"link_codes\": false}}"));
            Assert.That(HelpScreen.Faq(with, true).Any(f => f.a.Contains("Link another device")), Is.True, "how to play on another phone");
            Assert.That(HelpScreen.Faq(without, true).Any(f => f.a.Contains("link")), Is.False, "a server without link codes: no promise of one");
            Assert.That(HelpScreen.Faq(off, true).Any(f => f.a.Contains("link")), Is.False, "nor while they are switched off");
        }

        [Test]
        public void ApplesLogoIsDrawnFromItsWholeOutline()
        {
            var outline = SvgPath.Parse(AppleLogo.Outline);
            Assert.That(outline.Count(s => s.Kind == SvgPath.Kind.Move), Is.EqualTo(2), "the apple and its leaf");
            Assert.That(outline.Count(s => s.Kind == SvgPath.Kind.Cubic), Is.EqualTo(16), "every curve of it");
            Assert.That(outline.Count(s => s.Kind == SvgPath.Kind.Close), Is.EqualTo(1));
            foreach (var s in outline)
                Assert.That(s.To.x >= -0.001f && s.To.x <= 24.001f && s.To.y >= -0.001f && s.To.y <= 24.001f, Is.True,
                    $"{s.Kind} to {s.To} stays inside the 24-unit box");
            var numbers = SvgPath.Parse("M1 2l3.5.5h-1v-.25z");
            Assert.That(numbers.Select(s => s.To).ToArray(), Is.EqualTo(new[] { new Vector2(1, 2), new Vector2(4.5f, 2.5f), new Vector2(3.5f, 2.5f), new Vector2(3.5f, 2.25f), new Vector2(1, 2) }),
                "numbers run together as SVG allows (3.5.5 is 3.5 then .5), relative to the point before");
        }
    }
}
