# Journey: stage data and challenge rules (contract)

Journey stages are solo puzzles: a fixed layout, a goal, and a strike limit, with no opponent. The client runs them offline with `Carrom.Core`. The server replays the exact shots with `carrom-core` before it grants stars, XP or coins. So the rules below are a twin contract, like the match rules:
- They are integer-only.
- They are implemented in Rust (`core-rs/src/challenge.rs`, the authority) and in C# (`Carrom.Core/Challenge.cs`).
- A generated corpus keeps the two equal.

## Data: `unity/Assets/Carrom/Resources/Carrom/Data/journey.json`

There is one file, read by Unity through Resources and embedded into `carrom-core` with `include_str!`. Never hand-edit the `solution`, `stars` or `par` fields: the stage tool (`core-rs/examples/journey_tool.rs`) computes them.

```json
{
  "version": 1,
  "chapters": [
    {
      "number": 1,
      "name": "Chennai Terrace",
      "board": "board.chennai",
      "stages": [
        {
          "id": "1-1",
          "name": "First Pot",
          "brief": "Pot the white coin",
          "pieces": [ { "kind": "white", "x": 0, "y": 15000 } ],
          "goal": { "type": "pocket_all", "kinds": ["white"] },
          "forbid": [],
          "shots": 3,
          "stars": [1, 2, 3],
          "par": 1,
          "solution": [ { "place": 0, "dir_x": 120, "dir_y": 1000, "power": 420 } ]
        }
      ]
    }
  ]
}
```

- **`x`, `y`** are hundredths of a millimetre. The origin is the board centre and +y points away from the player.
  - Fixed-point value = `v * 2560` (`UNITS_PER_MM / 100`).
  - Pieces must lie on the board and must not overlap each other.
  - Pieces must not overlap the striker's legal baseline strip, which is |y + 252 mm| < 15.9 + 20.65 mm and |x| ≤ 219 mm + 20.65 mm.
- **`kind`** is `white`, `black` or `queen`. Body ids are assigned in order of appearance: whites take 1..9, blacks 10..18, and the queen 19 (at most one).
- **`stars`** is `[s3, s2, s1]`, the maximum number of strikes for 3, 2 and 1 stars, where `s3 ≤ s2 ≤ s1 = shots`. Three stars also require no foul.
- **`solution`** is a sequence of shots that wins the stage within `s3`. It is found by the tool and replayed by both cores' tests.
- **Stages 4, 8 and 12** of each chapter are checkpoints. Their rewards live in `progression.json`, not here.

## Goals

| `type` | Params | Met when |
|---|---|---|
| `pocket_all` | `kinds` | Every piece of those kinds is off the board. |
| `pocket_count` | `kinds`, `count` | At least `count` pieces of those kinds are off the board. |
| `queen_cover` | none | The queen has been covered. |
| `cushion_pot` | `count` | At least `count` coins have fallen on strikes where the striker hit a cushion before its first piece. |
| `single_strike` | `count` | At least `count` coins (not the queen) fell on one strike. |
| `score` | `points` | Points reach `points`, at white 20, black 10 and a covered queen 50. |

- **`forbid`** lists kinds that end the stage as failed if one of them falls on a strike that is not a foul.

## Rules (both cores, in this order, after each strike)

1. **Validate as a match does.** The striker sits on seat 0's baseline, with |place| ≤ baseline_half, overlapping no piece. The aim must be forward and power must be between 1 and 1000. An invalid strike is rejected, not counted.
2. **Simulate** with `physics::simulate` from the current pieces plus the launched striker. The launch formula is the same as `GameState::launch`.
3. **Classify the strike.**
   - `fallen` = the pocketed ids except the striker, in order.
   - `foul` = the striker was pocketed.
   - `cushion_first` = the striker's first `Cushion` event happened before its first `Hit`, or it had no `Hit` at all.
4. **If the strike is a foul:**
   - Every id in `fallen` returns to the centre, using the same nearest-free-spot search as the match rules.
   - A pending queen also returns.
   - `fouls += 1`.
5. **If the strike is not a foul:**
   - If any `fallen` piece is of a forbidden kind, the stage has **failed** (`forbidden`).
   - **Queen:**
     - If it fell together with a coin, it is covered.
     - If it fell alone, it is pending.
     - If it was pending from the last strike: a coin falling now covers it; otherwise the queen returns to the centre.
   - If `cushion_first` is true, `cushion_pots += count of fallen coins` (not the queen).
   - `best_single = max(best_single, coins fallen)` (not the queen).
   - Points are added: white 20, black 10, and the queen's 50 when it is covered.
6. `shots_used += 1`.
7. **If the goal is met:** the stage is **won**. Stars:
   - **3** if `shots_used ≤ s3` and `fouls == 0`.
   - otherwise **2** if `shots_used ≤ s2`.
   - otherwise **1**.
8. **Otherwise,** if `shots_used ≥ shots`, the stage has **failed** (`out_of_shots`).

A strike after the stage has ended is rejected with `game_over`, and changes nothing.

### Readings settled while implementing

Where the rules above left a choice, both cores take the simplest deterministic reading:
- **Only placed pieces exist.** Ids a layout does not use stay off the board and never count. `pocket_all` means every *placed* piece of those kinds; `pocket_count` counts placed pieces only.
- **For the pocket goals, the queen counts once it is covered.** A pending queen is off the board but may still come back, so it does not count yet.
- **A forbidden pot ends the stage at once, even on the strike that meets the goal.** The rest of step 5 and step 6 still run, so the counters describe the strike, but steps 7 and 8 only decide a stage that is still being played.
- **The goal is checked before the strike limit,** so the last allowed strike can still win.
- **`cushion_first` reads the physics events in order.** These are the `Hit` events that involve the striker and the striker's `Cushion` events. Within one step, hits are recorded before cushions. Contacts slower than `min_event_speed` leave no event and so do not count.
- **The queen on a foul.** A queen that falls on a foul is in `fallen` and is returned like any piece. Any coin covers a pending queen, including one of a forbidden kind (which fails the stage anyway).
- **Validation order** is the match's: `game_over`, `bad_power`, `bad_direction`, `off_baseline`, `overlap`.

### Layout rules (checked by `Stage::check` and the Rust tests)

- At most 9 whites, 9 blacks and one queen.
- Every centre lies within `board_half − coin_radius` of the middle on both axes, and outside every pocket's capture circle.
- Pieces don't overlap each other or the baseline strip.
- `1 ≤ s3 ≤ s2 ≤ s1 = shots`.
- The goal must be reachable: `pocket_*` needs enough placed pieces of its kinds, `queen_cover` needs the queen and a coin, and `cushion_pot` and `single_strike` need `count` coins.
- Chapters are numbered from 1, and stage ids are `{chapter}-{n}` in order from 1.

### The stage tool

`cd core-rs && cargo run --release --example journey_tool [stage-id ...]` searches strikes breadth first, as the computer opponent aims:
- **Placements:** 15 spots along the baseline.
- **Aims:** the ghost spot behind each coin for each pocket, played straight or banked off the left, right or top cushion.
- **Powers:** four multiples of the estimated power.
- **Boards kept:** the 24 most promising boards at each depth, up to the strike limit.

It writes back:
- `solution`: the shortest line it found, preferring a win without a foul.
- `par`: the length of that line, `best`.
- `stars`: `[best, min(best + 1, shots), shots]`.

After changing `journey.json`, run the tool and then `gen_journey_corpus`.

### State hash and JSON (contract with the C# twin)

`challenge::state_hash` / `Challenge.Hash` is FNV-1a 64, the same as the match hash, over little-endian fields in this order:
- For each of the 20 bodies: `on_board` (u8), `x` (i64), `y` (i64).
- `shots_used`, `fouls` (u32 each).
- The queen: one u8, 0 on the board, 1 pending, 2 covered.
- `points`, `cushion_pots`, `best_single` (u32 each).
- The status: `[0]` for playing, `[1, stars]` for won, `[2, reason]` for failed, where reason is 0 for `forbidden` and 1 for `out_of_shots`.

Add fields only at the end, on both sides.

A strike's outcome serializes as:

```json
{ "pocketed": [12, 0], "returned": [12], "foul": true, "cushion_first": false, "first_contact": 12, "steps": 812, "status": { "state": "playing" } }
```

Here `pocketed` includes the striker. The status is `{"state":"playing"}`, `{"state":"won","stars":3}` or `{"state":"failed","reason":"forbidden"|"out_of_shots"}`.

## Verification

`POST /carrom/v1/journey/verify {stage_id, shots}` replays the shots on a fresh `ChallengeState`.
- It succeeds only if the replay ends **won**.
- Stars come from the replay, not from the client.
- Rewards are granted once per star tier with the ledger key `stage:{id}:star{n}`.
- Checkpoint rewards use `checkpoint:{id}`.
- `challenge::replay(stage, shots)` does the replay. It returns the final state, or the index and error of the first refused strike. Look the stage up with `challenge::journey().stage(id)`.

## Corpus

`cargo run --example gen_journey_corpus` replays every stage's `solution` and writes `conformance/journey_corpus.json`. It records:
- each case's starting hash;
- the state hash and outcome after each strike;
- refused strikes, as `"rejected": "<code>"`;
- the final status and stars.

It also plays sequences that go wrong on purpose:
- a foul that sinks a coin;
- a forbidden pot, followed by a refused strike;
- misses until the strike limit, followed by a refused strike;
- a queen that falls alone and is returned, then falls alone again and is returned by a foul.

Two corpus-only stages, `x-1` (`single_strike`) and `x-2` (`score`), cover the goals that chapter 1 doesn't use. Their definition travels in the case as `stage_def`.

The C# twin must match all of it exactly.
