// The Friends page: your own player code to share, Add friend by theirs,
// requests waiting on you (Accept, Decline), and your friends, each with a
// dot for online or in a game. Removing one asks first. Tapping a face opens
// that player's card, with Report and Block (MemberCard). Offline the page says
// so and offers to connect, rather than showing an empty list as if you had
// no friends. Build() draws from plain data, so the look renders without a
// server. The room's "Invite a friend" popup lives here too.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class FriendsScreen
    {
        /// <summary>What the page shows and what its buttons do.</summary>
        public sealed class View
        {
            /// <summary>Your player code; null before the first sign-in.</summary>
            public string MyCode;
            /// <summary>Null when not connected: the page offers to connect instead.</summary>
            public FriendList List;
            public Action Back, Connect, AddFriend;
            public Action<FriendRequest> Accept, Decline;
            public Action<Friend> Remove;
            /// <summary>Opens a player's card (Report, Block) by public id, name and avatar; null leaves faces plain.</summary>
            public Action<string, string, string> Card;
        }

        public const string CodeName = "friends-my-code";
        public const string FriendRowName = "friend-row";
        public const string RequestRowName = "friend-request-row";
        public const string PresenceName = "presence-dot";
        public const string CardFaceName = "friend-card-face";

        static VisualElement _shown;

        /// <summary>Opens the page, loading the list; <paramref name="back"/> defaults to home.</summary>
        public static void Show(App app, Action back = null) => Open(app, back ?? app.GoHome).Forget("friends.open");

        static async Awaitable Open(App app, Action back)
        {
            var loading = ShopScreen.Loading("FRIENDS", "Loading…", back);
            app.Ui.Show(loading);
            var list = await Load(app);
            // The player went back while it loaded.
            if (loading.panel == null) return;
            _shown = Build(ViewFor(app, list, back));
            app.Ui.Show(_shown, "friends");
        }

        /// <summary>Loads again and redraws in place, keeping any popup above the page.</summary>
        static async Awaitable Refresh(App app, Action back)
        {
            var list = await Load(app);
            var old = _shown;
            if (old == null || old.panel == null) return;
            _shown = Build(ViewFor(app, list, back), enter: false);
            app.Ui.Replace(old, _shown);
        }

        /// <summary>The list, or null when there is no connection or no account yet.</summary>
        static async Awaitable<FriendList> Load(App app)
        {
            var session = Session.Shared;
            if (!session.IsSignedIn && !session.HasStoredSession) return null;
            try
            {
                var list = await SocialApi.Shared.Friends();
                // A blocked player's requests are not shown (blocking also ended any friendship).
                list.RequestsIn.RemoveAll(r => Blocklist.Shared.IsBlocked(r.PublicId));
                // A block made offline, or whose unfriend failed, left the friendship on the
                // server, and a friend can still invite: end it now.
                foreach (var f in list.Friends.Where(f => Blocklist.Shared.IsBlocked(f.PublicId)).ToList())
                    MemberCard.Unfriend(f.PublicId).Forget("friends.unfriend");
                list.Friends.RemoveAll(f => Blocklist.Shared.IsBlocked(f.PublicId));
                return list;
            }
            catch (ApiException e) when (e.IsNetwork)
            {
                return null;
            }
            catch (Exception e)
            {
                app.Ui.Toast(Friendly.Error(e, "friends.load"));
                return null;
            }
        }

        static View ViewFor(App app, FriendList list, Action back)
        {
            void Again() => Refresh(app, back).Forget("friends.refresh");
            return new View
            {
                // Read after loading: a stored session only names its player once refreshed.
                MyCode = Session.Shared.User?.PublicId,
                List = list,
                Back = back,
                Connect = () => Connect(app, back).Forget("friends.connect"),
                AddFriend = () => AskCode(app, Again),
                Accept = r => Act(app, () => SocialApi.Shared.Accept(r.Id), $"You and {r.Name} are friends now", Again).Forget("friends.accept"),
                Decline = r => Act(app, () => SocialApi.Shared.Decline(r.Id), "Request declined", Again).Forget("friends.decline"),
                Remove = f => ConfirmRemove(f, () => Act(app, () => SocialApi.Shared.Remove(f.PublicId), $"{f.Name} is no longer a friend", Again).Forget("friends.remove")),
                Card = (publicId, name, avatar) => MemberCard.Show(publicId, name, null, Again, avatar),
            };
        }

        static async Awaitable Connect(App app, Action back)
        {
            if (await OnlineScreens.SignIn(app)) await Open(app, back);
        }

        static async Awaitable Act(App app, Func<Awaitable> call, string done, Action then)
        {
            try
            {
                await call();
                app.Ui.Toast(done);
                then?.Invoke();
            }
            catch (Exception e)
            {
                Friendly.Noticed(e, "friends.act");
                app.Ui.Toast(SocialApi.RequestError(e));
            }
        }

        // ---- the page ---------------------------------------------------------------------------

        public static VisualElement Build(View v, bool enter = true)
        {
            var view = Page.Build("FRIENDS", v.Back);
            var body = view.Body;
            body.Add(CodeCard(v));
            var list = v.List;
            if (list == null) body.Add(Offline("Connect to see your friends", "Friends, requests and invites need the internet.", v.Connect));
            else
            {
                if (list.RequestsIn.Count > 0)
                {
                    body.Add(Page.Section($"REQUESTS · {list.RequestsIn.Count}", "person_add"));
                    foreach (var r in list.RequestsIn) body.Add(RequestRow(r, v));
                }
                body.Add(Page.Section($"FRIENDS · {list.Friends.Count}", "groups"));
                if (list.Friends.Count == 0) body.Add(NoFriends());
                foreach (var f in Sorted(list.Friends)) body.Add(FriendRow(f, v));
                if (list.RequestsOut.Count > 0)
                {
                    body.Add(Page.Section("SENT", "schedule"));
                    foreach (var r in list.RequestsOut) body.Add(SentRow(r));
                }
            }
            if (enter) Page.Enter(view);
            return view.Screen;
        }

        /// <summary>In a game first, then online, then the rest; by name within each.</summary>
        static IEnumerable<Friend> Sorted(IEnumerable<Friend> friends) =>
            friends.OrderByDescending(f => f.Playing).ThenByDescending(f => f.Online).ThenBy(f => f.Name ?? "", StringComparer.OrdinalIgnoreCase);

        static VisualElement CodeCard(View v)
        {
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 36;
            card.style.paddingBottom = 42;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            card.Add(CareerWidgets.Caps("Your player code", 30, Ui.Gold, TextAnchor.MiddleCenter));
            var well = Ui.Row().NoPick();
            well.style.marginTop = 14;
            well.Pad(10, 50);
            well.Skin("well");
            bool known = !string.IsNullOrEmpty(v.MyCode);
            var code = Ui.Title(known ? v.MyCode : "––––––", 110, Ui.Gold);
            code.name = CodeName;
            code.style.letterSpacing = 16;
            well.Add(code);
            card.Add(well);
            var hint = Ui.Body(Ui.NoOrphan(known ? "Friends add you by this code." : "Connect once to get your code."), 30, Ui.Muted);
            hint.style.marginTop = 14;
            card.Add(hint);
            if (known && v.List != null)
            {
                var row = Ui.Row();
                row.style.marginTop = 26;
                row.style.alignSelf = Align.Stretch;
                var copy = Ui.KitButton("Copy", () => Copy(v.MyCode), Ui.Look.Cream, "content_copy", 130, 40);
                copy.style.flexGrow = 1;
                copy.style.flexBasis = 0;
                row.Add(copy);
                var add = Ui.KitButton("Add friend", v.AddFriend, Ui.Look.Primary, "person_add", 130, 42);
                add.style.flexGrow = 1.4f;
                add.style.flexBasis = 0;
                add.style.marginLeft = 20;
                row.Add(add);
                card.Add(row);
            }
            return card;
        }

        static void Copy(string code)
        {
            GUIUtility.systemCopyBuffer = code ?? "";
            App.Instance?.Ui.Toast("Code copied");
        }

        /// <summary>No connection: what is missing, and a way to connect.</summary>
        public static VisualElement Offline(string title, string text, Action connect)
        {
            var card = new Kit.Surface("card");
            card.name = "social-offline";
            card.style.marginTop = 30;
            card.style.paddingTop = 40;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            card.Add(Ui.Icon("wifi_off", 96, Ui.Dim));
            var t = Ui.Title(title, 50, Ui.Ink);
            t.style.marginTop = 10;
            t.style.whiteSpace = WhiteSpace.Normal;
            card.Add(t);
            var b = Ui.Body(Ui.NoOrphan(text), 30, Ui.Muted);
            b.style.marginTop = 4;
            card.Add(b);
            if (connect != null)
            {
                var go = Ui.KitButton("Connect", connect, Ui.Look.Primary, "sync", 140, 44);
                go.style.marginTop = 28;
                card.Add(go);
            }
            return card;
        }

        static VisualElement NoFriends()
        {
            var card = new Kit.Surface("card");
            card.style.paddingTop = 34;
            card.style.paddingBottom = 40;
            card.style.paddingLeft = card.style.paddingRight = 40;
            card.Content.style.alignItems = Align.Center;
            card.Add(Ui.Icon("group", 84, Ui.Dim));
            card.Add(Ui.Title("No friends yet", 46, Ui.Ink));
            card.Add(Ui.Body(Ui.NoOrphan("Share your code, or tap Add friend and type theirs."), 30, Ui.Muted));
            return card;
        }

        /// <summary>A wood card laid out as a row: face, text, buttons.</summary>
        static Kit.Surface RowCard(string name)
        {
            var row = new Kit.Surface("card") { name = name };
            row.style.marginBottom = 18;
            row.style.paddingTop = row.style.paddingBottom = 22;
            row.style.paddingLeft = 24;
            row.style.paddingRight = 28;
            row.Content.style.flexDirection = FlexDirection.Row;
            row.Content.style.alignItems = Align.Center;
            return row;
        }

        static VisualElement Text(string name, Label second)
        {
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 26;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            var n = Ui.Title(string.IsNullOrEmpty(name) ? "Player" : name, 44, Ui.Ink, TextAnchor.MiddleLeft);
            n.style.whiteSpace = WhiteSpace.NoWrap;
            n.style.overflow = Overflow.Hidden;
            n.style.textOverflow = TextOverflow.Ellipsis;
            text.Add(n);
            if (second != null)
            {
                second.style.marginTop = -4;
                text.Add(second);
            }
            return text;
        }

        public static Color PresenceColour(Friend f) => f.Playing ? Ui.Accent : f.Online ? Ui.Good : Ui.Hex("#8a7560");

        public static string PresenceText(Friend f) => f.Playing ? "In a game" : f.Online ? "Online" : "Offline";

        /// <summary>A player's face in a wood rim, with a presence dot when one is given.</summary>
        public static VisualElement Face(string name, string avatar, Color? dot, float size = 120)
        {
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.Size(size, size);
            face.style.flexShrink = 0;
            face.Add(Widgets.Portrait(Portraits.ForPlayer(name, avatar), size, "wood"));
            if (dot != null)
            {
                float d = size * 0.3f;
                var mark = new VisualElement { name = PresenceName, pickingMode = PickingMode.Ignore }.Bg(dot.Value).Round(d / 2);
                mark.Size(d, d);
                mark.style.position = Position.Absolute;
                mark.style.right = 0;
                mark.style.bottom = 0;
                mark.style.borderTopWidth = mark.style.borderBottomWidth = mark.style.borderLeftWidth = mark.style.borderRightWidth = 5;
                mark.style.borderTopColor = mark.style.borderBottomColor = mark.style.borderLeftColor = mark.style.borderRightColor = Ui.Hex("#2a1508");
                face.Add(mark);
            }
            return face;
        }

        /// <summary>A face that opens the player's card when tapped, where the page has one.</summary>
        static VisualElement OpensCard(VisualElement face, string publicId, string name, string avatar, View v)
        {
            if (v.Card == null || string.IsNullOrEmpty(publicId)) return face;
            face.name = CardFaceName;
            face.pickingMode = PickingMode.Position;
            face.RegisterCallback<ClickEvent>(_ => v.Card(publicId, name, avatar));
            return face;
        }

        static VisualElement FriendRow(Friend f, View v)
        {
            var row = RowCard(FriendRowName);
            row.Add(OpensCard(Face(f.Name, f.Avatar, PresenceColour(f)), f.PublicId, f.Name, f.Avatar, v));
            row.Add(Text(f.Name, Ui.Body(PresenceText(f), 30, f.Online || f.Playing ? PresenceColour(f) : Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft)));
            if (f.TournamentTrophies > 0)
            {
                // Tournament rooms they have won (GET /friends).
                var cups = Ui.Row().NoPick();
                cups.name = "friend-trophies";
                cups.style.marginLeft = 12;
                cups.Add(Kit.ImageWidth("trophy_gold", 46));
                var n = Ui.Title(f.TournamentTrophies.ToString(), 38, Ui.Gold);
                n.style.marginLeft = 6;
                cups.Add(n);
                row.Add(cups);
            }
            if (v.Remove != null)
            {
                var remove = Ui.IconButton("close", () => v.Remove(f), "wood", 96);
                remove.name = "friend-remove";
                remove.style.marginLeft = 16;
                row.Add(remove);
            }
            return row;
        }

        static VisualElement RequestRow(FriendRequest r, View v)
        {
            var row = RowCard(RequestRowName);
            row.Add(OpensCard(Face(r.Name, r.Avatar, null), r.PublicId, r.Name, r.Avatar, v));
            row.Add(Text(r.Name, Ui.Body("Wants to be friends", 28, Ui.Muted, align: TextAnchor.MiddleLeft)));
            var accept = Ui.KitButton("Accept", () => v.Accept?.Invoke(r), Ui.Look.Claim, null, 120, 36);
            accept.style.marginLeft = 12;
            row.Add(accept);
            var decline = Ui.KitButton("Decline", () => v.Decline?.Invoke(r), Ui.Look.Cream, null, 120, 36);
            decline.style.marginLeft = 12;
            row.Add(decline);
            return row;
        }

        static VisualElement SentRow(FriendRequest r)
        {
            var row = RowCard("friend-sent-row");
            row.Add(Face(r.Name, r.Avatar, null, 100));
            row.Add(Text(r.Name, null));
            row.Add(Widgets.Tag("Waiting", new Color(0, 0, 0, 0.35f), Ui.Muted, 28));
            return row;
        }

        // ---- popups -----------------------------------------------------------------------------

        /// <summary>A text field for a code, set large in the well, as the room's Join asks.</summary>
        public static TextField CodeField(int maxLength)
        {
            var field = new TextField { maxLength = maxLength };
            field.style.marginTop = 26;
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 76;
            field.style.unityFontDefinition = Fonts.Title;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = Color.clear;
                input.style.color = Ui.Gold;
                input.style.unityTextAlign = TextAnchor.MiddleCenter;
                input.style.height = 150;
                input.style.borderLeftWidth = input.style.borderRightWidth = input.style.borderTopWidth = input.style.borderBottomWidth = 0;
                input.style.letterSpacing = 18;
                input.Skin("well");
            }
            return field;
        }

        static void AskCode(App app, Action added)
        {
            var box = PopupPanel.Build("ADD A FRIEND", out var content, "blue", 900);
            content.Add(Ui.Body(Ui.NoOrphan("Type your friend's player code. They'll see your request under Friends."), 32, Ui.Muted));
            var field = CodeField(8);
            content.Add(field);
            Action close = null;
            var send = Ui.KitButton("Send request", () =>
            {
                string code = (field.value ?? "").Trim();
                if (code.Length == 0)
                {
                    app.Ui.Toast("Type your friend's code first");
                    return;
                }
                close?.Invoke();
                Send(app, code, added).Forget("friends.add");
            }, Ui.Look.Primary, "person_add", 140, 48);
            send.style.marginTop = 34;
            content.Add(send);
            close = PopupPanel.Open(box);
        }

        static async Awaitable Send(App app, string code, Action added)
        {
            try
            {
                bool friends = await SocialApi.Shared.SendRequest(code);
                app.Ui.Toast(friends ? "You're friends now!" : "Request sent");
                added?.Invoke();
            }
            catch (Exception e)
            {
                Friendly.Noticed(e, "friends.add");
                app.Ui.Toast(SocialApi.RequestError(e));
            }
        }

        static void ConfirmRemove(Friend f, Action remove)
        {
            var box = PopupPanel.Build("REMOVE FRIEND?", out var content, "red", 900);
            var face = Face(f.Name, f.Avatar, null, 180);
            face.style.alignSelf = Align.Center;
            content.Add(face);
            var name = Ui.Title(f.Name ?? "", 56, Ui.Ink);
            name.style.marginTop = 10;
            content.Add(name);
            content.Add(Ui.Body(Ui.NoOrphan("They won't be told. You can add each other again with your codes."), 30, Ui.Muted));
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 36;
            var yes = Ui.KitButton("Remove", () =>
            {
                close?.Invoke();
                remove?.Invoke();
            }, Ui.Look.Danger, "block", 130, 40);
            yes.style.flexGrow = 1;
            yes.style.flexBasis = 0;
            buttons.Add(yes);
            var keep = Ui.KitButton("Keep", () => close?.Invoke(), Ui.Look.Primary, "check", 130, 44);
            keep.style.flexGrow = 1.4f;
            keep.style.flexBasis = 0;
            keep.style.marginLeft = 20;
            buttons.Add(keep);
            content.Add(buttons);
            close = PopupPanel.Open(box);
        }

        /// <summary>A scroller as tall as its content, up to <paramref name="max"/>, for a long list in a popup.</summary>
        public static DragScroll FitScroll(float max)
        {
            var scroll = new DragScroll();
            scroll.style.flexGrow = 0;
            scroll.style.height = 0;
            scroll.Content.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float h = Mathf.Min(scroll.Content.layout.height, max);
                if (!float.IsNaN(h) && Mathf.Abs(scroll.resolvedStyle.height - h) > 0.5f) scroll.style.height = h;
            });
            return scroll;
        }

        // ---- inviting a friend into a room -----------------------------------------------------------

        /// <summary>The room's "Invite a friend": your online friends, each with Invite.</summary>
        public static void InviteToRoom(App app, string roomId) => Invite(app, roomId).Forget("friends.invite");

        static async Awaitable Invite(App app, string roomId)
        {
            if (string.IsNullOrEmpty(roomId))
            {
                app.Ui.Toast(Friendly.Error(ErrorCodes.NoSuchRoom));
                return;
            }
            FriendList list;
            try
            {
                list = await SocialApi.Shared.Friends();
            }
            catch (Exception e)
            {
                app.Ui.Toast(Friendly.Error(e, "friends.invite"));
                return;
            }
            InvitePopup(list.OnlineFriends.Where(f => !Blocklist.Shared.IsBlocked(f.PublicId)).ToList(), f => SendInvite(app, roomId, f));
        }

        static async Awaitable<bool> SendInvite(App app, string roomId, Friend f)
        {
            try
            {
                await SocialApi.Shared.InviteToRoom(roomId, f.PublicId);
                app.Ui.Toast($"Invited {f.Name}");
                return true;
            }
            catch (Exception e)
            {
                Friendly.Noticed(e, "friends.invite_send");
                app.Ui.Toast(SocialApi.RequestError(e));
                return false;
            }
        }

        /// <summary>The invite popup over the room; <paramref name="invite"/> answers whether it went.</summary>
        public static VisualElement InvitePopup(IReadOnlyList<Friend> online, Func<Friend, Awaitable<bool>> invite)
        {
            var box = PopupPanel.Build("INVITE A FRIEND", out var content, "blue", 900);
            if (online.Count == 0)
            {
                content.Add(Ui.Icon("group", 84, Ui.Dim));
                content.Add(Ui.Title("Nobody's online", 50, Ui.Ink));
                content.Add(Ui.Body(Ui.NoOrphan("None of your friends are online right now. Share the room code instead."), 30, Ui.Muted));
            }
            else
            {
                content.Add(Ui.Body(Ui.NoOrphan("Friends who are online now. They'll get an invite with the room code."), 30, Ui.Muted));
                var scroll = FitScroll(980);
                scroll.style.marginTop = 20;
                foreach (var f in online) scroll.Add(InviteRow(f, invite));
                content.Add(scroll);
            }
            PopupPanel.Open(box);
            return box;
        }

        static VisualElement InviteRow(Friend f, Func<Friend, Awaitable<bool>> invite)
        {
            var row = Ui.Row();
            row.name = "invite-row";
            row.style.alignItems = Align.Center;
            row.style.height = 150;
            row.Add(Face(f.Name, f.Avatar, PresenceColour(f), 110));
            row.Add(Text(f.Name, Ui.Body(PresenceText(f), 28, PresenceColour(f), semibold: true, align: TextAnchor.MiddleLeft)));
            Button button = null;
            button = Ui.KitButton("Invite", async () =>
            {
                button.SetEnabled(false);
                bool sent = invite != null && await invite(f);
                var label = button.Q<Label>();
                if (sent && label != null) label.text = "SENT";
                else button.SetEnabled(true);
            }, Ui.Look.Primary, null, 120, 36);
            row.Add(button);
            return row;
        }
    }
}
