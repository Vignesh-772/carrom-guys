//! Replays `conformance/corpus.json` and demands identical results.
//!
//! A failure here means a change moved where coins stop or what a shot
//! means. If that was intended, regenerate the corpus
//! (`cargo run --example gen_corpus`) and port the change to the C# twin —
//! its own conformance test will fail until you do.

use std::path::PathBuf;

use carrom_core::params::PARAMS;
use carrom_core::{GameConfig, GameState, Mode, ShotInput, ShotOutcome, apply_shot, state_hash};
use serde_json::Value;

fn corpus() -> Value {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../conformance/corpus.json");
    let text = std::fs::read_to_string(&path)
        .expect("corpus.json exists — run `cargo run --example gen_corpus`");
    serde_json::from_str(&text).expect("corpus.json is valid JSON")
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
