// The link-code and Sign in with Apple screens as a phone draws them, from
// plain data. What they protect: a live code shows in two groups of three with
// its countdown, copy, share and cancel; a used code says the account is on
// the other phone, and an ended one offers a new code; the confirmation names
// what this phone leaves behind and asks with a button of its own; the Apple
// button carries Apple's logo and words, white on black, as Apple's guidelines ask.
using System.Collections;
using System.Linq;
using Carrom.Game;
using Carrom.Game.Net;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class AccountScreensTests
    {
        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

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

        /// <summary>Shows <paramref name="body"/> in a popup on the real app, the way the game shows it.</summary>
        static (App app, VisualElement box) Popup(VisualElement body, string title = "LINK A DEVICE")
        {
            var app = Object.FindAnyObjectByType<App>();
            var box = PopupPanel.Build(title, out var content, "blue", 900);
            content.Add(body);
            PopupPanel.Open(box);
            return (app, box);
        }

        [UnityTest]
        public IEnumerator ALiveCodeShowsInTwoGroupsWithItsCountdownCopyShareAndCancel()
        {
            SceneManager.LoadScene("Main");
            yield return Frames(5);
            int copied = 0, shared = 0, cancelled = 0;
            var (app, box) = Popup(AccountScreens.CodeView(LinkCodeShow.Phase.Live, "7KQ2MX", 582.4, null,
                copy: () => copied++, share: () => shared++, cancel: () => cancelled++));
            yield return Frames(3);
            Assert.That(box.Q<Label>("link-code").text, Is.EqualTo("7KQ 2MX"), "the code reads as two groups of three");
            Assert.That(box.Q<Label>("link-code-countdown").text, Is.EqualTo("Expires in 9:43"));
            Press(box.Q<Button>("link-code-copy"));
            Press(box.Q<Button>("link-code-share"));
            Press(box.Q<Button>("link-code-cancel"));
            Assert.That((copied, shared, cancelled), Is.EqualTo((1, 1, 1)), "copy, share and cancel each do their own thing");
            Assert.That(box.Query<Label>().ToList().Any(l => l.text.Contains("Only type it on your own phone")), Is.True,
                "the player is warned that the code is the account");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator AUsedCodeSaysSoAndAnEndedOneOffersANewCode()
        {
            SceneManager.LoadScene("Main");
            yield return Frames(5);
            var (app, used) = Popup(AccountScreens.CodeView(LinkCodeShow.Phase.Used, null, 0, "Your account is on your other phone too."));
            yield return Frames(3);
            Assert.That(used.Q<Label>("link-code-message").text, Is.EqualTo("Your account is on your other phone too."));
            Assert.That(used.Q<Button>("link-code-new"), Is.Null, "a used code needs no other");
            Assert.That(used.Q<Label>("link-code"), Is.Null, "and is no longer shown");
            app.GoHome();
            yield return Frames(2);

            int again = 0;
            var (_, ended) = Popup(AccountScreens.CodeView(LinkCodeShow.Phase.Ended, null, 0, "That code expired. Make a new one to link another phone.", again: () => again++));
            yield return Frames(3);
            Press(ended.Q<Button>("link-code-new"));
            Assert.That(again, Is.EqualTo(1), "an expired or locked code offers a new one");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheConfirmationNamesWhatStaysBehindAndAsksWithItsOwnButton()
        {
            SceneManager.LoadScene("Main");
            yield return Frames(5);
            var code = new LinkAccount { Name = "Vicky", Level = 12, Coins = 3400 };
            var mine = new LinkAccount { Name = "Arjun", Level = 4, Coins = 1200, Identities = new System.Collections.Generic.List<string> { "device", "play_games" } };
            bool yes = false;
            var (app, box) = Popup(AccountScreens.ConfirmView(code, mine, ios: false, yes: () => yes = true, no: () => { }), "LINK CODE");
            yield return Frames(3);
            Assert.That(box.Q<Label>("link-confirm-question").text, Is.EqualTo("Sign in as Vicky, level 12?"));
            Assert.That(box.Q<Label>("link-leave-behind").text,
                Is.EqualTo("Arjun, level 4, 1,200 coins, will no longer be on this phone. You can get it back with Play Games."));
            var go = ButtonLabelled(box, "LEAVE IT AND SWITCH");
            Assert.That(go, Is.Not.Null, "leaving an account with progress is confirmed by a button that says so");
            Press(go);
            Assert.That(yes, Is.True);
            app.GoHome();
            yield return Frames(2);

            var (_, plain) = Popup(AccountScreens.ConfirmView(code, null, ios: true, yes: () => { }, no: () => { }), "LINK CODE");
            yield return Frames(3);
            Assert.That(plain.Q<Label>("link-leave-behind"), Is.Null, "nothing to leave behind, nothing to warn of");
            Assert.That(ButtonLabelled(plain, "SIGN IN"), Is.Not.Null);
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator TheAppleButtonCarriesApplesLogoAndWordsWhiteOnBlack()
        {
            SceneManager.LoadScene("Main");
            yield return Frames(5);
            int pressed = 0;
            var button = AppleButton.Build(() => pressed++, 130);
            var (app, box) = Popup(button, "ACCOUNT");
            yield return Frames(3);
            Assert.That(button.Q<Label>().text, Is.EqualTo("Sign in with Apple"), "Apple's own words, not shouted in capitals like the kit's buttons");
            Assert.That(button.Q<AppleLogo>(), Is.Not.Null, "with Apple's logo");
            Assert.That(button.resolvedStyle.backgroundColor, Is.EqualTo(Color.black));
            Assert.That(button.Q<Label>().resolvedStyle.color, Is.EqualTo(Color.white));
            Assert.That(button.layout.height, Is.GreaterThanOrEqualTo(Ui.MinTouch), "a full touch target");
            Press(button);
            Assert.That(pressed, Is.EqualTo(1));
            Assert.That(box.panel, Is.Not.Null);
            app.GoHome();
        }
    }
}
