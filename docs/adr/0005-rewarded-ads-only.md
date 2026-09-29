# 0005 — Rewarded ads only, verified by the server

**Decided:** no banners and no interstitials. Players may choose to watch an
ad for coins or a room card. The client first asks the server for an ad
ticket (the daily cap is enforced there), passes it to AdMob as SSV
`custom_data`, and the reward is credited only when AdMob's signed
server-to-server callback arrives.

**Why:** forced ads in a game of touch and timing wreck the feel. Crediting
on the client's word would let anyone mint coins.

**Reverse if:** revenue needs force it — and then only between games, never
during a turn.
