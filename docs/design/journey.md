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
          "stars": [3, 2, 1],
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

A strike after the stage has ended is rejected.

## Verification

`POST /carrom/v1/journey/verify {stage_id, shots}` replays the shots on a fresh `ChallengeState`.
- It succeeds only if the replay ends **won**.
- Stars come from the replay, not from the client.
- Rewards are granted once per star tier with the ledger key `stage:{id}:star{n}`.
- Checkpoint rewards use `checkpoint:{id}`.

## Corpus

`cargo run --example gen_journey_corpus` replays every stage's `solution` and writes `conformance/journey_corpus.json`, which records the state hash and outcome after each strike plus the final stars. The C# twin must match it exactly.
