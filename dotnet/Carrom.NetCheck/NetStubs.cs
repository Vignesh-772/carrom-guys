// Stand-ins for the two Net classes ProgressApi names that need UnityWebRequest
// and PlayerPrefs (Economy.cs, Session.cs). Economy keeps the one thing
// ProgressApi uses, Publish, so a check can see the wallet each answer
// published. Requests go through LiveApi instead of the Session.
using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public sealed class Economy
    {
        public static Wallet LastWallet { get; private set; }
        public static int Published;

        public static void Publish(Wallet wallet)
        {
            if (wallet == null) return;
            LastWallet = wallet;
            Published++;
        }
    }

    public sealed class Session
    {
        public static Session Shared { get; } = new Session();

        public Awaitable<JToken> Authed(string method, string path, JObject body = null) =>
            throw new NotSupportedException("the net check sends through LiveApi, not the Session");
    }
}
