# Carrom Guys

Carrom Guys is a 3D carrom game for Android, with iOS to follow. It is built in Unity 6 with URP.

- **Game modes:** you can play against the computer at five levels, pass-and-play with 2 to 4 players (3 play Freestyle), or play online.
  - Online offers quick match, and friendly private rooms (2 to 4 seats) joined by code; each match uses a room card and earns no XP or coins.
- **Rule sets:** Freestyle, Classic (ICF-lite) and Disc Pool.

## Layout

| Path | What it is |
|---|---|
| `core-rs/` | The authoritative physics, rules and wire protocol, in integer maths. The server links this crate. |
| `unity/` | The Unity project. `Assets/Carrom/Core` is the bit-exact C# twin of `core-rs`, and `Assets/Carrom/Game` is everything on screen. |
| `conformance/` | Authored shots, plus the corpus and golden wire messages generated from Rust. Both implementations must reproduce them exactly. |
| `dotnet/` | Runs the C# core's tests, and compiles all Unity scripts, without Unity. |
| `docs/` | The API contract (`api.md`) and architecture decisions (`adr/`). |
| `tool/` | Local checks, Unity batch builds, and the Play Developer API upload scripts. |

The server lives in the ChessMate repository, on the `feat/multi-app-platform` branch; locally it is checked out in the `chessmate-platform` worktree. It serves `/carrom/v1` next to `/chess/v1`; see ADR 0002.

## Run it

```sh
tool/check.sh          # Rust core + corpus, C# twin vs corpus, AI tests, Unity compile
```

**Unity** needs a free Personal licence:
1. Open Unity Hub and sign in.
2. Run `tool/unity.sh open`, then press Play in `Assets/Scenes/Main.unity`. The game builds itself from code, so there is nothing to wire in the scene.
3. For a phone, run `tool/unity.sh apk` and then `adb install build/carrom-dev.apk`.

**Online play against a local server:**
1. In the ChessMate worktree, run `docker compose -f infra/docker-compose.yml up -d` and start the server. The worktree's `docs/carrom.md` has the details.
2. In the game, open **Settings → Server** and enter `http://10.0.2.2:8080` for the Android emulator, or your laptop's LAN address for a real phone.

## Status

For the plan from here to the Play Store, see the architecture decisions and the release notes in `docs/`.
