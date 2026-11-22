# Analytics and crash reporting

What the app sends to Firebase Analytics (GA4) and Crashlytics, when, and how to
read it. It answers three questions: where players go, where they drop off, and
where the game is slow or broken. Event and parameter names are contract with
the GA4 custom definitions and the funnels below: rename one and a dashboard
breaks, so add a new name instead.

## How it works

- `Game/Telemetry/` is the whole C# side; `Plugins/Android/Telemetry.androidlib`
  (TelemetryBridge.java, Firebase BoM 34.19.0: analytics, crashlytics,
  crashlytics-ndk) the whole Android side, and `Plugins/iOS/CarromFirebase.mm`
  (firebase-ios-sdk 13.2.0: FirebaseAnalyticsCore, FirebaseCrashlytics, from
  iPhone build 11) the whole iPhone side, reading the same batches. There is no
  Firebase Unity SDK and no Crashlytics Gradle plugin. Both apps report to the
  one Firebase project and GA4 property, each as its own data stream, so
  GA4's `platform` dimension tells them apart; the event names and parameters
  below are the same on both.
- `Analytics.Event(name, params)` and `Crash.Log` / `Crash.Key` /
  `Crash.Report(e, where)` / `Crash.Failure(type, message, where)` are safe from
  any thread and never throw. They queue; `TelemetryLoop` (a player-loop
  system) drains the queue on Unity's main thread once a frame and hands the
  bridge one JSON batch (`TelemetryBatch`). Only the watchdog sends directly,
  from its own thread (on Android attached to the JVM).
- Anywhere but an Android or iPhone player (the editor, the compile harness,
  the tests) no sink is installed and every call returns at once.
- `TelemetryHooks` (SubsystemRegistration) turns what nobody caught into
  non-fatals: exceptions and errors Unity logs, unobserved tasks, unhandled
  exceptions. Warnings and the game's own `[carrom]`/`[net]`/`[progress]` lines
  become breadcrumbs. Starting an Awaitable with `.Forget("where")` (never
  `_ = Foo()`) is what lets its exception reach any of this.
- A launch reports each failure once: the signature is the exception's short
  type, where it was caught, and the first three frames of the game's own code.
  At most `nonfatal_session_cap` (8) different failures go per launch; the rest
  are counted in the key `nonfatals_dropped`.
- Text that leaves the phone goes through `TelemetryScrub` (tokens, JWTs,
  Play Games codes, emails); "Report a problem"'s log does too.

## Consent

Decided by `Telemetry.Decide` whenever an input changes (`TelemetryHooks.ApplyConsent`):

| Player / build | Analytics | Crashlytics | User id |
|---|---|---|---|
| Settings → Share usage and crash data **off** | off | off (unsent reports deleted) | none |
| Age bracket `under_13` (the age gate's answer, then the server's) | off | on | none |
| Development build | off unless Settings' developer toggle "Analytics from this build" is on | on, key `dev_build` = true | server id |
| Everyone else | on (unless Remote Config `analytics_enabled` = false) | on | server id |

The user id is the server's opaque `user.id` (not the name or player code), so a
"Report a problem" can be matched to that player's crashes. Collection starts
off in the manifest (`firebase_analytics_collection_enabled=false`) and the
bridge turns it on once the consent is known; Crashlytics is on from process
start so crashes before Unity draws are caught. The SDKs remember the last
decision across launches. Players who never went online have no age bracket and
count as adults.

Remote Config (`remoteconfig/remoteconfig.template.json`, group Telemetry):
`analytics_enabled` (kill switch), `perf_sample_percent` (share of installs, by a
fixed per-install bucket, that send `perf_*` and `art_paint`),
`nonfatal_session_cap`.

## Events

`kind` is one of `computer`, `pass_play`, `journey`, `career`, or for an online match its `match_found.kind`: `quick`, `friendly` (a room's; an older server's room code counts) or `tournament`. Watching someone else's tournament match is `spectate` where a kind is named (Crashlytics keys); it sends no `match_start`, `match_end` or `match_quit`, only `tournament_spectate`.

| Event | When | Parameters |
|---|---|---|
| `screen_view` | A screen or popup with a name opens (UiRoot.Show/Push, PopupPanel.Open); closing a popup views the screen beneath again | `screen_name`, `screen_class` = carrom |
| `startup_timing` | Once a launch, when the home screen is revealed (`ready`) | `pre_unity_ms` (process start to the first script), then a `<phase>_ms` for each `StartupTimings` mark in the order reached: `scripts`, `before_scene`, `after_scene`, `app_awake`, `first_frame`, App's launch steps (`lighting`, `camera`, `board`, `table_drawn`, `sound`, `match`, `home`), `home_drawn` (drawn under the loading view), `board_art` (first board painted, when it came first), `reveal`, `ready`; `total_ms` (process start to `ready`), `first_run` (first launch of this build: IL2CPP unpacks), `backgrounded`, `gfx_api`, `ram_mb` |
| `startup_incomplete` | The last launch never reached `ready` | `last_phase` (the last checkpoint it passed: a launch step, `first_frame`, `before_scene`…), `backgrounded`, `crashed` (Crashlytics saw a crash) |
| `match_start` | A match begins on the table | `kind`, `mode`, `players`, `cpu_level`, `cpu_style`, `nth` (matches this launch) |
| `match_end` | The result is in | `kind`, `mode`, `players`, `result` (win, loss, none, pass_play), `reason`, `shots`, `my_shots`, `fouls`, `pots`, `secs`, `sim_ms_max`/`sim_ms_avg` (main-thread shot replay), `desyncs` (online), `fps_avg`, `slow_pct`, `jank`, `worst_ms`, `plan_ms_max`/`plan_ms_avg` (computer), then counters other code adds with `GameEvents.Count`: `ignored_taps` (a touch on the board that played nothing) and `aim_aborts` (a pull let go, or taken back by the OS, with no shot armed), from `AimInput` |
| `match_quit` | Left before the result | `kind`, `shots`, `via` (home, new_match), `secs` |
| `level_start` / `level_end` | A Journey stage (GA4's recommended pair) | `level_name` (stage id); end adds `success`, `stars`, `shots` |
| `career_event_start` / `career_event_end` | A career match | `event_id`; end adds `result` |
| `sign_in_result` | A sign-in or link outcome | The game's sign-in (going online): `method` (stored, device, play_games), `flow` (online, age_gate), `status` (ok, age_gate, account_deleted, play_games_unreachable, failed), `code` (the server's error code or the exception's type). A new install that came in another way before the age gate: `method` apple or link_code, `flow` way_in, `status` ok. Every Play Games step (`SignInLog.Reported`): `method` = play_games, `flow` (launch, button, sign_in: the game's sign-in taking the Play Games path), `step` (check, sign_in, code, update, exchange, link, switch), `status` (`SignInOutcome.Classification`: ok, not_signed_in, cancelled, unavailable, failed, network, misconfigured, play_services_outdated, timeout, or the server's own code such as bad_identity, provider_unavailable, identity_taken), `code` (Google's status code, or the server's HTTP status), `ui` (Google's own screen was shown), `ms`. A player declining to switch to their Play Games profile: `flow` switch, `status` kept_guest |
| `age_gate_view` / `age_gate_done` | The age question; never the answer | done: `result` (answered, dismissed) |
| `room_create` | Create room answered | `players`, `mode`, `result` |
| `room_join` | Join answered | `via` (code, invite), `result`, `kind` (friendly, tournament: the room joined) |
| `room_start` / `room_leave` | The host's Start, anyone's Leave | `players` (seated now); start adds `seats` (the room's size: 3 of 4 starts Freestyle) and `result` (ok, not_full); a tournament room's leave adds `kind` = tournament |
| `tournament_create` | Create tournament answered (a server before tournaments counts as failed) | `seats` (3 to 8), `mode`, `result` (ok, failed) |
| `tournament_start` | The host's START TOURNAMENT | `players` (present), `result` (ok, too_few, failed) |
| `tournament_ready` | I'M READY at the player's own gate | `round` (0 first), `rounds`, `result` (ok, failed) |
| `tournament_spectate` | Watch a live match | `round`, `rounds`, `via` (bracket, switch), `result` (ok, failed) |
| `tournament_result` | The player's own tournament match ended | `round`, `rounds`, `result` (through, out, champion, runner_up), `reason` |
| `tournament_end` | A tournament seen running on this phone stopped (once each) | `status` (finished, abandoned), `ended` (server_restart, closed, everyone_left), `entrants`, `place` (0 when none), `champion` (this player won it) |
| `net_desync` | This build's replay of a server shot disagreed (once a match) | `turn`, `replay_failed` |
| `net_rules_mismatch` | A match the server plays on another rules version than this app's: a server deployed out of order (docs/api.md, Rules versions). Also a `RulesMismatchMatch` non-fatal | `match_rules`, `app_rules`, `kind` |
| `link_code_shown` | A link code was made and is on screen (`AccountLog.Reported`, as are the next three) | `expires_in` (seconds) |
| `link_code_redeemed` | This phone signed in to another phone's account with a code | `left_behind` (this phone's own account was left), `identity` (play_games, apple or none: what the redeem offered), `attached` (the providers the server attached, comma-separated) |
| `link_code_failed` | A link-code step failed | `step` (create, check, redeem), `reason` (the server's code, network, or the exception's type), `status` (HTTP, or -1) |
| `apple_sign_in` | A Sign in with Apple step ended (iPhone only, so sent from build 11) | `step` (sheet, exchange, link, switch), `outcome` (sheet: ok, cancelled, unavailable, timeout, failed; else ok or the server's code), `code` (Apple's error code or the HTTP status) |
| `purchase_intent` | A buy or equip button, before the server answers | `kind` (room_card, coin_pack, striker, board, coins), `item_id`, `action` (buy, equip) |
| `rewarded_ad` | Each step of a rewarded ad (`AdFunnel.Step`) | `step` (offer_shown, started, rewarded, failed), `reward` (coins, room_card), `placement` (shop, rooms), `detail` (rewarded: credited, pending; failed: not_earned, no_fill, cap_reached, test_only, busy, unavailable, failed) |
| `coming_soon_view` | A "Coming soon" popup: demand for what to open next | `feature` (e.g. online_quick_match, the_store; tournament_rooms until tournaments opened behind their flag) |
| `settings_change` | A setting changed | `setting`, `value` |
| `report_problem` | A problem report sent | `category`, `with_log`, `result` |
| `ui_error` | The player was shown an error for a failed action | `where`, `code` (server code, or client), `status`, `error` (client exception type) |
| `perf_frames` | Per screen when the app goes to the background; per match at its end (sampled) | `screen` (or match), `kind`, `target_fps`, `frames`, `secs`, `fps_avg`, `slow_pct` (frames over 1.5 target frames), `jank` (≥100 ms), `frozen` (≥700 ms), `worst_ms`, histogram `ms_lt20`, `ms_20_33`, `ms_33_50`, `ms_50_100`, `ms_100_250`, `ms_250_700`, `ms_gt700` |
| `perf_hitch` | A single frame over 700 ms, up to 3 a launch (sampled) | `ms`, `screen`, `in_match`, `last` (the last breadcrumb: what the game was doing) |
| `art_paint` | A texture set painted, up to 16 a launch (sampled) | `what` (board, coins, striker…), `size`, `paint_ms` (painter thread), `upload_ms` (main thread), `ok`, `in_match` |
| `low_memory` | The OS's low-memory warning (Android's, or iOS's memory warning), at most once a minute | `screen`, `in_match`, `heap_mb`, `ram_mb` |
| `tier_step_down` | A phone on Auto played slowly long enough to drop a graphics tier (`QualityTier.StepDown`, kept until the next app version) | `from`, `to` (low, medium, high), `detected` (Auto's own pick for the phone) |

Firebase also logs its own `first_open`, `session_start`, `user_engagement`,
`app_update` and `app_remove`.

**User properties:** `account` (none, guest, play_games, account), `quality`
(the player's pick in Settings: auto, low, medium, high), `device_tier` (the
tier in force, `QualityTier.Current`: low, medium, high; it follows a
step-down), `rules` (the app's rules version), `gfx_api`, `ram_band` (2gb …
8gb_plus), `perf_sampled`.

## Crashlytics

**Keys on every report:** `build`, `version`, `dev_build`, `rules` (the app's
rules version; the wire has no version of its own), `unity`, `quality` (the
pick), `tier` and `tier_auto` (the tier in force, and Auto's own), `server`
(production, override), `gfx_api`, `gpu`, `ram_mb`, `cpu_cores`, `screen`,
`in_match`, `match_kind`, `nonfatals_dropped`.
**On each non-fatal:** `where`, `screen_at_report`, and its own keys.

**Non-fatals the game notices itself** (no exception, grouped by `where`):
`Desync` (online.replay: match_id, turn, local_hash, server_hash),
`ReplayDisagreed` (match.replay), `PlannerIllegalShot` (planner),
`WireParse` (socket.read), `StartupIncomplete` (startup), `MainThreadHang`
(watchdog: no frame for 6 s with the app in focus; breadcrumbs attached),
`PlayGamesSignIn` (sign_in.<step>: a Play Games step that failed for a reason
the player cannot fix, i.e. misconfigured, failed or timeout; flow, outcome,
code), `RulesMismatchMatch` (online.rules), `AnimationOverstayed`
(match.watchdog: the table moved on from a stuck animation).
Exceptions are grouped by their own stack, with `where` saying which catch saw
them: `art.paint`, `art.maple`, `render.setup`, `planner`, `match.replay`,
`match.step`, `match.animation`, `match.animation_end`, `match.decoration`
and `match.submit` (the table's guards: it carried on), `startup.service`
(Remote Config, Play Games or app config failing to start),
`online.settled`, `socket.supervisor`, `progress.refresh`, `save.<tag>`,
`bridge.remote_config`, `bridge.play_games`, `server_config.version_code`, every
`.Forget` site (`online.open`, `room.join`, `shop.open`…), the screens' catch-alls
(`shop.action`, `friends.load`…, which also log `ui_error`), `task.unobserved`
and `log` (anything Unity logged as an exception or error).

## Funnels (GA4 Explorations)

- **First session:** `first_open` → `screen_view`(home) → `startup_timing` →
  `match_start` → `match_end` → a second `session_start` on another day.
- **Online:** `screen_view`(online_lobby) ← `sign_in_result`(ok) → `room_create` or
  `room_join`(ok) → `room_start`(ok) → `match_end`(kind = friendly).
- **Tournament rooms:** `tournament_create`(ok) or `room_join`(kind = tournament) →
  `tournament_start`(ok) → `tournament_ready` → `match_end`(kind = tournament) →
  `tournament_result`, with `tournament_spectate` between, → `tournament_end`(finished).
- **Journey:** `level_start` → `level_end`(success) by `level_name`.
- **Shop:** `screen_view`(shop) → `purchase_intent` → no `ui_error`(where = shop.action).
- **Where it is slow:** `perf_frames` by `screen` and `device` model, `startup_timing.total_ms`
  by `ram_band`, `perf_hitch.last`.

Register these as **custom dimensions** (event scope): `kind`, `mode`, `result`,
`screen`, `status`, `method`, `flow`, `feature`, `where`, `code`, `via`, `what`,
`last_phase`, `gfx_api`; and as **custom metrics**: `secs`, `shots`, `fps_avg`,
`slow_pct`, `jank`, `worst_ms`, `sim_ms_max`, `plan_ms_max`, `total_ms`,
`pre_unity_ms`, `home_drawn_ms`, `ready_ms`, `paint_ms`, `upload_ms`, `ms`. GA4 has 50 custom
dimensions and 50 metrics per property; percentiles need the free BigQuery export.

## Release builds

Crashlytics without its Gradle plugin needs one thing at every launch: a
non-empty string resource `com.google.firebase.crashlytics.mapping_file_id`,
or it throws in Firebase's start-up provider, before Unity, on every build.
`Telemetry.androidlib/res/values/crashlytics.xml` carries a fixed default (a
test keeps it non-empty); `Editor/CrashlyticsBuildId.cs` overrides it per
release from the launcher module and `BuildScript.AndroidRelease` writes the same
id to `build/crashlytics-build-id.xml`. After `tool/unity.sh aab`, run
`tool/crashlytics_upload.sh`: it uploads the R8 mapping under that id and the
bundle's IL2CPP and native symbol tables (renamed from `.so.sym` to `.so`, the
only name the firebase CLI reads).

## Checking on a phone

- Analytics DebugView: `adb shell setprop debug.firebase.analytics.app in.vickyapp.carromguys`
  (a development build also needs Settings → seven taps on the version → "Analytics from this build").
- Crashlytics: `adb logcat -s FirebaseCrashlytics CarromTelemetry`; reports go up at the next launch.
- A native crash, once per SDK update: `UnityEngine.Diagnostics.Utils.ForceCrash(ForcedCrashCategory.AccessViolation)`
  from a development build, to confirm the NDK handler chains with Unity's and LiveKit's.
