# The app's Remote Config

Firebase Remote Config for **the app's own settings only**: the client template
of the `carrom-guys` project, read by `ClientConfig.cs` through
`RemoteConfig.androidlib`. Links, the invite text, the computer's ladder and
names, lobby tips, the frame rates (busy and idle), the cut-offs Auto uses to
put a phone on the Low, Medium or High graphics tier, whether a launch signs in
with Play Games on its own, the AdMob units rewarded ads load from, one per
platform (`admob_rewarded_unit_android`, `admob_rewarded_unit_ios`;
`docs/ads-setup.md`), whether the iPhone app offers room voice (`voice_ios`),
the App Store page the update screen opens (`app_store_url`), and telemetry's
switches (`analytics_enabled`, `perf_sample_percent`, `nonfatal_session_cap`,
docs/analytics.md).

Only the Android app fetches it today. The iPhone app has no Firebase yet, so
it plays by the compiled defaults: `voice_ios`, `app_store_url` and
`admob_rewarded_unit_ios` reach iPhones once the iOS app fetches Remote Config
(until then the iPhone loads the owner's iOS unit compiled into the build, and
the server's `rewarded_ads` flag is the remote off switch for its ads). Until then the server's `voice`
flag is the remote off switch for room voice, on both platforms.

Nothing the server enforces goes here. Room cards, prices, payouts, timers and
feature flags are the server's config, edited on the admin dashboard
(<https://carrom-guys-admin.web.app>, Server config).

## Publish

```sh
cd remoteconfig
firebase deploy --only remoteconfig --project carrom-guys
```

`remoteconfig.template.json` has every parameter the app reads, at the app's
compiled defaults, so publishing it as it stands changes nothing. Edit values in
the console for day-to-day changes; edit this file (and `ClientConfig.cs`) to
add a parameter or change a default. `ClientConfigTests` fails until the two
agree and every value parses.

A phone fetches at most hourly (a development build at every launch) and uses
what it fetched at once; the frame rates change on the spot, the tier
cut-offs and render widths from the next launch. A value the app cannot use (a
link that is not https, an invite without `{code}`, a ladder of six steps) is
refused on its own and logged, and the app keeps its default for that one
setting.
