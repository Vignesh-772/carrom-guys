// Every Play Games sign-in step's outcome, in one place. Each is one log line with
// a stable "[signin]" prefix (a warning when it failed), so `adb logcat | grep
// '\[signin\]'` finds the real reason on any build, and one event, Reported, which
// the telemetry layer turns into analytics events and non-fatals. A player only
// ever sees the short text PlayGamesAccount chooses; Detail is for the log.
using System;
using Carrom.Game.Services;
using UnityEngine;

namespace Carrom.Game.Net
{
    public readonly struct SignInOutcome
    {
        /// <summary>What started it: <see cref="SignInLog.Launch"/>, <see cref="SignInLog.Button"/> or <see cref="SignInLog.GameSignIn"/>.</summary>
        public readonly string Flow;
        public readonly PlayGamesStep Step;
        /// <summary>
        /// Play Games' answer, classified (PlayGamesFacts). For the server's steps (exchange, link,
        /// switch): Ok, Network when no answer came, Failed otherwise, with <see cref="ServerCode"/>.
        /// </summary>
        public readonly PlayGamesStatus Status;
        /// <summary>Google's status code for Play Games' steps, the HTTP status for the server's (0: no answer); -1 for none.</summary>
        public readonly int Code;
        /// <summary>The server's error code for its steps (bad_identity, provider_unavailable, identity_taken…); null otherwise.</summary>
        public readonly string ServerCode;
        /// <summary>The player saw one of Google's own screens during the step.</summary>
        public readonly bool ShownUi;
        public readonly long ElapsedMs;
        /// <summary>Play Games' or the server's own words, for the log only. May be long; never shown to a player.</summary>
        public readonly string Detail;

        public SignInOutcome(string flow, PlayGamesStep step, PlayGamesStatus status, int code, string serverCode, bool shownUi, long elapsedMs, string detail)
        {
            Flow = flow ?? SignInLog.GameSignIn;
            Step = step;
            Status = status;
            Code = code;
            ServerCode = serverCode;
            ShownUi = shownUi;
            ElapsedMs = elapsedMs;
            Detail = detail;
        }

        /// <summary>One stable snake_case word for dashboards: the server's code for its steps, else the status.</summary>
        public string Classification => ServerCode ?? SignInLog.Name(Status);

        /// <summary>
        /// False for what is only a state: nobody signed in to Play Games at launch, no Play Games
        /// on this phone, a new player asked for an age, a Play Games player who has a profile already,
        /// a profile waiting to be deleted.
        /// </summary>
        public bool IsFailure
        {
            get
            {
                if (Status == PlayGamesStatus.Ok) return false;
                if (Step == PlayGamesStep.Check && (Status == PlayGamesStatus.NotSignedIn || Status == PlayGamesStatus.Unavailable)) return false;
                return ServerCode != ErrorCodes.AgeBracketRequired && ServerCode != ErrorCodes.IdentityTaken && ServerCode != ErrorCodes.AccountDeleted;
            }
        }

        public override string ToString() =>
            $"{SignInLog.Prefix} flow={Flow} step={SignInLog.Name(Step)} outcome={Classification} code={Code} ui={(ShownUi ? "yes" : "no")} ms={ElapsedMs}"
            + (string.IsNullOrEmpty(Detail) ? "" : " detail=" + Detail);
    }

    public static class SignInLog
    {
        public const string Prefix = "[signin]";

        /// <summary>A launch, signing in by itself.</summary>
        public const string Launch = "launch";
        /// <summary>The player's "Sign in with Play Games" (profile or account popup).</summary>
        public const string Button = "button";
        /// <summary>The game's own sign-in (going online, the age gate) taking the Play Games path.</summary>
        public const string GameSignIn = "sign_in";

        /// <summary>
        /// Every outcome, on Unity's main thread, after it is logged. Subscribers must not throw;
        /// one that does is logged and the others still hear.
        /// </summary>
        public static event Action<SignInOutcome> Reported;

        public static void Report(in SignInOutcome outcome)
        {
            if (outcome.IsFailure) Debug.LogWarning(outcome.ToString());
            else Debug.Log(outcome.ToString());
            var reported = Reported;
            if (reported == null) return;
            foreach (Action<SignInOutcome> listener in reported.GetInvocationList())
            {
                try
                {
                    listener(outcome);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"{Prefix} a listener failed: {e.Message}");
                }
            }
        }

        /// <summary>A Play Games step's outcome.</summary>
        public static void Report(string flow, PlayGamesStep step, in PlayGamesResult result, long elapsedMs) =>
            Report(new SignInOutcome(flow, step, result.Status, result.Code, null, result.ShownUi, elapsedMs, result.Message));

        /// <summary>A server step's outcome: null <paramref name="error"/> is a success.</summary>
        public static void Report(string flow, PlayGamesStep step, ApiException error, long elapsedMs)
        {
            if (error == null)
            {
                Report(new SignInOutcome(flow, step, PlayGamesStatus.Ok, -1, null, false, elapsedMs, null));
                return;
            }
            var status = error.IsNetwork ? PlayGamesStatus.Network : PlayGamesStatus.Failed;
            Report(new SignInOutcome(flow, step, status, error.Status, error.Code, false, elapsedMs, error.Message));
        }

        public static string Name(PlayGamesStep step) => step switch
        {
            PlayGamesStep.Check => "check",
            PlayGamesStep.SignIn => "sign_in",
            PlayGamesStep.Code => "code",
            PlayGamesStep.Update => "update",
            PlayGamesStep.Exchange => "exchange",
            PlayGamesStep.Link => "link",
            PlayGamesStep.Switch => "switch",
            _ => step.ToString().ToLowerInvariant(),
        };

        public static string Name(PlayGamesStatus status) => status switch
        {
            PlayGamesStatus.Ok => "ok",
            PlayGamesStatus.NotSignedIn => "not_signed_in",
            PlayGamesStatus.Cancelled => "cancelled",
            PlayGamesStatus.Unavailable => "unavailable",
            PlayGamesStatus.Failed => "failed",
            PlayGamesStatus.Network => "network",
            PlayGamesStatus.Misconfigured => "misconfigured",
            PlayGamesStatus.PlayServicesOutdated => "play_services_outdated",
            PlayGamesStatus.Timeout => "timeout",
            _ => status.ToString().ToLowerInvariant(),
        };
    }
}
