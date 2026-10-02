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

- **Strengths 1, 3, 5, 7 and 9 are the old levels 1–5, unchanged.** Each even strength takes the midpoint of its two neighbours on every lever, with candidates rounded. A strength outside 1–10 is clamped. Anything that stored or offered the old 1–5 scale maps old level `n` to strength `2n − 1`. Today that is the vs-computer sheet's chips and `Settings.LastLevel`, owned by the Interface workstream.
- **Strength 10:** 100 candidates, aim noise 0.002, power noise 0.008, and it never settles. It also looks ahead: for its 4 best clean shots that keep the turn, it simulates the 8 best follow-ups and adds half of the best follow-up's value. A mid-game plan takes about 200 ms (median) in the debug test build on an M-series Mac.
- **Every simulated shot's value includes twice its geometric score,** in every style. The geometric score measures how straight, short and unobstructed the shot is. A sure pot therefore beats a risky pot of the same value. This is base scoring, not a style.
- **The foul filter runs first.** Style and settling only choose among shots the planner simulated as clean. If no aimed shot is clean, it also simulates plain straight shots from free baseline spots before it accepts a foul.
- **Cushion banks are generated for every style.** The striker goes off the left, right or far cushion into the coin. Banks carry a 0.5 geometric penalty, so `steady` rarely picks one unless the straight lines are blocked.
- **Style biases**, added to a simulated shot's value (power is on the 0–1000 scale):

| Style | Bias |
|---|---|
| `aggressive` | Every candidate is hit at 1.15 × planned power + 40. Adds +6 × power / 1000, and +8 for each coin beyond the first in one clean shot |
| `defensive` | −3 for each easy pot left to the next opponent when the turn passes, −1 for each while the turn continues. An easy pot is a distinct coin–pocket pair the opponent could play straight from some baseline spot with a geometric score of at least 1.0. Counting pairs rather than candidates keeps the count independent of how finely the baseline is sampled |
| `trickster` | Leans the shortlist towards banks (+0.8, which more than cancels the 0.5 bank penalty) and thin cuts (+0.5 × (1 − cut)). Adds +2 when the striker meets a cushion before any piece, and +3 × (1 − cut) for a clean pot |
| `steady`, empty or unknown | No bias |

- **Measured, seeded Classic games:**
  - Strength 9 beat strength 2 in 40 of 40 games (the unit test).
  - Each strength beat the one below it in 61–75% of 80 games.
  - Strength 10 beat 9 in 80 of 120 games in Classic and 65 of 120 in Freestyle.
  - At equal strength 7 against `steady`, the styles won: aggressive 55/120, defensive 65/120, trickster 53/120. A style is a flavour, not a handicap.

## The cast (original, editable in `characters.json`)

| Id | Name | Role | Style |
|---|---|---|---|
| `mentor` | Velu Anna | Retired state player, runs a board behind the fish market | — |
| `rival` | Sathya | Your childhood rival, now at a rich academy, met at every tier | steady |
| `harbour_raja` | Harbour Raja | Street boss, a tea-shop hustler who never loses at home | trickster |
| `babu_bhai` | Babu Bhai | Veteran with a hundred tricks | trickster |
| `kumaran` | Kumaran | 15-year-old prodigy, fearless | aggressive |
| `stanley` | Stanley "Steady" Joseph | District champion, flawless cuts | steady |
| `revathi` | Revathi Krishnan | District finalist, ice-cold defence | defensive |
| `meena` | Meena Ilango | State champion from Madurai | defensive |
| `karthik` | Karthik Balan | State rival, power breaker | aggressive |
| `vikram` | Vikram Desai | National champion from Mumbai | aggressive |
| `anjali` | Anjali Rao | National dark horse | trickster |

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

## Verification and fairness

- **Career matches against the computer can't be replayed by the server** (the computer is client-side), so career rewards are trust-based but bounded. Each title is granted once per tournament id, and the server checks the unlock order: 5 district titles before the district championship, and so on.
- **Training drills and online matches are fully verified.**
- **Nothing in the career costs money,** and nothing random is sold.
