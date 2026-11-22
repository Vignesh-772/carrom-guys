// Friends, friend requests, room invites and the notification inbox over REST
// (docs/api.md, "Friends" and "Notifications"). Calls go through the Session
// as Economy's do, or through any ApiCall a test hands in.
//
// Parsing is lenient the way ProgressApi's is: a field of the wrong shape
// reads as missing, so a renamed field shows an empty name rather than a
// screen that will not open. Ids are kept as strings whether the server sends
// numbers or text, because the client only ever hands them back.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class Friend
    {
        public string PublicId;
        public string Name;
        /// <summary>An avatar id ("avatar_07"), or null when they never picked one.</summary>
        public string Avatar;
        public bool Online;
        public bool Playing;
        /// <summary>Tournament rooms they have won; 0 from servers before tournaments.</summary>
        public int TournamentTrophies;

        public static Friend From(JToken t)
        {
            if (!(t is JObject o)) return null;
            return new Friend
            {
                PublicId = SocialApi.ReadId(o["public_id"]),
                Name = Lenient.Str(o["name"]),
                Avatar = Lenient.Str(o["avatar"]),
                Online = Lenient.Bool(o["online"]) ?? false,
                Playing = Lenient.Bool(o["playing"]) ?? false,
                TournamentTrophies = Models.Count(o["tournament_trophies"]),
            };
        }
    }

    public sealed class FriendRequest
    {
        public string Id;
        public string PublicId;
        public string Name;
        public string Avatar;
        public DateTime CreatedAt;

        public static FriendRequest From(JToken t)
        {
            if (!(t is JObject o)) return null;
            return new FriendRequest
            {
                Id = SocialApi.ReadId(o["id"]),
                PublicId = SocialApi.ReadId(o["public_id"]),
                Name = Lenient.Str(o["name"]),
                Avatar = Lenient.Str(o["avatar"]),
                CreatedAt = SocialApi.ReadTime(o["created_at"]),
            };
        }
    }

    /// <summary>GET /friends.</summary>
    public sealed class FriendList
    {
        public List<Friend> Friends = new List<Friend>();
        public List<FriendRequest> RequestsIn = new List<FriendRequest>();
        public List<FriendRequest> RequestsOut = new List<FriendRequest>();

        public IEnumerable<Friend> OnlineFriends => Friends.Where(f => f.Online);

        public static FriendList From(JToken t)
        {
            var o = t as JObject;
            return new FriendList
            {
                Friends = SocialApi.Many(o?["friends"], Friend.From),
                RequestsIn = SocialApi.Many(o?["requests_in"], FriendRequest.From),
                RequestsOut = SocialApi.Many(o?["requests_out"], FriendRequest.From),
            };
        }
    }

    /// <summary>One line of the inbox.</summary>
    public sealed class Notice
    {
        public const string FriendRequest = "friend_request";
        public const string FriendAccepted = "friend_accepted";
        public const string RoomInvite = "room_invite";
        public const string GameUpdate = "game_update";
        public const string Reward = "reward";

        public string Id;
        public string Kind;
        public string Title;
        public string Body;
        public JObject Data;
        public bool Read;
        public DateTime CreatedAt;

        /// <summary>A room invite's room code; null for anything else.</summary>
        public string RoomCode => Kind == RoomInvite ? Lenient.Str(Data?["code"]) : null;
        public string RoomId => Kind == RoomInvite ? SocialApi.ReadId(Data?["room_id"]) : null;

        public static Notice From(JToken t)
        {
            if (!(t is JObject o)) return null;
            return new Notice
            {
                Id = SocialApi.ReadId(o["id"]),
                Kind = Lenient.Str(o["kind"]),
                Title = Lenient.Str(o["title"]),
                Body = Lenient.Str(o["body"]),
                Data = o["data"] as JObject,
                Read = Lenient.Bool(o["read"]) ?? false,
                CreatedAt = SocialApi.ReadTime(o["created_at"]),
            };
        }
    }

    /// <summary>GET /notifications, newest first.</summary>
    public sealed class Inbox
    {
        public int Unread;
        public List<Notice> Notifications = new List<Notice>();

        public static Inbox From(JToken t)
        {
            var o = t as JObject;
            var list = SocialApi.Many(o?["notifications"], Notice.From);
            // Stable, so notices with the same time keep the server's order.
            list = list.OrderByDescending(n => n.CreatedAt).ToList();
            return new Inbox
            {
                // An older server without the count: count the unread lines.
                Unread = Lenient.Int(o?["unread"]) ?? list.Count(n => !n.Read),
                Notifications = list,
            };
        }
    }

    public sealed class SocialApi
    {
        static SocialApi _shared;
        public static SocialApi Shared => _shared ??= new SocialApi(Session.Shared.Authed);

        /// <summary>The last unread count seen, or -1 before any. Main thread only.</summary>
        public static int LastUnread { get; private set; } = -1;

        /// <summary>When the inbox was last asked (realtime seconds), so the bell polls at most once a minute.</summary>
        public static double LastPolledAt { get; private set; } = double.NegativeInfinity;

        public const double PollSeconds = 60;

        /// <summary>Raised whenever a newer unread count is known.</summary>
        public static event Action<int> UnreadChanged;

        readonly ApiCall _call;

        public SocialApi(ApiCall call) => _call = call ?? throw new ArgumentNullException(nameof(call));

        public static void PublishUnread(int unread)
        {
            unread = Math.Max(0, unread);
            if (unread == LastUnread) return;
            LastUnread = unread;
            UnreadChanged?.Invoke(unread);
        }

        /// <summary>True when a minute has passed since the inbox was last asked.</summary>
        public static bool PollDue(double now) => now - LastPolledAt >= PollSeconds;

        public async Awaitable<FriendList> Friends() => FriendList.From(await _call("GET", "/friends", null));

        /// <summary>
        /// Sends a friend request by player code. True when it accepted their earlier
        /// request instead and you are friends now. 404 no_such_player,
        /// 400 cannot_befriend_self, 409 already_friends / already_requested /
        /// too_many_friends, 429 too_many_requests, 403 social_locked.
        /// </summary>
        public async Awaitable<bool> SendRequest(string publicId)
        {
            var body = new JObject { ["public_id"] = (publicId ?? "").Trim().ToUpperInvariant() };
            var answer = await _call("POST", "/friends/requests", body);
            return Lenient.Bool(answer?["friends"]) ?? false;
        }

        public async Awaitable Accept(string requestId) =>
            await _call("POST", "/friends/requests/" + Uri.EscapeDataString(requestId ?? "") + "/accept", new JObject());

        public async Awaitable Decline(string requestId) =>
            await _call("POST", "/friends/requests/" + Uri.EscapeDataString(requestId ?? "") + "/decline", new JObject());

        public async Awaitable Remove(string publicId) =>
            await _call("DELETE", "/friends/" + Uri.EscapeDataString(publicId ?? ""), null);

        /// <summary>Invites a friend into your private room. 403 not_friends, 404 no_such_room.</summary>
        public async Awaitable InviteToRoom(string roomId, string publicId) =>
            await _call("POST", "/rooms/" + Uri.EscapeDataString(roomId ?? "") + "/invite", new JObject { ["public_id"] = publicId });

        public async Awaitable<Inbox> Notifications()
        {
            LastPolledAt = Time.realtimeSinceStartupAsDouble;
            var inbox = Inbox.From(await _call("GET", "/notifications", null));
            PublishUnread(inbox.Unread);
            return inbox;
        }

        /// <summary>Marks the whole inbox read.</summary>
        public async Awaitable MarkAllRead()
        {
            await _call("POST", "/notifications/read", new JObject());
            PublishUnread(0);
        }

        /// <summary>What a friend request's refusal means, in plain words.</summary>
        public static string RequestError(Exception e) => e is ApiException a ? RequestError(a.Code, a.Message) : Friendly.Error(e);

        public static string RequestError(string code, string serverMessage = null) => code switch
        {
            "no_such_player" => "No player has that code. Check it and try again.",
            "cannot_befriend_self" => "That's your own code. Ask your friend for theirs.",
            "already_friends" => "You're already friends.",
            "already_requested" => "You've already asked. Waiting for them to accept.",
            "too_many_friends" => "Your friends list is full. Remove someone to add more.",
            "too_many_requests" => "That's a lot of requests. Try again later.",
            "social_locked" => "Friends aren't available on this account.",
            "not_friends" => "You can only invite your friends.",
            _ => Friendly.Error(code, serverMessage),
        };

        // ---- lenient readers --------------------------------------------------------------------

        /// <summary>An id as text, whether the server sent a string or a number.</summary>
        public static string ReadId(JToken t)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.String) return (string)t;
            long? n = Lenient.Long(t);
            return n?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static DateTime ReadTime(JToken t)
        {
            if (t != null && t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
            string s = Lenient.Str(t);
            return s != null && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : default;
        }

        public static List<T> Many<T>(JToken t, Func<JToken, T> read) where T : class =>
            t is JArray a ? a.Select(read).Where(x => x != null).ToList() : new List<T>();
    }
}
