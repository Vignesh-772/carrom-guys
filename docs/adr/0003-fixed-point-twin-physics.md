# 0003 — Fixed-point physics, implemented twice, proven equal by a corpus

**Decided:** the carrom simulation and rules exist in Rust (`core-rs`, the
authority the server runs) and in C# (`Carrom.Core`, what the phone runs). Both
are integer-only. `conformance/corpus.json`, generated from Rust, must replay
bit-for-bit in C#.

**Why:** the server decides every online shot, and every phone replays it to
draw it. They must agree to the unit or the animation and the truth diverge.
Floats cannot promise that across ARM64 IL2CPP (which may fuse multiply-adds)
and x86-64 Rust. Integers can. This is ChessMate's ADR 0003 pattern — two
implementations kept honest by a generated corpus — rather than a native bridge.

**Why not a native Rust plugin in Unity:** Unity cannot unload native plugins
in the editor (every core change would mean an editor restart), IL2CPP iOS
needs static linking, and a native crash takes the app down with it.

**Reverse if:** keeping the twins in step costs more than shipping core-rs as
a native plugin — for example if the rules grow far beyond what they are now.
