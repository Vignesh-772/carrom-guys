# Carrom Guys admin dashboard

A static page on Firebase Hosting, at <https://carrom-guys-admin.web.app>. It
calls the server's `https://api.vickyapp.in/carrom/v1/admin/*` with the
`x-admin-token` header (docs/api.md, Admin). The server answers it only from
the origins in `CARROM_ADMIN_ORIGINS`, and `GET /carrom/v1/admin` redirects
here.

The **Server config** tab edits the rules the server plays by (room cards,
prices, payouts, timers, feature flags), drawn from the document itself so a
field the server adds appears without a page change. A save sends the whole
document with the version it was loaded at; if someone saved in between, the
server refuses it and the page says to reload. The app's own settings are not
here: they are Firebase Remote Config (`remoteconfig/`).

## Deploy

```sh
cd admin
firebase deploy --only hosting --project carrom-guys
```

`firebase.json` names the hosting site (`carrom-guys-admin`) and the headers:
a CSP that lets the page reach only `https://api.vickyapp.in`, no framing,
`noindex` and `no-store`. Because the CSP is strict, the page has no inline
script, style or handlers: keep it that way when editing `public/`.

## Testing against another server

`?api=` overrides the API base. It takes a host (`http://localhost:8080`), a
`.../carrom/v1` root, or the `.../admin` base itself. The deployed page's CSP
still blocks anything but production, so serve the folder locally instead:

```sh
python3 -m http.server 5000 -d admin/public
# open http://localhost:5000/?api=http://localhost:8080
# and start the server with CARROM_ADMIN_ORIGINS=http://localhost:5000
```
