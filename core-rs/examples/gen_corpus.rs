//! Regenerates `conformance/corpus.json` from `conformance/shots.json`.
//!
//! The inputs are authored; the expectations are generated from this crate,
//! which is the authority (the server runs it). Two readers pin it:
//!
//!   * `core-rs/tests/conformance.rs` — catches a Rust change that quietly
//!     moves where a coin stops.
//!   * `dotnet/Carrom.Core.Tests` — catches the C# twin drifting from Rust.
//!
//! Seeded cases are expanded here into explicit shots, so readers need no
//! random number generator of their own.
//!
//! Run with: `cargo run --example gen_corpus` (from core-rs/)

use std::path::PathBuf;

use carrom_core::fixed::V2;
use carrom_core::layout::{BODY_COUNT, striker_position, world_to_seat};
use carrom_core::params::{PARAMS, RULES_VERSION};
use carrom_core::rules::DIR_LIMIT;
use carrom_core::{GameConfig, GameState, Mode, ShotInput, Status, apply_shot, state_hash};
use serde_json::{Value, json};

/// PCG-style LCG. Only the generator uses it; its outputs are written out.
struct Lcg(u64);

impl Lcg {
    fn next(&mut self) -> u64 {
        self.0 = self
            .0
            .wrapping_mul(6_364_136_223_846_793_005)
            .wrapping_add(1_442_695_040_888_963_407);
        self.0 >> 33
    }

    fn range(&mut self, lo: i64, hi: i64) -> i64 {
        lo + (self.next() % ((hi - lo + 1) as u64)) as i64
    }
}

/// A plausible shot: a legal placement, aimed near a real coin.
fn seeded_shot(state: &GameState, rng: &mut Lcg) -> ShotInput {
    let seat = state.seat_of(state.turn);
    for _ in 0..64 {
        let place = rng.range(-PARAMS.baseline_half, PARAMS.baseline_half);
        if state.check_placement(place).is_err() {
            continue;
        }
        let targets: Vec<usize> = (1..BODY_COUNT)
            .filter(|&id| state.pieces[id].on_board)
            .collect();
        if targets.is_empty() {
            break;
        }
        let t = targets[rng.range(0, targets.len() as i64 - 1) as usize];
        let aim = V2::new(state.pieces[t].x, state.pieces[t].y).sub(striker_position(seat, place));
        let local = world_to_seat(seat, aim);
        let (mut dx, dy) = (local.x / 1024, local.y / 1024);
        if dy <= 0 {
            continue;
        }
        dx += rng.range(-(dy / 12) - 1, dy / 12 + 1);
        if dx.abs() > DIR_LIMIT || dy > DIR_LIMIT {
            continue;
        }
        let power = rng.range(250, 1000) as i32;
        return ShotInput {
            place,
            dir_x: dx,
            dir_y: dy,
            power,
        };
    }
    // Nothing aimable: a gentle straight shot from the first legal spot.
    let place = (-8..=8)
        .map(|k| k * PARAMS.baseline_half / 8)
        .find(|&p| state.check_placement(p).is_ok())
        .unwrap_or(0);
    ShotInput {
        place,
        dir_x: 0,
        dir_y: 1000,
        power: 600,
    }
}

/// Authored multi-shot cases cannot know where earlier shots leave the coins,
/// so a placement that lands on a coin slides toward the centre until legal,
/// and on past it when a coin sits there (from the centre itself, to the
/// right). The corpus records the shot actually played.
fn legalize(state: &GameState, mut shot: ShotInput) -> ShotInput {
    let step = if shot.place > 0 {
        -PARAMS.pitch / 4
    } else {
        PARAMS.pitch / 4
    };
    for _ in 0..64 {
        if state.check_placement(shot.place).is_ok() {
            return shot;
        }
        shot.place += step;
    }
    shot
}

fn mode_of(v: &Value) -> Result<Mode, Box<dyn std::error::Error>> {
    Ok(serde_json::from_value(v.clone())?)
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let root = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .canonicalize()?;
    let inputs: Vec<Value> = serde_json::from_str(&std::fs::read_to_string(
        root.join("conformance/shots.json"),
    )?)?;

    let mut cases = Vec::new();
    let mut total_shots = 0;
    for case in &inputs {
        let name = case["name"].as_str().ok_or("case is missing `name`")?;
        let mode = mode_of(&case["mode"])?;
        let players = case["players"]
            .as_u64()
            .ok_or("case is missing `players`")? as u8;
        let mut state = GameState::new(GameConfig::new(mode, players));

        let shots: Vec<Option<ShotInput>> = if let Some(list) = case["shots"].as_array() {
            list.iter()
                .map(|s| serde_json::from_value(s.clone()).map(Some))
                .collect::<Result<_, _>>()?
        } else {
            let n = case["shots_count"]
                .as_u64()
                .ok_or("seeded case needs `shots_count`")?;
            vec![None; n as usize]
        };
        let mut rng = Lcg(case["seed"].as_u64().unwrap_or(0));

        let mut steps = Vec::new();
        for authored in shots {
            if state.status != Status::Playing {
                break;
            }
            let shot = match authored {
                Some(s) => legalize(&state, s),
                None => seeded_shot(&state, &mut rng),
            };
            let outcome = apply_shot(&mut state, &shot, |_, _| {})
                .map_err(|e| format!("{name}: shot {} rejected: {e}", steps.len()))?;
            steps.push(json!({ "shot": shot, "outcome": outcome, "hash": state_hash(&state) }));
        }
        total_shots += steps.len();
        cases.push(json!({
            "name": name,
            "why": case["why"],
            "mode": case["mode"],
            "players": players,
            "steps": steps,
            "final_state": state,
        }));
    }

    let opening = GameState::new(GameConfig::new(Mode::Freestyle, 2));
    let doc = json!({
        "generated_by": "cd core-rs && cargo run --example gen_corpus",
        "authority": "carrom-core (Rust). The C# twin must match every hash and every outcome exactly.",
        "rules_version": RULES_VERSION,
        "params": PARAMS,
        "opening_hash": state_hash(&opening),
        "opening_state": opening,
        "cases": cases,
    });
    let out = root.join("conformance/corpus.json");
    std::fs::write(&out, format!("{}\n", serde_json::to_string_pretty(&doc)?))?;
    println!(
        "wrote {} cases ({total_shots} shots) to {}",
        cases.len(),
        out.display()
    );
    Ok(())
}
