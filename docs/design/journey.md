# Journey: stage data and challenge rules (contract)

Journey stages are solo puzzles: a fixed layout, a goal, and a strike limit, with no opponent. The client runs them offline with `Carrom.Core`. The server replays the exact shots with `carrom-core` before it grants stars, XP or coins. So the rules below are a twin contract, like the match rules:
- They are integer-only.
- They are implemented in Rust (`core-rs/src/challenge.rs`, the authority) and in C# (`Carrom.Core/Challenge.cs`).
- A generated corpus keeps the two equal.

## Data: `unity/Assets/Carrom/Resources/Carrom/Data/journey.json`

There is one file, read by Unity through Resources and embedded into `carrom-core` with `include_str!`. Never hand-edit the `solution`, `stars`, `par`, `robustness` or `difficulty` fields: the stage tool (`core-rs/examples/journey_tool.rs`) computes them.

The example shows the shape only. Its layout, solution and measured numbers are illustrative, not the shipped stage 1-1.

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
          "robustness": 100,
          "difficulty": 5,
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
- **`par`** is the solution's length, which is also `s3`.
- **`robustness`** (percent) and **`difficulty`** (1 to 100) are measured by the tool (see below). No rule reads them; they are there for the tool's checks, the tests and the map screen.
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
   - `cushion_first` = the striker has a `Cushion` event before any striker `Hit` event. With no striker `Cushion` event it is false, even if no `Hit` was recorded.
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
- **`cushion_first` reads the physics events in order.** These are the `Hit` events that involve the striker and the striker's `Cushion` events. Within one step, hits are recorded before cushions. A contact slower than `min_event_speed` (5120 units a step, about 2 cm/s) leaves no event. So "no `Hit` recorded" does not mean the striker touched nothing, and only a recorded striker `Cushion` before any striker `Hit` counts. Without that rule, a slow direct nudge of a coin at a pocket's lip would count as a cushion pot.
  - The one gap left is a graze before the cushion whose closing speed is under `min_event_speed` while the striker itself is fast. This needs the striker's path to pass within about 7 µm of tangent to the coin. The simulation does not record the step of `first_contact`, so the rules cannot see it. A graze that thin barely moves the coin.
- **The queen on a foul.** A queen that falls on a foul is in `fallen` and is returned like any piece. Any coin covers a pending queen, including one of a forbidden kind (which fails the stage anyway).
- **Validation order** is the match's: `game_over`, `bad_power`, `bad_direction`, `off_baseline`, `overlap`.

### Layout rules (checked by `Stage::check` and the Rust tests)

- At most 9 whites, 9 blacks and one queen.
- Every centre lies within `board_half − coin_radius` of the middle on both axes, and outside every pocket's capture circle.
- Pieces don't overlap each other or the baseline strip.
- `1 ≤ s3 ≤ s2 ≤ s1 = shots`.
- The goal must be reachable by clean strikes. A forbidden kind never falls on one, and the queen counts only once a coin of an allowed kind covers it.
  - A pocket goal may not name a forbidden kind, and needs `count` placed pieces of its kinds (`pocket_all`: at least one). If that count needs the queen, the layout must also hold a coin of an allowed kind to cover it.
  - `queen_cover` needs a queen that is not forbidden and a coin of an allowed kind.
  - `cushion_pot` and `single_strike` need `count` coins of allowed kinds.
  - `score` may not ask for more than the layout holds: 20 a white and 10 a black of the allowed kinds, plus 50 if the queen can be covered.
- Chapters are numbered from 1, and stage ids are `{chapter}-{n}` in order from 1.

### The stage tool

`cd core-rs && cargo run --release --example journey_tool` runs every stage in `journey.json` through the pipeline below and writes the computed fields back. Name stage ids after it to run only those; `-- --check` measures without writing. It prints a table of every stage, and warns about a stage under 30% robustness or a difficulty that falls.

1. **Validate.** `Stage::check` (on the board, no overlaps, clear of the pockets and the baseline strip, ids within limits, a goal the layout can meet), plus a name of at most 24 characters, a brief of at most 60, and at most 6 strikes.
2. **Solve** with a beam search over strikes, one strike deeper at a time:
   - **Aims:** the ghost-ball spot behind each coin the goal wants, for each pocket. Cushion goals also bank the striker off the left, right or top cushion; other goals bank only if no straight line wins.
   - **Placements:** 13 evenly along the baseline, plus the spot that lines the striker up with the coin and the pocket, and 15 mm and 40 mm either side of it.
   - **Powers:** six multiples (0.85 to 2.3) of the estimated power.
   - **Pruning:** only clean (foul-free) boards go on, and the 32 with the most goal progress are kept at each depth.
   - The first depth with a clean win is the shortest solution, `best`. Of up to 24 wins at that depth, the most forgiving is kept, then nudged (±0.3°, ±3 mm, ±8% power) toward the middle of the window of strikes that still win.
3. **Measure robustness.** 50 attempts by a wobbly hand: every strike is moved by up to ±2 mm along the baseline, ±0.4° in direction and ±2% in power, uniformly. The hand plays the solution's strikes while each keeps up with it (no foul, at least the solution's progress so far). Once one falls behind, it chooses its own strikes from then on: of the 16 easiest-looking aims, the one whose clean result goes furthest toward the goal. `robustness` is the percentage of attempts that win, with any number of stars, within the strike limit. A stage under **30%** needs a kinder layout or more strikes.
4. **Measure difficulty.** The same attempts with hands 1, 2, 3 and 4 times as wobbly. For each hand, count the attempts that fail and the attempts that miss three stars. `difficulty` is the total over the four hands as a percentage of the most it could be (400), clamped to 1..100.
5. **Write back** `solution`, `par = best`, `stars = [best, min(best + 1, shots), shots]`, `robustness` and `difficulty`.

The search and the wobbles use floats and a fixed integer generator (SplitMix64 seeded from the stage id), so the same machine always writes the same file. Only the integer core decides whether a strike wins. A different machine may find a different, still valid, solution; if it does, regenerate the corpus afterwards.

After changing `journey.json`, run the tool and then `gen_journey_corpus`.

### Generating the Journey

`cargo run --release --example journey_tool -- generate` rebuilds all 72 stages and writes `journey.json`; the committed file is its output. It keeps chapter 1's four hand-made stages, and builds every other stage from the chapter plans in the tool:
1. **Plans.** Each chapter lists its stages as templates (a name and what the stage asks: coins to clear, cuts, decoys, guards beside the lanes, cushion pots, a queen and cover, a double, a score). Layouts are drawn around the top pockets: goal coins at a distance and angle from a pocket, clear of each other's lanes, with decoys away from every lane and guards close beside them. A hardness from 0 to 1 sets distances, cut angles and how close guards stand.
2. **Survey.** Each planned stage is drawn twice at each of 9 hardness steps, and every draw goes through the pipeline. A draw is dropped if the search cannot win it, if it is won in fewer strikes than the stage asks for (one per coin, two for a queen and its cover; a lucky double teaches something else), if it needs every strike, or if its robustness is under 30%. The strike limit is the solution plus two strikes of slack (one for harder draws).
3. **Refine.** Difficulty varies a lot between draws at one hardness, so a survey leaves gaps that a ramp which never falls cannot cross. While a stage holds fewer than 4 draws within 3 of its point on the ramp, the tool draws 8 more around the hardness of the two closest draws, stepping toward the ramp, for at most 10 rounds.
4. **Select.** One draw per stage, by dynamic programming over the whole Journey: difficulty never falls, each chapter's stage 12 is harder than its stage 11, and the sum of squared distances from the ramp is as small as it can be. The ramp runs straight from the last hand-made stage's difficulty to 75 at stage 6-12. (A fall is allowed only at a prohibitive price, for when the pools leave no other way; the tool then warns, and the Rust tests fail.)

Every draw is seeded from its stage id, step and round, so a run reproduces the committed file. `JT_CACHE=<file>` keeps the pools (and how many refine rounds made them) between runs while plans are tuned; a cached pool resumes refining where it stopped, so it ends as a run without the cache would. Delete the file after changing how layouts are drawn or measured.

### The six chapters

The Journey is the mentor's training (docs/design/career.md): each chapter drills one technique, on its own board, and its stage 12 is its hardest.

| Chapter | Board | Technique |
|---|---|---|
| 1. Chennai Terrace | `board.chennai` | Straight pots and easy cuts: one and two coins near the top pockets, then cut angles and decoys. Opens with the four hand-made stages (a pot, blacks only, a cushion pot, the queen). |
| 2. Mumbai Chawl | `board.mumbai` | Two-coin stages and cuts: both colours, deeper cuts, decoys, and "any 2 of 3". |
| 3. Kolkata Para Club | `board.kolkata` | Cushion pots: coins on the rails, the striker banks first; decoys in the open tempt a straight pot that does not count. |
| 4. Goa Shack | `board.goa` | Queen and cover: pot the queen, then cover it on the next strike, later with forbidden blacks guarding the lanes. |
| 5. Jaipur Haveli | `board.jaipur` | Forbid stages ("blacks only", "whites only", "leave the queen") with blockers of the forbidden kind beside the lanes. |
| 6. Kerala Houseboat | `board.kerala` | Mixed finals: two coins with one strike, score targets, two cushion pots, guarded clears and the queen, ending on Velu Anna's own board. |

The four hand-made stages keep their names, goals, forbidden kinds and strike limits, but their pieces were moved closer to the pockets. Their first layouts measured 22, 52, 5 and 86, and 1-4 was under 30% robustness, so no ramp that never falls could start from them. They now measure 5, 8, 8 and 11.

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

Corpus-only stages keep fixed layouts that do not move when the Journey is regenerated. Their definition travels in the case as `stage_def`.
- `x-1` (`single_strike`) and `x-2` (`score`) were written before the shipped chapters used those goals.
- `x-3` is a white at a pocket's lip, nudged in by a strike too slow to record any striker event. It is not a cushion pot.

One more case refuses strikes whose `place` or `dir_x` is `i64::MIN` or `i64::MAX`, then plays stage 1-1's solution. The checks compare against a range rather than taking an absolute value: in Rust `abs()` of `i64::MIN` wraps to itself in a release build, and C#'s `Math.Abs` throws.

The C# twin must match all of it exactly.
