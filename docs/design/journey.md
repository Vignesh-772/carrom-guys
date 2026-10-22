# Journey: stage data and challenge rules (contract)

Journey stages are solo puzzles: a fixed layout, a goal, and a strike limit, with no opponent. The client runs them offline with `Carrom.Core`. The server replays the exact shots with `carrom-core` before it grants stars, XP or coins. So the rules below are a twin contract, like the match rules:
- They are integer-only.
- They are implemented in Rust (`core-rs/src/challenge.rs`, the authority) and in C# (`Carrom.Core/Challenge.cs`).
- A generated corpus keeps the two equal.

## Data: `unity/Assets/Carrom/Resources/Carrom/Data/journey.json`

There is one file, read by Unity through Resources and embedded into `carrom-core` with `include_str!`. Never hand-edit the `solution`, `stars`, `par`, `robustness`, `replay` or `difficulty` fields: the stage tool (`core-rs/examples/journey_tool.rs`) computes them.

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
          "replay": 100,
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
  - Pieces must not overlap the striker's legal baseline strip, which is |y + 252 mm| < 20 + 25.56 mm and |x| ≤ 219 mm + 25.56 mm (coin and striker radius: `Params`).
- **`kind`** is `white`, `black` or `queen`. Body ids are assigned in order of appearance: whites take 1..9, blacks 10..18, and the queen 19 (at most one).
- **`stars`** is `[s3, s2, s1]`, the maximum number of strikes for 3, 2 and 1 stars, where `s3 ≤ s2 ≤ s1 = shots`. Three stars also require no foul.
- **`solution`** is a sequence of shots that wins the stage within `s3`. It is found by the tool and replayed by both cores' tests.
- **`par`** is the solution's length, which is also `s3`. It is never fewer strikes than the goal takes at one piece a strike (a queen and its cover count as two; a score counts the fewest pieces worth the points), so three stars never demand a double. A layout that allows a double keeps it as a bonus.
- **`stars`** are always `[par, par + 1, par + 2]`, so `shots = par + 2` and every star tier can be earned.
- **`replay`** (percent), **`robustness`** (percent) and **`difficulty`** (1 to 100) are measured by the tool (see below). No rule reads them; they are there for the tool's checks, the tests and the map screen.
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

`cd core-rs && cargo run --release --example journey_tool` runs every stage in `journey.json` through the pipeline below and writes the computed fields back. Name stage ids after it to run only those; `-- --check` measures without writing; `--file <path>` works on another copy. It prints a table of every stage and warns about a stage under a floor or a ramp that does not hold.

1. **Validate.** `Stage::check` (on the board, no overlaps, clear of the pockets and the baseline strip, ids within limits, a goal the layout can meet), plus a name of at most 24 characters, a brief of at most 60, and at most 6 strikes.
2. **Solve** with a beam search over strikes, one strike deeper at a time:
   - **Aims:** the ghost-ball spot behind each coin the goal wants, for each pocket. Cushion goals also bank the striker off the left, right or top cushion; other goals bank only if no straight line wins.
   - **Placements:** 13 evenly along the baseline, plus the spot that lines the striker up with the coin and the pocket, and 15 mm and 40 mm either side of it.
   - **Powers:** six multiples (0.85 to 2.3) of the estimated power.
   - **Pruning:** only clean (foul-free) boards go on, and the 32 with the most goal progress are kept at each depth. A pending queen that the goal counts already counts as progress (its cover is the next strike's job), and a board that can no longer cover a queen its goal needs counts nothing. Without that, boards that pot the coins first crowd out the ones that pot the queen, and the only lines left end on a lucky queen-and-coin double.
   - The search keeps up to 24 clean wins at each depth from the shallowest win to `par`.
3. **Choose.** `par` is the shortest win, but never fewer strikes than the goal takes at one piece a strike. Only wins of exactly `par` strikes are considered (a shorter line that leans on a double only if there is nothing else). Each is scored by how often plain wobbled replays (below) win it with three stars, summed over hands one, two and three times as wobbly, on the **tuning** attempts. The three best are centred: for each strike and each of placement (±8 mm in 0.25 mm steps), direction (±1.2° in 0.025° steps) and power (±15% in 0.5% steps), the tool scans the window of values that still win, and moves the strike to the middle of its window, or of the widest window, when that scores better. The best centred line is the solution.
4. **Measure,** on attempts that took no part in choosing the solution. Every measured strike is moved by up to ±2 mm along the baseline, ±0.4° in direction and ±2% in power, uniformly (the hand), or by a multiple of that.
   - **`replay`:** the percentage of plain replays of the solution (every strike wobbled, nothing re-aimed) that win with three stars. It measures how forgiving the three-star line itself is. A stage under **50%** has a knife-edge line.
   - **`robustness`:** the percentage of attempts by a recovering hand that win with any stars. The hand plays the solution's strikes while each keeps up with it (no foul, at least the solution's progress so far). Once one falls behind, it picks its own strikes: of the 16 easiest-looking aims, the one whose exact result goes furthest toward the goal. It sees each result before it chooses, so it is a skilled player, and robustness is how often a skilled player clears the stage at all. A stage under **30%** needs a kinder layout.
   - **`difficulty`:** the recovering hand at 1, 2, 3 and 4 times the wobble. For each, count the attempts that fail and the attempts that miss three stars. `difficulty` is the total as a percentage of the most it could be, clamped to 1..100.
5. **Write back** `solution`, `par`, `stars = [par, par + 1, par + 2]`, `robustness`, `replay` and `difficulty`.

**Seeds.** Every wobble comes from a fixed integer generator (SplitMix64) seeded from the stage id, the purpose and the hand. The purposes never share attempts: *tune* (choosing and centring the solution, 48 replays a hand), *select* (a drawn layout's numbers, which build the ramp, 200 attempts a hand), *confirm* (the numbers written to the file, 400 attempts a hand) and *audit*. So no published number comes from the attempts that chose what it measures. `-- --fresh` re-measures the file on the audit attempts and warns where the ramp would not hold on them; a fall of up to 3 within a chapter is noise there, and a finale need only stay its chapter's hardest stage.

The search, the choice and the wobbles use floats, so the same machine always writes the same file. Only the integer core decides whether a strike wins. A different machine may find a different, still valid, solution; if it does, regenerate the corpus afterwards.

After changing `journey.json`, run the tool and then `gen_journey_corpus`.

### Generating the Journey

`cargo run --release --example journey_tool -- generate` rebuilds all 72 stages and writes `journey.json`; the committed file is its output. It keeps chapter 1's four hand-made stages (re-solved, re-measured and re-briefed), and builds every other stage from the chapter plans in the tool:
1. **Plans.** Each chapter lists its stages as templates: a name and what the stage asks (coins to clear, cuts, decoys, guards beside the lanes, cushion pots, a queen and cover, a double, a score). Layouts are drawn around the top pockets: goal coins at a distance and angle from a pocket, clear of each other's lanes, with decoys away from every lane and guards close beside them. A hardness from 0 to 1 sets distances, cut angles and how close guards stand. No plan asks for more than three pieces at one a strike, as four-strike lines almost never replayed cleanly half the time.
2. **Brief.** The brief is worded from the goal and the layout, in at most 60 characters: what to pot and how many of how many ("Pot 2 of the 3 blacks", "Pot any 2 whites or blacks"), the point values of a score ("Score 90: white 20, black 10, covered queen 50"), that a potted queen must be covered on the next strike, and what to leave alone. A draw whose full brief does not fit is dropped rather than worded vaguely.
3. **Survey.** Each planned stage is drawn twice at each of 9 hardness steps, and every draw goes through the pipeline with the *select* attempts. `par` is the plan's count of pieces at one a strike, or more if the search needs more; the strike limit is `par + 2`. A draw is dropped if the search cannot win it, if `par + 2` would pass 6 strikes, or if it falls under either floor (robustness 30%, replay 50%).
4. **Refine.** Difficulty varies a lot between draws at one hardness, so a survey leaves gaps in the ramp. While a stage holds fewer than 4 draws within 3 of its point on the ramp, the tool draws 8 more around the hardness of the two closest draws, stepping toward the ramp, for at most 8 rounds.
5. **Select.** One draw per stage, by dynamic programming over the whole Journey, so that the ramp holds and the sum of squared distances from its aims is as small as it can be. The ramp, chapter by chapter:
   - within a chapter, difficulty never falls;
   - each stage 12 stands at least **4** above every other stage of its chapter (a fresh re-measure moves a number by a point or two, so a one-point lead is a tie);
   - each later chapter opens below the finale before it (a breather after the climax) and ends on a harder finale.
   The aims run from the hand-made stages up through each chapter (stage 1 to stage 11 evenly), with stage 12 seven above stage 11. A broken ramp is priced so high that it breaks only when the pools leave no other way; the tool then warns, and the Rust tests fail.
6. **Confirm.** Each pick is measured again on the *confirm* attempts, and those are the numbers written. A pick that falls under a floor there is dropped, and a pick whose confirmed difficulty breaks the ramp is judged by it: the selection runs again until the picks stop changing.

Every draw is seeded from its stage id, step and round, so a run reproduces the committed file. `JT_CACHE=<file>` keeps the pools (with their confirmed numbers and how many refine rounds made them) between runs while plans are tuned. A cached pool resumes refining where it stopped, so it ends as a run without the cache would. Delete the file after changing how layouts are drawn, solved or measured. A full run without the cache takes about an hour and a quarter on 14 cores.

### The six chapters

The Journey is the mentor's training (docs/design/career.md): each chapter drills one technique, on its own board, and its stage 12 is a finale at least 4 harder than any other stage of the chapter, asking for something no other stage of the chapter asks.

| Chapter | Board | Technique |
|---|---|---|
| 1. Chennai Terrace | `board.chennai` | Straight pots and easy cuts: one to three coins near the top pockets, "2 of the 3" and "any 2", a decoy or two. Opens with the four hand-made stages (a pot, blacks only, a cushion pot, the queen); ends on all 3 whites. |
| 2. Mumbai Chawl | `board.mumbai` | Cuts and two- and three-coin stages: both colours, deeper cuts, decoys, "any 2 of 3", a first score. Ends on three coins, every one a cut. |
| 3. Kolkata Para Club | `board.kolkata` | Cushion pots: coins on the rails, the striker banks first; one pot, then two; decoys in the open tempt a straight pot that does not count. Ends on two banked pots past forbidden blacks guarding the lanes. |
| 4. Goa Shack | `board.goa` | Queen and cover: pot the queen, then cover it on the next strike, with forbidden blacks guarding the lanes, two score targets, and the queen with whites to clear. Ends on the queen, its cover and both whites. |
| 5. Jaipur Haveli | `board.jaipur` | Forbid stages ("blacks only", "whites only", "leave the queen") with guards of the forbidden kind beside the lanes, a guarded cushion pot and a guarded queen. Ends on all 3 blacks past four white guards. |
| 6. Kerala Houseboat | `board.kerala` | Mixed finals: two coins with one strike, scores with and without the queen, two cushion pots, guarded clears, the queen with whites. Ends on Velu Anna's own board: score 90, which needs the covered queen. |

The four hand-made stages keep their names, goals, forbidden kinds and strike limits, but their pieces were moved so that a ramp could start from them. First they moved closer to the pockets (their first layouts measured 22, 52, 5 and 86, and 1-4 was under 30% robustness). Then, when the measurement moved to separate attempts, 1-2 measured 15 and 1-3 measured 3, so chapter 1 fell twice: 1-2's two whites moved to the middle of the board and 1-3's whites 6 mm down their rails. They now measure 4, 5, 6 and 8. The tool re-words their briefs like every other stage's.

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
