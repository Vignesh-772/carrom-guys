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
- **Errors:** always `{"error": "<code>", "message": "<human text>"}`, sometimes with more fields named where the code is.
- **Version gating:** every request may carry `platform` and `build`, either as query parameters or as `x-client-platform` / `x-client-build` headers.
  - Below `min_supported_build`, REST returns `426 update_required` and the socket closes with code 4001.
  - The Android app's `build` is the installed APK's version code (what Play shows), read from the package manager at launch; the editor says 1.
  - The iOS app's `build` is its CFBundleVersion (the build number App Store Connect shows), a whole number set by `tool/unity.sh ios BUILD`.
- **Rules version:** every request may also carry `rules` (query) or `x-client-rules` (header), the version of the rules the app plays. Absent means 1. See [Rules versions](#rules-versions): it is what keeps apps already installed playing online.
- **Money:** every mutation of coins or room cards is a ledger entry with a unique idempotency key. Replaying a request returns the first result and never applies it twice.

## Config
`GET /app-config?platform=android&build=12` returns the following. It is cacheable, and the server sends an `ETag`: the stored document's, with the rules versions it plays after it (`"<sha>-rules-1.2"`), so a phone holding the document from a server that played other versions fetches it again.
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
              "ad_coins": 50, "ad_room_cards": 1, "ad_daily_cap": 10},
  "room_cards": {"refill_when_below": 1, "refill_to": 10, "refill_step": 10, "refill_minutes": 30,
                 "price_coins": 100, "max_per_purchase": 50, "welcome": 10},
  "matchmaking": {"bot_offer_after_seconds": 30},
  "match": {"disconnect_grace_seconds": 60, "timeouts_to_forfeit": 3},
  "ads": {"rewarded_ad_units": []},
  "rules": [1, 2]
}
```
- Unknown flags count as **on**, which is ChessMate's rule. So a new flag that must start off has to be written as `false` explicitly.
- **Where the numbers come from:** the server's own database, edited on the admin dashboard (`GET`/`PUT /admin/config`, below). Firebase Remote Config is not involved: it holds only the app's own settings (`ClientConfig`, `remoteconfig/` in this repository), never a number the server enforces.
- **The app reads it leniently** (`Game/Net/AppConfig.cs`): a section or field that is missing or of the wrong type reads as the default shown above, so an older server, a first launch with no connection, or a renamed field all leave the app with a full set of numbers. The last document served is kept on the phone for the next offline launch. `tool/netcheck.sh` walks it strictly.
- **`room_cards`** is the free refill and the shop price:
  - The refill clock runs only while a player holds fewer than `refill_when_below` cards (1 means only when they have none).
  - `refill_minutes` after the clock starts, the wallet gets `refill_step` cards, never past `refill_to`. 0 minutes means at once.
  - With the defaults: a player spends their last card, and 30 minutes later is topped up to 10 in one step. A player holding 1 or more gets nothing; bought, rewarded or welcome cards are never taken away; a wallet at or above `refill_to` never gets free cards.
  - `refill_when_below = 4, refill_to = 4, refill_step = 1` is the old rule (a card every 30 minutes below 4).
  - `price_coins` is the shop price of one card (the catalog's `room_card_price_coins` reads it too), `max_per_purchase` the most one `/shop/buy` takes, and `welcome` the cards a new account starts with.
  - Help, the store's "coming soon" note and the out-of-cards messages are written from these numbers, never from copies in the app.
- **`matchmaking`** and **`match`** are the server's own timings; the app does not read them yet.
- **`ads.rewarded_ad_units`** lists the rewarded ad units (`ca-app-pub-…/N` or just `N`) whose SSV callbacks the server credits; empty credits any unit (and the server logs a warning on each callback). A callback from another unit answers `200 {credited: false, reason: "unknown_ad_unit"}` and leaves the ticket for one of ours. The list is public: `GET /app-config` serves the whole document, and the ids ship in the app anyway. A release build offers ads only from a unit this list lets through (`AdRules.Credits`, the server's own rule). Which unit the app loads is Remote Config's `admob_rewarded_unit_android` (`docs/ads-setup.md`).
- **`rules`** (`[1, 2]`) lists the rules versions this server plays, ascending; see [Rules versions](#rules-versions). The server adds it when serving the document. It is not stored: `PUT /admin/config` ignores it.

## Rules versions
A **rules version** names how a shot plays: the physics and its constants, the three rule sets, the opening layout and the Journey stages. It is `RULES_VERSION` in `core-rs/src/params.rs` and `Params.RulesVersion` on the phone, and the conformance corpus pins it. Two cores agree on a shot only if they carry the same number. It is neither the API's `/v1` nor the build number.

- **1** is every build released before versions existed, as it has played since the 6 October piece change (b5e36fd): `core-rs-v1` is that core. Those apps send no version, and **absent means 1** everywhere in this document.
  - **Builds from before the piece change are not rules 1.** Android builds 1–5 ([ADR 0006](adr/0006-rules-versions-frozen-cores.md)) also send no version, but they play an older core that no server keeps, so they stay out of step online exactly as they are today. Rules versions do not reach them: only the build floor (`min_supported_build` 6, an update prompt) or a frozen core of their own, chosen by `build`, would, and choosing between those is the owner's call.
- **2** is the release that brings three-player Freestyle, contacts resolved at the moment of touch, and bigger pieces (40 mm coins, a 51.1 mm striker, pockets that capture at 27.78 mm and a 40.22 mm opening pitch, from 36, 46, 25 and 36.2 mm; the board is unchanged), so a shot on rules 2 plays differently from the same shot on 1.
- **The phone plays only its own version.** The **server plays every version still in players' hands, each on its own core**: `carrom-core` for the newest, and frozen copies for older ones (`carrom-core-v1`, `core-rs-v1/core-rs` in this repository). Every match, quick-match queue, room and Journey claim belongs to exactly one version and is decided by that version's core. Players on different versions never share a game.
- **Deploy order:** the server ships before any app on a new version. An app that meets a server without its version holds its Journey claims and does not animate that server's matches from its own core (below), rather than play apart from it.

### Where the version travels

| Where | How | What reads it |
|---|---|---|
| Socket | `GET /ws?token=…&platform=android&build=12&rules=2` | The connection's version, for everything it does: queues, rooms, matches. |
| REST | `x-client-rules: 2` header, or `rules=2` in the query, beside `platform` and `build` | `POST /rooms` (the room takes it) and `POST /rooms/join` (must match the room's). Other routes ignore it. Something that is not a whole number answers `400 bad_rules` on those two. |
| Journey claim | `"rules": 2` in the body of `POST /journey/verify` | The version the stage was **played** on, stamped when the win was queued, never the app's current one: a claim queued before an app update keeps its version. The header is not read on this route. |

### What the server does with it
- **The socket:** a `rules` that is not a whole number fails the handshake with HTTP 400, as a bad `build` does. A version the server does not play is upgraded and then closed with **`4006`** (`close_code::RULES_UNSUPPORTED`). The close reason is `{"required": R, "yours": Y}` (JSON, under 123 bytes), where `R` is the server's newest version when `Y` is above it, and otherwise the oldest version it plays above `Y`, so `Y < R` always means update. It is not 4001, because the build may be current and the server the one behind. A build below `min_supported_build` gets 4001 first, whatever its version.
- **Quick match:** queues are kept per mode, players and version. There is no three-player queue yet.
- **Rooms:** a room takes the version of the `POST /rooms` that created it. Joining with another version answers `409 rules_mismatch`, with `required` set to the room's version.
- **Matches** run on their version's core, and `match_found` and `state_resume` say which (`rules`).
- **Journey claims** replay on the claim's version, against that version's own stages, so a v1 win is checked on v1's layouts and physics. The answer carries `rules`: the version whose core replayed it.
  - **The star count is that replay's** (`Won {stars}`), from that version's own `stars` thresholds, which were measured on its physics; never re-scored against the live stage's.
  - **What the stars pay comes from the live tables:** the stage is looked up there by id for the `stage:{id}:star{n}` grants and any Star Road step. A stage id the live tables do not have answers `404 no_such_stage`, and so does one the claim's version does not have.
- **An app updated in the middle of things:**
  - **In a match:** a socket whose version differs from its live match's gets no `state_resume`. It gets `error{code:"rules_mismatch"}`, and the seat stays away from that match (the disconnect grace, then a forfeit), because the new app cannot play the old match's shots. Its shots, resignation and state requests for that match are ignored.
  - **In a room:** a member whose socket's version differs from the room's is taken out of the room, as `DELETE /rooms/{id}` would, and told `error{code:"rules_mismatch"}`. This happens when they connect (even while playing a match elsewhere), on any room change, and when a room game they played in ends. A host's `room_start` with such a member present is refused before the card is charged.
- **`GET /health` and `GET /app-config`** carry `"rules": [1, 2]`, so anyone can see what production plays.
- **Message shapes do not depend on the version.** In rules 1 and 2 a match's `state`, `outcome`, `shot` and `hash` have the same JSON shapes, so the server writes every message with `carrom-core`'s wire types and carries a rules-1 core's values across through their JSON. Only what the numbers mean differs.

### The `rules_mismatch` error
```json
{"error": "rules_mismatch", "message": "This room is on a newer version of Carrom Guys. Update the app to join it.", "required": 2, "yours": 1}
```
- **Status** `409`, on `POST /rooms/join` (another version's room), `POST /rooms` and `POST /journey/verify` (a version this server does not play).
- **`required`** is the version the request needed: the room's, or for a version the server does not play, the same `R` as the 4006 close reason (its newest when `yours` is above it, otherwise the oldest it plays above `yours`). **`yours`** is the version the server read, 1 when absent.
- **What the app does:**
  - `yours < required`: this app is behind. Ask the player to update.
  - `yours > required`, room: the host's app is behind ("Ask the host to update Carrom Guys").
  - `yours > required`, otherwise: the server is behind. Say online play is being updated, try again later, and keep any Journey claim queued.
  - A Journey claim with `yours < required` was played on a version the server no longer plays, so it can never be verified. Drop it and tell the player.
- **`message`** must read right on its own: builds from before versions show it as it comes, without the numbers. The server's are:
  - joining a newer room: "This room is on a newer version of Carrom Guys. Update the app to join it."
  - joining an older room: "This room is on an older version of Carrom Guys. Ask the host to update the app."
  - a version the server no longer plays: "This version of Carrom Guys is no longer played online. Update the app to play."
  - a version newer than the server: "Online play is being updated. Try again in a little while."
- **On the socket** the same code arrives as `error{code:"rules_mismatch", message}`, without fields, so the numbers are in the message, which is written to be shown as it comes:
  - taken out of a room: "This room is on another version of Carrom Guys (rules R; your app plays Y), so you have left it. Everyone in a room needs the same version."
  - a start refused: "{name} is on another version of Carrom Guys (rules Y; this room plays R). Everyone in a room needs the same version."
  - a match in progress: "Your game in progress is on another version of Carrom Guys, so this app cannot play it. It ends for you when the time to come back runs out."
- **What the player sees** (rules-2 app): a room refusal names both versions ("This room is on version 1 of the game rules; you have 2. Ask the host to update the app." or "...Update the app to join."). Wherever this app is the one behind (4001, any `426`, 4006 or `409 rules_mismatch` with `yours < required`) it shows an update screen with a store button: the Play listing on Android, the App Store page from Remote Config's `app_store_url` on iOS (no button while that is empty). A server behind the app says "Online play is being updated. Try again in a little while." and sends no one to the store.

### What the app does with the version
- **Sends** `Params.RulesVersion` as `rules` on the socket, `x-client-rules` on REST, and in the body of every Journey claim, stamped when the claim was queued.
- **Checks** the `rules` of `match_found` and `state_resume` against its own. A different number (absent counts as 1) means the server was deployed out of order: show each shot's resulting state as the server sends it rather than animating it from this phone's core, and report it.
- **Reads** `rules` from `/app-config` (absent counts as `[1]`). While its own version is not listed, it holds its Journey claims: a server from before versions would replay them on rules 1 and refuse them as `not_won`, and the stars would be lost. Online play needs no such check: a server that knows versions closes the socket with 4006, and one that does not sends `match_found` without `rules`.
  - The app holds each claim by the version stamped on it, and sends the reports queued after a held claim. Before any `/app-config` has been fetched or cached it holds nothing (with no server there is nothing to send to), and a new document that lists a held claim's version sends it.

## Accounts
- `POST /auth/exchange` takes `{provider: "device"|"google"|"play_games", token, age_bracket?: "under_13"|"under_18"|"adult", display_name?, device_fingerprint?}`.
  - `device_fingerprint` is a salted SHA-256 (64 hex characters) of the phone's device identifier, for device binding. The welcome reward is paid once per phone, and the admin page shows accounts that share a phone. An invalid one is ignored.
  - It returns `{access_token, refresh_token, user}`.
  - The first sign-in with no age bracket answers `400 age_bracket_required`.
- `POST /auth/refresh` takes `{refresh_token}` and returns the same shape. Refresh tokens rotate, and reusing an old one revokes the whole session chain.
- `POST /auth/link` (Bearer) takes `{provider: "google"|"play_games", token}` and returns `{user}`. It attaches the identity to the signed-in (usually guest) account.

### Google Play Games
- **The token** for `play_games` is a one-time **server auth code** from Play Games Services v2: `GamesSignInClient.requestServerSideAccess(WEB_CLIENT_ID, false)`, where `WEB_CLIENT_ID` is the web OAuth client of the `carrom-guys` project (`382383627088-53mjtm70mq4g7pnhtc4b5uj98t0b9ai2.apps.googleusercontent.com`).
  - A code is single-use: every request that carries one needs a fresh code, including a retry.
- **The server** trades the code at `https://oauth2.googleapis.com/token` (`grant_type=authorization_code`, empty `redirect_uri`) with `CARROM_PLAY_GAMES_CLIENT_ID` / `CARROM_PLAY_GAMES_CLIENT_SECRET`, then reads `GET https://games.googleapis.com/games/v1/players/me`. The identity is provider `play_games`, subject `playerId`.
- **`/auth/exchange`** behaves as for `device` and `google`: it creates the account on first sight, which needs `age_bracket`. A new account with no `display_name` is named after the Play Games display name.
- **Errors** (as the server sends them). The server reads Google's own `error` field, not its HTTP status: only `invalid_grant` is the player's code; a refused client (`invalid_client`, `unauthorized_client`, `invalid_request`, `redirect_uri_mismatch`, any 401 or 403, a `players/me` refusal) is the server's own setup, and a timeout, 5xx, 429 or unreadable answer is Google failing. `message` is a fixed sentence, never Google's reply; the app maps the code to its own words anyway.

  | Endpoint | Status and code | Meaning | What the app does |
  |---|---|---|---|
  | exchange | `401 bad_identity` | Google refused the code (`invalid_grant`): ask Play Games for a fresh one | Retries once with a fresh code; then "Play Games couldn't confirm your account" (a sign-in with no account of its own falls back to a guest) |
  | link | `401 bad_identity_token` | the same, on link | the same |
  | link | `409 identity_taken` | that Play Games player already has another Carrom account | Nothing is moved; offers to switch, which is `/auth/exchange` with a fresh code. Never retried |
  | exchange | `400 unknown_provider` | the server has no Play Games client id or secret, or is too old to know `play_games` | "Not switched on yet"; stays a guest and stops offering Play Games for the process |
  | link | `501 provider_not_configured` | the same, on link | the same |
  | both | `503 provider_unavailable` | the server could not finish with Google: Google refused this server's client, or is down | "Play Games isn't answering right now"; never blames the player, not retried at once. A phone with no account of its own makes no guest (below) |
  | exchange | `400 age_bracket_required` | a new Play Games player | The age gate, then the same exchange with a fresh code |
- **What the app does** (`Game/Net/PlayGamesAccount.cs`, `Game/Net/Session.cs`):
  - At launch, when Play Games has signed the player in by itself: a phone with no session and no guest of its own signs in with Play Games, which brings an account back after a reinstall. A new player is asked their age first, as always: the age gate's sign-in then goes through Play Games with a fresh code.
  - A guest not yet linked is linked. On `identity_taken` the player is asked whether to switch; declining keeps the guest, and later launches stop asking.
  - The account popup and the profile have "Sign in with Play Games" for an account not linked yet. It signs in to Play Games first, then to the game, so a phone with no session goes straight to the account Play Games holds. One sign-in runs at a time; the profile's button is locked and reads "Signing in…" meanwhile.
  - The device id is kept only once the server has made its guest. When Play Games or the server cannot be reached during the sign-in of a phone with no account of its own, the sign-in stops with the app's own `play_games_unreachable` and nothing is made: going online asks "Couldn't reach Play Games" with Try again and Play as guest.
  - Every step is logged with a `[signin]` prefix and reported to `SignInLog.Reported` (`docs/signin-checklist.md`).
  - After an account deletion nothing signs back in until the player does, since signing in cancels the deletion.
  - None of it blocks offline play.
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
  - `player` is the in-app "Report player" (a room member's or a friend's card). Its `message` starts with `Player report: <reason>` (`name`, `voice`, `cheating` or `other`), then the reported player's name and public id, the room code when there is one, and the platform and build; the player's own words follow.
  - `message` is up to 2000 characters.
  - `log` is the game's recent log; the server keeps the newest 16 KB.
  - Limit: 10 reports a day (`429 too_many_reports`).
  - Errors: `400 bad_category`, `400 bad_message`.

## Admin
The dashboard is a static page on Firebase Hosting, at `https://carrom-guys-admin.web.app` (`admin/` in this repository). `GET /carrom/v1/admin` answers `302` to it, so old bookmarks still land there. Every `/admin/*` call needs the header `x-admin-token: $ADMIN_TOKEN`. When the server has no `ADMIN_TOKEN`, they all answer `404 not_enabled`. Each change is written to `admin_actions`.

- **CORS** on `/carrom/v1/admin/*`: only the origins in `CARROM_ADMIN_ORIGINS` (comma-separated; default `https://carrom-guys-admin.web.app,https://carrom-guys-admin.firebaseapp.com`), methods GET, POST, PUT and OPTIONS, headers `x-admin-token` and `content-type`. Never a wildcard.

- **Read endpoints:**
  - `overview`
  - `users?q=`
  - `users/{id}`: progress, wallet, ledger, reports and `shares_device_with`
  - `rooms`
  - `matches` (live)
  - `reports?status=`
  - `actions`
  - `config`: the document `GET /app-config` serves, read from the database
- **Change endpoints:**
  - `POST users/{id}/grant {coins, room_cards, reason, idempotency_key}`, which goes through the ledger, so a double-submit pays once
  - `POST rooms/{id}/close`
  - `POST reports/{id}/close`
  - `PUT config` with the whole document, carrying the `config_version` it was edited from. The server saves it as the next version and logs which sections changed; an edit from an older version answers `409 stale_config` (someone saved first: reload and edit again). Players get it within a minute (the server caches it that long).

## Economy
- `GET /catalog` returns `{items: [{id, kind: "striker"|"board"|"coin_set", name, price_coins}], room_card_price_coins, iap_products: [{product_id, grants: {coins, room_cards, items}}]}`.
- `GET /wallet` returns `{coins, room_cards, next_card_at?, recent: [{delta_coins, delta_room_cards, reason, at}]}`.
  - `next_card_at` is when the next free room-card credit arrives (see `room_cards` in Config), and is absent while no refill is running. Every wallet the server sends over REST carries it (`/me`, progression answers, purchases). The socket's `wallet_update` does not, so the app keeps a running clock while the player still holds none, and asks `GET /wallet` when the socket reports the last card spent.
  - The app shows a countdown to the top-up wherever the card count is shown, while the player holds none and `next_card_at` is set.
- `POST /shop/buy` takes `{item_id?, room_cards?, idempotency_key}` and returns `{wallet, inventory}`.
  - It answers `402 insufficient_funds` or `409 already_owned`.
- `POST /shop/equip` takes `{slot: "striker"|"board"|"coins", item_id}` and returns `{equipped}`.
- `POST /daily/claim` returns `{wallet, granted: {coins, room_cards}, next_claim_at}`. It answers `409 already_claimed` if called again the same day.
- `POST /store/play/verify` takes `{product_id, purchase_token, order_id}` and returns `{wallet, inventory, granted}`.
  - The server checks the token with the Play Developer API, grants what was bought exactly once per `order_id`, then consumes the purchase.
  - Local and dev builds use the `fake` store (`STORE_MODE=fake`): tokens starting with `test-` verify without calling Google.
- `POST /ads/ticket` takes `{reward: "coins"|"room_card"}` and returns `{ticket, expires_at}`. It answers `429 ad_cap_reached` once the daily cap is hit.
  - A ticket can be redeemed until its `expires_at` (1 hour), and not after. Until then it counts against `ad_daily_cap`, whatever day it was issued: the cap counts today's credits plus every unexpired ticket.
  - The client passes `ticket` to AdMob as the server-side-verification (SSV) `custom_data`.
- `GET /ads/ssv` is AdMob's server-to-server callback.
  - The server verifies the ECDSA signature against Google's published keys, as Tink's `RewardedAdsVerifier` does: over the query decoded (`%XX` only), so reward item names may contain spaces. A key id it does not hold makes it fetch the keys again, at most once a minute. It then credits the ticket's reward exactly once per `transaction_id`, and only for units in `ads.rewarded_ad_units` (Config).
  - It answers `200 {credited, reason}`, with `reason` one of `no_ticket`, `unknown_ad_unit`, `duplicate`, `unknown_ticket` or `expired` when nothing was credited, or `403 bad_signature`.
  - Local runs set `ADS_SSV_MODE=insecure-dev` to skip the signature check.
  - The client learns about the credit through a `wallet_update` message on the socket, or by polling `GET /wallet`. After a watched ad it reads the wallet 1, 3, 6, 11 and 19 seconds later (`RewardArrival`); the shop has no socket open. The SDK's own "rewarded" callback credits nothing.
  - The client takes a ticket only once an ad has loaded, so a no-fill costs nothing against the cap, and keeps the ticket of an ad closed early for the next try at that reward while it has more than 5 minutes to live.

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
- `POST /journey/verify {stage_id, shots: [{place, dir_x, dir_y, power}], rules?}`:
  - `rules` is the rules version the stage was played on, stamped by the app when it queued the win (absent means 1: claims queued by builds before versions). See [Rules versions](#rules-versions).
  - The server replays the shots with that version's core on a fresh stage of that version and grants each star tier not yet held (`stage:{id}:star{n}`), plus any Star Road step.
  - It answers `{stars, rules, ...}`: `rules` is the version whose core replayed the claim (the claim's own).
  - Errors: `404 no_such_stage`, `422 not_won {reason}`, `422 bad_shot {index, reason}`, `409 rules_mismatch {required, yours}` for a version the server does not play.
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
- **Online matches** settle on the server, and only quick match pays:
  - XP by `game_xp`, the counters, missions and the online badges.
  - **Quick match is ranked:** Glicko-2 from 1000 (reusing the chess rating code), with the division and its one-time `division_reward` and badge on promotion.
  - `game_over` gains `rating: {before, after, division}` for ranked games, and `grants: [Grant]`.
  - **Friendly rooms earn and count nothing** (owner, 21 October 2026), and tournament rooms will settle the same way: no win coins, XP, levels, counters, missions, badges, first-win bonus, streak or rating. Their `game_over` has `rewards: null`, no `rating` and `grants: []`, and no `wallet_update` follows. The match's `match_results` rows are written empty, so a late `game_over` or a second settlement finds nothing to pay. The match is recorded, and the room's scoreboard is its only tally. What a match pays is its kind (`match_found.kind`), never whether it has a room; a tournament match will settle as a friendly does. Nothing granted by rooms before this was taken back.
  - **The app** never reports an online game to `/games/report` (the server refuses `kind: "online"` anyway). A friendly's result says it was a friendly match and shows no rewards, XP bar or level-up, even if an older server still sends grants.
- **Freestyle without someone:** a seat that has left the game (resigned, timed out three times in a row, or away past the grace) never wins, though its points stay on the board's score. When the board ends a Freestyle game (a cleared board, or someone reaching the target), the winners are the best scores among the seats still in, ties sharing. (When a rules winner is still in this is the same answer; it differs only when the leader has gone, which used to end the game with no winner.) This holds for 3 and 4 players alike.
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
Friendly rooms, per the owner's rules of 3 October 2026 (and of 21 October: a room's matches are just friendly, see [Online matches](#endpoints)):

- **A room's matches earn and count nothing:** no coins, XP, levels, missions, badges or rating. The room's scoreboard keeps the tally.
- **Opening a room is free** (since 3 October 2026: creating one with no card is no error). `POST /rooms {seats: 2|3|4, mode}` returns `{room_id, code, expires_at}`.
  - `expires_at` is only the first expiry. Every game that starts or ends in the room pushes it `rooms.idle_minutes` (120) on, never earlier, and a room with a game in play never expires.
  - Seats and mode must be playable together (`GameConfig::is_supported`): 2 or 4 seats in any mode, 3 in Freestyle only, because Classic and Disc Pool are white against black and 3 would be two against one. Otherwise `400 bad_seats` ("a room has 2 or 4 seats, or 3 for Freestyle").
  - The room takes the caller's rules version (`x-client-rules`; absent means 1), and only members on that version may join it. A version the server does not play answers `409 rules_mismatch`. Rules 1 has no three-player game, so a rules-1 room has 2 or 4 seats.
- **Each match uses one of the host's room cards** when it starts, under the ledger key `room:{id}:match:{match_id}` (the server mints the match id before charging, so a restart can never replay a key already paid). With no card, the socket answers `error{code:"no_room_cards"}`. Every reason not to start (below) is checked before the card is charged, so `room_not_full`, `bad_players`, `rules_mismatch` and `already_playing` arrive as socket errors with no card taken; a start refused after its charge and then retried pays once. If the server restarts between charging and dealing, that card is lost.
- `POST /rooms/join {code}` takes a seat. It answers `409 room_full`, or `409 rules_mismatch {required, yours}` when the caller's rules version is not the room's.
- **Starting a game** is `room_start {room_id, mode?}` on the socket, from the host:
  - The members present play in seat order, in `mode` when it is given and in the room's mode when not. `mode` is for this game only; the room keeps its own.
  - A game starts when every seat is filled, or when 3 of a 4-seat room's seats are. Three play Freestyle, sitting bottom, right and top. The app starting 3 of 4 sends `mode: "freestyle"` after asking the host, so a Classic room never becomes Freestyle unasked; a Freestyle room may start with 3 without it.
  - Refusals: `error{code:"room_not_full"}` (too few present, or 3 of 4 in a rules-1 room), `error{code:"bad_players"}` (3 present and a mode other than Freestyle: "3 players play Freestyle: start as Freestyle, or wait for a fourth"), `error{code:"rules_mismatch"}` (a member's app is on another version), `error{code:"already_playing"}`.
  - The match is `kind: "friendly"`.
- `POST /rooms/{id}/host {public_id}`: the host hands the room to a member. It answers `204`, `403 not_host` (the caller is not the host, or the target is not in the room) or `404 no_such_player`.
- `POST /rooms/{id}/voice` returns `{url, token, room}`: a 10-minute LiveKit token for a member of that open room, microphone only, with the member's `public_id` as identity (so the app knows whose portrait to ring). It answers `404 no_such_room` to anyone not in the room, `403 voice_not_permitted` to under-13 accounts, `403 feature_disabled` with the `voice` flag off and `503 voice_not_configured` on a server without LiveKit. The app joins on the room screen and keeps the call through the room's matches, listening only; the mic is the player's to turn on.
- `DELETE /rooms/{id}` leaves the room. The room stays open while anyone is in it: a host who leaves hands it to the next member in seat order, and the last one out closes it. Leaving during a match gives `409 already_playing`.
- **A room closes** when its last member leaves, a moderator closes it, or it expires. Members still in the lobby get `error{code:"room_closed"}` with a message naming the reason ("this room expired after N minutes without a game", "a moderator closed this room", "everyone left this room"). Key on the code; the message is for showing.
- **The room scoreboard:** `room_update` carries `scoreboard: [{public_id, name, wins, games}]` across the room's matches, absent before the first match.
- **Tournament rooms** are "Coming soon" in the app.

## Realtime
`GET /ws?token=<access>&platform=android&build=12&rules=2` opens the WebSocket. Messages follow `core-rs/src/wire.rs`. `rules` is the app's rules version (absent means 1); see [Rules versions](#rules-versions).
- **Keepalive:** the client sends `ping` every 15 s. The server closes a socket that has been silent for 45 s.
- **Duplicate connections:** a second socket for the same account closes the first with code `4005 replaced`.
- **Reconnecting:** a reconnect within the grace period gets `state_resume` before anything else, unless the app has changed rules version since (then `error{code:"rules_mismatch"}`, and the seat stays away).
- **Close codes:** `4001` the build is below `min_supported_build` (update); `4002` the session expired (sign in again); `4003` the account is restricted; `4004` attestation failed; `4005` replaced by a newer socket; `4006` the server does not play this rules version, reason `{"required": R, "yours": Y}` (update when `Y < R`, try again later when `Y > R`). A socket that fails both the build floor and the rules version gets 4001.
- **Quick match:** `queue_join {mode, players}` takes 2 or 4 players in any mode; there is no three-player queue yet, so 3 answers `error{code:"bad_players"}` ("quick match is for 2 or 4 players; 3 can play Freestyle in a room"). Queues are kept per mode, players and rules version, first come first seated. The match is `kind: "quick"`.
- **`match_found` and `state_resume`** carry:
  - `kind`: `"quick"` (the queue), `"friendly"` (a room) or `"tournament"` (reserved: no tournament rooms run yet). Absent from older servers, where a `room_code` means friendly. A kind the app does not know reads as absent.
  - `rules`: the rules version the server plays the match on. Absent from servers before versions, which play 1. Servers from now on always send both.
- **Three players:** `players` has 3 entries and the state's `config.players` is 3. The left side (seat 3) stays empty; `scores` and `dues` keep four slots, the fourth always 0.

## Differences in the implementation

Verified against the server on `feat/multi-app-platform` by the client's live check.

**Sessions**
- Session answers also carry `expires_in`.
- An expired access token gives `401 invalid_token`.
- Reusing a refresh token gives `401 refresh_token_reused`.

**Rooms**
- Before rules versions, a room needed 2 or 4 seats, and every seat had to be filled before the host could start. The rules-2 server adds 3-seat Freestyle rooms and 3-of-4 starts ([Private rooms](#private-rooms)).
- Deleting a room during a match gives `409 already_playing`. A room that closes (last member out, a moderator, expiry) tells the members still in its lobby `error{code:"room_closed"}`, with a message naming which.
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
- `ads/ssv` answers `200 {credited, reason}`, or `403 bad_signature` (see Economy).
- The daily reward resets at midnight UTC.

**The socket**
- A bad token is upgraded and then closed with 4002. An outdated build is upgraded and then closed with 4001: the REST gate does not apply to `/ws`.
- A silent socket is closed with 1001, and a flooding one with 1008.
- Socket errors can also be `not_host`, `room_not_full`, `bad_players`, `not_playing`, `room_closed` or `internal`, and from the rules-2 server `rules_mismatch`.
- A rejected shot gives `turn_over`, `not_yet`, `forfeited` or `not_your_turn`, or one of the rule codes.
- A player who is disconnected when their match ends receives the `game_over` when they reconnect, if they come back within the disconnect grace period. Without that, the client gives up after 8 s and ends the match as `lost_connection`.
