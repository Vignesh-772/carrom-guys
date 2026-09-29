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
- `POST /auth/exchange` takes `{provider: "device"|"google", token, age_bracket?: "under_13"|"under_18"|"adult", display_name?}`.
  - It returns `{access_token, refresh_token, user}`.
  - The first sign-in with no age bracket answers `400 age_bracket_required`.
- `POST /auth/refresh` takes `{refresh_token}` and returns the same shape. Refresh tokens rotate, and reusing an old one revokes the whole session chain.
- `POST /auth/link` (Bearer) takes `{provider: "google", token}` and returns `{user}`.
- `GET /me` returns `{user, wallet: {coins, room_cards}, inventory: ["striker.classic", ...], equipped: {striker, board, coins}}`.
  - `user` is `{id, public_id, name, age_bracket, guest}`.
- `DELETE /me` returns `204`. The account is deleted after a 24-hour grace period, and signing in again within that window cancels the deletion.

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

## Private rooms
- `POST /rooms` takes `{seats: 2|4, mode: "freestyle"|"classic"|"disc_pool"}` and returns `{room_id, code, expires_at}`.
  - The host needs at least 1 room card. The card is charged when the first game **starts**, not when the room is created.
- `POST /rooms/join` takes `{code}` and returns `{room_id, code}`.
  - It answers `404 no_such_room`, `409 room_full` or `409 already_playing`.
  - Once joined, lobby updates (`room_update`) and the match (`match_found`) arrive on the socket.
- `DELETE /rooms/{room_id}` returns `204`. The host can delete the room, and so can a member leaving it.

## Realtime
`GET /ws?token=<access>&platform=android&build=12` opens the WebSocket. Messages follow `core-rs/src/wire.rs`.
- **Keepalive:** the client sends `ping` every 15 s. The server closes a socket that has been silent for 45 s.
- **Duplicate connections:** a second socket for the same account closes the first with code `4005 replaced`.
- **Reconnecting:** a reconnect within the grace period gets `state_resume` before anything else.
