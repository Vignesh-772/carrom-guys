// Every analytics event the game logs, by name. They are contract with the GA4
// custom definitions and the funnels in docs/analytics.md: renaming one
// breaks a dashboard, so add a new name instead. A test checks each is a name
// Firebase accepts.
//
// Pure constants, so the online layer (compiled without Unity by the net
// check) names its events the same way.
namespace Carrom.Game
{
    public static class EventNames
    {
        // ---- where players go ----
        public const string ScreenView = "screen_view";
        /// <summary>Once a launch, when the home screen is revealed: how long each phase took.</summary>
        public const string StartupTiming = "startup_timing";
        /// <summary>The last launch never reached home (a crash, a hang or a white screen before it).</summary>
        public const string StartupIncomplete = "startup_incomplete";
        public const string ComingSoonView = "coming_soon_view";
        public const string SettingsChange = "settings_change";
        public const string ReportProblem = "report_problem";

        // ---- matches ----
        public const string MatchStart = "match_start";
        public const string MatchEnd = "match_end";
        /// <summary>Left before the result: the quit button, back, or leaving the room.</summary>
        public const string MatchQuit = "match_quit";
        /// <summary>GA4's recommended pair, for Journey stages.</summary>
        public const string LevelStart = "level_start";
        public const string LevelEnd = "level_end";
        public const string CareerEventStart = "career_event_start";
        public const string CareerEventEnd = "career_event_end";

        // ---- online ----
        public const string SignInResult = "sign_in_result";
        public const string AgeGateView = "age_gate_view";
        public const string AgeGateDone = "age_gate_done";
        public const string RoomCreate = "room_create";
        public const string RoomJoin = "room_join";
        public const string RoomStart = "room_start";
        public const string RoomLeave = "room_leave";
        /// <summary>Create tournament answered: seats, mode, result (ok, failed).</summary>
        public const string TournamentCreate = "tournament_create";
        /// <summary>The host's START TOURNAMENT: players present, result (ok, too_few, failed).</summary>
        public const string TournamentStart = "tournament_start";
        /// <summary>A player said ready at their match's gate: round, rounds.</summary>
        public const string TournamentReady = "tournament_ready";
        /// <summary>A member began watching a live match: round, rounds, via (bracket, switch).</summary>
        public const string TournamentSpectate = "tournament_spectate";
        /// <summary>A player's own tournament match ended: round, rounds, result (through, out, champion, runner_up).</summary>
        public const string TournamentResult = "tournament_result";
        /// <summary>A tournament this member was in stopped: status (finished, abandoned), ended, entrants, place, champion (this player won it).</summary>
        public const string TournamentEnd = "tournament_end";
        /// <summary>This build's replay of a server shot disagreed with the server's (once per match).</summary>
        public const string NetDesync = "net_desync";
        /// <summary>A match the server plays on another rules version than this app's: a server deployed out of order.</summary>
        public const string NetRulesMismatch = "net_rules_mismatch";

        // ---- accounts (AccountLog.Reported) ----
        /// <summary>A link code was made and is on screen.</summary>
        public const string LinkCodeShown = "link_code_shown";
        /// <summary>This phone signed in to another phone's account with a code.</summary>
        public const string LinkCodeRedeemed = "link_code_redeemed";
        /// <summary>A step of a link code failed: step (create, check, redeem) and reason (the server's code).</summary>
        public const string LinkCodeFailed = "link_code_failed";
        /// <summary>A Sign in with Apple step ended: step (sheet, exchange, link, switch) and outcome.</summary>
        public const string AppleSignIn = "apple_sign_in";

        // ---- the shop ----
        /// <summary>A buy or equip button pressed, before the server answers.</summary>
        public const string PurchaseIntent = "purchase_intent";
        /// <summary>A step of a rewarded ad (AdFunnel): an offer shown, an ad started, rewarded, or fallen through.</summary>
        public const string RewardedAd = "rewarded_ad";

        // ---- where it goes wrong ----
        /// <summary>The player was shown an error ("Something went wrong…") for a failed action.</summary>
        public const string UiError = "ui_error";

        // ---- where it is slow ----
        /// <summary>Frame times on one screen since the last report (sent when the app goes to the background).</summary>
        public const string PerfFrames = "perf_frames";
        /// <summary>A single frame over 700 ms.</summary>
        public const string PerfHitch = "perf_hitch";
        /// <summary>A texture set painted: how long the painter thread and the upload took.</summary>
        public const string ArtPaint = "art_paint";
        public const string LowMemory = "low_memory";
        /// <summary>A phone on Auto played slowly long enough to drop a graphics tier (QualityTier.StepDown).</summary>
        public const string TierStepDown = "tier_step_down";
    }
}
