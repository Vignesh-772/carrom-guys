# core-rs-v1: rules version 1, frozen

`carrom-core-v1` (lib `carrom_core_v1`) is `core-rs` exactly as main had it at
f8374c5, the core every build released before rules versions existed has
played since the 6 October piece change (b5e36fd; nothing in the core changed
after it). The server links it beside `carrom-core` and plays every match, room
and Journey claim from those apps on it, so they keep working online (owner, 21
October 2026). The phone never runs it: an app only ever plays its own version.
Builds from before the piece change (Android 1–5) play an older core than this
one, and it does not bring them back in step (docs/api.md, "Rules versions").

**Frozen forever.** Never change what it does. Edit it only to keep it
compiling and lint-clean on a newer toolchain, and only so that
`tests/conformance.rs` (the v1 corpus, `conformance/v1/corpus.json`) and the
Journey replay in `src/challenge.rs` still pass untouched.

**Why the folder looks like the repository.** The sources are byte-identical to
main's (only `params.rs` gains `RULES_VERSION = 1`), and they embed their tables
with paths such as `include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/journey.json")`
and read `../conformance/journey_corpus.json` in their own tests. The crate
therefore sits one level down, in `core-rs/`, so those paths land on the frozen
copies here instead of the live files:

- `unity/Assets/Carrom/Resources/Carrom/Data/*.json`: the tables as of f8374c5.
  The Journey stages matter (a v1 claim replays on v1's layouts); the
  progression and career tables only keep the sources compiling. The server
  grants from the live tables, never from these.
- `conformance/journey_corpus.json`, `conformance/progression_corpus.json`: what
  the sources' own tests replay.

The folder builds on its own (no path outside it), so the server's image needs
only `core-rs-v1/` copied next to `core-rs/`. Only `tests/conformance.rs` reaches
outside, to the repository's `conformance/v1/corpus.json`. Its dependency line is
`carrom-core-v1 = { path = "../carrom-guys/core-rs-v1/core-rs", version = "0.1.0" }`.

`examples/` and `tests/story_names.rs` were left out: nothing regenerates v1.
