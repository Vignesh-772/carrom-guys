//! Regenerates `conformance/progression_corpus.json` from the progression and
//! career tables embedded in this crate.
//!
//! The tables are authored (progression.json, career.json, characters.json,
//! story.json); the expectations are generated here, because this crate is
//! the authority the server runs. Two readers pin it:
//!
//!   * `progression::tests::the_committed_corpus_matches_the_tables` — fails
//!     when a table or rule changed and this was not re-run.
//!   * `dotnet/Carrom.Core.Tests` (ProgressionTableTests, CareerTableTests) —
//!     fails when the C# twin disagrees with Rust.
//!
//! Run with: `cargo run --example gen_progression_corpus` (from core-rs/)

use std::path::PathBuf;

use carrom_core::progression::corpus;

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let out = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .canonicalize()?
        .join(corpus::PATH);
    let doc = corpus::build();
    std::fs::write(&out, format!("{}\n", serde_json::to_string_pretty(&doc)?))?;
    let count = |k: &str| doc[k].as_array().map_or(0, Vec::len);
    println!(
        "wrote {} ({} totals, {} mission days, {} game reports, {} career steps) to {}",
        corpus::PATH,
        count("level_for_total_xp"),
        count("missions"),
        count("game_xp"),
        doc["career"]["script"].as_array().map_or(0, Vec::len),
        out.display()
    );
    Ok(())
}
