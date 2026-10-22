//! carrom-core: the authoritative carrom simulation, rules and wire protocol.
//!
//! Everything here is integer arithmetic. The Unity client carries a C# twin
//! (`unity/Assets/Carrom/Core`) that must produce bit-identical results.
//! `conformance/corpus.json`, generated from this crate by
//! `cargo run --example gen_corpus`, is what holds the two together: a change
//! to any formula here is a change to the C# twin too, and the corpus is how
//! you find out you forgot.

pub mod bracket;
pub mod career;
pub mod challenge;
pub mod fixed;
pub mod hash;
pub mod layout;
pub mod params;
pub mod physics;
pub mod progression;
pub mod rules;
pub mod wire;

pub use hash::state_hash;
pub use rules::{
    GameConfig, GameState, Mode, Queen, ShotError, ShotInput, ShotOutcome, Status, apply_shot,
};
