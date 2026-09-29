# 0004 — The server owns the economy

**Decided:** coins, room cards and skins live on the server. Every change is a
row in an append-only ledger with a unique idempotency key; balances are
checked `>= 0` by the database. Every store product is a *consumable* as far
as Google/Apple know; the server grants what was bought, once per order id,
and claws back refunds from Play's voided-purchase notifications.

**Why:** a client-side wallet is a wallet anyone can edit. Idempotency keys
make retries, duplicate callbacks and replays harmless by construction.
Skins are cosmetic only — no pay-to-win strikers.

**Stake tables** (coin entry, winner takes the pot) are built but behind
`flag_stake_tables`, off, pending legal advice under India's Online Gaming
Act 2025.

**Reverse if:** store-side entitlements become necessary (e.g. a
non-consumable "remove ads" purchase that must restore without an account).
