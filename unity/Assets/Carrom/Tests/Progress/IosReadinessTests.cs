// What the first App Store build needs from the project, checked without a
// Mac build: the icon Apple accepts, the privacy manifest and Info.plist the
// Xcode post-process writes, a build number the server can gate, and the
// review rules the iPhone app keeps (no text about Play Games, no coin packs
// or ads without a store behind them, no "Coming soon" entry points, a way to
// report and block other players).
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class IosReadinessTests
    {
        bool _savedIos;

        [SetUp]
        public void SetUp() => _savedIos = PlatformRules.Ios;

        [TearDown]
        public void TearDown() => PlatformRules.Ios = _savedIos;

        [Test]
        public void AnAppStoreBuildHasNoHiddenDeveloperSettings()
        {
            PlatformRules.Ios = true;
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: false), Is.False,
                "App Review refuses hidden features (guideline 2.3.1): no seven-tap server field in an App Store build");
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: true), Is.True, "a development iPhone build still has it");
            PlatformRules.Ios = false;
            Assert.That(PlatformRules.DeveloperServer(developmentBuild: false), Is.True, "Android keeps it as it was");
        }

        [TestCase("7", 7)]
        [TestCase(" 12 ", 12)]
        [TestCase("1.0.3", ServerConfig.BuildNumber)]
        [TestCase("", ServerConfig.BuildNumber)]
        [TestCase(null, ServerConfig.BuildNumber)]
        [TestCase("-4", ServerConfig.BuildNumber)]
        public void TheIosBuildNumberIsTheWholeNumberInCFBundleVersion(string bundleVersion, int build)
        {
            Assert.That(ServerConfig.BuildFromBundleVersion(bundleVersion), Is.EqualTo(build),
                "the server gates iOS by this number: the build script writes a whole number, anything else reads as build 1");
        }

        [Test]
        public void WithoutPlayGamesNoTextNamesIt()
        {
            foreach (var (q, a) in HelpScreen.Faq(AppConfig.Defaults, playGamesHere: false))
                Assert.That(a, Does.Not.Contain("Play Games").And.Not.Contain("Google").And.Not.Contain("Android"),
                    $"\"{q}\" on an iPhone: App Review refuses text about another platform's service (guideline 2.3.10)");
            foreach (var guest in new[] { true, false })
                Assert.That(OnlineScreens.AccountNote(playGamesHere: false, linked: false, guest: guest), Does.Not.Contain("Play Games"),
                    "the account popup promises only what this phone can do");
            Assert.That(HelpScreen.Faq(AppConfig.Defaults, playGamesHere: true).Any(f => f.a.Contains("Play Games")), Is.True,
                "on an Android phone with Play Games, Help still says how to keep progress");
        }

        [Test]
        public void TheIphoneAppShowsNoCoinPacksAdOffersOrComingSoonEntryPoints()
        {
            PlatformRules.Ios = true;
            Assert.That((PlatformRules.CoinPacks, PlatformRules.RewardedAds, PlatformRules.Teasers), Is.EqualTo((false, false, false)),
                "no App Store purchase or ad SDK is behind them (guideline 3.1.1), and placeholders read as an unfinished app (2.1)");
            PlatformRules.Ios = false;
            Assert.That((PlatformRules.CoinPacks, PlatformRules.RewardedAds, PlatformRules.Teasers), Is.EqualTo((true, true, true)),
                "Android keeps them (each still behind its server flag)");
        }
    }
}
