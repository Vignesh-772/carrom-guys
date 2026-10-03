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
