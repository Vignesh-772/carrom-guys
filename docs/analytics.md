# Analytics and crash reporting

What the app sends to Firebase Analytics (GA4) and Crashlytics, when, and how to
read it. It answers three questions: where players go, where they drop off, and
where the game is slow or broken. Event and parameter names are contract with
the GA4 custom definitions and the funnels below: rename one and a dashboard
breaks, so add a new name instead.

## How it works

- `Game/Telemetry/` is the whole C# side; `Plugins/Android/Telemetry.androidlib`
  (TelemetryBridge.java, Firebase BoM 34.19.0: analytics, crashlytics,
  crashlytics-ndk) the whole Android side. There is no Firebase Unity SDK and
  no Crashlytics Gradle plugin.
- `Analytics.Event(name, params)` and `Crash.Log` / `Crash.Key` /
  `Crash.Report(e, where)` / `Crash.Failure(type, message, where)` are safe from
  any thread and never throw. They queue; `TelemetryLoop` (a player-loop
  system) drains the queue on Unity's main thread once a frame and hands the
  bridge one JSON batch (`TelemetryBatch`). Only the watchdog sends directly,
  from its own thread attached to the JVM.
- Anywhere but an Android player (the editor, the compile harness, the tests,
  iOS this release) no sink is installed and every call returns at once.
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

`kind` is one of `computer`, `pass_play`, `journey`, `career`, `room`, `quick`.

| Event | When | Parameters |
|---|---|---|
| `screen_view` | A screen or popup with a name opens (UiRoot.Show/Push, PopupPanel.Open); closing a popup views the screen beneath again | `screen_name`, `screen_class` = carrom |
| `startup_timing` | Once a launch, the frame after home is drawn | `pre_unity_ms` (process start to the first script), `scripts_ms`, `before_scene_ms`, `after_scene_ms`, `app_awake_ms`, `app_built_ms`, `home_ms`, `first_frame_ms`, `home_drawn_ms`, `board_art_ms` (first board painted), `total_ms`, `first_run` (first launch of this build: IL2CPP unpacks), `backgrounded`, `gfx_api`, `ram_mb` |
| `startup_incomplete` | The last launch never drew home | `last_phase`, `backgrounded`, `crashed` (Crashlytics saw a crash) |
| `match_start` | A match begins on the table | `kind`, `mode`, `players`, `cpu_level`, `cpu_style`, `nth` (matches this launch) |
| `match_end` | The result is in | `kind`, `mode`, `players`, `result` (win, loss, none, pass_play), `reason`, `shots`, `my_shots`, `fouls`, `pots`, `secs`, `sim_ms_max`/`sim_ms_avg` (main-thread shot replay), `desyncs` (online), `fps_avg`, `slow_pct`, `jank`, `worst_ms`, `plan_ms_max`/`plan_ms_avg` (computer), then counters other code adds with `GameEvents.Count` |
| `match_quit` | Left before the result | `kind`, `shots`, `via` (home, new_match), `secs` |
| `level_start` / `level_end` | A Journey stage (GA4's recommended pair) | `level_name` (stage id); end adds `success`, `stars`, `shots` |
| `career_event_start` / `career_event_end` | A career match | `event_id`; end adds `result` |
| `sign_in_result` | A sign-in or link outcome | `method` (stored, device, play_games), `flow` (online, age_gate, launch, button, link, switch), `status` (ok, age_gate, failed, cancelled, not_signed_in, unavailable, no_code, identity_taken, refused, kept_guest), `code` |
| `age_gate_view` / `age_gate_done` | The age question; never the answer | done: `result` (answered, dismissed) |
| `room_create` | Create room answered | `players`, `mode`, `result` |
| `room_join` | Join answered | `via` (code, invite), `result` |
| `room_start` / `room_leave` | The host's Start, anyone's Leave | `players`; start adds `result` (ok, not_full) |
| `net_desync` | This build's replay of a server shot disagreed (once a match) | `turn`, `replay_failed` |
| `purchase_intent` | A buy or equip button, before the server answers | `kind` (room_card, coin_pack, striker, board, coins), `item_id`, `action` (buy, equip) |
| `coming_soon_view` | A "Coming soon" popup: demand for what to open next | `feature` (e.g. online_quick_match, tournament_rooms, the_store) |
| `settings_change` | A setting changed | `setting`, `value` |
| `report_problem` | A problem report sent | `category`, `with_log`, `result` |
| `ui_error` | The player was shown an error for a failed action | `where`, `code` (server code, or client), `status`, `error` (client exception type) |
| `perf_frames` | Per screen when the app goes to the background; per match at its end (sampled) | `screen` (or match), `kind`, `target_fps`, `frames`, `secs`, `fps_avg`, `slow_pct` (frames over 1.5 target frames), `jank` (≥100 ms), `frozen` (≥700 ms), `worst_ms`, histogram `ms_lt20`, `ms_20_33`, `ms_33_50`, `ms_50_100`, `ms_100_250`, `ms_250_700`, `ms_gt700` |
| `perf_hitch` | A single frame over 700 ms, up to 3 a launch (sampled) | `ms`, `screen`, `in_match`, `last` (the last breadcrumb: what the game was doing) |
| `art_paint` | A texture set painted, up to 16 a launch (sampled) | `what` (board, coins, striker…), `size`, `paint_ms` (painter thread), `upload_ms` (main thread), `ok`, `in_match` |
| `low_memory` | Android's low-memory warning, at most once a minute | `screen`, `in_match`, `heap_mb`, `ram_mb` |

Firebase also logs its own `first_open`, `session_start`, `user_engagement`,
`app_update` and `app_remove`.

**User properties:** `account` (none, guest, play_games, account), `quality`,
`gfx_api`, `ram_band` (2gb … 8gb_plus), `perf_sampled`.

## Crashlytics

**Keys on every report:** `build`, `version`, `dev_build`, `protocol`, `unity`,
`quality`, `server` (production, override), `gfx_api`, `gpu`, `ram_mb`,
`cpu_cores`, `screen`, `in_match`, `match_kind`, `nonfatals_dropped`.
**On each non-fatal:** `where`, `screen_at_report`, and its own keys.

**Non-fatals the game notices itself** (no exception, grouped by `where`):
`Desync` (online.replay: match_id, turn, local_hash, server_hash),
`ReplayDisagreed` (match.replay), `PlannerIllegalShot` (planner),
`WireParse` (socket.read), `StartupIncomplete` (startup), `MainThreadHang`
(watchdog: no frame for 6 s with the app in focus; breadcrumbs attached).
Exceptions are grouped by their own stack, with `where` saying which catch saw
them: `art.paint`, `art.maple`, `render.setup`, `planner`, `match.replay`,
`online.settled`, `socket.supervisor`, `progress.refresh`, `save.<tag>`,
`bridge.remote_config`, `bridge.play_games`, `server_config.version_code`, every
`.Forget` site (`online.open`, `room.join`, `shop.open`…), the screens' catch-alls
(`shop.action`, `friends.load`…, which also log `ui_error`), `task.unobserved`
and `log` (anything Unity logged as an exception or error).

## Funnels (GA4 Explorations)

- **First session:** `first_open` → `startup_timing` → `screen_view`(home) →
  `match_start` → `match_end` → a second `session_start` on another day.
- **Online:** `screen_view`(online_lobby) ← `sign_in_result`(ok) → `room_create` or
  `room_join`(ok) → `room_start`(ok) → `match_end`(kind = room).
- **Journey:** `level_start` → `level_end`(success) by `level_name`.
- **Shop:** `screen_view`(shop) → `purchase_intent` → no `ui_error`(where = shop.action).
- **Where it is slow:** `perf_frames` by `screen` and `device` model, `startup_timing.total_ms`
  by `ram_band`, `perf_hitch.last`.

Register these as **custom dimensions** (event scope): `kind`, `mode`, `result`,
`screen`, `status`, `method`, `flow`, `feature`, `where`, `code`, `via`, `what`,
`last_phase`, `gfx_api`; and as **custom metrics**: `secs`, `shots`, `fps_avg`,
`slow_pct`, `jank`, `worst_ms`, `sim_ms_max`, `plan_ms_max`, `total_ms`,
`pre_unity_ms`, `home_drawn_ms`, `paint_ms`, `upload_ms`, `ms`. GA4 has 50 custom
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
