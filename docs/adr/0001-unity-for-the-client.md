# 0001 — Unity (URP) for the client

**Decided:** the game client is Unity 6 LTS with the Universal Render Pipeline,
Android first, iOS from the same project later.

**Why:** the board is the product. ChessMate chose Flutter because it is mostly
lists and forms, and its ADR 0001 named "a 3D board as core differentiator" as
the reason to reopen that. Carrom is that case: lit wood, lacquer, shadows,
physics you can feel. Unity gives mobile-grade 3D, IL2CPP performance, and one
project for Android and iOS.

**Consequences:** the simulation that must agree with the server is written
twice (see 0003). Unity needs a licence to build (Unity Personal is free under
the revenue threshold); `tool/check.sh` covers what can be verified without one.

**Reverse if:** Unity licensing or runtime fees change for the worse, or the
game's visual ambition drops to something a 2D renderer would carry.
