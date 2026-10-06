# Play Console declarations (draft answers)

These are what the app and server do today. Re-check each before submitting —
especially once the real AdMob and Firebase SDKs are in (they add their own
data collection).

## App access
All functionality is available without special access: offline play needs no
account, and online play creates a guest account automatically. No reviewer
credentials needed.

## Ads
**Yes, the app contains ads** — opt-in rewarded ads only (AdMob). No banners, no
interstitials.

## Content rating (IARC questionnaire)
- Violence, fear, sexuality, language, drugs: none.
- Gambling: **no real-money gambling; no simulated casino games.** Coins cannot be
  cashed out. (Stake tables are off. If ever enabled, re-answer: coins can be
  bought, and staking them could count as simulated gambling.)
- User interaction: **yes** — players interact online: preset emotes, and
  **voice chat** with the other players in a private room (no free text).
  Voice is off for the under-13 bracket, the mic starts off, and any player can
  be muted.
- Shares location: no. Digital purchases: **yes**.

## Target audience
13 and over (not designed for children). Do not opt into the Families
programme.

## Data safety
| Data type | Collected | Shared | Purpose | Optional? |
|---|---|---|---|---|
| User IDs (account id, guest device id) | Yes | No | App functionality, account management | Required for online |
| Name (display name) | Yes | No (shown to opponents in-app) | App functionality | Required for online |
| Email / Google account id (if linked) | Yes | No | Account management | Optional |
| Purchase history | Yes | No | App functionality (granting purchases) | — |
| App interactions (games played) | Yes | No | App functionality, analytics | — |
| Crash logs, diagnostics | Yes (Firebase) | No | App functionality | — |
| Device or other IDs (advertising ID) | Yes (AdMob) | Yes (AdMob) | Advertising | — |
| Device or other IDs (Firebase installation ID, for Remote Config) | Yes (Firebase) | No | App functionality | — |
| Audio: voice (room voice chat) | No — relayed live through LiveKit to the room, never stored (ephemeral processing) | No | — | Optional (mic off until turned on) |
| Approximate location (IP, by AdMob) | Yes (AdMob) | Yes (AdMob) | Advertising, fraud prevention | — |

- Data is encrypted in transit: **yes** (HTTPS/WSS only).
- Users can request deletion: **yes** — in-app and at https://carrom.vickyapp.in/delete-account.

## Account deletion URL
https://carrom.vickyapp.in/delete-account

## Closed testing (personal account: 12+ testers, 14 consecutive days)
Start as soon as the first offline-playable build is uploaded. Use a Google
Group as the tester list so ChessMate's testers can be added in one step;
testers must stay opted in for the whole 14 days.
