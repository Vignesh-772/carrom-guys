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
- **Features:** every request may also carry `x-client-features` (header) or `features` (query): a comma-separated list of what the app can show beyond what every build understood. Unknown names are ignored and absent means none. The only name so far is `tournaments` ([Tournament rooms](#tournament-rooms)). The rules version says how a shot plays; this says which screens an app has.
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
  "flags": {"online": true, "rooms": true, "shop": true, "iap": true, "rewarded_ads": true, "stake_tables": false,
            "tournaments": false},
  "turn_seconds": 20,
  "online_aim_guide": "short",
  "economy": {"daily_coins": 100, "daily_room_cards": 1, "win_coins": 50, "win_coins_daily_cap": 500,
              "ad_coins": 50, "ad_room_cards": 1, "ad_daily_cap": 10},
  "room_cards": {"refill_when_below": 1, "refill_to": 10, "refill_step": 10, "refill_minutes": 30,
                 "price_coins": 100, "max_per_purchase": 50, "welcome": 10},
  "matchmaking": {"bot_offer_after_seconds": 30},
  "match": {"disconnect_grace_seconds": 60, "timeouts_to_forfeit": 3},
  "ads": {"rewarded_ad_units": []},
  "tournaments": {"ready_seconds": 60},
  "rules": [1, 2]
}
```
- Unknown flags count as **on**, which is ChessMate's rule. So a new flag that must start off has to be written as `false` explicitly.
  - **`tournaments`** is one: write `"tournaments": false` into the live document before a server that knows tournament rooms deploys, and `true` to open them. The app reads it the other way round: absent is off, so the Tournament room entry stays hidden against a server that does not serve it.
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
- **`tournaments.ready_seconds`** (60; clamped to 15–300) is how long a tournament match's ready gate stays open ([Tournament rooms](#tournament-rooms)). Each gate also carries its own time left, so the app needs this only for words like Help's.
- **`ads.rewarded_ad_units`** lists the rewarded ad units (`ca-app-pub-…/N` or just `N`) whose SSV callbacks the server credits; empty credits any unit (and the server logs a warning on each callback). A callback from another unit answers `200 {credited: false, reason: "unknown_ad_unit"}` and leaves the ticket for one of ours. The list is public: `GET /app-config` serves the whole document, and the ids ship in the app anyway. A release build offers ads only from a unit this list lets through (`AdRules.Credits`, the server's own rule). Which unit the app loads is Remote Config's `admob_rewarded_unit_android` (`docs/ads-setup.md`).
- **`rules`** (`[1, 2]`) lists the rules versions this server plays, ascending; see [Rules versions](#rules-versions). The server adds it when serving the document. It is not stored: `PUT /admin/config` ignores it.
- **`auth_providers`** (`["apple", "device", "play_games"]`) lists the providers this server's `/auth/exchange` takes now, ascending: `device` always, and each of `play_games`, `apple` and `google` once its credentials are set. Like `rules`, the server adds it when serving, never stores it, and puts it in the `ETag`. The app offers Sign in with Apple only when `apple` is listed. A document without the field comes from a server older than Apple sign-in and link codes. The app then offers neither, and Play Games keeps its own fallback (`unknown_provider`).
- **`flags.link_codes`** switches link codes off (Accounts, below). Every `/auth/link-code` route then answers `403 feature_disabled`, and the app hides both entries. Unknown flags count as on, so link codes start on with no write to the document. That is also why the app looks for `auth_providers`, not this flag, to know the server has link codes at all.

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
A player has one account, on the server. A phone reaches it through **identities**, each a `(provider, subject)` that belongs to one account at most:
- `device`: the phone's own random id. Every guest has one.
- `play_games`: Android's Play Games player.
- `apple`: Sign in with Apple on the iPhone.
- `google`: recorded from Play Games for a later cross-platform Google sign-in. Nothing signs in with it yet.

Several phones, on either platform, may hold one account. **Two accounts are never merged.** A link code carries an account to another phone. Why: [ADR 0008](adr/0008-account-linking.md).

### Signing in
- `POST /auth/exchange` takes `{provider: "device"|"google"|"play_games"|"apple", token, nonce?, authorization_code?, age_bracket?: "under_13"|"under_18"|"adult", display_name?, device_fingerprint?, restore?}`.
  - `device_fingerprint` is a salted SHA-256 (64 hex characters) of the phone's device identifier, for device binding. The welcome reward is paid once per phone, and the admin page shows accounts that share a phone. An invalid one is ignored.
  - `nonce` and `authorization_code` are for `apple` only ([Sign in with Apple](#sign-in-with-apple)).
  - `restore` decides whether an account waiting to be deleted is brought back ([Deleting an account](#deleting-an-account)).
  - It returns `{access_token, refresh_token, expires_in, user}`.
  - The first sign-in of an identity with no age bracket answers `400 age_bracket_required`.
  - `400 unknown_provider` means this server has no verifier for that provider. `auth_providers` in Config lists the ones it has.
  - `410 account_deleted` means the account is waiting to be deleted and `restore` was not true.
- `POST /auth/refresh` takes `{refresh_token}` and returns the same shape. Refresh tokens rotate. Reusing an old one revokes every session the account has, on every phone; each phone then comes back through its own identity.
- `POST /auth/link` (Bearer) takes `{provider: "google"|"play_games"|"apple", token, nonce?, authorization_code?}` and returns `{user}`. It attaches the identity to the signed-in account.
  - It never moves an identity. When another account holds it, the answer is `409 identity_taken`, and the app offers to switch: `/auth/exchange` with that identity.
  - Its other errors: `401 bad_identity_token` (the provider refused the token), `501 provider_not_configured` (no verifier here) and `503 provider_unavailable`.

### Google Play Games
- **The token** for `play_games` is a one-time **server auth code** from Play Games Services v2: `GamesSignInClient.requestServerSideAccess(WEB_CLIENT_ID, forceRefresh, scopes)`. `WEB_CLIENT_ID` is the web OAuth client of the `carrom-guys` project (`382383627088-53mjtm70mq4g7pnhtc4b5uj98t0b9ai2.apps.googleusercontent.com`).
  - A code is single-use: every request that carries one needs a fresh code, including a retry.
  - **Scopes:** `[AuthScope.OPEN_ID]` for a code the player asked for: a button, a switch or a link code. The launch's own requests use the two-argument call. The reason is that Google shows a one-time consent screen for an added scope, and launch must never show one. play-services-games-v2 22.1.0 has the three-argument call; it answers an `AuthResponse`, whose `getAuthCode()` is the token. When the three-argument call fails in any way but a cancel, the app asks once more with the two-argument call: a Google identity is never worth a failed sign-in. A player who declines the consent screen still gets a code, without `OPEN_ID`.
- **The server** trades the code at `https://oauth2.googleapis.com/token` (`grant_type=authorization_code`, empty `redirect_uri`) with `CARROM_PLAY_GAMES_CLIENT_ID` / `CARROM_PLAY_GAMES_CLIENT_SECRET`, then reads `GET https://games.googleapis.com/games/v1/players/me`. The identity is provider `play_games`, subject `playerId`.
- **`/auth/exchange`** behaves as for `device` and `google`: it creates the account on first sight, which needs `age_bracket`. A new account with no `display_name` is named after the Play Games display name.
- **The Google identity.** When the player granted `OPEN_ID`, Google's token answer also carries an `id_token`.
  - **Checks:** the server checks its `iss` (`https://accounts.google.com` or `accounts.google.com`), `aud` (the web client id) and `exp`. It came straight from Google over TLS on a request this server authenticated, which OpenID Connect accepts in place of a signature check.
  - **Recording:** it records provider `google`, subject `sub`, on the account this request signed in to, linked to or redeemed into, when no account holds it yet. In a redeem, only when the Play Games player itself is on that account now: a player left on another account keeps its Google identity for its own next sign-in, so one person is never split across two accounts. When another account holds it, the server leaves it there and logs the clash.
  - It never fails the request and changes no answer. A sign-in that stops at the age gate keeps it for the retry, together with the player.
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
  | exchange | `410 account_deleted` | the account is waiting to be deleted | [Deleting an account](#deleting-an-account) |
- **What the app does** (`Game/Net/PlayGamesAccount.cs`, `Game/Net/Session.cs`):
  - **At launch,** when Play Games has signed the player in by itself, a phone with no session and no guest of its own signs in with Play Games. That brings an account back after a reinstall. A new player is asked their age first, as always; the age gate's sign-in then goes through Play Games with a fresh code.
  - **A guest not yet linked** is linked. On `identity_taken` the player is asked whether to switch. Declining keeps the guest, and later launches stop asking.
  - **"Sign in with Play Games"** is on the account popup and the profile, for an account not linked yet.
    - It signs in to Play Games first, then to the game, so a phone with no session goes straight to the account Play Games holds.
    - One sign-in runs at a time. The profile's button is locked and reads "Signing in…" meanwhile.
  - **The device id** is kept only once the server has made its guest. If Play Games or the server cannot be reached while a phone with no account of its own signs in, nothing is made: the sign-in stops with the app's own `play_games_unreachable`. Going online then asks "Couldn't reach Play Games", with Try again and Play as guest.
  - **Logging:** every step is logged with a `[signin]` prefix and reported to `SignInLog.Reported` (`docs/signin-checklist.md`).
  - **After an account deletion** nothing signs back in until the player does ([Deleting an account](#deleting-an-account)).
  - None of it blocks offline play.

### Sign in with Apple
iPhone only. Available when `auth_providers` lists `apple`, which needs `CARROM_APPLE_AUDIENCES` on the server.
- **The token** is the identity token (a JWT) from `ASAuthorizationAppleIDProvider`.
  - The request asks for **no scopes**: no name, no email.
  - Its `nonce` is the lowercase hex SHA-256 of a raw nonce. The raw nonce is 32 random bytes, base64url, made fresh for each request to Apple.
  - The body's `nonce` is the raw nonce. `authorization_code` is the credential's `authorizationCode` as UTF-8 text; send it whenever there is one.
- **The server** verifies the token against Apple's keys (`https://appleid.apple.com/auth/keys`):
  - **Key refresh:** hourly. Also, a token that names a key the server does not hold makes it refetch the keys, at most once a minute.
  - **The checks:** RS256; `iss` is `https://appleid.apple.com`; `aud` is one of `CARROM_APPLE_AUDIENCES` (comma-separated, the bundle id `in.vickyapp.carromguys`); `exp`, with 30 s of leeway; and the token's `nonce` claim equals the lowercase hex SHA-256 of the body's `nonce`. A missing nonce fails.
  - **The identity** is provider `apple`, subject `sub` (stable for one Apple ID across our team's apps).
- **A nonce is spent only by a request that succeeds,** one that issued a session or attached the identity. The server remembers spent nonces for the token's life.
  - `age_bracket_required` and `identity_taken` leave the nonce unspent. So the age gate's retry and the switch to the other account send the same token and nonce, within the token's 10 minutes.
  - Anything later needs a new request to Apple.
- **A new account** follows the same rules as for the other providers. The name is `display_name` (the player's chosen name) or a generated one, never Apple's.
- **`authorization_code`** is what makes revocation possible ([Deleting an account](#deleting-an-account)).
  - When the server has the Apple key (`CARROM_APPLE_TEAM_ID`, `CARROM_APPLE_KEY_ID`, `CARROM_APPLE_PRIVATE_KEY`), it trades the code at `https://appleid.apple.com/auth/token`. The client id is the token's `aud`; the client secret is an ES256 JWT signed with that key, with `iss` the team, `sub` the client id and `aud` `https://appleid.apple.com`.
  - It keeps Apple's refresh token for that `(account, sub)`, replacing any earlier one. It never logs the token or sends it to the app.
  - A failed trade is logged and does not fail the sign-in. Without the key, nothing is traded.
- **Errors:**

  | Endpoint | Status and code | Meaning | What the app does |
  |---|---|---|---|
  | exchange | `401 bad_identity` | the token failed a check (signature, issuer, audience, expiry, nonce), or its nonce is spent | "Couldn't sign in with Apple. Try again." That token is never sent again; trying again asks Apple with a new nonce |
  | link | `401 bad_identity_token` | the same, on link | the same |
  | link | `409 identity_taken` | that Apple ID already has another Carrom account | Nothing is moved. Offers to switch: `/auth/exchange` with the same token and nonce |
  | exchange | `400 unknown_provider` | no `CARROM_APPLE_AUDIENCES` here | Hides the button for the process (`auth_providers` should have hidden it already) |
  | link | `501 provider_not_configured` | the same, on link | the same |
  | both | `503 provider_unavailable` | the server holds none of Apple's keys (it could not fetch them) | "Sign in with Apple isn't answering right now. Try again in a minute." |
  | exchange | `400 age_bracket_required` | a new Apple ID | The age gate, then the same exchange with the same token and nonce |
  | exchange | `410 account_deleted` | the account is waiting to be deleted | [Deleting an account](#deleting-an-account) |
- **What the app does** (iOS only; `Game/Net/AppleAccount.cs`, `Game/Services/AppleSignIn.cs`):
  - **The plugin:** a native call in `Plugins/iOS/CarromNative.mm` runs the request (`ASAuthorizationAppleIDProvider`, no scopes, the hashed nonce); the C# side polls its answer once a frame. The Xcode post-process (`Editor/IosBuild.cs`) adds the Sign in with Apple capability (entitlement `com.apple.developer.applesignin` = `["Default"]`, in `CarromGuys.entitlements` when Unity's project names none) and links `AuthenticationServices` into UnityFramework.
  - **The button** follows Apple's Human Interface Guidelines for a custom button: Apple's logo and "Sign in with Apple", white on black (`Game/UI/AppleButton.cs`). The logo is painted from its outline, like the rest of the game's art.
  - **The paths** are Play Games's:
    - A phone with no session exchanges (the age gate if new).
    - A signed-in account not yet holding `apple` links.
    - On `identity_taken` the app offers to switch.
  - **Before any guest is made:** a new install's first sign-in asks "Played before?" with Sign in with Apple, "I have a link code" and "I'm new here" before the age gate makes a guest (Android shows the same without Apple).
  - **No silent sign-in:** Apple has none, and its sheet always shows. The refresh token and device id keep a phone signed in; Apple is for a reinstall or a new iPhone.
  - **Cancelling** Apple's sheet (`ASAuthorizationError` 1001) says nothing.
  - **Words:** no text on iOS names Play Games, Google or Android, even when the account holds those identities.

### Link codes
A signed-in phone shows a code, and another phone, Android or iPhone, types it to sign in to the same account. All of these routes answer `403 feature_disabled` while `flags.link_codes` is off. The app offers link codes only when `/app-config` carries `auth_providers`, which servers without link codes lack.

**The code.** It is 6 characters from `23456789ABCDEFGHJKMNPQRSTUVWXYZ`, the alphabet of public ids and room codes (31 characters, with no 0, O, 1, I or L).
- It works once and lasts 10 minutes. An account has one live code at most.
- It is shown as two groups of three (`7KQ 2MX`). The server reads it after removing spaces and hyphens and upper-casing.

**On the phone that has the account:**
- `POST /auth/link-code` (Bearer, empty body) returns `201 {code, expires_at, expires_in}`.
  - `expires_in` is 600 (seconds). The app counts down from it, so a phone whose clock is wrong still shows the right time.
  - Any account may make one, guest or not, of any age.
  - Making one cancels the account's earlier live code.
  - The code appears in this answer only.
  - **Errors:**
    - `401`, as for every Bearer route (an account waiting to be deleted gets `401 no_such_user`).
    - `429 too_many_link_codes {retry_after}`: more than 5 codes in an hour.
    - `503 link_codes_busy`: no free code could be drawn. Try again.
- `GET /auth/link-code` (Bearer) returns the newest code this account made in the last hour, as one of:
  - `{status: "none"}`
  - `{status: "live", expires_at}`
  - `{status: "used", used_at, platform}`, where `platform` is the redeeming phone's `android` or `ios`, or null
  - `{status: "expired", expires_at}`
  - `{status: "cancelled"}`
  - `{status: "locked"}` (five wrong tries; see Limits)

  The app polls it every 5 s while the code is on screen.
- `DELETE /auth/link-code` (Bearer) cancels the live code and answers `204`, also when there is none.

**On the other phone.** Neither route needs a Bearer. A phone that has an account sends its own Bearer, so the server can say what it would leave behind. `device_fingerprint` is as for `/auth/exchange`.
- `POST /auth/link-code/check {code, device_fingerprint?}` spends nothing and answers `200`:
  ```json
  {
    "account": {"public_id": "Q7M2KX", "name": "Vicky", "avatar": "avatar_07", "level": 12, "coins": 3400,
                "has_progress": true, "identities": ["device", "play_games"]},
    "expires_at": "2026-10-22T10:10:00Z",
    "current": null,
    "same_account": false,
    "leave_behind_required": false
  }
  ```
  - `account` is the code's account.
  - `current` is the Bearer's account in the same shape, or null without a Bearer.
  - `same_account` means this phone is already signed in to the code's account.
  - `leave_behind_required` means `current` is another account that has progress, so the redeem must name it.
  - **The shape of an account:**
    - `avatar` is null when none was chosen.
    - `level` comes from the account's XP (1 for a new player).
    - `has_progress` and `identities` are as on `/me`.
- `POST /auth/link-code/redeem` signs this phone in to the code's account:
  ```json
  {
    "code": "7KQ2MX",
    "device": "<a fresh 32-character device id>",
    "device_fingerprint": "<64 hex characters>",
    "identity": {"provider": "play_games", "token": "<a fresh server auth code>"},
    "leave_behind": "AB12CD"
  }
  ```
  - `identity` is optional. For Apple it is `{"provider": "apple", "token", "nonce", "authorization_code"}`.
  - `leave_behind` is the public id of the Bearer's account. It is required when `check` said `leave_behind_required`.
  - It answers `200 {access_token, refresh_token, expires_in, user, attached, not_attached}`.
    - `attached` lists the providers this request's identities now give the account, counting any it already held, for example `["device", "google", "play_games"]`.
    - `not_attached` is a list of `{provider, reason}`. The reason is the code the provider's own link would have answered: `identity_taken`, `bad_identity_token`, `provider_unavailable` or `provider_not_configured`. A malformed device id gives `bad_device` (a device id is 16 to 128 letters, digits, `-` or `_`).
  - **What is attached:**
    - **The device id:** attached when no account holds it; the app always sends a fresh one. When another account holds it, the server leaves it there and `not_attached` lists `{provider: "device", reason: "identity_taken"}`. A device id goes only in `device`: offered as `identity` it answers `provider_not_configured`, so it cannot skip the fresh-id rule.
    - **The identity:** verified as `/auth/link` verifies it.
      - When no account holds it, it is attached.
      - When this account holds it already, nothing changes.
      - When another account with **no progress** holds it, it is moved here and logged on both accounts. Only a redeem ever moves an identity.
      - When another account that has progress holds it, it stays there (`identity_taken`).
      - A failed verification goes in `not_attached` and never fails the redeem.
    - **The Google identity** from a Play Games code is recorded as in Play Games above, never moved, and only when the Play Games player was attached (or already here).
  - **The order:** the code is checked, then the identity verified, then one transaction spends the code (if it is still live), attaches the identities and issues the session. The session the phone had stays valid on the server; the app forgets it.

**Errors** on `check` and `redeem`:

| Status and code | When | Counts as a wrong try |
|---|---|---|
| `400 bad_link_code_format` | not 6 characters of the alphabet | no |
| `404 bad_link_code` | no live code matches. Wrong, expired, used, cancelled and locked codes all read alike | yes |
| `409 same_account` (redeem) | the Bearer is the code's account; the code stays live (`check` says it in `same_account`) | no |
| `409 leave_behind_required` (redeem) | the Bearer's account has progress and `leave_behind` does not name it. It carries `current`; the code stays live | no |
| `429 too_many_attempts {retry_after}` | a wrong-try limit, below | — |
| `401` | a Bearer that is expired or bad: refresh and send again, or send none | — |

**Limits:**
- **Per code:** the first three characters find a code and the last three prove it. A wrong code whose first three characters belong to a live code counts against that code. Its fifth such try locks it (`status: "locked"`), and its phone says to make a new one.
- **Per caller:** 5 wrong tries in 15 minutes per `device_fingerprint` and per signed-in account. 20 an hour per address: the last `X-Forwarded-For` entry, which Caddy adds, or else the socket's peer.
- **Server-wide:** 300 wrong tries an hour. Past that, every `check` and `redeem` gets `429` for the rest of the hour, and the server logs an error.
- **Where the counts live:** the caller and server-wide counts may be kept in memory (one process; a restart clears them). A code's own count is stored with the code.
- **Guesses sent at once** are held to the same limits: a guess is counted when the server lets it through, before it is judged, and handed back if it is right. A code is judged while its row is held, so once its fifth wrong try locks it, no guess waiting behind that one gets in.
- **What that bounds:** the alphabet gives 31^6 ≈ 8.9 × 10^8 codes. At most 300 guesses an hour reach the codes, so with L codes live the chance that any guess in an hour signs in is at most 300·L / 8.9 × 10^8 ≈ 3.4 × 10^-7 · L: for one code over its ten minutes, which can straddle two of the server's hours (600 guesses), about one in 1.5 million; for an attacker who keeps the server at its limit all year with ten codes always live, about 3%, while the server logs an error every hour.

**Storage and the log:**
- **The code** is never stored. The server keeps an HMAC-SHA-256 of its first three characters and of all six, keyed from `JWT_SECRET_CARROM` (rotating that secret voids live codes).
- **Each code's record** keeps its account, expiry and wrong tries, and how it ended: used (when, and the redeeming platform), cancelled or locked.
- **The server log** gets one line for each create, cancel, lock, redeem, identity attached or moved, and wrong try. A line carries account ids and never a code, token, nonce or whole fingerprint.
- **`account_events`:** creates, cancels, locks, redeems and identity links and moves are also written to this table, newest first. The admin `users/{id}` answer carries the account's events as `account_events: [{kind, provider?, other_public_id?, platform?, at}]`.
  - The kinds: `link_code_created`, `link_code_cancelled`, `link_code_locked`, `link_code_redeemed` (on the account joined; other is the account left), `left_behind` (on the account left), `identity_linked`, `identity_moved_in` and `identity_moved_out`.
  - These rows are erased with the account.

**What the app does** (`Game/Net/AccountLink.cs`, `Game/UI/AccountScreens.cs`):
- **"Link another device"** is in the Account popup, for any signed-in account.
  - It makes a code and shows it with a countdown and "Cancel code".
  - Closing the popup cancels a code that has not been used.
  - When the code is used, it says "Your account is on your other phone too."
  - When the code is locked or expired, it offers a new one.
- **"I have a link code"** is in the Account popup. A new install's first sign-in offers it too, so nobody makes a guest just to type a code.
  - The field takes only the alphabet's characters, upper-cased.
  - A phone that has an account signs in to it first (it never makes one for this) and sends its Bearer.
- **Asking before switching:** `check` first, then "Sign in as {name}, level {level}?".
  - With `leave_behind_required`, the app names what stays behind: "{name}, level {level}, {coins} coins, will no longer be on this phone." It adds how to get that account back: "with Play Games" on Android or "with Sign in with Apple" on iOS when the account holds that identity, otherwise "It can't be recovered." A separate "Leave it and switch" button confirms.
  - With `same_account`: "This phone is already signed in as {name}."
- **The redeem** sends a fresh device id.
  - **Android** also sends a fresh Play Games code (with `OPEN_ID`) when Play Games is signed in.
  - **iOS** sends Apple's token only when this flow already holds a fresh one; it never shows Apple's sheet just for the redeem. After switching, the iPhone offers Sign in with Apple, which is `/auth/link`, so a reinstall keeps the account.
- **After the redeem:**
  - **The session:** the phone keeps the new session.
  - **The device id:** it keeps the new device id only when `attached` lists `device`; otherwise it keeps none. It never keeps the old device id: a failed refresh would silently sign it back in to the account it left.
  - **Play Games:** marked linked when attached. When `not_attached` lists `play_games` or `apple` as `identity_taken`, the app remembers that the player declined, so launches do not offer to switch.
  - **The message:** "Signed in as {name}".
- **Error messages:**
  - `404`: "That code didn't work. Check it, or make a new one on your other phone: codes last 10 minutes."
  - `429`: "Too many tries. Try again in {n} minutes."
  - The server's `message` is never shown.
- **Two phones on one account** can't both be online: the newer socket replaces the older (`4005`).
- **Analytics:** every step is one `[account]` log line and one `AccountLog.Reported` event: `link_code_shown`, `link_code_redeemed` (`left_behind`, `identity`, `attached`), `link_code_failed` (`step`, `reason`, `status`) and `apple_sign_in` (`step`, `outcome`, `code`). None carries a code, token, nonce or device id.

### The account
- `GET /me` returns `{user, wallet: {coins, room_cards}, inventory: ["striker.classic", ...], equipped: {striker, board, coins}, avatar, identities, has_progress, tournament_trophies}`.
  - `user` is `{id, public_id, name, age_bracket, guest}`.
    - `guest` is true for an account made by a device id, and stays true after linking.
    - How an account can be reached again is in `identities`.
  - `identities` is the distinct providers the account holds, ascending, for example `["apple", "device"]`.
  - `tournament_trophies` is how many tournament rooms this player has won ([Tournament rooms](#trophies)). Absent from older servers: read it as 0.
  - `has_progress` is true when the account has any of the following:
    - XP;
    - a Journey star, a career win, a badge, an online match result or a reported game;
    - a ledger entry other than the welcome grant and free refills (`welcome`, `refill`): a daily claim, a purchase, a win or a room start all count;
    - an item it did not start with;
    - a friend.

    A new account that has only been named or given an avatar has none.
- `PATCH /me` takes `{display_name?, avatar?}` and returns `{user}`, with the avatar included.
  - Avatars are `avatar_01` to `avatar_24`.
  - Errors: `400 bad_name` (its message gives the reason), `403 name_locked` (an under-13 account keeps the name the game gave it), `400 bad_avatar`.

### Deleting an account
- `DELETE /me` returns `204`. The account is erased after a 24-hour grace period.
  - **At once:**
    - every phone's session ends (refresh tokens are deleted, and Bearer routes stop seeing the account);
    - its live link code is cancelled;
    - Apple's tokens for it are revoked (below).
  - **After 24 hours** the hourly sweep erases the account and everything on it: identities, link codes, account events and Apple tokens.
- **Bringing it back:** within the 24 hours, `/auth/exchange` with `restore: true` cancels the deletion and signs in.
  - **Without it,** an exchange that finds the account waiting answers `410 account_deleted {erase_at, public_id, name}` and issues nothing.
  - **An absent `restore`** means false for `device` and true for every other provider, which is what builds from before the field expect.
  - **The app** sends `true` only after the player's "Keep my account" answer. A linked phone's launch must never undo a deletion made on another phone, and neither may a "Switch profiles?" prompt, which says nothing of a deletion.
  - A link code never restores an account: deleting one cancels its code, and an account waiting to be deleted cannot make one.
- **Apple:** with Sign in with Apple, Apple requires the app's tokens to be revoked when the account is deleted.
  - When the server has the Apple key, `DELETE /me` revokes every Apple refresh token it keeps for the account (`POST https://appleid.apple.com/auth/revoke`, `token_type_hint=refresh_token`, with the client secret as above).
  - A failed revoke is logged and retried by the hourly sweep. Before erasing an account, the sweep revokes whatever is still kept, which also covers deletions an admin completes.
  - Without the key, nothing can be revoked, and the server warns at boot.
- **What the app does** (`Session.EnsureSignedIn`'s `restore`, `OnlineScreens.SignIn`, `AccountScreens.AskKeepDeleted`):
  - **Every exchange** sends `restore` explicitly: `false`, except the retry after "Keep my account". A launch never restores, and nor does a switch (Play Games or Apple): one that finds its profile being deleted asks "Keep your account?" too.
  - **The confirmation** for Account > Delete says what is erased (coins, room cards, items, progress and friends) and that the account leaves every phone it is on.
  - **The deleting phone** forgets its session and device id, and signs in again only when the player does.
  - **Another phone** that gets `410` asks "This account is being deleted. Keep it?"
    - **"Keep my account"** exchanges again with `restore: true`.
    - **"Let it go"** forgets the session and device id and remembers the account until `erase_at`. A later `410` for that account then signs in as a new player rather than asking again.
    - **After a switch,** "Let it go" stays on the profile the phone is playing and forgets nothing; a launch then stops offering that switch.

## Friends and the inbox
- `GET /friends` returns:
  - `friends: [{public_id, name, avatar, online, playing, tournament_trophies}]` (`tournament_trophies` absent from older servers: 0)
  - `requests_in: [{id, public_id, name, avatar, created_at}]`
  - `requests_out: [{id, public_id, name}]`
- `POST /friends/requests {public_id}` returns `201 {id}`.
  - **Crossing requests:** if they already asked you, this accepts their request instead and answers `200 {friends: true}`.
  - **Limits:** 200 friends and 30 requests a day.
  - Errors: `404 no_such_player`, `400 cannot_befriend_self`, `409 already_friends`, `409 already_requested`, `409 too_many_friends`, `429 too_many_requests`.
  - **Under 13:** these accounts can't use friends at all (`403 social_locked`), and they look like `no_such_player` to everyone else.
- `POST /friends/requests/{id}/accept` and `/decline` (`404 no_such_request`).
- `DELETE /friends/{public_id}` removes the friendship for both players.
- `POST /rooms/{id}/invite {public_id}` returns `204`, and only works for a friend (`403 not_friends`) while you are in that open room (`404 no_such_room`). It puts a `room_invite` in their inbox carrying `{room_id, code, kind}` (`kind` is `"friendly"` or `"tournament"`, absent from older servers), and the app joins by the code. An app without tournament rooms that follows a tournament invite is refused with words that tell it to update ([Tournament rooms](#older-apps-and-the-flag)).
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
  - `users/{id}`: progress, wallet, ledger, reports, `shares_device_with` and `account_events` (link codes and identity changes, [Link codes](#link-codes))
  - `rooms`, with each room's `kind` and, for a tournament room, its tournament's status and round (so a deploy can wait until none is running)
  - `matches` (live)
  - `reports?status=`
  - `actions`
  - `config`: the document `GET /app-config` serves, read from the database
- **Change endpoints:**
  - `POST users/{id}/grant {coins, room_cards, reason, idempotency_key}`, which goes through the ledger, so a double-submit pays once
  - `POST rooms/{id}/close`, which abandons a tournament running in it ([Tournament rooms](#the-card-the-record-and-restarts))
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
  - **Friendly rooms earn and count nothing** (owner, 21 October 2026), and tournament rooms settle the same way (owner, 22 October 2026): no win coins, XP, levels, counters, missions, badges, first-win bonus, streak or rating. Their `game_over` has `rewards: null`, no `rating` and `grants: []`, and no `wallet_update` follows. The match's `match_results` rows are written empty, so a late `game_over` or a second settlement finds nothing to pay. The match is recorded, and the room's scoreboard (a friendly room) or bracket (a tournament room) is its only tally. What a match pays is its kind (`match_found.kind`), never whether it has a room; a tournament match settles as a friendly does. Nothing granted by rooms before this was taken back. A tournament's champion gets a trophy and nothing else ([Trophies](#trophies)).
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
- **Opening a room is free** (since 3 October 2026: creating one with no card is no error). `POST /rooms {seats: 2|3|4, mode, kind?}` returns `{room_id, code, expires_at, kind}`. `kind` is `"friendly"` when absent; `"tournament"` opens a [tournament room](#tournament-rooms), whose rules differ from here on. The answer's `kind` is absent from servers before tournament rooms.
  - `expires_at` is only the first expiry. Every game that starts or ends in the room pushes it `rooms.idle_minutes` (120) on, never earlier, and a room with a game in play never expires.
  - Seats and mode must be playable together (`GameConfig::is_supported`): 2 or 4 seats in any mode, 3 in Freestyle only, because Classic and Disc Pool are white against black and 3 would be two against one. Otherwise `400 bad_seats` ("a room has 2 or 4 seats, or 3 for Freestyle").
  - The room takes the caller's rules version (`x-client-rules`; absent means 1), and only members on that version may join it. A version the server does not play answers `409 rules_mismatch`. Rules 1 has no three-player game, so a rules-1 room has 2 or 4 seats.
- **Each match uses one of the host's room cards** when it starts, under the ledger key `room:{id}:match:{match_id}` (the server mints the match id before charging, so a restart can never replay a key already paid). With no card, the socket answers `error{code:"no_room_cards"}`. Every reason not to start (below) is checked before the card is charged, so `room_not_full`, `bad_players`, `rules_mismatch` and `already_playing` arrive as socket errors with no card taken; a start refused after its charge and then retried pays once. If the server restarts between charging and dealing, that card is lost.
- `POST /rooms/join {code}` takes a seat and returns `{room_id, code, kind}`. It answers `409 room_full`, or `409 rules_mismatch {required, yours}` when the caller's rules version is not the room's. A tournament room adds its own refusals ([Tournament rooms](#rest)).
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
- **`room_update.kind`** is `"friendly"` or `"tournament"`; absent from older servers, which means friendly. Its players' `tournament_trophies` is how many tournaments each has won (left out when 0).

## Tournament rooms
A knockout among friends (owner, 22 October 2026; [ADR 0007](adr/0007-tournament-rooms.md)). A tournament room is a private room of kind `"tournament"`. The host gathers 3 to 8 players by code, invite or share, exactly as for a friendly room, and starts it. The server then runs a single-elimination bracket of 1-against-1 matches: drawn at random, with byes, ready gates and walkovers. Anyone in the room who is not playing can watch any live match, and everyone shares the room's voice from start to finish.

- **Who plays:** every member of the room when the host starts, 3 to 8 of them. Nobody joins once it has started.
- **The mode** is the room's, for every match (the app's picker starts on Freestyle). Any mode works, since every match is 1 against 1. **The rules version** is the creator's, as for any room.
- **Cost:** the host pays **one room card per tournament**, when it starts. Its matches cost nothing.
- **What it pays:** nothing. Every match is `kind: "tournament"` and settles like a friendly ([Online matches](#endpoints)). The champion gets a trophy ([Trophies](#trophies)).
- **Scoring:** each match's final score, the bracket with every result, and final places (champion, runner-up, semi-finalists...).
- **Who decides:** the server, alone. The bracket logic is `core-rs/src/bracket.rs`, which only the server runs; the app draws `tournament_update` and computes nothing.

### Older apps and the flag
- **The `tournaments` flag** ([Config](#config)) gates it. Off: `POST /rooms` with `kind: "tournament"` and joining a tournament room answer `403 feature_disabled`, and `room_start` in a tournament room answers `error{code:"feature_disabled"}`. A tournament already running plays to its end. The server counts an absent flag as on, so the owner writes `"tournaments": false` before this server deploys. The app counts it as off, and hides the Tournament room entry entirely while it is off (no "Coming soon"), on Android and iOS.
- **The app says it has the screens:** `x-client-features: tournaments` on REST, and `features=tournaments` on the socket ([Conventions](#conventions), [Realtime](#realtime)). The rules version cannot say this, because a rules-2 app may or may not have tournament screens.
- **An older app joining by code** (or from an invite) gets `409 room_needs_update` with "This is a tournament room. Update Carrom Guys to join it." Released apps show the message of a code they do not know as it comes, so the message must read right on its own. Once the code names an open tournament room, this is checked before any other refusal of the join, `rules_mismatch` included: an update fixes both. Nothing else changes for older apps. Tournament messages go only to sockets in tournament rooms that named the feature, and the fields added elsewhere (`room_update.kind`, `tournament_trophies`) are ones older parsers skip.
- **The same account on an older app** (a second phone) while it sits in a tournament room: at connect that socket gets `error{code:"room_needs_update", message:"You're in a tournament room. Update Carrom Guys to play in it."}` and no `room_update` or tournament message for the room. A `room_start` from it gets the same error. The account stays a member, so the new app can come back. A gate it cannot answer is lost by walkover. A live match of theirs plays on as any match does: an older app plays it as a friendly.
- **A new app on an older server:** the server serves no `tournaments` flag, so the app hides the entry. If a tournament create still reaches such a server, it creates a friendly room (it ignores `kind`) or answers `400 bad_seats` (more than 4 seats). The app therefore checks that the answer's `kind` is `"tournament"`. If it is not, the app leaves the room (`DELETE /rooms/{id}`) and says tournaments are not open yet.

### REST
- **`POST /rooms {seats, mode, kind: "tournament"}`** returns `{room_id, code, expires_at, kind: "tournament"}`.
  - `seats` is the most players it takes: 3 to 8 (`400 bad_seats`, "a tournament has 3 to 8 players").
  - `mode` is any of the three.
  - An unknown `kind` answers `400 bad_kind`.
  - With `rooms` or `tournaments` off: `403 feature_disabled`.
  - A rules version the server does not play: `409 rules_mismatch`.
  - As with any room, creating is free and leaves the caller's other rooms.
- **`POST /rooms/join {code}`** returns `{room_id, code, kind}`. A tournament room adds these refusals:
  - `409 room_needs_update`: no `tournaments` in `x-client-features`. Checked first, once the code is known to name an open tournament room.
  - `403 feature_disabled`: the flag is off.
  - `409 tournament_started`: a tournament is running in it ("That tournament has already started."). Between tournaments, joining works again.
  - The rest as for any room: `404 no_such_room`, `409 rules_mismatch`, `409 room_full`, `409 already_playing`.
- **`DELETE /rooms/{id}`** always leaves a tournament room (`204`), even mid-match. While a tournament runs, leaving withdraws the player ([Leaving](#leaving-presence-and-versions)). A friendly room's `409 already_playing` does not apply.
- **`POST /rooms/{id}/host`** and **`/invite`**: as for any room.
- **`POST /rooms/{id}/voice`**: unchanged. It serves every member for the whole tournament ([Voice](#voice)).
- **`GET /me`** and **`GET /friends`** carry `tournament_trophies` ([Trophies](#trophies)).

### Socket messages
Every message below is in `core-rs/src/wire.rs`, with samples in `conformance/wire/` (`*_tournament*`, `*_spectate*`, `*_spectated*`).

| Direction | Message | When |
|---|---|---|
| app → server | `room_start {room_id}` | The host starts a tournament. `mode` is ignored: every match plays the room's mode. |
| app → server | `tournament_ready {match_id}` | The player is at their match's ready gate. Repeats, and ids that are not one of the sender's open gates, are ignored. |
| app → server | `spectate {match_id}` | Watch a live match of this room, instead of any watched before. |
| app → server | `spectate_stop` | Stop watching. Nothing comes back. |
| app → server | `state_request` | As always, plus: a member gets `room_update` and `tournament_update` again (after `state_resume` when in a match). |
| server → app | `room_update` | As for any room, with `kind: "tournament"`. `seats` has one slot per place (3 to 8), `ready` means connected on an app with the tournament screens (a member on an older app could answer no gate), and there is no `scoreboard`. |
| server → app | `tournament_update {room_id, tournament}` | The whole knockout. Sent on every change, and on connecting or `state_request`. Only to members whose socket named `tournaments`. |
| server → app | `match_found` / `state_resume` | A player's own match, dealt when both are ready: `kind: "tournament"`, the room's `room_code`, `rules`. |
| server → app | `spectate_snapshot {match_id, players, state, turn_seconds, remaining_ms, rules}` | The watched table as it stands. |
| server → app | `spectated {match_id, event}` | One event of the watched match ([Spectating](#spectating)). |
| server → app | `spectate_end {match_id, reason}` | The server stopped sending that match. `reason` is `over`, `your_match` or `left`. |

**`tournament`** (`TournamentView`) names players by seed. `entrants[s - 1]` holds seed `s`.

| Field | Meaning |
|---|---|
| `id` | The tournament's own id. A room can run one tournament after another. |
| `status` | `running`, `finished` or `abandoned`. |
| `mode` | Every match's mode. |
| `entrants` | `[{seed, public_id, name, left?}]` in seed order. `left: true` once they left the room after the start. |
| `rounds` | `[[match]]`, the first round first and the final last. Match `i` of a round is fed by matches `2i` (its `a`) and `2i + 1` (its `b`) of the round before. |
| `round` | The round being played, 0 first. Absent once it is over. |
| `champion` | The winning seed. Absent until the final is decided, and when nobody won the final. |
| `standings` | `[{seed, place}]`, best first, once `finished`. Place 1 is the champion, 2 the runner-up, 3 both semi-final losers, 5 every quarter-final loser. |
| `ended` | Why an `abandoned` tournament stopped: `server_restart`, `closed` (a moderator) or `everyone_left`. |

**A match** (`BracketMatchView`):

| Field | Meaning |
|---|---|
| `a`, `b` | Seeds. `null` while not known yet, and for the empty side of a bye. |
| `status` | `waiting` (its players are not both known, or its round has not opened), `ready_check` (its gate is open), `playing` or `done`. |
| `match_id` | From `ready_check` on. `tournament_ready`, `spectate` and the match's own `match_found` all use it. |
| `ready` | `ready_check`: the seeds who have said they are ready. |
| `remaining_ms` | `ready_check`: the time left on the gate, relative like a turn's clock. |
| `watchers` | `playing`: how many are watching. Left out when 0. |
| `result` | `done`: `{winner, how, reason?, score?}`. `winner` is a seed, or `null` when nobody went through. `how` is `played`, `walkover` (the other player missed the gate or had left), `bye` (there was no other player) or `no_winner` (neither came). For `played`, `reason` is the game's end reason and `score` is `[a's, b's]` as the board showed it: Freestyle points, or in Classic and Disc Pool the coins of one's colour off the board (`GameState::score_of`). |

Fields and names the app does not know are ignored: an unknown status, `how`, `ended` or `reason` reads as absent.

### Starting
`room_start {room_id}` from the host of a tournament room. Every refusal is checked **before** the card is charged, and again after it, because the room may change in between. A start refused after its charge and then retried pays once. The refusals are socket errors:
- `not_host`
- `feature_disabled`: the flag is off.
- `room_needs_update`: the host's socket did not name `tournaments`.
- `already_playing`: a tournament is already running here, or a member is in a game elsewhere.
- `too_few_players`: fewer than 3 members.
- `rules_mismatch`: a member's app is on another version.
- `no_room_cards` (the host has no card) or `internal` (the charge could not be made).

Then the server draws. The entrants are the members at that moment, in seat order, connected or not. The seeds are shuffled at random. The bracket is the next power of two (4 or 8). Seeds sit at the standard places, so 1 and 2 can only meet in the final, and the places beyond the entrants are byes for the top seeds. Byes never meet each other. Every member gets `tournament_update` with the first round's gates open.

### Rounds and ready gates
- **A round opens all at once.** Every match of the round with two players gets a ready gate (`ready_check`, a `match_id`, and `tournaments.ready_seconds`, 60, on its clock). A match already decided does not wait: a bye, or a match against someone who left.
- **The gate:** each player sends `tournament_ready {match_id}`, and everyone sees who is ready. The match is dealt **as soon as both are ready**. A player who is watching a match gets `spectate_end{reason:"your_match"}` first. Then each player gets `match_found`, and every member gets `tournament_update` (`playing`). Ready is the player's own choice. The gate exists so that nobody is pulled into a match while reading a result, as the app's `match_found` takes over the screen.
- **When the gate closes:** if one player said ready, they win by walkover. If neither did, nobody goes through (`no_winner`), and their next opponent has a bye. A player who is not connected is simply not ready.
- **The match** is an ordinary 1-against-1 room match on the room's version and mode, with the start countdown, the turn clock, the disconnect grace, three timeouts and resignation as usual. Its `game_over` is a friendly's (`rewards: null`, no `rating`, `grants: []`). Its winner, end reason and score go into the bracket.
  - **One winner, always.** A knockout sends one player through, so a tournament match's `game_over` names exactly one: a tied board (Freestyle, where two can share the best score), or one nobody won, goes to the better seed (the lower number), which is luck since seeds are drawn at random. Its players and its watchers get that same one winner, so the app's "You go through" / "Knocked out" and a watcher's "goes through" agree with the bracket that follows. The bracket's `score` still shows the tie.
- **The next round opens** when every match of this one is decided, never earlier. A player who wins early waits, and can watch meanwhile.
- **The end:** after the final, `status` is `finished` with `champion` and `standings`, and the champion's trophy is counted. The room stays open (it expires `rooms.idle_minutes` after its last match), and its last `tournament_update` stays as the room's until the host starts another. That one charges another card and takes whoever is in the room then.

### Leaving, presence and versions
- **Leaving the room** (`DELETE /rooms/{id}`) withdraws the player, and they are marked `left`:
  - a live match of theirs: they are resigned from it, and the other player wins (`reason: "resigned"`);
  - an open gate: an immediate walkover;
  - any later match: lost by walkover as soon as its other side is known.
  - They lose the room's voice and its messages like anyone who leaves.
- **A host who leaves** hands the room to the next member, as in any room. The tournament goes on.
- **The last member out** closes the room. A tournament still running is `abandoned` (`everyone_left`).
- **Dropping the connection is not leaving.** In a live match the usual grace applies. At a gate the player is simply not ready.
- **An app on another rules version** than the room's is taken out of the room, as for a friendly room, and that withdraws the player.
- **Opening or joining another room** leaves this one first (one room at a time, as always), and so withdraws the player.
- **No quick match while still in:** an entrant not yet knocked out who sends `queue_join` gets `error{code:"already_playing"}`, because they could not answer their next gate. A player who is out, or a member of a finished tournament, may queue.

### Spectating
- **Who can watch:** any member of the tournament room, on a socket that named `tournaments`, who is not seated in a live match. That covers players waiting for their round, players at a gate, players knocked out and players finished. They can watch **any live match of that tournament** (`playing` in the bracket) and switch between them. Anyone else asking gets `error{code:"cannot_spectate"}`: not a member, a match that is not live in their room's tournament, or a player in a match of their own.
- **`spectate {match_id}`** is answered with `spectate_snapshot` (players, state with the scores, the turn's time left, rules). After that, every `turn`, `opponent_aim`, `shot_result`, `turn_skipped`, `emote`, `player_disconnected`, `player_reconnected` and `game_over` of that match arrives as `spectated {match_id, event}`. The event is exactly the message its players get, in the same order, and reads with the same parser. The watcher's `game_over` carries no rewards.
- **Switching** is a `spectate` for another match. No `spectate_end` comes for the old one, so the app drops any `spectated` frame whose `match_id` is not the match it now watches. `spectate_stop` stops watching, and nothing comes back.
- **The server stops a watch** with `spectate_end`: `over` right after the match's `game_over`, `your_match` before the watcher's own `match_found`, and `left` when they are no longer in the room or it closed.
- **A watch belongs to one socket.** A reconnect forgets it, so the app sends `spectate` again.
- **Watchers cannot act.** They are in no match, so their aims, shots, emotes and resignations reach no match.
- **Players see how many are watching:** the match's `watchers` in the bracket. Every member gets a `tournament_update` whenever that changes.

### Voice
Unchanged on the server, and the room's one channel for everyone. `POST /rooms/{id}/voice` gives every member of the room a token: players in matches, players waiting, players knocked out and players watching, before, during and after the tournament. The server decides who may talk, as for any room: no voice for under-13 accounts, none with the `voice` flag off. The app joins in the room's lobby and stays in the same call through ready gates, matches, spectating, results and the bracket, because a screen change is not leaving the room. Only leaving the room ends it. The microphone starts off and is remembered.

### The card, the record and restarts
- **The card:** one per tournament, taken from the host when it starts, under the ledger key `room:{room}:tournament:{tournament_id}` (reason `room_start`). The tournament id is minted at `room_start` and kept until a tournament starts with it, so a start refused after its charge and retried pays once, even by a new host (the card already taken carries it). A key no card was taken under (`no_room_cards`) belongs to the host who pressed start: a host who takes over then starts on a key of their own, so nobody who has handed over or left is charged.
- **The record:** the server writes each tournament down: room, rules, mode, entrants and their seeds, the bracket with every result, champion, and start and finish times. It writes it at the start and after every decided match, and closes it at the end. A finished tournament's result and its trophy are never lost.
- **A restart mid-tournament ends it.** The hub is in memory, so a match in progress at a restart is lost, like every match. Resuming would mean replaying those matches from the start, which is unfair to whoever was ahead. At boot, every tournament still running is marked `abandoned` (`ended: "server_restart"`). The results already decided are kept, nobody gets a trophy, and the host's card is given back once (`room:{room}:tournament:{tournament_id}:refund`, reason `room_refund`), so the restart costs nobody a card. A member reconnecting finds the room as the database has it: `room_update`, then `tournament_update` showing the abandoned tournament. The host can start a new one.
- **A moderator closing the room** abandons a running tournament (`closed`, no refund), and members get `error{code:"room_closed"}` as for any room.
- **Expiry:** a room never expires while its tournament runs, and every match that starts or ends pushes its expiry on.

### Trophies
- The champion of a **finished** tournament gets one trophy. `tournament_trophies` counts them, on `GET /me`, on each friend in `GET /friends`, and on every `PlayerView` (`room_update` seats, `match_found` and `state_resume` players). It is left out of a `PlayerView` when 0, and absent from older servers, which means 0.
- There is no XP, coin, badge or progression table behind a trophy. An abandoned tournament, or a final nobody won, gives none.

### Ordering
Each socket gets the hub's messages in the order the hub produced them.
- **Connecting:** `state_resume` (if in a live match), then `room_update`, then `tournament_update` (if the room has had a tournament). A socket without the feature gets `error{code:"room_needs_update"}` instead of the last two.
- **A change:** `room_update` (when the membership changed), then `tournament_update`.
- **A deal:** `spectate_end{your_match}` (to a player who was watching), then `match_found` to its two players, then `tournament_update` to every member.
- **A match's end:** `game_over` to its players. Its watchers get `spectated{game_over}`, then `spectate_end{over}`. Then every member gets `tournament_update` with the result. If that completed the round, the next round's gates are already open in it; if it was the final, it carries the champion and standings.
- `tournament_update` is always whole. Apply the newest; never patch one onto another.

### Socket errors
| Code | When |
|---|---|
| `feature_disabled` | `room_start` in a tournament room with `tournaments` off. |
| `room_needs_update` | A socket without `tournaments` connecting while in a tournament room, or sending its `room_start`. |
| `too_few_players` | `room_start` with fewer than 3 members. |
| `already_playing` | `room_start` while a tournament runs here, or with a member in a game elsewhere; `queue_join` from an entrant still in a running tournament. |
| `rules_mismatch` | `room_start` with a member on another version, as for any room. |
| `no_room_cards` | The host has no card. Nothing starts. |
| `cannot_spectate` | `spectate` for a match that is not a live match of the player's own tournament room, or while seated in a live match. |

### What the app does
(`Game/Net/OnlineLobby.Tournament.cs`, `Game/Net/SpectatorSession.cs`, `Game/Net/TournamentBracket.cs`, `Game/UI/TournamentScreens.cs`)
- **The entry:** the online lobby's "Tournament room" shows only while `AppConfig.Tournaments` (the served flag; absent is off), on Android and iOS alike (`PlatformRules.TournamentEntry`). Off, it is not drawn at all: no "Coming soon".
- **Creating:** mode (Freestyle first) and the most players (3 to 8, 8 first). An answer without `kind: "tournament"`, or `400 bad_seats` / `bad_kind` / `403 feature_disabled`, says "Tournaments aren't open yet"; a friendly room made by mistake is left again at once.
- **Pages:** the room (code, share, invite, members with their trophies, the host's START TOURNAMENT once 3 are present) before and between tournaments; the bracket while one runs; the champion's page once, when a final is decided. A newer `room_update` or `tournament_update` redraws the page in place, and only while it is up: it never pulls the player off home, a result or a watched match. The online lobby is the one page it replaces: a new socket (a launch, or a return after leaving online play) lands there before the server has said which room the player is in, and the lobby's buttons would open another room, which withdraws them.
- **The gate:** the bracket's own card has I'M READY and the gate's clock. A gate that opens while the player is elsewhere (watching, reading a result, at home) is called out once in a popup with I'M READY and Bracket.
- **A match of one's own** is an ordinary room match on the table. Its result says "You go through to the semi-final", "Knocked out — watch the rest", the champion's or the runner-up's line, shows no rewards or XP ("TOURNAMENT MATCH"), and its main button is "Back to bracket". Players see how many watch (`watchers`, from the bracket).
- **Watching:** Watch (or the HUD's Switch match) sends `spectate`; the matching `spectate_snapshot` puts the match on the table as a `SpectatorSession`: every seat remote, nobody's view, no striker for anyone, the camera on the first player's side, no countdown. The plate says "Watching A vs B", the count shows, and Bracket (or the pause menu's Stop watching) goes back and sends `spectate_stop`. Frames of a match no longer watched are dropped; a reconnect sends `spectate` again. `spectate_end` `left` and `cannot_spectate` leave the table; `over` lets the watched result show.
- **Leaving** a running tournament the player is still in asks first ("your current or next match is lost by walkover").
- **A stopped tournament** shows why on the room page: a restart says results so far are kept, nobody gets a trophy and the host's card came back, and the host can start again.
- **Voice:** the room's one call, entered on every tournament page, match and watch, and left only with the room (or at home, as for any room).

## Realtime
`GET /ws?token=<access>&platform=android&build=12&rules=2&features=tournaments` opens the WebSocket. Messages follow `core-rs/src/wire.rs`. `rules` is the app's rules version (absent means 1); see [Rules versions](#rules-versions). `features` names what the app can show (absent means none); only a socket naming `tournaments` is sent a tournament room's messages ([Tournament rooms](#tournament-rooms)).
- **Keepalive:** the client sends `ping` every 15 s. The server closes a socket that has been silent for 45 s.
- **Duplicate connections:** a second socket for the same account closes the first with code `4005 replaced`.
- **Reconnecting:** a reconnect within the grace period gets `state_resume` before anything else, unless the app has changed rules version since (then `error{code:"rules_mismatch"}`, and the seat stays away).
- **Close codes:** `4001` the build is below `min_supported_build` (update); `4002` the session expired (sign in again); `4003` the account is restricted; `4004` attestation failed; `4005` replaced by a newer socket; `4006` the server does not play this rules version, reason `{"required": R, "yours": Y}` (update when `Y < R`, try again later when `Y > R`). A socket that fails both the build floor and the rules version gets 4001.
- **Quick match:** `queue_join {mode, players}` takes 2 or 4 players in any mode; there is no three-player queue yet, so 3 answers `error{code:"bad_players"}` ("quick match is for 2 or 4 players; 3 can play Freestyle in a room"). Queues are kept per mode, players and rules version, first come first seated. The match is `kind: "quick"`.
- **`match_found` and `state_resume`** carry:
  - `kind`: `"quick"` (the queue), `"friendly"` (a friendly room) or `"tournament"` (a tournament room's bracket match, which carries the room's `room_code` too). Absent from older servers, where a `room_code` means friendly. A kind the app does not know reads as absent.
  - `rules`: the rules version the server plays the match on. Absent from servers before versions, which play 1. Servers from now on always send both.
- **Three players:** `players` has 3 entries and the state's `config.players` is 3. The left side (seat 3) stays empty; `scores` and `dues` keep four slots, the fourth always 0.

## Differences in the implementation

Verified against the server on `feat/multi-app-platform` by the client's live check.

**Accounts**
- Until the server's account-linking work deploys: no `/auth/link-code` routes, no `apple` provider, no `auth_providers` in Config, no `identities` or `has_progress` on `/me`, and no `restore`. Every sign-in brings back an account waiting to be deleted, as before.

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
- Socket errors can also be `not_host`, `room_not_full`, `bad_players`, `not_playing`, `room_closed` or `internal`, and from the rules-2 server `rules_mismatch`. Tournament rooms add `feature_disabled`, `too_few_players`, `room_needs_update`, `no_room_cards` and `cannot_spectate` ([Socket errors](#socket-errors)).
- A rejected shot gives `turn_over`, `not_yet`, `forfeited` or `not_your_turn`, or one of the rule codes.
- A player who is disconnected when their match ends receives the `game_over` when they reconnect, if they come back within the disconnect grace period. Without that, the client gives up after 8 s and ends the match as `lost_connection`.
