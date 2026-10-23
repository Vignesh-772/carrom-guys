# Carrom Guys — working notes

A 3D carrom game for Android (iOS later), built in Unity 6 with URP. Online
play runs on the shared vickyapp server (the ChessMate server, grown into a
multi-app server at `api.vickyapp.in/{app}/v1`). Read `docs/adr/` before
changing architecture; each ADR says what would make us reverse it.

## Shape of the system

- `core-rs/` — the **authoritative** simulation, rules and wire protocol in
  Rust. The server links it and decides every online shot.
- `core-rs-v1/` — rules version 1 (`carrom-core-v1`), today's core as every
  build before rules versions played it, frozen for the server so those apps
  keep working online. The phone never runs it.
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
  differently. Version 2 stays unfrozen until this release ships, so the
  follow-up physics branches land without a bump.
- **The wire has no version of its own.** `PROTOCOL_VERSION` was never sent
  and is gone. Messages change only additively (new fields optional and left
  out when absent, unknown types and fields ignored both ways), the build
  floor retires builds, and the rules version is the one number that decides
  who may play whom. A Journey claim carries the version it was **played** on,
  stamped when the win is queued, never the app's current one: a claim queued
  before an update must still replay on the old core.
- **Three players are Freestyle only.** `team_of` is `player % 2`, so Classic
  or Disc Pool with 3 would be two against one. `GameConfig::is_supported`
  (`IsSupported` in C#) is the one rule: both cores, the server's queues and
  rooms and the app's pickers ask it, never `== 2 || == 4`. Three sit bottom,
  right and top; the left side stays empty. Rules 1 (`core-rs-v1`) still
  refuses 3, so three-player games exist only from rules 2.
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
  these.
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
  A new flag that must start off — `stake_tables` — has to be written as
  `false` in the config document before any client that knows it ships.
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
  other Unity API those files start to use needs a stand-in there.
- **The projection credits only what the server will.** Pass and play counts
  nothing, not even a game played, and a report holds one game's worth
  (cushion pots up to the pieces, a multi-pot two pieces each, a clean sweep
  only in a win). Both go through `GameReportBody.Credited*`.
- **Server numbers come from `AppConfig`, never from copies.** Room-card
  rules, prices and payouts are served by `GET /app-config`, from the
  server's own database (edited on the admin dashboard). Text that states one — Help, the store note,
  the out-of-cards messages — is built from `AppConfig.Current`, whose
  defaults equal the server's compiled defaults so offline play still reads
  right. A new number on screen goes in `AppConfig.cs` and its test.
- **Remote Config is the app's alone** (owner's call, 4 October 2026).
  `ClientConfig` holds settings only the app decides (links, invite text, the
  computer's ladder and names, lobby tips, frame rate and quality cut-offs,
  launch sign-in), from the client template in `remoteconfig/`. Anything the
  server enforces belongs in `AppConfig`, never there. A new setting goes in
  `ClientConfig.Keys`, its parser and the template together: a test fails
  until the template's defaults are the compiled ones and all parse.
- **Firebase starts from strings, not the Google services plugin.**
  `RemoteConfig.androidlib/res/values/firebase-ids.xml` holds what the plugin
  would generate from `Assets/google-services.json`; a test keeps them equal.
  There is no Firebase Unity SDK: the androidlib's Java bridge is the whole
  Android side, as with Play Games.
- **Room voice is LiveKit behind `IVoiceLink`.** Only `Game/Voice/`
  (`Carrom.Voice`, its own asmdef) references the LiveKit package; it puts
  itself into `VoiceLinks` at start-up, so `Carrom.Game` and the compile
  harness (which skips `**/Voice/**`) never need the package. `RoomVoice` is
  the testable rest. Audio is LiveKit's `PlatformAudio` (WebRTC's own audio
  module, with the phone's echo canceller), not Unity's `Microphone`;
  `Voice.androidlib` adds the permissions and `CallAudio` (communication mode
  on the loudspeaker, or a headset). The server decides who may talk
  (`POST /rooms/{id}/voice`); the mic starts off and is remembered.
  LiveKit's `libwebrtc.jar` is reached only from native code, so its keep
  rules live in `Voice.androidlib/proguard-rules.pro`: without them R8 strips
  it and voice fails in release builds only (dev builds are not minified).
- **A Play Games server auth code is spent by one request.** Ask
  `Session.PlayGamesCodes` for a fresh one per exchange or link, including
  the switch after `identity_taken`, and never retry with the same code.
  `Session.LinkPlayGames` skips `Authed`'s refresh-and-retry for that reason.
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
  same `start_countdown_ms` to that turn's clock; turns announced during the
  countdown have it taken off their clock. Change both together. A Journey
  stage has no countdown.
- **A room match stays on screen after `game_over`.** The `room_update`
  that follows every game must not switch to the room while
  `Match.InMatch`: the winning shot is still playing and the result unread.
  The result's "Back to room" is what leaves.
- **The shop follows the server's `shop` flag** (open for coins since 6
  October 2026; off shows "Coming soon", so the dashboard can close it). Coin
  packs show only with `iap` on, and the watch-an-ad offers only in
  development builds: the ads behind them are still `FakeRewardedAds`, whose
  reward a production server refuses. Real AdMob or Play Billing replaces the
  fakes behind `IRewardedAds` / `IStore` before either opens.
- **Equipped cosmetics apply in every mode through `Cosmetics`,** the phone's
  copy of the server's answer (`/me`, `/shop/equip`), so offline modes use
  them too. Online, each player's striker is the server's word
  (`SeatInfo.StrikerSkin`); offline only the phone's owner plays theirs
  (`Cosmetics.StrikerFor`). The board and coin set are drawn on this phone
  only; a Journey stage keeps its chapter's board.
- **`ServerConfig.Build` is the APK's versionCode,** read once on the main
  thread before the first scene (JNI needs an attached thread). The editor
  says `BuildNumber` (1).

## Working in this repo

- Branch from `main` and open a PR; don't commit on `main` once it has a
  remote. Commit only the files your change touches.
- Before a PR: `tool/check.sh` (Rust core, C# twin vs corpus, compile of all
  Unity scripts). With a Unity licence also `tool/unity.sh test`.
- `tool/check.sh` does not compile `Tests/Play` (no NUnit/TestTools in the
  harness). After merging branches, run `tool/unity.sh test`: two branches
  once each added a `JourneyData` and only the play tests saw the clash.
- New behaviour ships with tests that state the rule they protect in the
  name, with a failure message. Any non-obvious constraint you hit goes here.
- Comments explain why, not what.

## Commands

```sh
tool/check.sh                       # everything that needs no Unity licence
tool/unity.sh test                  # Unity EditMode tests (needs a licence)
tool/unity.sh apk                   # dev APK -> build/carrom-dev.apk
tool/unity.sh aab 7 0.1.0           # signed release AAB (CARROM_KEYSTORE…)
cd core-rs && cargo run --example gen_corpus        # after any Rust rule/physics change
cd core-rs && cargo run --example gen_wire_golden   # after any wire.rs change
cd core-rs && cargo run --release --example journey_tool [-- generate|--fresh|--check]
cd core-rs && cargo run --example gen_journey_corpus        # after journey.json or challenge rules change
cd core-rs && cargo run --example gen_progression_corpus    # after progression/career table changes
```

Tooling: Unity 6000.3.25f1 (Hub at /Applications/Unity Hub.app), Rust 1.95
(`core-rs/rust-toolchain.toml`), .NET SDK 10 at `~/.dotnet`.
