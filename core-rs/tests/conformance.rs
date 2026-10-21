//! Replays `conformance/corpus.json` and demands identical results.
//!
//! A failure here means a change moved where coins stop or what a shot
//! means. If that was intended, regenerate the corpus
//! (`cargo run --example gen_corpus`) and port the change to the C# twin —
//! its own conformance test will fail until you do.

use std::path::PathBuf;

use carrom_core::params::{PARAMS, RULES_VERSION};
use carrom_core::{GameConfig, GameState, Mode, ShotInput, ShotOutcome, apply_shot, state_hash};
use serde_json::Value;

fn repo() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("..")
}

fn read(relative: &str) -> Option<Value> {
    let text = std::fs::read_to_string(repo().join(relative)).ok()?;
    Some(serde_json::from_str(&text).unwrap_or_else(|e| panic!("{relative} is not JSON: {e}")))
}

fn corpus() -> Value {
    read("conformance/corpus.json")
        .expect("corpus.json exists — run `cargo run --example gen_corpus`")
}

/// `conformance/v{n}/corpus.json`, the corpus of a rules version that shipped.
fn frozen_corpus(version: u32) -> Option<Value> {
    read(&format!("conformance/v{version}/corpus.json"))
}

/// Every case of `frozen` must still be in `now`, unchanged. New cases may be
/// authored after a version ships; old ones must keep playing as they did.
fn assert_frozen_cases_unchanged(frozen: &Value, now: &Value, file: &str) {
    let cases = now["cases"].as_array().expect("cases");
    for case in frozen["cases"].as_array().expect("frozen cases") {
        let name = case["name"].as_str().expect("name");
        let current = cases.iter().find(|c| c["name"] == case["name"]);
        assert_eq!(
            current,
            Some(case),
            "rules {RULES_VERSION} has shipped and is frozen, but {file} case {name} now plays \
             differently: bump RULES_VERSION and freeze this core first (CLAUDE.md)"
        );
    }
}

#[test]
fn params_match_the_corpus() {
    assert_eq!(
        corpus()["params"],
        serde_json::to_value(PARAMS).unwrap(),
        "PARAMS changed without regenerating the corpus"
    );
}

#[test]
fn the_rules_version_matches_the_corpus() {
    assert_eq!(
        corpus()["rules_version"].as_u64(),
        Some(u64::from(RULES_VERSION)),
        "RULES_VERSION changed without regenerating the corpus"
    );
}

#[test]
fn every_older_rules_version_is_frozen_for_the_server() {
    // Apps already installed keep playing online on the version they shipped
    // with (owner, 21 October 2026), so the server links every older core.
    for version in 1..RULES_VERSION {
        assert!(
            frozen_corpus(version).is_some(),
            "rules {version} shipped, so conformance/v{version}/corpus.json must keep its corpus"
        );
        assert!(
            repo()
                .join(format!("core-rs-v{version}/core-rs/Cargo.toml"))
                .is_file(),
            "rules {version} shipped, so core-rs-v{version} must keep its core for the server"
        );
    }
}

#[test]
fn a_frozen_rules_version_never_changes() {
    // Freezing the current version (copying the corpora to conformance/v{n}/)
    // is what marks it shipped. From then on any change to how a shot or a
    // stage plays must come with a new RULES_VERSION, or old apps would
    // replay it apart from the server.
    assert!(
        frozen_corpus(RULES_VERSION + 1).is_none(),
        "conformance/v{} is frozen, but RULES_VERSION is still {RULES_VERSION}",
        RULES_VERSION + 1
    );
    let Some(frozen) = frozen_corpus(RULES_VERSION) else {
        return;
    };
    let now = corpus();
    for field in ["params", "opening_hash"] {
        assert_eq!(
            frozen[field], now[field],
            "rules {RULES_VERSION} has shipped and is frozen, but `{field}` changed: bump \
             RULES_VERSION and freeze this core first (CLAUDE.md)"
        );
    }
    assert_frozen_cases_unchanged(&frozen, &now, "corpus.json");
    if let Some(frozen) = read(&format!("conformance/v{RULES_VERSION}/journey_corpus.json")) {
        let now = read("conformance/journey_corpus.json").expect("journey_corpus.json exists");
        assert_frozen_cases_unchanged(&frozen, &now, "journey_corpus.json");
    }
}

#[test]
fn opening_matches_the_corpus() {
    let doc = corpus();
    let opening = GameState::new(GameConfig::new(Mode::Freestyle, 2));
    assert_eq!(
        doc["opening_hash"].as_str(),
        Some(state_hash(&opening).as_str()),
        "opening layout drifted"
    );
}

#[test]
fn every_recorded_shot_replays_exactly() {
    let doc = corpus();
    for case in doc["cases"].as_array().expect("cases") {
        let name = case["name"].as_str().unwrap();
        let mode: Mode = serde_json::from_value(case["mode"].clone()).unwrap();
        let players = case["players"].as_u64().unwrap() as u8;
        let mut state = GameState::new(GameConfig::new(mode, players));
        for (i, step) in case["steps"].as_array().unwrap().iter().enumerate() {
            let shot: ShotInput = serde_json::from_value(step["shot"].clone()).unwrap();
            let expected: ShotOutcome = serde_json::from_value(step["outcome"].clone()).unwrap();
            let outcome = apply_shot(&mut state, &shot, |_, _| {}).unwrap_or_else(|e| {
                panic!("{name} shot {i}: rejected ({e}) but the corpus played it")
            });
            assert_eq!(
                outcome, expected,
                "{name} shot {i}: outcome differs from the corpus"
            );
            assert_eq!(
                state_hash(&state),
                step["hash"].as_str().unwrap(),
                "{name} shot {i}: state hash differs from the corpus"
            );
        }
        assert_eq!(
            serde_json::to_value(&state).unwrap(),
            case["final_state"],
            "{name}: final state differs from the corpus"
        );
    }
}
