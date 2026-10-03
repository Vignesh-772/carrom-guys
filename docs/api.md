# Carrom Guys server API (v1)

The source of truth for the contract between the Unity client and the shared
vickyapp server. The WebSocket message shapes live in code
(`core-rs/src/wire.rs`), with golden samples in `conformance/wire/`.

- **Production:** `https://api.vickyapp.in/carrom/v1`
- **Local:** `http://localhost:8080/carrom/v1`

The same server serves ChessMate under `/chess/v1`. For builds already in the store, it also still serves ChessMate under the legacy `/v1`.

## Conventions
- **Auth:** `Authorization: Bearer <access_token>`.
  - Access tokens are HS256 JWTs with `aud: "carrom"` and a 15-minute lifetime.
  - A token whose audience is another app is rejected with `401 wrong_app`.
- **Errors:** always `{"error": "<code>", "message": "<human text>"}`.
- **Version gating:** every request may carry `platform` and `build`, either as query parameters or as `x-client-platform` / `x-client-build` headers.
  - Below `min_supported_build`, REST returns `426 update_required` and the socket closes with code 4001.
- **Money:** every mutation of coins or room cards is a ledger entry with a unique idempotency key. Replaying a request returns the first result and never applies it twice.

## Config
`GET /app-config?platform=android&build=12` returns the following. It is cacheable, and the server sends an `ETag`.
```json
{
  "config_version": 3,
  "min_supported_build": {"android": 1, "ios": 1},
  "latest_build": {"android": 12, "ios": 0},
  "update": {"mode": "none", "nag_interval_hours": 24, "max_nags": 3},
  "maintenance": null,
  "flags": {"online": true, "rooms": true, "shop": true, "iap": true, "rewarded_ads": true, "stake_tables": false},
  "turn_seconds": 20,
  "online_aim_guide": "short",
  "economy": {"daily_coins": 100, "daily_room_cards": 1, "win_coins": 50, "win_coins_daily_cap": 500,
              "ad_coins": 50, "ad_room_cards": 1, "ad_daily_cap": 10}
}
```
- Unknown flags count as **on**, which is ChessMate's rule. So a new flag that must start off has to be written as `false` explicitly.

## Accounts
- `POST /auth/exchange` takes `{provider: "device"|"google", token, age_bracket?: "under_13"|"under_18"|"adult", display_name?, device_fingerprint?}`.
  - `device_fingerprint` is a salted SHA-256 (64 hex characters) of the phone's device identifier, for device binding. The welcome reward is paid once per phone, and the admin page shows accounts that share a phone. An invalid one is ignored.
  - It returns `{access_token, refresh_token, user}`.
  - The first sign-in with no age bracket answers `400 age_bracket_required`.
- `POST /auth/refresh` takes `{refresh_token}` and returns the same shape. Refresh tokens rotate, and reusing an old one revokes the whole session chain.
- `POST /auth/link` (Bearer) takes `{provider: "google", token}` and returns `{user}`.
- `GET /me` returns `{user, wallet: {coins, room_cards}, inventory: ["striker.classic", ...], equipped: {striker, board, coins}}`.
  - `user` is `{id, public_id, name, age_bracket, guest}`.
- `DELETE /me` returns `204`. The account is deleted after a 24-hour grace period, and signing in again within that window cancels the deletion.
- `PATCH /me` takes `{display_name?, avatar?}` and returns `{user}`, with the avatar included.
  - Avatars are `avatar_01` to `avatar_24`.
  - Errors: `400 bad_name` (its message gives the reason), `403 name_locked` (an under-13 account keeps the name the game gave it), `400 bad_avatar`.

## Friends and the inbox
- `GET /friends` returns:
  - `friends: [{public_id, name, avatar, online, playing}]`
  - `requests_in: [{id, public_id, name, avatar, created_at}]`
  - `requests_out: [{id, public_id, name}]`
- `POST /friends/requests {public_id}` returns `201 {id}`.
  - **Crossing requests:** if they already asked you, this accepts their request instead and answers `200 {friends: true}`.
  - **Limits:** 200 friends and 30 requests a day.
  - Errors: `404 no_such_player`, `400 cannot_befriend_self`, `409 already_friends`, `409 already_requested`, `409 too_many_friends`, `429 too_many_requests`.
  - **Under 13:** these accounts can't use friends at all (`403 social_locked`), and they look like `no_such_player` to everyone else.
- `POST /friends/requests/{id}/accept` and `/decline` (`404 no_such_request`).
- `DELETE /friends/{public_id}` removes the friendship for both players.
- `POST /rooms/{id}/invite {public_id}` returns `204`, and only works for a friend (`403 not_friends`) while you are in that open room (`404 no_such_room`). It puts a `room_invite` in their inbox carrying `{room_id, code}`, and the app joins by the code.
- `GET /notifications?limit=50` returns `{unread, notifications: [{id, kind, title, body, data, read, created_at}]}`, newest first.
  - `kind` is one of `friend_request`, `friend_accepted` or `room_invite`.
  - `POST /notifications/read` marks everything read (`204`).
- `POST /push/register {token, platform?}` stores a Firebase Cloud Messaging token (`400 bad_token`). Push goes out only when the server has `CARROM_FCM_SERVICE_ACCOUNT`; the inbox works without it.

## Support
- `POST /support/reports {category, message, app_version?, device?, log?}` returns `201 {id}`.
  - `category` is `bug`, `account`, `player` or `other`.
  - `message` is up to 2000 characters.
  - `log` is the game's recent log; the server keeps the newest 16 KB.
  - Limit: 10 reports a day (`429 too_many_reports`).
  - Errors: `400 bad_category`, `400 bad_message`.

## Admin
`GET /carrom/admin` serves the dashboard page. Every `/admin/*` call needs the header `x-admin-token: $ADMIN_TOKEN`. When the server has no `ADMIN_TOKEN`, they all answer `404 not_enabled`. Each change is written to `admin_actions`.

- **Read endpoints:**
  - `overview`
  - `users?q=`
  - `users/{id}`: progress, wallet, ledger, reports and `shares_device_with`
  - `rooms`
  - `matches` (live)
  - `reports?status=`
  - `actions`
- **Change endpoints:**
  - `POST users/{id}/grant {coins, room_cards, reason, idempotency_key}`, which goes through the ledger, so a double-submit pays once
  - `POST rooms/{id}/close`
  - `POST reports/{id}/close`

## Economy
- `GET /catalog` returns `{items: [{id, kind: "striker"|"board"|"coin_set", name, price_coins}], room_card_price_coins, iap_products: [{product_id, grants: {coins, room_cards, items}}]}`.
- `GET /wallet` returns `{coins, room_cards, recent: [{delta_coins, delta_room_cards, reason, at}]}`.
- `POST /shop/buy` takes `{item_id?, room_cards?, idempotency_key}` and returns `{wallet, inventory}`.
  - It answers `402 insufficient_funds` or `409 already_owned`.
- `POST /shop/equip` takes `{slot: "striker"|"board"|"coins", item_id}` and returns `{equipped}`.
- `POST /daily/claim` returns `{wallet, granted: {coins, room_cards}, next_claim_at}`. It answers `409 already_claimed` if called again the same day.
- `POST /store/play/verify` takes `{product_id, purchase_token, order_id}` and returns `{wallet, inventory, granted}`.
  - The server checks the token with the Play Developer API, grants what was bought exactly once per `order_id`, then consumes the purchase.
  - Local and dev builds use the `fake` store (`STORE_MODE=fake`): tokens starting with `test-` verify without calling Google.
- `POST /ads/ticket` takes `{reward: "coins"|"room_card"}` and returns `{ticket, expires_at}`. It answers `429 ad_cap_reached` once the daily cap is hit.
  - The client passes `ticket` to AdMob as the server-side-verification (SSV) `custom_data`.
- `GET /ads/ssv` is AdMob's server-to-server callback.
  - The server verifies the ECDSA signature against Google's published keys, then credits the ticket's reward exactly once per `transaction_id`.
  - Local runs set `ADS_SSV_MODE=insecure-dev` to skip the signature check.
  - The client learns about the credit through a `wallet_update` message on the socket, or by polling `GET /wallet`.

## Progression, Journey, career and ranked

Rules and numbers come from the shared tables (`progression.json`, `career.json`, `journey.json`), read by `carrom-core` on the server; `docs/design/overhaul.md` §4b and `docs/design/career.md` say how. The server grants; the client never sends an amount.

### Shapes

- **`Reward`:** `{coins, room_cards, xp, items: ["board.chennai", ...]}`.
- **`Grant`:** `{source, title, reward: Reward, badge?: "district_champion"}`.
  - `source` is one of `level_up`, `daily`, `free_chest`, `stage`, `checkpoint`, `star_road`, `mission`, `match`, `career`, `division` or `badge`.
  - `title` is a short human line, e.g. `"Level 7!"`.
- **`Progress`:**
```json
{
  "level": {"level": 7, "xp_total": 2310, "xp_into_level": 120, "xp_for_next": 567, "rank": "Club Player"},
  "daily": {"claims": 9, "claimable": true, "next_at": "2026-10-03T00:00:00Z"},
  "free_chest": {"banked": 1, "max_banked": 2, "next_at": "2026-10-02T21:14:00Z"},
  "missions": {"day": 20363, "list": [{"id": "win_1", "progress": 1, "target": 1, "claimed": false}]},
  "journey": {"stars": {"1-1": 3, "1-2": 2}, "checkpoints": ["1-4"]},
  "career": {"won": ["street-1", "street-2"], "trophies": [{"event_id": "d1", "won_at": "..."}]},
  "ranked": {"rating": 1000, "rd": 350, "games": 0, "division": "silver", "provisional": true},
  "badges": [{"id": "online_debut", "earned_at": "..."}],
  "counters": {"games": 12, "wins": 7, "online_games": 3, "online_wins": 2, "online_streak": 1, "best_streak": 2,
               "pieces": 61, "queens": 3, "cushion_pots": 4, "multi_pots": 1, "clean_sweeps": 0, "computer_xp_today": 40}
}
```
  - `daily.claims` is the count of claims ever made; the next reward is `days[claims % 7]`.
  - Badge progress is computed from `counters` on the phone.
- **Every mutating answer** is `{grants: [Grant], progress: Progress, wallet: {coins, room_cards}}`, plus any fields named below.

### Endpoints

- `GET /progress` returns `Progress`.
- `POST /daily/claim` now follows the 7-day loop.
  - It keeps its old fields (`wallet`, `granted`, `next_claim_at`) for old builds and adds `grants` and `progress`.
  - It answers `409 already_claimed`.
- `POST /chest/free/open` opens one banked chest. It answers `409 nothing_banked`.
- `POST /missions/claim {id}` answers `404 no_such_mission` (not one of today's), `409 not_complete` or `409 already_claimed`.
- `POST /journey/verify {stage_id, shots: [{place, dir_x, dir_y, power}]}`:
  - The server replays the shots with `carrom-core` on a fresh stage and grants each star tier not yet held (`stage:{id}:star{n}`), plus any Star Road step.
  - It answers `{stars, ...}`.
  - Errors: `404 no_such_stage`, `422 not_won {reason}`, `422 bad_shot {index, reason}`.
  - Stage order is not enforced; any stage may be verified.
- `POST /journey/checkpoint {stage_id}` requires the stage to be cleared (1+ star) and grants once (`checkpoint:{id}`).
  - Errors: `404 not_a_checkpoint`, `409 not_cleared`, `409 already_claimed`.
- `POST /games/report {local_id, kind: "computer"|"pass_and_play", won, pieces, queens, cushion_pots, multi_pots, clean_sweep, shots, computer_level}`:
  - It applies `game_xp` (with the day's computer cap), the counters and mission progress.
  - It is idempotent on `local_id`: a replay returns the first answer.
  - Offline reports may arrive late, in any order.
  - Counts are clamped (pieces ≤ 19, queens ≤ 1, shots ≤ 500).
- `POST /career/result {local_id, event_id}` reports that a Street match, a whole tournament (all its rounds) or a championship was won. Lost runs are not reported.
  - The server checks the unlock rules against its own `won` set, then grants `grant_for` once, plus the trophy, items and badge.
  - It is idempotent on `local_id`; a repeat of an already-won event answers `200` with no grants.
  - It answers `409 locked {needs}` when the event is not open, where `needs` is e.g. `"5 district titles"`.
  - Career matches against the computer cannot be replayed (the computer runs on the phone), so this is trust-based but bounded by the unlock order and one grant per event.
- **Online matches** (quick match and rooms) settle on the server:
  - XP by `game_xp`, the counters, missions and the online badges.
  - **Quick match is ranked:** Glicko-2 from 1000 (reusing the chess rating code), with the division and its one-time `division_reward` and badge on promotion. Private rooms are unrated.
  - `game_over` gains `rating: {before, after, division}` for ranked games, and `grants: [Grant]`.
- **Quits and void games:** a player who leaves before their 3rd strike has quit. They earn and count nothing, their streak ends, and in quick match the loss is rated. A game ended by a forfeit in which every loser quit is void: its winners get no win coins (`rewards.coins` is 0), XP, counters, missions, badges or rating. Pass and play is recorded and earns and counts nothing.
- **Report limits:** `cushion_pots` ≤ `pieces`, `multi_pots` ≤ `pieces / 2`, and `clean_sweep` counts only in a win. An optional `fouled` says the player fouled; without it, a win does not count as clean.
- **Divisions:** each division's reward and badge are paid once, the first time a ranked game ends at or above it. A new player is shown as Silver; Silver's reward and badge come with their first ranked game that ends at 1000 or more.
- **Extra errors:** `404 no_such_event`, `400 bad_local_id`, `400 bad_kind`, `400/415/422 bad_request` for a body that can't be read. `422 not_won` reasons include `incomplete`, `forbidden` and `out_of_shots`. `needs` is `"{n} {tier} titles"` or the event to win first (e.g. `"street-6"`).
- **Ledger keys** carry the account: `levelup:{user}:{L}`, `stage:{user}:{id}:star{n}`, `mission:{user}:{day}:{id}`, `match:{user}:{match_id}` or `match:{user}:report:{local_id}`.
- **The `match` grant** repeats the win coins already in `rewards.coins`: show one or the other, never both added.
- **The shop** never sells cosmetics that progression awards.
- **Level-ups** are applied wherever XP is, with ledger key `levelup:{L}` and a `level_up` grant.
- **Badges** are granted wherever their event is seen, once each (`badge:{id}`). Grants are idempotent through the ledger, so a retried request never pays twice.

## Private rooms
Friendly rooms, per the owner's rules of 3 October 2026:

- **Opening a room is free.** `POST /rooms {seats: 2|4, mode}` returns `{room_id, code, expires_at}`.
- **Each match uses one of the host's room cards** when it starts, under the ledger key `room:{id}:game:{n}`. A retried start never pays twice. With no card, the socket answers `error{code:"no_room_cards"}`.
- `POST /rooms/join {code}` takes a seat. It answers `409 room_full`.
- `POST /rooms/{id}/host {public_id}`: the host hands the room to a member. It answers `204`, `403 not_host` (the caller is not the host, or the target is not in the room) or `404 no_such_player`.
- `DELETE /rooms/{id}` leaves the room. The room stays open while anyone is in it: a host who leaves hands it to the next member in seat order, and the last one out closes it. Leaving during a match gives `409 already_playing`.
- **The room scoreboard:** `room_update` carries `scoreboard: [{public_id, name, wins, games}]` across the room's matches, absent before the first match.
- **Tournament rooms** are "Coming soon" in the app.

## Realtime
`GET /ws?token=<access>&platform=android&build=12` opens the WebSocket. Messages follow `core-rs/src/wire.rs`.
- **Keepalive:** the client sends `ping` every 15 s. The server closes a socket that has been silent for 45 s.
- **Duplicate connections:** a second socket for the same account closes the first with code `4005 replaced`.
- **Reconnecting:** a reconnect within the grace period gets `state_resume` before anything else.

## Differences in the implementation

Verified against the server on `feat/multi-app-platform` by the client's live check.

**Sessions**
- Session answers also carry `expires_in`.
- An expired access token gives `401 invalid_token`.
- Reusing a refresh token gives `401 refresh_token_reused`.

**Rooms**
- Creating a room with no room card gives `402 no_room_cards`.
- A room needs 2 or 4 seats, and every seat must be filled before the host can start.
- Deleting a room during a match gives `409 already_playing`. When a host deletes a room, its members get `error{code:"room_closed"}`.
- Codes are 5 characters and not case-sensitive.

**Other REST behaviour**
- A flag that is switched off gives `403 feature_disabled`.
- `store/play/verify` can also answer:
  - `no_such_product`
  - `purchase_invalid`
  - `purchase_not_paid`
  - `purchase_mismatch`
  - `store_unavailable`
  - `409 order_owned_by_other`
- `ads/ssv` answers `200 {credited, reason}`, or `403 bad_signature`.
- The daily reward resets at midnight UTC.

**The socket**
- A bad token is upgraded and then closed with 4002. An outdated build is upgraded and then closed with 4001: the REST gate does not apply to `/ws`.
- A silent socket is closed with 1001, and a flooding one with 1008.
- Socket errors can also be `not_host`, `room_not_full`, `bad_players`, `not_playing` or `internal`.
- A rejected shot gives `turn_over`, `not_yet`, `forfeited` or `not_your_turn`, or one of the rule codes.
- A player who is disconnected when their match ends receives the `game_over` when they reconnect, if they come back within the disconnect grace period. Without that, the client gives up after 8 s and ends the match as `lost_connection`.
