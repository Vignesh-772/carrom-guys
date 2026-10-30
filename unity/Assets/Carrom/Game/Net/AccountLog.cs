// What happens to link codes and Sign in with Apple, for the log and for
// analytics: one "[account]" line per step, and one event, Reported, shaped as
// Analytics.Event takes it (a name from Names, then name/value pairs), so the
// telemetry layer forwards it in one line. Never a link code, a token, a nonce
// or a whole fingerprint: only what happened and the server's or Apple's code.
using System;
using System.Linq;
using UnityEngine;

namespace Carrom.Game.Net
{
    public readonly struct AccountEvent
    {
        /// <summary>One of <see cref="AccountLog"/>'s event names.</summary>
        public readonly string Name;
        public readonly (string Name, object Value)[] Parameters;

        public AccountEvent(string name, (string Name, object Value)[] parameters)
        {
            Name = name;
            Parameters = parameters ?? Array.Empty<(string, object)>();
        }

        public object this[string parameter] => Parameters.FirstOrDefault(p => p.Name == parameter).Value;

        public override string ToString() =>
            $"{AccountLog.Prefix} {Name}" + string.Concat(Parameters.Select(p => $" {p.Name}={p.Value}"));
    }

    public static class AccountLog
    {
        public const string Prefix = "[account]";

        // Analytics event names: contract with dashboards, so they live in EventNames with the rest.
        /// <summary>A link code was made and is on screen.</summary>
        public const string LinkCodeShown = EventNames.LinkCodeShown;
        /// <summary>This phone signed in to another phone's account with a code.</summary>
        public const string LinkCodeRedeemed = EventNames.LinkCodeRedeemed;
        /// <summary>A step of a link code failed: step (create, check, redeem) and reason (the server's code).</summary>
        public const string LinkCodeFailed = EventNames.LinkCodeFailed;
        /// <summary>A Sign in with Apple step ended: step (sheet, exchange, link, switch) and outcome.</summary>
        public const string AppleSignIn = EventNames.AppleSignIn;

        public static readonly string[] Names = { LinkCodeShown, LinkCodeRedeemed, LinkCodeFailed, AppleSignIn };

        /// <summary>
        /// Every event, on Unity's main thread, after it is logged. Subscribers must not throw; one
        /// that does is logged and the others still hear.
        /// </summary>
        public static event Action<AccountEvent> Reported;

        public static void Report(string name, params (string Name, object Value)[] parameters)
        {
            var e = new AccountEvent(name, parameters);
            Debug.Log(e.ToString());
            var reported = Reported;
            if (reported == null) return;
            foreach (Action<AccountEvent> listener in reported.GetInvocationList())
            {
                try
                {
                    listener(e);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"{Prefix} a listener failed: {ex.Message}");
                }
            }
        }

        /// <summary>The one word an error is reported as: the server's code, "network", or the exception's kind.</summary>
        public static string Reason(Exception e) => e switch
        {
            ApiException a => a.Code,
            null => "none",
            _ => e.GetType().Name,
        };
    }
}
