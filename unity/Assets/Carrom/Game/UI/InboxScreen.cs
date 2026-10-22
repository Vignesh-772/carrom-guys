// The inbox: a popup of notifications, newest first, the unread ones in bold.
// A room invite carries Join, which joins by its code the way Online's Join
// room does; a friend request offers a way to the Friends page. Opening the
// inbox marks everything read on the server, but the lines that came in
// unread stay bold while the popup is up, so the player can see what was new.
//
// The home bell asks for the unread count at most once a minute (PollIfDue),
// only for a player who has an account: it never signs anyone in.
using System;
using System.Collections.Generic;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class InboxScreen
    {
        /// <summary>What the inbox's buttons do.</summary>
        public sealed class Actions
        {
            /// <summary>Join a room by its code.</summary>
            public Action<string> Join;
            public Action Friends;
            /// <summary>Not connected: sign in and open the inbox again.</summary>
            public Action Connect;
        }

        public const string RowName = "inbox-row";
        public const string TitleName = "inbox-title";
        public const string UnreadClass = "inbox-unread";
        public const string JoinName = "inbox-join";

        public static void Show(App app) => Open(app).Forget("inbox.open");

        static async Awaitable Open(App app)
        {
            var act = ActionsFor(app);
            var box = Build(out var holder);
            PopupPanel.Open(box, screen: "inbox");
            var session = Session.Shared;
            if (!session.IsSignedIn && !session.HasStoredSession)
            {
                Fill(box, holder, null, act);
                return;
            }
            holder.Add(Ui.Body("Loading…", 32, Ui.Muted));
            Inbox inbox = null;
            try
            {
                inbox = await SocialApi.Shared.Notifications();
            }
            catch (ApiException e) when (e.IsNetwork)
            {
                // Shown as offline below.
            }
            catch (Exception e)
            {
                PopupPanel.Close(box, null);
                app.Ui.Toast(Friendly.Error(e, "inbox.load"));
                return;
            }
            // Closed while it loaded: nothing was seen, so nothing is marked read.
            if (box.panel == null) return;
            // A blocked player's friend requests are not shown.
            inbox?.Notifications.RemoveAll(n => Blocklist.Shared.IsBlocked(SocialApi.ReadId(n.Data?["public_id"])));
            Fill(box, holder, inbox, act);
            if (inbox != null) MarkRead().Forget("inbox.mark_read");
        }

        static async Awaitable MarkRead()
        {
            try
            {
                await SocialApi.Shared.MarkAllRead();
            }
            catch (Exception e)
            {
                // The lines stay unread on the server and come back bold next time.
                Debug.LogWarning("[carrom] marking the inbox read failed: " + e.Message);
            }
        }

        static Actions ActionsFor(App app) => new Actions
        {
            Join = code => OnlineScreens.JoinByCode(app, code).Forget("inbox.join"),
            Friends = () => FriendsScreen.Show(app),
            Connect = () => Connect(app).Forget("inbox.connect"),
        };

        static async Awaitable Connect(App app)
        {
            if (await OnlineScreens.SignIn(app)) Show(app);
        }

        // ---- the popup ---------------------------------------------------------------------------

        /// <summary>The inbox popup filled at once (no loading), and opened.</summary>
        public static VisualElement Popup(Inbox inbox, Actions act)
        {
            var box = Build(out var holder);
            Fill(box, holder, inbox, act);
            PopupPanel.Open(box);
            return box;
        }

        static VisualElement Build(out VisualElement holder)
        {
            var box = PopupPanel.Build("INBOX", out var content, "blue", 980);
            holder = Ui.Column();
            holder.name = "inbox-list";
            content.Add(holder);
            return box;
        }

        static void Fill(VisualElement box, VisualElement holder, Inbox inbox, Actions act)
        {
            holder.Clear();
            if (inbox == null)
            {
                holder.Add(FriendsScreen.Offline("Connect to see your messages", "Friend requests and room invites need the internet.",
                    act?.Connect == null ? null : (Action)(() => PopupPanel.Close(box, act.Connect))));
                return;
            }
            if (inbox.Notifications.Count == 0)
            {
                var empty = Ui.Column().NoPick();
                empty.style.alignItems = Align.Center;
                empty.style.paddingTop = 10;
                empty.style.paddingBottom = 10;
                empty.Add(Ui.Icon("notifications", 96, Ui.Dim));
                empty.Add(Ui.Title("All caught up", 50, Ui.Ink));
                empty.Add(Ui.Body(Ui.NoOrphan("Friend requests, room invites and rewards show up here."), 30, Ui.Muted));
                holder.Add(empty);
                return;
            }
            var scroll = FriendsScreen.FitScroll(1180);
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < inbox.Notifications.Count; i++)
            {
                if (i > 0) scroll.Add(CareerWidgets.Divider(8));
                scroll.Add(Row(box, inbox.Notifications[i], act, now));
            }
            holder.Add(scroll);
        }

        static string IconFor(string kind) => kind switch
        {
            Notice.FriendRequest => "person_add",
            Notice.FriendAccepted => "group",
            Notice.RoomInvite => "groups",
            Notice.GameUpdate => "sports_esports",
            Notice.Reward => "redeem",
            _ => "notifications",
        };

        static VisualElement Row(VisualElement box, Notice n, Actions act, DateTime now)
        {
            bool unread = !n.Read;
            var row = Ui.Row();
            row.name = RowName;
            row.style.alignItems = Align.Center;
            row.style.paddingTop = row.style.paddingBottom = 16;
            var disc = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(new Color(0, 0, 0, unread ? 0.45f : 0.25f)).Round(46);
            disc.Size(92, 92);
            disc.style.flexShrink = 0;
            disc.style.alignItems = Align.Center;
            disc.style.justifyContent = Justify.Center;
            disc.Add(Ui.Icon(IconFor(n.Kind), 52, unread ? Ui.Gold : Ui.Dim));
            if (unread)
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#ff3b30")).Round(11);
                dot.Size(22, 22);
                dot.style.position = Position.Absolute;
                dot.style.top = 2;
                dot.style.right = 2;
                disc.Add(dot);
            }
            row.Add(disc);

            var text = Ui.Column().NoPick();
            text.style.marginLeft = 24;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            // Unread lines are set bold, read ones in the regular face, a shade quieter.
            var title = Ui.Body(n.Title ?? "", 36, unread ? Ui.Ink : Ui.Muted, semibold: unread, align: TextAnchor.MiddleLeft);
            title.name = TitleName;
            if (unread) title.AddToClassList(UnreadClass);
            title.style.whiteSpace = WhiteSpace.Normal;
            text.Add(title);
            if (!string.IsNullOrEmpty(n.Body))
            {
                var body = Ui.Body(n.Body, 30, unread ? Ui.Muted : Ui.Dim, align: TextAnchor.MiddleLeft);
                body.style.whiteSpace = WhiteSpace.Normal;
                text.Add(body);
            }
            if (n.CreatedAt != default) text.Add(Ui.Body(Ago(n.CreatedAt, now), 28, Ui.Dim, align: TextAnchor.MiddleLeft));
            row.Add(text);

            string code = n.RoomCode;
            if (n.Kind == Notice.RoomInvite && !string.IsNullOrEmpty(code) && act?.Join != null)
            {
                var join = Ui.KitButton("Join", () => PopupPanel.Close(box, () => act.Join(code)), Ui.Look.Primary, "arrow_forward", 120, 38);
                join.name = JoinName;
                join.style.marginLeft = 16;
                row.Add(join);
            }
            else if (n.Kind == Notice.FriendRequest && act?.Friends != null)
            {
                var view = Ui.KitButton("View", () => PopupPanel.Close(box, act.Friends), Ui.Look.Cream, null, 120, 36);
                view.style.marginLeft = 16;
                row.Add(view);
            }
            return row;
        }

        /// <summary>"just now", "5 min ago", "3 h ago", "2 d ago", else the date.</summary>
        public static string Ago(DateTime atUtc, DateTime nowUtc)
        {
            var d = nowUtc - atUtc;
            if (d.TotalMinutes < 1) return "Just now";
            if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
            if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
            if (d.TotalDays < 7) return $"{(int)d.TotalDays} d ago";
            return atUtc.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ---- the home bell ------------------------------------------------------------------------

        /// <summary>
        /// Asks for the unread count when the player has an account and a minute has passed
        /// since the last ask. The answer arrives as SocialApi.UnreadChanged.
        /// </summary>
        public static void PollIfDue()
        {
            var session = Session.Shared;
            if (!session.IsSignedIn && !session.HasStoredSession) return;
            if (!SocialApi.PollDue(Time.realtimeSinceStartupAsDouble)) return;
            Poll().Forget("inbox.poll");
        }

        static async Awaitable Poll()
        {
            try
            {
                await SocialApi.Shared.Notifications();
            }
            catch (Exception)
            {
                // The bell is decoration: it keeps its last count and asks again in a minute.
            }
        }
    }
}
