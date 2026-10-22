# 0007 — Tournaments are knockouts in a room among friends

**Decided:** a tournament is a private room of kind `tournament` (owner, 22
October 2026: "Room knockout with spectating and voice chat with every one").
The host gathers 3 to 8 people the way rooms already do (code, invite,
share), pays one room card, and starts it. The server draws a single-elimination
bracket of 1-against-1 matches at random, with byes up to 4 or 8. Each round
opens together, behind a ready gate per match, and a player who misses the
gate loses by walkover. The rounds produce a champion and final places. Its
matches settle like friendlies, and the champion gets a trophy count and
nothing else. Anyone in the room who is not playing can watch any live match,
and the whole room shares the room's one voice call throughout. It is behind
the `tournaments` flag. The contract is docs/api.md, "Tournament rooms".

**Why a room:** it reuses everything a group of friends already uses: codes,
invites, sharing, host handover, moderation, voice, and the whole match
pipeline with its clocks and graces. The players are people who know each
other, which is how carrom is played. Chess learned the same thing about its
arenas: a code beats a public list, and phones need a ready gate (chess
migration 0007). The other options were weaker:
- **Public scheduled brackets** need 8 strangers at one hour, which the
  player numbers do not support yet.
- **A season leaderboard** needs quick match open first.

**Why these rules:**
- **A ready gate, and rounds that open together.** `match_found` takes over
  the phone's screen at once, so a player reading their semi-final result
  would otherwise be pulled straight into the final. Rounds that open
  together make "round 2 is starting" a moment the whole room shares, and
  give the early finishers something to watch. A gate is short (60 s by
  default), so nobody waits long.
- **Byes to the top seeds at the standard places.** No bye ever meets
  another bye, and the seeding is random, so a bye is luck and not a reward.
- **Both players missing a gate sends nobody through.** "Not there loses" is
  the owner's rule. The alternative, advancing the higher seed, could crown
  someone who never turned up.
- **One card per tournament, from the host,** under a key minted from the
  tournament's id. Entrants pay nothing, and nothing anyone pays reaches
  anyone else, so a tournament is never a stake table (ADR 0004).
- **A trophy only, no progression.** A room is a closed group, so anything a
  tournament paid could be farmed by friends playing each other.
- **The server decides alone.** `core-rs/src/bracket.rs` is pure and tested
  by name, and the server keeps a bracket as JSON. The app only draws the
  `tournament_update` it is sent, so there is no C# twin and no corpus:
  nothing on the phone has to agree with it bit for bit.
- **Older apps declare nothing, so they are refused by what they lack.** A
  new app names `features=tournaments` / `x-client-features: tournaments`.
  Joining a tournament room without it is refused with words that say
  "update", and tournament messages go only to sockets that named it. The
  rules version could not carry this: it says how a shot plays, not which
  screens an app has.
- **A restart ends a running tournament instead of resuming it.** The hub
  keeps no game state outside memory, so a match in progress cannot survive
  a restart either way. Resuming would replay those matches from the start,
  unfair to whoever was ahead, and would mean rebuilding gates, timers and
  lobbies in a hub that today cannot rebuild a friendly lobby. A tournament
  takes 25 to 40 minutes, so ending it honestly is the smaller harm:
  - its results so far are kept;
  - the host gets the card back;
  - the room stays, so the host can start again.

  Deploys can wait until no tournament is running.

**Consequences:**
- The hub runs several matches per room for tournament rooms. Friendly rooms
  keep one at a time and all their current behaviour.
- The server needs a migration:
  - room kinds, and 3 to 8 seats for tournaments;
  - a tournaments table;
  - a `room_refund` ledger reason;
  - the trophy count.
- The live config must hold `"tournaments": false` before the server ships,
  because the server reads an unknown flag as on. The app reads an absent
  `tournaments` flag as off, so the entry stays hidden against a server that
  does not know it.
- A tournament match goes to its players exactly as a room match does. An
  older app on a second phone can still finish one as a friendly.

**Reverse if:**
- Players ask for open tournaments with strangers and the numbers can fill
  them: run this same bracket in pods filled by matchmaking.
- Restarts mid-tournament become common enough to matter: persist the gates
  and resume each round from its gate.
- Legal advice under India's Online Gaming Act 2025 allows prizes: only then
  could a tournament pay coins, and that payout would be server-minted, never
  pooled from entrants.
