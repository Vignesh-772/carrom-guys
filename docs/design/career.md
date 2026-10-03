# Career: "From the Harbour" (story mode)

A single-player rise from street carrom in North Chennai to the national title. It's inspired by the carrom culture of the harbour neighbourhoods. **The story, characters, names and dialogue are original.** We borrow no plot, character, title or line from any film, so the store listing stays clear of copyright and trademark claims. The owner fine-tunes the story over time, so all text lives in data:

| File | Holds |
|---|---|
| `unity/Assets/Carrom/Resources/Carrom/Data/career.json` | Tiers, tournaments, brackets, unlock rules and rewards |
| `unity/Assets/Carrom/Resources/Carrom/Data/characters.json` | The cast: name, title, home, playing style, strength and portrait seed |
| `unity/Assets/Carrom/Resources/Carrom/Data/story.json` | Dialogue cards keyed by story beat. Edit the text freely; the ids are the contract |

## The ladder

| Tier | Where | Content | Move up when |
|---|---|---|---|
| **Street** | Kasimedu, Royapuram, Washermanpet (tea shops, the harbour shed, the festival ground, the club) | 6 money-free challenge matches, unlocked one after another | You beat the Street boss (match 6) |
| **District** | The Chennai circuit (8 local tournaments, e.g. "Royapuram Open", "Perambur Cup") | 8 tournaments, each a 3-round knockout (quarter-final, semi-final, final) | You win **at least 5** district titles. That unlocks the District Championship; winning it promotes you |
| **State** | Tamil Nadu (Madurai, Coimbatore, Tiruchirappalli, Salem, Tirunelveli, Vellore, Thanjavur, Erode) | 8 tournaments, 3 rounds each | 5 titles, then the State Championship |
| **National** | India (Mumbai, Delhi, Kolkata, Bengaluru, Hyderabad, Pune, Goa, Jaipur) | 8 tournaments, 3 rounds each | 5 titles, then the National Championship |
| **Legend** (epilogue) | Invitationals | Harder replays and a champions' gauntlet | — |

- **Tournaments can be replayed.** A title counts once. Losing a round ends that run; you re-enter for free (no entry fees, ever).
- **Championship finals** are best of 3 boards. Every other match is a single board.
- **Rules:** Street matches mix Freestyle and Classic. From District up, play is Classic (ICF), as in real competition.
- **Training:** between tournaments the mentor offers drills: the Journey puzzles from `docs/design/journey.md`, server-verified. There are 6 drills per tier, each teaching the technique the next boss punishes. They are optional and pay XP, coins and stars.

## Strength and style

- **Computer strength runs on a 1–10 scale.** `ShotPlanner` is extended from 5 levels to 10 by interpolating its three levers: candidates searched, aim and power noise, and the settle rate.

| Tier | Strength range |
|---|---|
| Street | 1–3 |
| District | 3–5 |
| State | 5–7 |
| National | 7–9 |
| Champions | 9–10 |

- **Each opponent has a style, which biases the planner's candidate scoring:**
  - `aggressive`: favours power and multi-pot breaks.
  - `defensive`: prefers safe shots that leave nothing for you.
  - `trickster`: likes cushion and cut shots.
  - `steady`: balanced.
- **Style never changes physics or the rules,** only which legal shot the computer prefers.

### How `ShotPlanner` reads this

`ShotPlanner.Plan(state, strength, seed, style)` takes the strength and the style straight from `SeatInfo.Level` and `SeatInfo.Style`. Where the contract left a choice open, it takes the simplest deterministic reading:

- **Strengths 1, 3, 5, 7 and 9 keep the settings of the old levels 1–5, but they play stronger than those levels did.** Each even strength takes the midpoint of its two neighbours on every lever, with candidates rounded. A strength outside 1–10 is clamped. The planner around the settings is better than it was (the sureness term, bank shots and the rescue shots below), so the same settings win more: in 400 seeded Classic games per pair, strength `2k − 1` beat the old planner's level `k` in 59.6% (k = 1), 65.0%, 71.4%, 74.2% and 75.6% (k = 5) of games. That is as large as the gap between neighbouring strengths, so mapping old level `n` to strength `2n − 1` would make every stored level clearly harder than it was.
- **Old level `n` maps to the strength measured to play like it**, in 400 seeded Classic games per pair, both sides `steady` (a 95% interval is about ±5 points):

| Old level | Strength | Strength's wins against the old level |
|---|---|---|
| 1 | 1 | 59.6%. Strength 1 is the weakest there is |
| 2 | 2 | 40.7%. Strength 3 won 65.0% |
| 3 | 4 | 52.7%. Strength 3 won 40.7% |
| 4 | 5 | 57.0%. Strength 4 won 40.5%, strength 6 60.5% |
| 5 | 6 | 53.3%. Strength 5 won 51.9%, as close; 6 keeps the table rising |

Anything that stored or offered the old 1–5 scale should use this table rather than `2n − 1`. Today that is the vs-computer sheet's chips and `Settings.LastLevel` (default 2, which stays 2), owned by the Interface workstream. Left as they are, the chips' numbers 1–5 now mean strengths 1–5: as strong as the old level 5 at 5, a little stronger at 1, and weaker at 2, 3 and 4 (each about 41%).

- **Strength 10:** 100 candidates, aim noise 0.002, power noise 0.008, and it never settles. It also looks ahead: for its 4 best clean shots that keep the turn, it simulates the 8 best follow-ups and adds half of the best follow-up's value. A mid-game plan takes about 200 ms (median) in the debug test build on an M-series Mac.
- **Every simulated shot's value includes twice its geometric score,** in every style. The geometric score measures how straight, short and unobstructed the shot is. A sure pot therefore beats a risky pot of the same value. This is base scoring, not a style.
- **The foul filter runs first.** Style and settling only choose among shots the planner simulated as clean. If no aimed shot is clean, it next simulates the same shots at the power they need, without a style's extra power, and then straight shots at power 650, 120 and 40 from every free stretch of baseline, found by a scan 0.25 mm fine. Only then does it accept a foul. A tap that reaches nothing is not a foul, so wherever the striker may stand, one of these is usually clean. If the scan finds nowhere to stand, the planner returns a straight shot from the centre. `LocalSession` checks every computer plan with `Validate`, and plays a straight shot from `AimInput.DefaultPlace` instead of one the rules would refuse, so the computer never waits on a rejected shot.
- **Cushion banks are generated for every style.** The striker goes off the left, right or far cushion into the coin. Banks carry a 0.5 geometric penalty, so `steady` rarely picks one unless the straight lines are blocked.
- **Style biases**, added to a simulated shot's value (power is on the 0–1000 scale):

| Style | Bias |
|---|---|
| `aggressive` | Every candidate is hit at 1.15 × planned power + 40. Adds +6 × power / 1000, and +8 for each coin beyond the first in one clean shot. Before choosing, it replays its favourite clean shot turned by its strength's aim noise either way, and with its power noise added, and takes 20 (a third of a foul) off for each of those near misses that fouls. It repeats this for the new favourite, at most 3 times |
| `defensive` | −3 for each easy pot left to the next opponent when the turn passes, −1 for each while the turn continues. An easy pot is a distinct coin–pocket pair the opponent could play straight from some baseline spot with a geometric score of at least 1.0. Counting pairs rather than candidates keeps the count independent of how finely the baseline is sampled |
| `trickster` | Leans the shortlist towards banks (+0.8, which more than cancels the 0.5 bank penalty) and thin cuts (+0.5 × (1 − cut)). Adds +2 when the striker meets a cushion before any piece, and +3 × (1 − cut) for a clean pot |
| `steady`, empty or unknown | No bias |

- **Measured, seeded Classic games:**
  - Strength 4 beat 1 in 37 of 40 games, 7 beat 4 in 36 of 40, and 10 beat 7 in 32 of 40 (the unit test, which needs 26 of 40 for each).
  - Each strength beat the one below it, both `steady`, in 61.5–75.0% of 200 games: 2 over 1 71.5%, 3 over 2 75.0%, 4 over 3 72.5%, 5 over 4 66.5%, 6 over 5 66.0%, 7 over 6 67.0%, 8 over 7 61.5%, 9 over 8 62.5%, 10 over 9 69.0%. Every step is clear at 200 games but not at the 40 a unit test can afford, hence the three-step chain above.
  - Strength 10 beat 9 in 65 of 120 games in Freestyle (measured before the rescue shots and the near-miss check).
  - At equal strength 7 against `steady`, over 200 games each, the styles won: aggressive 58.0%, defensive 54.5%, trickster 42.0%. A style is a flavour, not a handicap, though the trickster's banks cost it a little.
- **Fouls in the shot actually played.** The foul filter judges the exact shot it intends; the shot played carries the strength's aim and power error, so it can still foul by mistake. Percent of shots that fouled, over 500 late-game positions (1–4 coins, near pockets) × 3 seeds, and in brackets over 431 positions from computer games:

| Strength | 1 | 3 | 5 | 7 | 9 | 10 |
|---|---|---|---|---|---|---|
| `steady`, `defensive` | 3.1 (1.9) | 1.7 (1.2) | 0.7 (0.2) | 0.4 (0.2) | 0.7 (0.7) | 0.5 (0.5) |
| `trickster` | 3.3 (1.4) | 1.7 (0.7) | 0.9 (0.2) | 0.4 (0.5) | 0.9 (0.7) | 0.7 (0.5) |
| `aggressive` | 6.9 (4.6) | 6.0 (4.2) | 4.7 (2.6) | 4.9 (3.7) | 3.6 (3.0) | 2.3 (1.2) |
| `aggressive` without the near-miss check | 6.9 (4.6) | 6.6 (5.1) | 6.8 (5.6) | 7.6 (5.3) | 7.1 (4.6) | 5.5 (2.8) |
| old planner, old level for strength `2k − 1` | 1.5 (1.6) | 0.6 (0.9) | 0.3 (0.0) | 0.4 (0.5) | 0.3 (0.9) | — |

The aggressive player still fouls far more often than `steady`, on 2.3–6.9% of shots against 0.4–3.1% in late-game positions: a striker hit harder than the pot needs follows the coin in on a near miss, and the near-miss check covers only its favourite shots at one standard deviation of error. Checking two deviations as well, or more favourites, cut the late-game rate at strengths 9–10 by about a third but did not help the weaker strengths, which also settle for shots it never checked, so it was left out. That is the style's price, and one reason it is not the default. In late-game positions the weak `steady` strengths foul two to three times as often as the old levels with the same settings, mostly on shots that meet a cushion first (36 of 46 fouls at strength 1, 19 of 25 at 3, 11 of 11 at 5), where the aim error grows over the longer path. In positions from computer games the gap is small.

## The cast (original, editable in `characters.json`)

| Id | Name | Role | Style |
|---|---|---|---|
| `mentor` | Sebastian "Seba" Master | Restores old boards in a harbour shed; lost a state final thirty years ago | — |
| `rival` | Sathya | Your childhood rival, now at a paid academy, met at every tier | steady |
| `tea_stall_sekar` | Tea-stall Sekar | First opponent, then the commentator of your matches | steady |
| `ice_kuppan` | "Ice" Kuppan | Street boss; plays on a fish crate at the ice wharf and never loses before sunrise | trickster |
| `jameel_bhai` | Jameel Bhai | Veteran with a hundred tricks | trickster |
| `kumaran` | Kumaran | 15-year-old prodigy, fearless | aggressive |
| `stanley` | Stanley "Steady" Joseph | District champion, flawless cuts | steady |
| `revathi` | Revathi Krishnan | District finalist, ice-cold defence | defensive |
| `meena` | Meena Ilango | State champion from Madurai | defensive |
| `karthik` | Karthik Balan | State rival, power breaker | aggressive |
| `vikram` | Vikram Desai | National champion from Mumbai | aggressive |
| `anjali` | Anjali Rao | National dark horse | trickster |

- **Names are original and checked.** `docs/design/name-denylist.txt` lists names the story must never use: the film's title and cast, real carrom players, and federation marks. A core test fails if any name or line in the story data contains one. An earlier cast reused three of the film's names and was renamed; see `docs/research/career.md`.
- **The story stays away from the film's plot devices:** no prison tournament, gang war, smuggling or real mills. The store listing never mentions the film.
- **Circuit players fill the other bracket slots:** 8 per tier, named for their home towns, strength 3, 5 and 7 by tier. Named characters take the final in some tournaments, so the rival and the next tier's names turn up before their championship.
- **Portraits are CC0 generated avatars** (DiceBear "lorelei" or "notionists" styles, CC0 1.0), rendered at build time from each character's seed. They are replaced by commissioned art later if wanted.

## Story beats (ids in `story.json`)

| When | Beat ids |
|---|---|
| First launch of the career | `intro` |
| A tier starts | `{tier}.start` |
| Before and after each boss match | `{tier}.boss.before`, `{tier}.boss.after` |
| The 5th title in a tier unlocks its championship | `{tier}.qualified` |
| The championship | `{tier}.final.before`, `{tier}.final.win`, `{tier}.final.loss` |
| Rival encounters | `rival.{tier}` |
| After the national title | `epilogue` |

- **Each beat is a list of `{speaker, text}` cards,** shown as dialogue cards with a portrait and a tap to continue.

## Rewards

These come from server-owned tables, granted once each:

| Event | Coins | XP | Other |
|---|---|---|---|
| Street win | 60 | 40 | — |
| Tournament title, District | 200 | 150 | Trophy |
| Tournament title, State | 350 | 250 | Trophy |
| Tournament title, National | 600 | 400 | Trophy |
| District championship | 1000 | — | Board "Chennai Classic", badge, striker skin |
| State championship | 2000 | — | Board "Tamil Nadu Teak", badge, striker skin |
| National championship | 4000 | — | Board "National Ebony", badge, striker skin, title "National Champion" |

- **Trophies** fill a cabinet on the profile.

## Online 1v1: points, levels, badges

- **Ranked quick match** uses rating points (Glicko-2, reused from the shared server's chess rating). It starts at 1000.
- **Divisions:**

| Division | Points |
|---|---|
| Bronze | < 1000 |
| Silver | 1000 |
| Gold | 1300 |
| Platinum | 1600 |
| Diamond | 1900 |
| Champion | 2200+ |

- **Seasons** soft-reset later.
- **Levels and XP** are shared across career, online and training (see `progression.json`).
- **Badges** are permanent achievements shown on the profile and the match panel:
  - career milestones
  - online milestones (debut, a 5-win streak, each division reached)
  - skill feats (queen hunter, cushion master, sharpshooter for two in one strike, clean sweep)
  - training perfection
  - level milestones
  - The list is in `progression.json` → `badges`.

## Unlock and grant rules (both cores)

`core-rs/src/career.rs` (the server's authority) and `Carrom.Core/CareerTable.cs` (offline unlocks on the phone) implement these. The progression corpus checks that they agree. Everything follows from one input: the set of event ids the player has won.

- **Tiers:**
  - The first tier is always open.
  - Each later tier opens when the tier before it is completed: its `promote` match (`street-6`) or its championship has been won. This is checked against the tier just before only, not the whole chain.
- **Events:**
  - Street match k opens when match k−1 is won; match 1 is always open.
  - Every tournament of an open tier is open.
  - Won events stay open, so they can be replayed.
- **Championships and titles:**
  - A championship opens when its tier is open and that tier holds at least `qualify.titles` titles. Any of its tournaments count toward that number.
  - A title is a won tournament. Championships and Street wins are not titles.
- **Grants:** `grant_for(event_id, progress)` returns nothing for an unknown, locked or already-won event. Otherwise it returns the tier's reward:
  - `win_reward` for a Street match
  - `title_reward` for a tournament
  - `champion_reward` for a championship, with its items, its badge (as a badge id) and any player `title`
- **The current tier** is the highest open tier.
- **Data checks.** Loading fails, naming the problem, when:
  - an opponent or a story speaker is not in `characters.json` (`you` and `narrator` are allowed as speakers)
  - a beat named in `career.json`, or the `intro` or `epilogue` beat, is missing from `story.json`
  - a reward names an item or badge that is not in `progression.json`
  - an event id is used twice
  - a strength falls outside 1–10
  - a tier mixes matches with tournament fields
- **What needs a regeneration:** the corpus keeps only rule outcomes, keyed by id.
  - Editing names, opponents, strengths or dialogue needs no regeneration.
  - Adding, removing or reordering events, or changing reward numbers, does: run `cd core-rs && cargo run --example gen_progression_corpus`.

## Verification and fairness

- **Career matches against the computer can't be replayed by the server** (the computer is client-side), so career rewards are trust-based but bounded. Each title is granted once per tournament id, and the server checks the unlock order: 5 district titles before the district championship, and so on.
- **Training drills and online matches are fully verified.**
- **Nothing in the career costs money,** and nothing random is sold.
