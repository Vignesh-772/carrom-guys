# 0002 — One server for every vickyapp app

**Decided:** online play, accounts, wallet and purchases run on the ChessMate
server, generalised into a multi-app server at `https://api.vickyapp.in/{app}/v1`.
Carrom is `/carrom/v1`. Each app has its own database on the shared Postgres,
and session tokens carry `aud = <app>`; a token for another app is refused.

**Why a path and not a header:** third parties call us too — AdMob's reward
callback (SSV), Play's purchase notifications (RTDN), the web account-deletion
form — and none of them can add our header. The path also shows in logs, and
Caddy can later route one app to its own machine with no client change.

**Why a database per app:** the platform code (accounts, sessions, config,
deletion) is shared, but no query needs an `app_id` filter, so a forgotten
WHERE clause cannot leak one app's players into another. Deletion, backups
and a future split happen per app.

**Reverse if:** a third app arrives, or chess and carrom need different
deploy cadences — then extract the server into its own repository or give an
app its own instance. The path prefix makes either a routing change.
