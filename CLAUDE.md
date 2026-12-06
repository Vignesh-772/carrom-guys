# Carrom Guys — working notes

A 3D carrom game for Android and iPhone, built in Unity 6 with URP. Online
play runs on the shared vickyapp server (the ChessMate server, grown into a
multi-app server at `api.vickyapp.in/{app}/v1`). Read `docs/adr/` before
changing architecture; each ADR says what would make us reverse it.

## Shape of the system

- `core-rs/` — the **authoritative** simulation, rules and wire protocol in
  Rust. The server links it and decides every online shot.
- `core-rs-v1/` — rules version 1 (`carrom-core-v1`), the core builds played
  from the 6 October piece change until rules versions, frozen for the server
  so those apps keep working online. The phone never runs it.
- `unity/Assets/Carrom/Core/` — `Carrom.Core`, the C# twin of core-rs. The
  phone uses it to animate shots, run offline games and plan the computer's
  moves. It must agree with Rust to the bit.
- `conformance/` — authored shots (`shots.json`) and the corpus generated
  from them by Rust (`corpus.json`), plus golden wire messages (`wire/`).
- `unity/Assets/Carrom/Game/` — everything on screen. `IMatchSession` is the
  seam: the table never knows whether a shot came from a finger, the
  computer or the server.
- `docs/api.md` — REST contract with the server.

## Non-obvious constraints

- **No floating point in the simulation, ever.** IL2CPP on ARM64 may fuse a
  multiply and an add into an FMA; the server's x86-64 Rust will not. Floats
  would put the server and the phones a hair apart after one break, and the
  hash check would fail on every shot. Positions are i64 in 1/256 µm, unit
  vectors are Q16, and every scaling divides with `/` (truncates toward zero
  in both languages). Never `>>` a signed value — it floors, and mirrored
  shots stop landing mirrored.
- **Squares must fit in i64.** Unity's C# has no `Int128`. The 1/256 µm unit
  was chosen so the largest squared distance on the board is ~7e16. Finer
  units need a different plan, not a quick change.
- **The order of operations in a physics step is contract.** Move → piece
  contacts → cushions → pockets → friction. Contacts go earliest touch
  first (equal times: lower i, then lower j). Each is rewound along the
  step's paths to the moment of touch, takes its normal from the line of
  centres there, and both pieces finish the step on their new velocities;
  then only the two pieces' pairs with the others are checked again, and a
  pair resolves at most 3 times a step. A cushion reflects the step's
  overshoot (× `e_cushion`) instead of stopping the piece on the line. The
  touch quadratic is solved in micrometres: that is what keeps its squares
  in i64 (`physics.rs`, `touch`). Taking the normal after the overlap, in id
  order, thinned full-power cuts by up to 10° and let ids decide breaks. The
  order of `returned` coins and of centre-return spots is observable too.
- **C# `Physics` keeps one step's working memory per thread** (a
  `[ThreadStatic]` scratch), so a simulation allocates nothing per step: the
  planner simulates on a pool thread while the table replays on the main
  one. Nothing in it may outlive a step, or a nested `Simulate` from an
  `onStep` callback would clobber the outer one.
- **Two implementations exist on purpose; the corpus keeps them honest.**
  Change a formula in Rust → `cd core-rs && cargo run --example gen_corpus`
  → port it to C# → `tool/check.sh`. Never hand-edit `corpus.json`; author
  inputs in `shots.json` and regenerate. Same for `wire/`
  (`cargo run --example gen_wire_golden`).
- **Tuning constants live in two files.** `core-rs/src/params.rs` and
  `Carrom.Core/Params.cs`. The corpus embeds the Rust values and the C#
  test compares them by name, so a one-sided change fails loudly.
- **Rules versions keep old apps playing.** `RULES_VERSION` (`params.rs`,
  `Params.RulesVersion`) covers everything a server replay depends on: the
  physics, `Params`, the rules, the opening and the Journey stages. The phone
  sends it (docs/api.md, "Rules versions"; absent means 1) and the server
  plays each match, room, queue and Journey claim on that version's own core.
  Once a version has shipped, changing how any shot or existing stage plays
  is a bump, never a quiet edit: freeze the current core as `core-rs-v{N}`
  (as `core-rs-v1` was made, README there), have the server link it, then
  bump both cores and regenerate. Adding a stage is not a change. When a
  version ships, copy `corpus.json` and `journey_corpus.json` to
  `conformance/v{N}/`: that marks N shipped, and from then on
  `a_frozen_rules_version_never_changes` fails on any frozen case that plays
  differently. Version 2 stays unfrozen until this release ships, which is
  how touch-time contacts and the 40 mm pieces joined it without a bump.
- **The wire has no version of its own.** `PROTOCOL_VERSION` was never sent
  and is gone. Messages change only additively (new fields optional and left
  out when absent, unknown types and fields ignored both ways), the build
  floor retires builds, and the rules version is the one number that decides
  who may play whom. A Journey claim carries the version it was **played** on,
  stamped when the win is queued, never the app's current one: a claim queued
  before an update must still replay on the old core.
- **Tournament rooms are server-only logic; the app draws what it is sent.**
  `core-rs/src/bracket.rs` (draw, byes, walkovers, places) runs only on the
  server and has no C# twin or corpus; the app renders `tournament_update`
  and computes nothing about a bracket. Whether an app has the tournament
  screens is not its rules version (that says how a shot plays) but its
  `features` (`ClientFeature.Tournaments`: `&features=` on the socket,
  `x-client-features` on REST). Without it the server refuses a join with
  `409 room_needs_update` and sends no tournament message, so every new
  tournament-only message stays behind that feature. docs/api.md,
  "Tournament rooms", is the contract; ADR 0007 the why.
- **A watched match is a `SpectatorSession` on the ordinary table.** Every
  seat Remote and `Viewer` -1 is what makes it input-free (nobody is handed
  the striker); `ISpectatorSession` is what keeps the camera on the first
  player's side, skips the countdown and keeps it out of `match_start`.
  Disposing it (switching, Bracket, home) makes the lobby send
  `spectate_stop` only when no newer watch has replaced it: `Match.Begin`
  disposes the old session after the new `spectate` has gone, and a stop
  then would end the new watch. The lobby's tests feed frames through
  `OnlineLobby.Receive`.
- **Tournament pages redraw in place, and only while they are up**
  (`TournamentScreens.Refresh`): watcher counts change the bracket often, and
  a page that `Show()`ed itself would pull a player off a result, a watch or
  home. A gate that opens elsewhere is called out in a popup instead. The
  online lobby is the exception (`OnlineScreens.LobbyUp`): a fresh socket
  lands there before its `room_update`, and "Create room" from it would
  silently withdraw the player, so a tournament room's `room_update` replaces
  it, as a friendly room's does.
- **Wire goldens are one file per message, plus named variants.**
  `gen_wire_golden` writes `<side>_<tag>.json`, and its `variants` list adds
  `<side>_<tag>_<what>.json` for a second shape of one message (a tournament
  room's `room_update`, a finished `tournament_update`). The C# round trip
  tells client from server by the prefix alone.
- **Three players are Freestyle only.** `team_of` is `player % 2`, so Classic
  or Disc Pool with 3 would be two against one. `GameConfig::is_supported`
  (`IsSupported` in C#) is the one rule: both cores, the server's queues and
  rooms and the app's pickers ask it, never `== 2 || == 4`. Three sit bottom,
  right and top; the left side stays empty. Rules 1 (`core-rs-v1`) still
  refuses 3, so three-player games exist only from rules 2. On the phone,
  `GamePicker` (the setup sheet and room creation) keeps every pair playable:
  picking 3 switches to Freestyle, and Classic or Disc Pool with 3 chosen
  moves to 4. A 4-seat room of 3 starts only as Freestyle, which
  `OnlineLobby.StartMode` sends in `room_start` and the room screen tells the
  host before START (`OnlineScreens.StartsWithThree`); keep the two agreeing.
- **`core-rs-v1` is frozen forever.** It is main's core at f8374c5 (sources
  byte-identical but for `RULES_VERSION = 1`), and the server plays every
  match, room and Journey claim from apps on rules 1 with it. Rules 1 is the
  core since the 6 October piece change (b5e36fd): builds 1–5 send no version
  either but predate it, and versions do not bring them back in step (only the
  build floor or a core of their own would; docs/api.md). Edit it only to
  keep it compiling and lint-clean; its v1 corpus (`conformance/v1/`) and
  Journey replay must pass untouched. The phone only ever runs the current
  version; the server runs both. The crate sits in `core-rs-v1/core-rs/` so
  the copied `include_str!("../../unity/...")` and `../conformance/` paths land
  on frozen copies of the tables beside it, not on the live ones, and the
  folder builds on its own: the server image must copy `core-rs-v1/` too.
- **Authored multi-shot cases are nudged, not rejected.** A later shot in
  `shots.json` cannot know where earlier shots left the coins, so the
  generator slides an illegal placement toward the centre (and on past it
  when a coin sits there) and records the shot it actually played.
- **Journey stages are generated data with hand-placed layouts.** After
  editing `journey.json`, run `journey_tool` (it solves, measures and writes
  back `solution`, `par`, `stars`, `replay`, `difficulty`), then
  `gen_journey_corpus`. Never hand-edit those fields. A full `generate` takes
  about 70 minutes; `JT_CACHE=<file>` keeps draws between runs, measured
  on the physics of the run that drew them, so start a fresh cache after any
  physics or `Params` change. When a physics change breaks a stored solution
  between generates, re-solve only those stages (`journey_tool -- 2-11`); if
  their numbers, or a neighbour's on the ramp, miss a floor (robustness 30%,
  replay 50%), the difficulty ramp or a finale's margin, which only
  `generate` can restore, list each stage that misses in `challenge.rs`'s
  `AWAITING_GENERATE` with the numbers it stands at, which is all it is
  spared. A test fails once a listed stage fits again, so the next
  `generate` empties the list. `journey_tool --check` stops at the first
  stage whose layout breaks the rules, so after a size change list them all
  first (`Stage::check`'s rules), fix them by hand, and re-solve those too:
  stored numbers describe the layout they were measured on. They describe
  the physics too: a stage whose solution still wins after a physics change
  keeps the old physics' numbers, and the Journey tests read only the file,
  so they pass on them. `journey_tool --fresh` re-measures every stage
  without writing (after the 40 mm coins the unchanged stages' replay moved
  by up to 54 points), so a physics change is unfinished until `generate`,
  or a re-solve of every stage, has run.
- **Piece sizes move together.** Coin, striker, pocket inset and capture
  and the opening's pitch keep the proportions of 6 October (a `params.rs`
  test), so a resize is all five. Besides the corpora and the Journey it
  re-finds hand-found test positions that lean on exact contact: the slow
  nudge into a pocket (`challenge.rs`, `ChallengeTests`, `gen_journey_corpus`)
  and the two `ShotPlannerStyleTests` positions; keep what each was built to
  show (which baseline stretches are blocked, which near misses scratch),
  not its numbers.
- **The story is data; its structure is contract.** Names, dialogue and
  strengths in `career.json` / `characters.json` / `story.json` change freely.
  Adding, removing or reordering events, or changing reward numbers, needs
  `gen_progression_corpus` (the server grants from the same tables). Loading
  rejects an opponent, speaker or beat that does not exist, in both cores.
- **The computer may use floats.** `ShotPlanner` runs only on the phone and
  its output is just an input like a finger's. It must never play a shot it
  has simulated to be a foul when a clean one exists, at any level.
- **Art is generated, not shipped.** Board markings are painted from the
  same `Params` the physics uses, so the printed baseline is exactly where
  the striker may sit, and the centre circle and its design grow with the
  opening (`ProceduralTextures.CentreScale`). Edit
  `ProceduralTextures`/`ProceduralMeshes`, never commit baked textures for
  these. The one exception is the app icon: stores take image files, so
  `dotnet/Carrom.ArtPreview` (`-- icon`) paints it from the same painters
  into `Assets/Carrom/Icons/`, committed. Repaint it after changing the
  board, coin or striker art; the App Store icon has no alpha.
- **Textures are painted off the main thread.** Anything called from
  `ProceduralTextures` must be pure managed code: `Mathf.PerlinNoise` is a
  native engine call and is not safe there — use `Art/Noise`.
- **Materials are cloned from templates in `Resources/Carrom/`.** Those
  `.mat` files are what guarantee URP's Lit/Unlit shaders (and the
  `_NORMALMAP` / transparent variants) are in the build. `Shader.Find` alone
  returns null on devices when no shipped material references the shader.
- **The UI is built in code with no theme.** Every style is set by `Ui.cs`.
  Don't rely on default UI Toolkit styling — without a theme there is none.
  Board touches arrive through `UiRoot`'s full-screen layer; any overlay
  element must set `pickingMode = Ignore` or it will swallow aiming.
- **`Ui` labels wrap by default** (`WhiteSpace.Normal`). A word that must
  stay whole in a box that shrinks to fit it needs `WhiteSpace.NoWrap`: the
  measured width can come up a fraction short of the drawn word (outline,
  letter spacing, the iPhone's 1179/1080 scale), and the loading view's
  CARROM broke its M onto a second line that way.
- **Input System only.** `activeInputHandler` is the new Input System; the
  legacy `UnityEngine.Input` throws. Code that touches `UnityEngine.InputSystem`
  goes inside `#if ENABLE_INPUT_SYSTEM` so the compile harness (which has no
  Input System) still builds.
- **Don't name a type after an engine type.** Unity compiles every script
  against all engine modules, so a class called `Social` was ambiguous with
  GameCenter's `UnityEngine.Social` in any file using `UnityEngine` (it is
  `SocialApi` now). The compile harness references those modules too, so
  `tool/check.sh` catches the next one.
- **Without a UI theme, nothing sizes the document root.** The default theme
  is what stretches a UIDocument's root over the panel; `UiRoot` does it in
  code (`_root.Fill()`). Remove that and every screen collapses into a strip.
- **`Ui.Show` clears the whole overlay,** popups and toasts included, and
  calls no popup's close. `PopupPanel.Open` runs `onClose` when its popup
  leaves the panel unclosed, so a flow awaiting an answer (the age gate, a
  Play Games prompt) never waits for good. A screen redrawn just after a
  toast goes through `Ui.Replace`, or the toast is gone in the same frame.
- **App belongs to its scene.** The board, camera and lights it builds are
  scene objects, so App must not be DontDestroyOnLoad; `Boot` creates one on
  every scene load that lacks it.
- **Textures paint on one dedicated thread, once per process** (`ArtCache`).
  Painting as parallel pool tasks starved the computer's planning, which is a
  pool task too, and nobody moved.
- **In a batchmode editor, `WaitForEndOfFrame` never resumes** (there is no
  game view to repaint). Tests that read render textures wait a normal frame.
- **Sound and haptics are decoration and fail silently.** A phone speaker
  plays almost nothing below 500 Hz, so knocks are built around 1–2.5 kHz.
- **Unknown feature flags count as ON** (inherited from the shared server).
  A new flag that must start off — `stake_tables`, `tournaments` — has to be
  written as `false` in the config document before any server or client that
  knows it ships. The app reads `tournaments` the other way round (absent is
  off: it belongs in `AppConfig`'s default-off list), so its entry stays
  hidden against a server that does not serve the flag.
- **Stake tables stay off** until legal advice on India's Online Gaming Act
  2025. Coins buy skins and room cards; they are never wagered by default.
- **The progression parsers are lenient on purpose,** so a field the server
  renames reads as zero instead of failing. Only `tool/netcheck.sh`'s strict
  walk (`Shapes.cs`) catches it: run it against the server after changing
  either side.
- **The live check compiles the progression code without Unity.**
  `Carrom.NetCheck` builds `ProgressApi`, `ProgressSnapshot`,
  `ProgressionService`, `ProgressStore`, `SafeFile`, `GameData` and
  `Contracts` over the stand-ins in `UnityStubs.cs` and `NetStubs.cs`. Any
  other Unity API those files start to use needs a stand-in there. The Net
  files it compiles (`AppConfig`, `RulesVersions`, `ApiException`, the socket
  and session) are listed in its csproj, not globbed: a new file they need
  goes there too. `Api.cs` is not among them (UnityWebRequest), so the checks
  build an `ApiException` themselves.
- **The phone's rules version travels in three places** (docs/api.md, "Where
  the version travels"): `&rules=` on the socket, `x-client-rules` on every
  request (`Api.ClientHeaders`), and a Journey claim's body. The claim's is
  `QueuedReport.Rules`, stamped when the win is queued and saved with it,
  never the app's current version. The queue passes over a claim whose
  version the server's `/app-config` `rules` does not list
  (`ProgressionService.Held`) and still sends the reports after it.
  `AppConfig.Rules` is null until a server document is fetched or cached, so a
  first launch holds nothing. The progression's first flush runs before the
  first scene, so `ProgressionBoot` loads the cached document itself first:
  BeforeSceneLoad methods run in no set order, and with the defaults a held
  claim would be sent. A match whose `rules` differ from the app's
  (`OnlineSession.PlaysOtherRules`, a server deployed out of order) adopts
  each server state unanimated: this core would play the shot differently.
- **The projection credits only what the server will.** Pass and play counts
  nothing, not even a game played, and a friendly room counts nothing
  either (below). A report holds one game's worth (cushion pots up to the
  pieces, a multi-pot two pieces each, a clean sweep only in a win). Both go
  through `GameReportBody.Credited*`.
- **A friendly room's match earns and counts nothing** (owner, 21 October
  2026): no coins, XP, levels, missions, badges or rating, on the server or
  here. What a match pays is its kind (`match_found.kind`; an older server's
  room code means friendly), never inferred from a room: a tournament match
  settles like a friendly but is not one. `App.ReportedFromThePhone` keeps
  every online game off `/games/report`, the dev `FakeProgression` credits
  computer games only, and a friendly's result ignores any grant an older
  server still sends rather than contradict "no XP".
- **Server numbers come from `AppConfig`, never from copies.** Room-card
  rules, prices and payouts are served by `GET /app-config`, from the
  server's own database (edited on the admin dashboard). Text that states one — Help, the store note,
  the out-of-cards messages — is built from `AppConfig.Current`, whose
  defaults equal the server's compiled defaults so offline play still reads
  right. A new number on screen goes in `AppConfig.cs` and its test.
- **Remote Config is the app's alone** (owner's call, 4 October 2026).
  `ClientConfig` holds settings only the app decides (links, invite text, the
  computer's ladder and names, lobby tips, frame rates and the graphics
  tiers' cut-offs, launch sign-in, room voice on iOS, the AdMob rewarded unit,
  the App Store link, telemetry's switches), from the client template in
  `remoteconfig/`. Anything the server enforces belongs in `AppConfig`, never
  there. A new setting goes in `ClientConfig.Keys`, its parser and the
  template together: a test fails until the template's defaults are the
  compiled ones and all parse.
- **The forced update is a screen, not a toast** (`UpdateScreen`): socket 4001,
  any REST 426, and a 4006 or 409 `rules_mismatch` with this app behind. It
  sits on `UiRoot.Root`, above the overlay, because a failed connect goes
  home straight after the refusal and `Ui.Show` clears the overlay. Its store
  button is the Play listing on Android and Remote Config's `app_store_url` on
  iOS, which stays empty (no button) until the App Store listing exists and is
  only ever an https App Store page. An iPhone build that fetches no Remote
  Config plays by the compiled default, so once the listing exists, set it in
  `ClientConfig` and the template together. A refusal with the server behind
  the app never sends anyone to the store.
- **Firebase starts from strings, not the Google services plugin.**
  `RemoteConfig.androidlib/res/values/firebase-ids.xml` holds what the plugin
  would generate from `Assets/google-services.json`; a test keeps them equal.
  There is no Firebase Unity SDK: the androidlib's Java bridge is the whole
  Android side, as with Play Games. The iPhone reads the console's own
  `Assets/GoogleService-Info.plist`, which the post-process copies into the
  app bundle; a test holds it to `google-services.json` (same project, the
  Android package name as its bundle id).
- **Firebase on the iPhone is `Plugins/iOS/CarromFirebase.mm`** (from build
  11), the twin of the two androidlibs' bridges: `IosTelemetrySink` hands it
  `TelemetryBatch`'s JSON, and `ClientConfigLoader` polls its Remote Config
  answers once a frame (nothing calls back into C#). The SDKs are Swift
  packages of one repository at one exact version (`IosBuild.FirebaseVersion`,
  `IosFirebaseProject`), in every export as on Android, with
  `CARROM_FIREBASE_SDK=1` defined so a missing header is a build error; check.sh
  compiles the plugin both ways against headers `tool/ios_firebase_sdk.sh`
  fetches. Analytics is the `FirebaseAnalyticsCore` product: the plain one
  brings the advertising identifier and Google Ads' on-device conversion.
  Firebase starts on UIKit's did-finish-launching notification, before any
  C#, so Crashlytics sees the engine's start-up. Unity's Xcode project has no
  Objective-C exceptions, so the plugin has no `@try` or `@synchronized`, and
  checks first what would raise (a second `configure`, a missing plist).
  Crashlytics on iOS keeps custom keys per session, not per report: a
  report's own keys become the session's. Its dSYMs go up after an archive
  with `tool/crashlytics_upload.sh ios`.
- **Room voice is LiveKit behind `IVoiceLink`.** Only `Game/Voice/`
  (`Carrom.Voice`, its own asmdef) references the LiveKit package; it puts
  itself into `VoiceLinks` at start-up, so `Carrom.Game` and the compile
  harness (which skips `**/Voice/**`) never need the package. `RoomVoice` is
  the testable rest. Audio is LiveKit's `PlatformAudio` (WebRTC's own audio
  module, with the phone's echo canceller), not Unity's `Microphone`;
  `Voice.androidlib` adds the permissions and `CallAudio` (communication
  mode). The server decides who may talk
  (`POST /rooms/{id}/voice`); the mic starts off and is remembered.
  LiveKit's `libwebrtc.jar` is reached only from native code, so its keep
  rules live in `Voice.androidlib/proguard-rules.pro`: without them R8 strips
  it and voice fails in release builds only (dev builds are not minified).
- **Where room voice plays is `RoomVoice`'s call, not the OS's.**
  `AudioRouting` picks speaker, earpiece, headset or Bluetooth; `CallAudio`
  (`CallAudio.java`, `Plugins/iOS/CallAudio.mm`) only reports, polled twice a
  second, and applies. On iOS, WebRTC sets the audio session up again from
  `RTCAudioSessionConfiguration.webRTCConfiguration` once audio starts, and
  that has no default-to-speaker, so every call went to the earpiece:
  `CallAudio.mm` rewrites it, which is why `CallAudio.Enter` must run before
  `new PlatformAudio()`. The class is found by the end of its name, since a
  WebRTC build may prefix its classes (`LKRTC…` in LiveKit's Swift SDK).
  Because `RoomVoice` routes only when outputs come or go, the iPhone's poll
  itself puts the pick back when anything leaves a room on an earpiece nobody
  picked (WebRTC reconfiguring as the mic starts, an interruption). Leaving
  drops its speaker override, and `IosNative.AfterCall` puts the game's
  ambient session back. On Android,
  leaving sets `MODE_NORMAL`, never the mode found on entry. During a phone
  call that was `MODE_IN_CALL`, which an app may not set, so the app kept
  communication mode (earpiece and call mic for every sound) until it was
  killed.
- **A Play Games server auth code is spent by one request.** Ask
  `Session.PlayGamesCodes` for a fresh one per exchange or link, including
  the switch after `identity_taken`, and never retry with the same code.
  `Session.LinkPlayGames` skips `Authed`'s refresh-and-retry for that reason.
  Send codes through `Session.WithFreshPlayGamesCode`: it retries a refused
  code (`bad_identity`/`bad_identity_token`) exactly once with a new one, and
  `NextPlayGamesCode` will not hand out a code this process has already sent
  (it asks once more with `forceRefreshToken`, then gives up).
- **Play Games v2 says "not authenticated" for almost every failed sign-in,**
  a player backing out included: a signing key the console lacks, a
  non-tester, an old Play Store. The bridge passes facts (status code, how long
  Google's screens hid the game, time taken) and `PlayGamesFacts` decides in C#,
  under EditMode tests. Never map a bare false to "cancelled" in Java again.
  Every step goes to `SignInLog` (`[signin]` in logcat, `Reported` for
  telemetry); docs/signin-checklist.md reads the lines.
- **The device id is kept only once the server has made its guest.** A phone
  with no saved id signs in through Play Games first, so an id kept for a
  sign-in that stopped at the age gate, or failed, would end Play Games
  restores for good. For the same reason a Play Games or server failure that
  may pass (network, timeout, `provider_unavailable`, 5xx) throws
  `play_games_unreachable` rather than falling through to a new guest;
  `OnlineScreens.SignIn` then offers Try again or Play as guest. Builds
  before October 2026 saved the id at once; a saved id the server answers
  with `age_bracket_required` was nobody's guest, so it is dropped and Play
  Games tried first.
- **PlayGamesAccount's time limits run on Unity's clock**
  (`Awaitable.WaitForSecondsAsync`), which stands still while Google's screens
  pause the game's activity, so time spent on the account picker does not
  count. Tests pass their own clock; the sign-in limit is 120 s of game time.
  A check or sign-in Play Games confirms after its limit still connects the
  session, so a slow first launch after a reinstall makes no guest; a code
  that comes late is dropped, never sent.
- **Accounts are linked, never merged** (docs/adr/0008-account-linking.md,
  docs/api.md "Accounts"). A link code signs another phone into the account,
  and only a redeem moves an identity, and only off an account with no
  progress. Four rules follow from it:
  - **A phone that redeems a code must not keep its old device id.** Session
    falls back to the saved device id whenever a refresh fails, so a phone
    still holding the old id would silently sign back in to the account it
    left. It keeps the fresh id the redeem attached, or none at all.
  - **Only the player's "Keep my account" may restore a deleted account**
    (`restore: true`). Signing in cancels a pending deletion. Without this
    rule, a linked phone's ordinary launch would undo a deletion made on
    another phone, and so would a "Switch profiles?" yes (a launch can ask
    it, and it says nothing of a deletion): a switch sends `false` and asks on
    `410`.
  - **Play Games' `OPEN_ID` scope shows a one-time consent screen.** Only code
    requests the player started ask for it; launch requests stay
    two-argument.
  - **Sign in with Apple's nonce is spent only by a request that succeeds.**
    So the age gate's retry and the switch after `identity_taken` reuse the
    same token and nonce within its 10 minutes. After a `bad_identity`, ask
    Apple again.
- **A link code's check and redeem run inside `PlayGamesAccount.Quietly`.**
  `Session.Adopt` raises `SignedIn`, and the automatic Play Games link that
  follows a sign-in would otherwise open a "Switch profiles?" prompt in the
  middle of the link-code flow. The redeem says itself what became of this
  phone's Play Games player (`not_attached`), and a player left on another
  account is remembered as declined.
- **Sign in with Apple's answer is polled, never called back.**
  `CarromNative.mm` holds the `ASAuthorizationController` and its delegate
  (the controller keeps its delegate weakly, so nothing else would) until Apple
  answers, and past the delegate call until the run loop turns; C# reads the
  state once a frame (`IosAppleSignIn`), as it does the microphone permission.
  An answer is applied on the main thread and only by the request still
  running, so a late one never passes for a newer request's (wrong nonce).
  The app target's Sign in with Apple entitlement comes from `IosBuild`'s
  post-process: without it Apple's sheet fails at once (error 1000).
- **The account rules' EditMode tests also run without Unity**
  (`dotnet/Carrom.Account.Tests`, in `tool/check.sh`), over the stand-ins in
  its `UnityStandIns.cs` (which also stands in for `GameEvents.SignIn` and
  `AfterFirstFrame`, both engine-bound). A Unity API newly used by `Session`,
  `PlayGamesAccount`, `AppleAccount`, `AccountLink` or the files they compile
  with needs a stand-in there, or check.sh stops.
- **AndroidJavaProxy picks the C# method by the arguments' runtime types,** so
  a Java callback passing `null` never matches by reflection. Override
  `Invoke(string, object[])` instead (`PlayGames.cs`), and keep Java classes
  reached only through JNI in the androidlib's `proguard-rules.pro`.
- **The socket's `wallet_update` has no `next_card_at`** (core-rs's wire has
  coins and room cards only). `Economy.PublishCounts` keeps a running refill
  clock while the player holds none and asks `GET /wallet` when the last card
  goes; REST wallets are the authority.
- **The start countdown is contract with the server.** A match's first turn
  waits for `MatchController.CountdownSeconds` (3 s), and the server adds the
  same `start_countdown_ms` to that turn's clock. Change both together. A
  Journey stage has no countdown.
- **An online turn's clock runs from when its `turn` arrived.** The server's
  `remaining_ms` already counts the shot's animation (and the countdown), and
  the message then waits in the socket's inbox and the table's queue while
  those play (the session is not ticked meanwhile). `MatchSocket` stamps each
  frame (`ReceivedAtMs`), `OnlineSession` takes the inbox wait and
  `TurnRules.LatencyMarginMs` off, `MatchController` the queue wait. Without
  that the ring ran about 1 s past the server's deadline after every shot
  (3 s or more on the first turn) and the drag died while time still showed.
  A frame plays at most `ShotPlayer.MaxFrameSeconds` of a shot, so on a
  struggling phone playback outlasts the server's allowance and the next
  turn starts with less on its clock: that is the server's clock, not a bug.
- **The striker's rules are engine-free and tested without Unity.**
  `AimGesture` (which finger owns a drag, tap vs drag in mm of glass, slide or
  pull by the drag's direction, where a pull is measured from), `AimGuide` and
  `TurnRules` are compiled by `dotnet/Carrom.Game.Tests` (in `tool/check.sh`)
  with their tests; a file listed there must not touch `UnityEngine`.
  `AimInput` only turns pixels into board points and millimetres and draws.
  `AimGesture.PullFromTouchPoint` is the owner's switch for slingshot-from-
  the-touch versus pull-from-the-striker.
- **Board touches carry their pointer id, and a cancel is not a lift.** UI
  Toolkit gives every finger its own id and turns a touch the OS takes back
  (notification shade, call, palm rejection) into `PointerCancelEvent`; one
  finger owns a drag, and a cancel or focus loss ends it with nothing fired.
  A finger that has only touched down (a thumb holding the phone) gives way
  to the next one, or a resting hand locks the board. No armed shot outlives
  its drag (`Begin`/`End`/`Cancel` clear it). Capture-out arrives after the
  `PointerUp` handler that released it, so it cannot cancel a lift.
- **`SubmitShot` says whether the shot was taken.** False (refused, nothing
  played) makes the table hand the striker back while it is still a local
  player's turn; true also when this turn's shot is already on its way
  online. While a shot is out, a reconnect's `state_resume` resends it and
  does not announce the turn again (that re-armed a striker whose shot was
  then dropped). Any `shot_rejected` on a turn still ours asks for the state,
  whose resume hands the striker back.
- **Nothing queued on the table may freeze it.** `MatchController` runs each
  queued step in try/catch and every animation through `Run`, whose finish
  always runs (end, exception, or the watchdog after 4× the shot's length +
  5 s). Don't set `_animating` by hand or start a table animation with a bare
  `StartCoroutine`. What the table survives goes to Crashlytics through
  `MatchController.Failed`, with where it happened, once.
- **During a match the socket checks its link every 4 s** (drops it after
  10 s of silence; 15 s / 40 s in the lobby), and a shot with no answer in
  5 s drops the link so the reconnect resends it. `OnlineSession` calls
  `EnterMatch`/`LeaveMatch`; the server answers a retried turn from what it
  played, so a spurious reconnect is harmless.
- **A room match stays on screen after `game_over`.** The `room_update`
  that follows every game must not switch to the room while
  `Match.InMatch`: the winning shot is still playing and the result unread.
  The result's "Back to room" is what leaves.
- **The shop follows the server's `shop` flag** (open for coins since 6
  October 2026; off shows "Coming soon", or on iOS "The store is closed right
  now", so the dashboard can close it). Coin packs show only with `iap` on and
  never on iOS, and Play Billing replaces `FakeStore` behind `IStore` before
  they open. The watch-an-ad offers show where `AdOffer.Shown` says (below).
- **Rewarded ads are AdMob through `Ads.androidlib` (Android) and
  `Plugins/iOS/CarromAds.mm` (iPhone, from build 10), with no Unity plugin**
  (`docs/ads-setup.md`). The Android SDK crashes the app at launch without an
  APPLICATION_ID. The id comes from the build (`CARROM_ADMOB_APP_ID` or
  `-admobAppId`, which `AdMobBuild` writes into a Gradle property for the
  manifest placeholder); a release given none carries the owner's
  (`AdMobIds.OwnerAppIdAndroid`). A build given an empty one leaves the SDK
  out completely, with no dependency, manifest entry or bridge, and offers no
  ads. A release refuses Google's sample ids. The reward is the server's, after AdMob's SSV
  callback, so the app polls `/wallet` afterwards (`RewardArrival`); the
  SDK's "earned" credits nothing. Google's test units never call any server,
  so a development build against the live server takes no ticket. A ticket is
  taken only once an ad has loaded, so a no-fill never uses up the daily cap.
  The unit the app loads is ClientConfig's, but a release offers it only if
  the server's `ads.rewarded_ad_units` would credit it (`AdRules.Credits`).
  `AndroidAdNetwork` checks the platform at run time rather than with `#if
  UNITY_ANDROID`, so the compile harness still sees it. Minors' requests
  (`AdsBridge.configuration`) are never personalised, and a test pins that.
  The request configuration is set before `MobileAds.initialize` too, because
  initialisation reads the child tags. The init callback is posted back to
  the main thread before an ad is requested. `AdOffer.Shown`, which both the
  shop and the rooms lobby ask, also asks `PlatformRules.RewardedAds`.
- **AdMob's ids are per platform** (`AdMobIds`, `AdPlatform`): the iPhone is
  its own AdMob app with its own unit (`OwnerAppIdIos`, `OwnerRewardedUnitIos`,
  ClientConfig `admob_rewarded_unit_ios`), and its build takes its id from
  `CARROM_ADMOB_APP_ID_IOS`, never `CARROM_ADMOB_APP_ID`, so a Mac set up for
  Android releases cannot give the iPhone the Android app's id. Each platform
  refuses the other's known ids. The owner must list the iOS unit
  (3657303192) in the server's `ads.rewarded_ad_units` too, or no iPhone
  offers an ad (`AdRules.Credits`).
- **Apple's tracking prompt is for adults, once, on a tap** (`AdTracking`,
  `IosAdNetwork`; owner, 31 October 2026). Order: Google's consent, then
  Apple's prompt, then the first ad request. A preload never prompts: until
  iOS has an answer, `GatherConsent(mayShowForm: false)` says ads may not be
  requested, so the shop's preload waits for WATCH. Only an adult who allowed
  tracking gets personalised ads; everyone else gets the publisher privacy
  state Disabled plus the `npa` extra. Minors are never asked and never
  personalised, even when an adult on the same iPhone said yes. The app asks
  once per install (`ads.tracking_asked`) whatever iOS says after. Don't
  create an IDFA explainer message in AdMob's Privacy & messaging: UMP would
  then show Apple's prompt itself, to minors too.
- **The iPhone's ads SDK is two Swift packages, added by the post-process**
  (`IosAdsProject`, versions pinned exactly in `IosBuild.AdsPackages`), only
  for an export that carries an AdMob app id. Unity 6000.3's PBXProject
  writes remote package references itself, but adds a second one when asked
  twice, so the edit skips a URL already there. Three things the link needs
  that nothing says: `CarromAds.mm` is Objective-C++, whose `#import`s are not
  module imports and autolink nothing, so AppTrackingTransparency and
  JavaScriptCore (the one framework the SDK's archive does not autolink) are
  linked by hand; the SDK's static archive contains Swift and autolinks
  Swift's back-deployment libraries, which the linker finds only on the
  toolchain and SDK `usr/lib/swift` paths added to UnityFramework; and the
  plugin compiles its ads code only under `CARROM_ADS_SDK=1`, which the
  post-process defines with the packages (with `$(inherited)`), so a header
  Xcode failed to provide is a build error rather than a release that shows
  no ads. Without the define the plugin is stubs and references no tracking
  API. `tool/check.sh` compiles it both ways, the SDK way against the pinned
  headers that `tool/ios_ads_sdk.sh` fetches into `build/ios-ads-sdk` (by the
  checksums in Google's own `Package.swift`, so the first run needs the
  network). Updating the SDK: change the versions in `IosBuild.AdsPackages`,
  run `tool/check.sh` (it holds the privacy manifest to the new SDK's own),
  and re-copy `Editor/SKAdNetworkItems.txt` from Google's quick-start page.
- **Equipped cosmetics apply in every mode through `Cosmetics`,** the phone's
  copy of the server's answer (`/me`, `/shop/equip`), so offline modes use
  them too. Online, each player's striker is the server's word
  (`SeatInfo.StrikerSkin`); offline only the phone's owner plays theirs
  (`Cosmetics.StrikerFor`). The board and coin set are drawn on this phone
  only; a Journey stage keeps its chapter's board.
- **`ServerConfig.Build` is the APK's versionCode,** read once on the main
  thread before the first scene (JNI needs an attached thread). On iOS it is
  CFBundleVersion (`Plugins/iOS/CarromNative.mm`), which must be a plain
  rising whole number: `tool/unity.sh ios BUILD` and the Xcode post-process
  refuse anything else. The editor says `BuildNumber` (1).
- **Store differences live in `PlatformRules`.** No "Coming soon" entry
  points, coin packs or hidden developer settings on iOS (App Review 2.1,
  3.1.1, 2.3.1), and no text naming Play Games, Google or Android there (the
  tracking prompt's text included). Ad offers show on both since iPhone
  build 10, and the "Share usage and crash data" switch since build 11, when
  the iPhone started sending telemetry. A screen asks `PlatformRules`, never the platform itself; tests flip
  `PlatformRules.Ios` to check the iPhone's rules in the editor.
- **iOS builds start Unity on the iOS target** (`-buildTarget iOS`, as
  `tool/unity.sh ios` does). `Editor/IosBuild.cs`, the Xcode post-process
  (Info.plist, `-ObjC` and frameworks for LiveKit, the privacy manifest), is
  compiled only under `UNITY_IOS`, and switching targets inside the run is too
  late for it. `tool/check.sh` compiles it against the iOS module's Xcode API.
  Keep the privacy manifest (`IosBuild.CollectedFor`) equal to the App
  Privacy label in App Store Connect (`docs/ios-release.md`). Every export
  declares the usage and crash data Firebase receives
  (`IosBuild.TelemetryCollectedData`, linked and never for tracking, held to
  Firebase's own manifests by `IosFirebaseTests`; its Analytics ships none, so
  the list states that part itself), and an export with ads adds the ads SDK's
  types (`IosBuild.AdsCollectedData`, held to the SDK's own manifest by
  `IosAdsTests`).
  `NSPrivacyTracking` stays false even with ads: true needs tracking domains,
  and iOS blocks those for every player who has not allowed tracking, which
  would stop their ads. The device ID's own entry says it tracks.
- **The iPhone's ads and Firebase tests run without Unity** (`dotnet/Carrom.IosAds.Tests`,
  in `tool/check.sh` when iOS Build Support is installed), the Xcode ones on
  the iOS module's own trampoline project through its real Xcode API
  (`CARROM_XCODE`). The test assembly's asmdef overrides references, so its
  tests never name `UnityEditor.iOS.Xcode` types: they ask `IosAdsProject`'s
  and `IosFirebaseProject`'s string helpers and parse plists with `XDocument`.
- **The iOS floor is 16.0, and LiveKit sets it** (`IosBuild.MinimumIos`).
  Its WebRTC objects say minos 14, but its own C++ bridge was built for
  26.5 and imports `objc_release_x21`, which libobjc has only from iOS 16:
  on iOS 15 the app would not launch. Before lowering the floor or updating
  LiveKit, check `nm -u` of the archive's members whose `otool -l` minos is
  above the floor.
- **Unity's microphone permission is not ours on iOS.**
  `Application.RequestUserAuthorization(Microphone)` answers "denied" unless
  a script uses Unity's `Microphone` class (`UNITY_USES_MICROPHONE`), and
  room voice records through LiveKit. `IosNative.MayRecord` asks natively.
  LiveKit's platform audio starts recording as it is created, so iOS asks
  before creating it; disposing it stops Unity's audio (`IosNative.AfterCall`
  restarts it) and a trip to the background breaks it (`IosLifecycle`
  rejoins). LiveKit imports only its device library, and Unity leaves even
  that out of a Simulator export: the post-process links `ffi-ios-sim-arm64`
  (arm64 Simulator only) into UnityFramework at order 998, before LiveKit's
  link-order fix (999) puts it ahead of the engine.
- **Unity's Xcode project builds without Objective-C exceptions**
  (`GCC_ENABLE_OBJC_EXCEPTIONS = NO`). A `@try` in a plugin compiles on its
  own and fails only the archive, so check a selector with
  `respondsToSelector:` instead. `tool/check.sh` compiles each plugin with
  `-fno-objc-exceptions` to catch it, by name: a new `Plugins/iOS/*.mm` goes
  on its list there.
- **Blocking is on the phone** (`Blocklist`, by public id) until the server
  keeps one: a blocked player is unheard in voice, named "Blocked player" in
  rooms and matches, hidden from friends and the inbox, and unfriended on the
  server, which is what stops their room invites. Reports ride on
  `POST /support/reports` with category `player`.
- **Telemetry is decoration** (`Game/Telemetry/`, docs/analytics.md).
  `Analytics.Event`, `Crash.Log`/`Key`/`Report`/`Failure` never throw and
  never log: the log hook turns Unity's exceptions and errors into
  non-fatals, so a log line from inside telemetry would report itself. Calls
  only queue; JNI (on the iPhone, the plugin call) happens in
  `Telemetry.Drain` on Unity's main thread (the player-loop system), or on
  the watchdog's thread after
  `AndroidJNI.AttachCurrentThread`, with the bridge class the main thread
  found (an attached native thread cannot look up the app's classes). JNI
  says an attached thread must detach before it exits (ART can abort the app
  when one does not), so the watchdog parks for good after its last report
  instead of returning. No sink
  is installed outside an Android or iPhone player, so the editor and tests
  send nothing. Consent is `Telemetry.Decide`: Settings' toggle off sends nothing,
  under 13 gets crash reports only and no user id, a development build no
  analytics unless asked. Code outside `Game/Telemetry/` announces through
  events of its own (`SignInLog.Reported`, `AccountLog.Reported`,
  `AdFunnel.Step`, `QualityTier.Changed`) and `TelemetryHooks.Listen`
  reports them, so it never depends on telemetry; the online layer, which
  NetCheck compiles with the pure telemetry files, may call
  `Analytics`/`Crash` directly. A match's `kind` in every event is the
  server's (`OnlineSession.KindName`: quick, friendly, tournament), never
  inferred from a room.
- **Never start an Awaitable with `_ = Foo()`.** Unity keeps its exception
  until someone awaits it, so the discard loses it: no log, no hook, a dead
  button. Use `Foo().Forget("screen.action")`. A test scans `Game/` for the
  discard; MatchSocket's three Task loops are the only ones allowed.
- **Crashlytics refuses to start without `mapping_file_id`.** With no Gradle
  plugin, the string `com.google.firebase.crashlytics.mapping_file_id` must
  be non-empty or every launch throws in Firebase's provider, before Unity.
  `Telemetry.androidlib/res/values/crashlytics.xml` keeps a default (tested);
  a release overrides it per build from the launcher module
  (`Editor/CrashlyticsBuildId.cs`), and `tool/crashlytics_upload.sh` uploads
  the R8 mapping under that id plus the bundle's symbol tables.
- **Event names are contract** with the GA4 custom definitions and funnels in
  docs/analytics.md: add a name to `EventNames` rather than rename one.
  `Analytics` refuses what GA4 would silently drop (40-character snake_case
  names, 25 parameters, 100-character strings, reserved names).
- **Warnings and `[carrom]` lines become crash breadcrumbs.** Keep players'
  names, raw socket frames and tokens out of them (`TelemetryScrub` only
  takes tokens, codes and emails out), or they leave the phone.
- **Some telemetry files are compiled without Unity.** NetCheck and
  `dotnet/Carrom.Account.Tests` build `Telemetry`, `TelemetrySink`,
  `Analytics`, `Crash`, `ManagedStack`, `TelemetryScrub`, `EventNames` and
  `AwaitableExtensions` with the online and account code that reports
  through them, and `dotnet/Carrom.Telemetry.Tests` adds
  `TelemetryBatch`, `FrameTimes` and `ClientConfig` (with the `AdMobIds` and
  `AppConfig` it reads); `dotnet/Carrom.IosAds.Tests` builds `TelemetryBatch`
  too, to hold CarromFirebase.mm to every operation it writes. Keep
  UnityEngine out of those files.
- **Graphics tiers change the picture, never the game.** Low / Medium /
  High come from `DeviceTier.Detect` (cut-offs in `ClientConfig`), the
  player's pick in Settings, or a step-down; what each draws is `TierLook`.
  Read the tier in force from `QualityTier.Current` / `.Look`, never from
  `Settings.Quality` (that is the pick, Auto included). Low is the lite
  board: no real-time shadows (the contact blobs grow to stand in), no HDR,
  MSAA or post, the key light alone, 1024 board, 128 pieces, 720 px render.
- **Per-tier URP settings only ever turn a feature off or down.** MSAA and
  the shadow map size are set on the loaded `Mobile_RPAsset` in players only
  (in the editor that object is the project's file and would be saved);
  HDR, MSAA, shadows and post are per-camera switches. URP strips shader
  variants by the shipped assets, so a feature switched *on* at runtime that
  no asset ships (soft-shadow quality Low, say) has no shader on the phone.
  With off-variants stripped, URP keeps `_ADDITIONAL_LIGHTS` on with zero
  lights and samples an empty shadow map: Low relies on both.
- **Nothing draws the table under an opaque page.** A layer that hides every
  pixel under it is marked `UiRoot.MarkOpaque` (the lobby wall
  `HomeScreen.Backdrop`, a story beat, a character card); fully shown over
  the safe area, it culls the camera (`CameraRig.Covered`). Never mark a
  see-through layer, and never stand a screen that should show the board on
  the backdrop. Captures render the UI into a texture, which never covers.
- **Idle frames are drawn at half rate** (`FramePace`, `idle_frame_rate`).
  Whatever moves calls `FramePace.Poke()`: tweens, scrolling, pieces,
  flights, effects, the camera's shake and touches already do. A new mover
  that forgets judders at 30 fps. Endless UI loops (`Tween.Pulse`) do not
  poke, on purpose. Off in the editor unless a test sets
  `FramePace.InEditor`, so captures never read a skipped frame. A step-down
  is earned on phones only and kept in PlayerPrefs per app version.
- **The board texture is sized to the screen** (`BoardView.BoardTextureSize`,
  about one texel a pixel, at most 2048, 1024 on Low): this camera never
  samples a larger one's top mip. Store art asks for more outright
  (`PaintBoardAt(4096)` in `CaptureMarketing`); play never does.
- **`Carrom.ArtPreview` compiles a fixed list of `Art/` files** (painters,
  `FrameShape`, `Grade`, …) and `tool/check.sh` does not build it. A painter
  may only call into that list: geometry shared by a mesh and its paint goes
  in `FrameShape` (the pocket rim's profile lives there for this).
- **The launch is staged behind a loading view** (`docs/launch.md`).
  `App.Awake` builds only the interface and `LoadingScreen`. The table,
  sound, match and home screen are steps in `App.Start`. Until `App.Ready`,
  `App.Board`, `Rig`, `Sound` and `Match` may still be null. Play tests
  boot with `yield return TestBoot.Main()`, never a count of frames. A step
  that throws is logged and skipped, and `LaunchGate`'s timeout reveals the
  home screen whatever is missing, so nothing can hold the loading view up.
- **`StartupTimings` is the one start-up clock.** App's launch steps and
  telemetry's phases (`scripts`, `before_scene`, `home_drawn`…) are marks on
  it; `ready` ends the launch with the `[carrom] launch:` log line on every
  build and, where telemetry runs, one `startup_timing` event. A new phase is
  a `Mark`, never a second clock. The marks plus the event's six other
  parameters must fit GA4's 25 (`MaxMarks`, `LaunchTests`). Each step is a
  checkpoint: a launch that hangs is reported by the next as
  `startup_incomplete`, naming the last step it passed.
- **The launch colour is `#231F20` everywhere:** Android's splash, the iOS
  launch screen (a background-colour type; Unity's Default storyboard has a
  white root), the loading view and the camera's clear until the table
  draws. It is defined once, as `LoadingScreen.Colour`. `LaunchSettingsTests`
  holds ProjectSettings to it.
- **Nothing on the table is ever drawn plain white while it is painted.**
  The arena and the small sprites are painter jobs too
  (`ArtCache.RequestWork`, urgent, `TableSprites`). Each stand-in is the
  theme's own colour; the caps stay hidden until they are painted. A new
  untextured unlit part needs a coloured stand-in, or
  `BootSmokeTests.AssertNothingWhite` fails.
- **The maple veneer ships uncompressed (RGB24, readable).** Reading it is
  one copy of its bytes, and the painter expands them. Imported as ASTC, the
  engine decoded it on the main thread at every launch. Its pixels are let
  go after each board paint, because reading them again is cheap.
- **Two import rules that touch the same files need an order.** Unity runs
  postprocessors of equal `GetPostprocessOrder` in no promised order: with
  `UiAssetImport` last, the story busts got its portraits' mips and stayed
  uncompressed. `ArtImportRules` (the narrower rule) runs at order 1. Raise
  its `GetVersion` when a rule changes, or a Library imported under the old
  rule keeps the old textures (the `.meta` alone does not decide them).
- **Vulkan's deny list lives in `VulkanFilters`.** Every Android build
  rewrites `Assets/Settings/VulkanDeviceFilters.asset` from it and keeps
  GLES3 listed after Vulkan; without GLES3, a denied phone cannot start.
  Patterns match the whole string, because the docs don't say whether the
  engine searches or matches.
- **Service start-ups wait for the first frame** (`AfterFirstFrame`).
  Remote Config, Play Games and app config start one per frame after the
  loading view is drawn: JNI and binder calls on the main thread held up
  the first frame. The cached configs adopted before the scene are all the
  first frames need.

## Working in this repo

- Branch from `main` and open a PR; don't commit on `main` once it has a
  remote. Commit only the files your change touches.
- Before a PR: `tool/check.sh` (Rust core and the frozen rules-1 core, C#
  twin vs corpus, the game's engine-free rules, the telemetry rules, compile
  of all Unity scripts, again as Android and iOS players, the iOS native
  plugin). With a Unity licence also `tool/unity.sh test`. After touching
  `OnlineSession`/`MatchSocket`, also `tool/netcheck.sh offline`.
- `tool/check.sh` compiles none of `Tests/` (no NUnit/TestTools in the
  harness) except the engine-free tests `dotnet/Carrom.Game.Tests` and
  `dotnet/Carrom.Telemetry.Tests` list. After merging branches, run
  `tool/unity.sh test`: two branches
  once each added a `JourneyData` and only the play tests saw the clash.
- Run the generators (`gen_corpus`, `gen_wire_golden`, `gen_journey_corpus`,
  `gen_progression_corpus`, `journey_tool`) with this worktree's own cargo
  target, never one shared with another worktree. They write to
  `env!("CARGO_MANIFEST_DIR")`, baked in at build time, and cargo judges a
  shared target's example fresh by the sources' times: it can run the binary
  another worktree built and rewrite that worktree's `conformance/`.
- To compile-check EditMode tests without Unity, build them as their own
  assembly that references `Carrom.UnityCompile` and, since they reach
  `Carrom.Editor`, `Carrom.UnityEditorCompile` (plus NUnit and a `LogAssert`
  stand-in). Compiled into the game's assembly, their `Carrom.Progress`
  namespace hides the game's `Progress` class and nothing builds.
- New behaviour ships with tests that state the rule they protect in the
  name, with a failure message. Any non-obvious constraint you hit goes here.
- Comments explain why, not what.

## Commands

```sh
tool/check.sh                       # everything that needs no Unity licence
tool/unity.sh test                  # Unity EditMode tests (needs a licence)
tool/unity.sh apk                   # dev APK -> build/carrom-dev.apk
tool/unity.sh aab 7 0.1.0           # signed release AAB (CARROM_KEYSTORE…)
tool/unity.sh ios 7 0.1.0           # App Store Xcode project -> build/ios (CARROM_APPLE_TEAM_ID)
tool/unity.sh ios-upload            # archive, sign, upload to App Store Connect (Xcode 26)
tool/unity.sh ios-dev [sim]         # development Xcode project (sim: for the Simulator)
tool/crashlytics_upload.sh          # after an aab: R8 mapping + native symbols to Crashlytics (firebase CLI)
cd core-rs && cargo run --example gen_corpus        # after any Rust rule/physics change
cd core-rs && cargo run --example gen_wire_golden   # after any wire.rs change
cd core-rs && cargo run --release --example journey_tool [-- generate|--fresh|--check]
cd core-rs && cargo run --example gen_journey_corpus        # after journey.json or challenge rules change
cd core-rs && cargo run --example gen_progression_corpus    # after progression/career table changes
```

Tooling: Unity 6000.3.25f1 (Hub at /Applications/Unity Hub.app) with Android
and iOS Build Support, Rust 1.95 (`core-rs/rust-toolchain.toml`), .NET SDK 10
at `~/.dotnet`. iOS: Xcode (26 or later to upload; `docs/ios-release.md`).
