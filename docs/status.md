# Status — 3 October 2026 (overhaul integrated)

## New since 30 September

All of the following is merged on `main`, which is local only and not pushed.

- **Career "From the Harbour":** Street, then District, State and National. Each tier past Street has 8 knockout tournaments, and 5 titles unlock its championship.
  - Story scenes have generated portraits. The cast is original and checked against a denylist (`docs/design/name-denylist.txt`).
  - The ladder, cast and dialogue live in `Resources/Carrom/Data/{career,characters,story}.json`.
- **Training (Journey):** 72 practice stages, each proven solvable within its 3-star limit by `journey_tool`. The server verifies them by replaying the strikes.
- **Computer opponent:** strength 1–10, with aggressive, defensive, trickster and steady styles.
- **Progression:** levels and XP, a 7-day calendar, a free chest, daily missions, ranked divisions (Glicko-2) and 24 badges.
  - The phone runs them offline and syncs with the server, which grants every reward.
  - The live check passes 147 of 147 against the local server.
- **Interface:** a drawn sprite kit, Baloo 2 and Poppins fonts, an icon font, and every screen: home, HUD, result, career map, bracket, opponent card, story, Training map, rewards, profile, shop, settings and online.
- **Table:** top-down on photo-wood maps, a thin rail with gold caps, a themed arena glow, HDRI reflections, effects and recorded sounds.
- **Quality bar (`overhaul.md` §0):** the critic needs 8/10 on every axis.

| Area | Critic's last scores |
|---|---|
| Table | 8, 8, 7, 8, 7 |
| Interface | 7, 7, 7, 6, 7 |

- **Checks:**
  - `tool/check.sh` passes: 136 Rust tests and 76 core C# tests.
  - Unity: EditMode 123/123 and PlayMode 74/74 pass on `main`.
  - The server's 336 tests pass in `../chessmate-platform`.
- **Debug APK:** `build/carrom-dev.apk` (112 MB) runs on the Pixel 9 emulator through home, story, career ladder, Street, opponent card and a career match, with no exceptions.

### Still short of the bar, or open
- **Table:**
  - Black coins are too warm.
  - The power meter's colours run opposite to the aim arrow's.
  - The trail has a fringe, and the confetti is flat.
  - Coins are 43 px against Carrom Pool's 55 px. Reaching that needs a Params change, which means a gameplay and corpus decision.
- **Interface:**
  - Layout and hierarchy score 6.
  - On a 1080×2424 phone, the story title overlaps the scene's sign.
- **Server:**
  - Room farming: one room card allows endless instant-resign rematches. It is documented; the fix needs a decision (`docs/carrom.md` on the server).
  - Career results are trust-based by design.
- **Data:** `board.chennai` is both Training chapter 1's board and the District Championship prize.
- **Cushion pots** are counted on the phone only; the server can't see striker-first contact yet.

## Earlier: 30 September 2026 (overnight build)

## What exists and is verified

| Piece | Where | Verified by |
|---|---|---|
| Deterministic carrom core in Rust: fixed-point physics, Freestyle/Classic/Disc Pool for 2 or 4 players, wire protocol | `core-rs/` | 33 tests, including a 9-case conformance corpus |
| Bit-exact C# twin in Unity | `unity/Assets/Carrom/Core` | replays every corpus shot with identical hashes; wire goldens round-trip |
| Computer opponent, 5 levels | `Core/ShotPlanner.cs` | every planned shot is legal; level 5 sinks sitting coins; computer vs computer finishes every mode |
| 3D table (procedural wood, ICF markings, real pocket holes, bevelled coins), aiming, shot playback with sound and haptics, HUD, menus | `unity/Assets/Carrom/Game` | compiles against Unity 6.3's engine and editor assemblies (`tool/check.sh`); art reviewed as images (`dotnet/Carrom.ArtPreview`) |
| Online client: sessions, REST, WebSocket with reconnect, online session, lobby, fake store and fake ads | `unity/Assets/Carrom/Game/Net`, `Services/Online` | `tool/netcheck.sh` against the live local server, all passing (see below) |
| Shared multi-app server serving `/chess/v1` + `/carrom/v1` (legacy `/v1` kept), with a database per app, the carrom realtime hub, rooms and room cards, wallet/ledger, shop, daily reward, Play purchase verification, AdMob SSV | ChessMate repo, worktree `../chessmate-platform`, branch `feat/multi-app-platform` (local commits, not pushed) | every existing ChessMate test passes unchanged, plus ~100 new; two bots finish full 2- and 4-player games against a live local server |

### Live check against the local server (`tool/netcheck.sh`, run 04:15)

The client's real `MatchSocket` and `OnlineSession` ran with two simulated players:
- every REST endpoint answered as expected, and every error code came back
- store and shop replays were charged once
- the ad ticket and SSV credited the reward
- close codes 4001, 4002 and 4005 behaved correctly
- a full match played through, with a dropped socket that resumed
- all 135 local replays matched the server's state hash, with 0 desyncs
- the winner was paid

Two bugs found this way were fixed on the server:
- An outdated build got a failed handshake instead of close code 4001.
- A player who was away when the game ended never learned who won.

## Verified in Unity and on Android (30 Sep / 1 Oct, after the Unity sign-in)

- **Unity EditMode:** 11/11 pass inside Unity. The corpus replays bit-exact in Unity's runtime too.
- **Unity PlayMode:** 3/3 pass.
  - The game boots from an empty scene.
  - Two computers play animated shots.
  - `CaptureScreens` renders home, lining up, after the break, mid-game and top-down to `build/screens/`.
- **Android dev APK:** built with IL2CPP (77 MB) and installed on the Pixel 9 emulator (Android 17, 16 KB pages, Vulkan).
  - Home, setup and game all render.
  - A real touch pull-back shot breaks the pack.
  - Turns alternate with the computer (level 2 plans in about 10 ms, level 5 in about 160 ms).
  - Textures paint in about 0.2 s.
  - No exceptions, crashes or ANRs in logcat.

Still to do on a device:
- Tune the camera framing and aim feel by hand.
- Play online against the local server (Settings → Server: `http://10.0.2.2:8080`).
- Test on a low-end phone.

## Run the whole thing locally

```sh
# server (ChessMate worktree)
cd ../chessmate-platform
docker compose -f infra/docker-compose.yml up -d postgres
ADS_SSV_MODE=insecure-dev cargo run -p server        # :8080, /carrom/v1 and /chess/v1
cargo run -p server --example carrom_sparring -- --queue   # (twice) two bots play a game

# client online layer, live (from carrom-guys)
tool/netcheck.sh

# game
cd ../carrom-guys
tool/check.sh
tool/unity.sh open      # Settings → Server: http://localhost:8080 (editor) / http://10.0.2.2:8080 (emulator)
```

## Next (from the plan)

- **P2:** create the Play Console app (`in.vickyapp.carromguys`), generate the upload keystore, and upload the first dev build to internal testing.
  - Then open the **closed test and recruit 12+ testers**. The 14-day clock is the critical path to production.
  - Publish `site/` to `carrom.vickyapp.in` after filling in the contact email.
- **Server:**
  - Make `carrom-core` a git dependency so Docker and CI can build the branch.
  - Point DNS for `api.vickyapp.in` at the box and add the Caddy site with the `/v1` → `/chess/v1` rewrite.
  - Open a PR from `feat/multi-app-platform`.
- **SDKs:**
  - Real AdMob (with UMP consent) behind `IRewardedAds`: built (`Ads.androidlib`, `RewardedAds`); release builds offer ads once the owner supplies the AdMob ids (`docs/ads-setup.md`).
  - Unity IAP (Play Billing) behind `IStore`.
  - Google sign-in through Credential Manager.
  - Firebase Analytics and Crashlytics are in (docs/analytics.md); still to do: enable Crashlytics in the console, register the GA4 custom definitions, a forced native crash on a device, and an iOS sink.
- **Feel:** play it and retune `params.rs` / `Params.cs` together (`cargo run --release --example feel` prints the numbers).
