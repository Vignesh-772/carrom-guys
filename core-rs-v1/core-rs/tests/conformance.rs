//! Replays `conformance/v1/corpus.json`, the corpus main had when rules 1 was
//! frozen, and demands identical results.
//!
//! Nothing may ever make this fail: apps already in players' hands play these
//! exact shots, and the server answers them with this crate. If a toolchain
//! upgrade forces an edit here, the edit must leave every hash as it was.

use std::path::PathBuf;

use carrom_core_v1::params::{PARAMS, RULES_VERSION};
use carrom_core_v1::{GameConfig, GameState, Mode, ShotInput, ShotOutcome, apply_shot, state_hash};
use serde_json::Value;

fn corpus() -> Value {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../conformance/v1/corpus.json");
    let text = std::fs::read_to_string(&path).expect("conformance/v1/corpus.json exists");
    serde_json::from_str(&text).expect("the v1 corpus is valid JSON")
}

#[test]
fn this_core_plays_rules_version_one() {
    assert_eq!(
        RULES_VERSION, 1,
        "core-rs-v1 is rules 1 forever; a new version gets its own frozen core"
    );
}

#[test]
fn params_are_still_the_frozen_ones() {
    assert_eq!(
        corpus()["params"],
        serde_json::to_value(PARAMS).unwrap(),
        "rules 1's constants changed: old apps would no longer agree with the server"
    );
}

#[test]
fn the_opening_is_still_the_frozen_one() {
    let doc = corpus();
    let opening = GameState::new(GameConfig::new(Mode::Freestyle, 2));
    assert_eq!(
        doc["opening_hash"].as_str(),
        Some(state_hash(&opening).as_str()),
        "rules 1's opening layout drifted"
    );
    assert_eq!(
        doc["opening_state"],
        serde_json::to_value(&opening).unwrap(),
        "rules 1's opening state JSON drifted"
    );
}

#[test]
fn every_rules_one_shot_replays_exactly() {
    let doc = corpus();
    let mut shots = 0;
    for case in doc["cases"].as_array().expect("cases") {
        let name = case["name"].as_str().unwrap();
        let mode: Mode = serde_json::from_value(case["mode"].clone()).unwrap();
        let players = case["players"].as_u64().unwrap() as u8;
        let mut state = GameState::new(GameConfig::new(mode, players));
        for (i, step) in case["steps"].as_array().unwrap().iter().enumerate() {
            let shot: ShotInput = serde_json::from_value(step["shot"].clone()).unwrap();
            let expected: ShotOutcome = serde_json::from_value(step["outcome"].clone()).unwrap();
            let outcome = apply_shot(&mut state, &shot, |_, _| {}).unwrap_or_else(|e| {
                panic!("{name} shot {i}: rules 1 now rejects ({e}) a shot it used to play")
            });
            assert_eq!(
                outcome, expected,
                "{name} shot {i}: rules 1's outcome changed"
            );
            assert_eq!(
                state_hash(&state),
                step["hash"].as_str().unwrap(),
                "{name} shot {i}: rules 1's state hash changed"
            );
            shots += 1;
        }
        assert_eq!(
            serde_json::to_value(&state).unwrap(),
            case["final_state"],
            "{name}: rules 1's final state changed"
        );
    }
    assert!(
        shots > 100,
        "the v1 corpus should hold a real number of shots"
    );
}
