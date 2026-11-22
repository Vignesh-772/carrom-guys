// The screens as the iPhone app shows them: the online lobby and Home offer
// only what can be played (no quick match, tournament or ranked teaser, though
// the career always has a rating to show), and every other member
// of a room, every friend and every friend request has a card with Report and
// Block (App Store guideline 1.2).
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Services;
using Carrom.Game.UI;
using NUnit.Framework;
using UnityEngine;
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
            yield return TestBoot.Main();
            var app = App.Instance;
            bool saved = PlatformRules.Ios;
            // The career service always has a standing (a starting rating), so the lobby is
            // checked with one: "no standing" never happens in the app.
            var standing = new Carrom.Game.Progression.RankedInfo { Rating = 1000, Division = "silver", DivisionName = "Silver", NextDivisionAt = 1200 };
            List<string> Labels() => app.Ui.Overlay.Query<Label>().ToList().Select(l => l.text ?? "").ToList();
            try
            {
                PlatformRules.Ios = true;
                app.Ui.Show(OnlineScreens.Lobby(new OnlineScreens.LobbyView { PlayerName = "Arjun", Ranked = standing, Mode = Mode.Classic, Players = 2, Back = app.GoHome }));
                yield return Frames(3);
                var labels = Labels();
                Assert.That(ButtonLabelled(app.Ui.Overlay, "QUICK MATCH"), Is.Null, "quick match is not open: on iOS its button would only say Coming soon (guideline 2.1)");
                Assert.That(labels.Any(l => l.IndexOf("quick match", System.StringComparison.OrdinalIgnoreCase) >= 0), Is.False,
                    "nor does any line promise quick matches");
                Assert.That(labels.Any(l => l.IndexOf("ranked", System.StringComparison.OrdinalIgnoreCase) >= 0 || l == "DIVISIONS"), Is.False,
                    "nor a ranked standing or the divisions, which only promise ranked play, even though the career always has a rating");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "TOURNAMENT ROOM"), Is.Null, "tournament rooms are not open either");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "CREATE ROOM"), Is.Not.Null, "rooms with friends are the iPhone's online play");
                Assert.That(ButtonLabelled(app.Ui.Overlay, "JOIN ROOM"), Is.Not.Null);

                app.GoHome();
                yield return Frames(3);
                Assert.That(Labels(), Has.Member("Rooms with friends"),
                    "Home's Online tile says what an iPhone can play, not a ranked division it cannot climb");

                PlatformRules.Ios = false;
                app.Ui.Show(OnlineScreens.Lobby(new OnlineScreens.LobbyView { PlayerName = "Arjun", Ranked = standing, Mode = Mode.Classic, Players = 2, Back = app.GoHome }));
                yield return Frames(3);
                Assert.That(ButtonLabelled(app.Ui.Overlay, "QUICK MATCH"), Is.Not.Null, "Android keeps its teaser");
                Assert.That(Labels(), Has.Member("DIVISIONS"), "and its ranked standing and divisions");
            }
            finally
            {
                PlatformRules.Ios = saved;
                app.GoHome();
            }
        }

        [UnityTest]
        public IEnumerator SettingsOffersTheUsageSharingSwitchOnBothStoresBecauseBothSend()
        {
            yield return TestBoot.Main();
            var app = App.Instance;
            bool saved = PlatformRules.Ios;
            List<string> Labels(VisualElement sheet) => sheet.Query<Label>().ToList().Select(l => l.text ?? "").ToList();
            try
            {
                PlatformRules.Ios = true;
                var sheet = Screens.SettingsSheet(() => { }, null);
                Assert.That(Labels(sheet), Has.Member(Screens.ShareUsageLabel),
                    "an iPhone sends Firebase Analytics and Crashlytics (IosTelemetrySink), and the privacy policy promises the switch that stops them");
                PlatformRules.Ios = false;
                sheet = Screens.SettingsSheet(() => { }, null);
                Assert.That(Labels(sheet), Has.Member(Screens.ShareUsageLabel), "Android players can turn telemetry off");
            }
            finally
            {
                PlatformRules.Ios = saved;
                app.GoHome();
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator EveryOtherRoomMemberHasACardWithReportAndBlock()
        {
            yield return TestBoot.Main();
            var app = App.Instance;
            string opened = null;
            // The table knows "you" by public id when signed in (an earlier test may have left a session), else by name.
            string myId = Carrom.Game.Net.Session.Shared.User?.PublicId ?? "ME0001";
            app.Ui.Show(OnlineScreens.Room("K7Q2", new List<(string, bool)> { (Settings.PlayerName, true), ("Divya", false) }, true, () => { }, app.GoHome,
                null, null, null, null, new List<string> { myId, "D20002" }, id => opened = id));
            yield return Frames(3);
            var cards = app.Ui.Overlay.Query<Button>("room-member-card").ToList();
            Assert.That(cards.Count, Is.EqualTo(1), "a card on every other member, none on yourself");
            Press(cards[0]);
            yield return null;
            Assert.That(opened, Is.EqualTo("D20002"), "the card is that member's");

            MemberCard.Show("D20002", "Divya", "K7Q2", null);
            yield return Frames(3);
            Assert.That(ButtonLabelled(app.Ui.Overlay, "REPORT"), Is.Not.Null, "a member can be reported (guideline 1.2)");
            var block = ButtonLabelled(app.Ui.Overlay, "BLOCK");
            Assert.That(block, Is.Not.Null, "and blocked");
            Press(block);
            yield return Frames(3);
            Assert.That(app.Ui.Overlay.Query<Label>().ToList().Any(l => l.text == "BLOCK PLAYER?"), Is.True,
                "blocking says what it does and asks first");
            app.GoHome();
        }

        [UnityTest]
        public IEnumerator EveryFriendAndFriendRequestOpensTheirCard()
        {
            yield return TestBoot.Main();
            var app = App.Instance;
            var opened = new List<string>();
            var list = new Carrom.Game.Net.FriendList
            {
                Friends = { new Carrom.Game.Net.Friend { PublicId = "D2XK9P", Name = "Divya", Avatar = "avatar_07", Online = true } },
                RequestsIn = { new Carrom.Game.Net.FriendRequest { Id = "41", PublicId = "N5PQ2W", Name = "Nisha" } },
            };
            app.Ui.Show(FriendsScreen.Build(new FriendsScreen.View
            {
                MyCode = "K7Q2MX",
                List = list,
                Back = app.GoHome,
                Connect = () => { },
                AddFriend = () => { },
                Accept = _ => { },
                Decline = _ => { },
                Remove = _ => { },
                Card = (publicId, name, avatar) => opened.Add($"{publicId} {name} {avatar}"),
            }));
            yield return Frames(3);
            var faces = app.Ui.Overlay.Query(FriendsScreen.CardFaceName).ToList();
            Assert.That(faces.Count, Is.EqualTo(2), "a friend's face and a requester's face each open a card: a stranger's request can be reported and blocked");
            foreach (var face in faces)
                using (var e = ClickEvent.GetPooled())
                {
                    e.target = face;
                    face.SendEvent(e);
                }
            yield return null;
            Assert.That(opened, Is.EquivalentTo(new[] { "D2XK9P Divya avatar_07", "N5PQ2W Nisha " }), "each card is that player's");
            app.GoHome();
        }
    }
}