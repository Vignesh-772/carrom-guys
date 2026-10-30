# 0006 — Rules versions: the server keeps every shipped core

**Decided:** one number, `RULES_VERSION`, names how a shot plays (physics,
constants, rules, opening, Journey stages). Both cores carry it, the corpus
pins it, and the phone sends it on the socket, on REST and in each Journey
claim; absent means 1. The phone only ever runs its own version. The server
links the current core and a frozen copy of every older version still in
players' hands (`core-rs-v1`), and runs each match, queue, room and Journey
claim on its own version's core. Players on different versions never meet.
Owner, 21 October 2026: old apps must keep working.

**Why:** the phone animates every online shot from its own core and the server
replays every Journey claim, so any change to how a shot plays used to split
the two silently: builds 1–5 desynced on 90% of shots after the October piece
change, and their queued Journey wins were refused. A build floor fixes that
only by locking players out, and iOS has no usable build number. With a
version, an update to the physics is a new number the server can serve beside
the old one, and a mismatch is an explicit error instead of coins jumping.

**Why not one core with switches:** an `if version == 1` inside the solver
would have to stay bit-exact with the C# twin for every version at once, and
every later change would risk the old path. A frozen copy is never edited, so
it cannot drift; the cost is a second crate in the server build.

**Consequences:** a change to how a shot plays after a version has shipped is
a bump, and a bump first freezes the current core (CLAUDE.md). Rooms and
queues split by version until old apps update. Message shapes must stay the
same across the versions the server runs, or it needs per-version wire types.
It does not rescue builds 1–5: they send no version either, so the server takes
them for rules 1, whose core (`core-rs-v1`) is the one after the piece change
they missed. Only the build floor or a frozen core chosen by build number
reaches them (docs/api.md, "Rules versions").

**Reverse if:** the frozen cores pile up (retire a version by raising the build
floor once few players remain on it), or the physics moves somewhere both
sides can share one binary.
