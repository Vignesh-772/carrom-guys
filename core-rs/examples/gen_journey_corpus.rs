//! Regenerates `conformance/journey_corpus.json`: every Journey stage's
//! solution replayed strike by strike, sequences that deliberately go wrong
//! (a foul, a forbidden pot, a queen left uncovered, running out of strikes,
//! a strike after the end), and two corpus-only stages with fixed layouts
//! for the single-strike and score goals.
//!
//! Like `corpus.json`, the expectations come from this crate, the authority.
//! Two readers pin them: `challenge::tests` in Rust and `ChallengeTests` in
//! the C# twin. Run after any change to the challenge rules or to
//! `journey.json` (and after `journey_tool`, which writes the solutions):
//!
//!   cargo run --release --example gen_journey_corpus   (from core-rs/)

#[allow(dead_code)]
#[path = "journey_tool.rs"]
mod journey_tool;

use std::path::PathBuf;

use carrom_core::ShotInput;
use carrom_core::challenge::{
    self, ChallengeState, ChallengeStatus, FailReason, QueenState, SEAT, Stage, StrikeOutcome,
    state_hash,
};
use carrom_core::layout::{pockets, striker_position, world_to_seat};
use carrom_core::params::PARAMS;
use serde_json::{Value, json};

/// Stages that exist only in the corpus. Unlike the shipped stages, their
/// layouts never move when the Journey is regenerated.
const SYNTHETIC: [(&str, &str); 2] = [
    (
        "single_strike counts the coins of the best strike, never the queen.",
        r#"{"id":"x-1","name":"Double","brief":"Pot two coins with one strike",
            "pieces":[{"kind":"white","x":-22000,"y":22000},{"kind":"white","x":-26000,"y":26000},
                      {"kind":"black","x":22000,"y":22000},{"kind":"black","x":26000,"y":26000}],
            "goal":{"type":"single_strike","count":2},"shots":3,"stars":[3,3,3]}"#,
    ),
    (
        "score adds white 20, black 10 and a covered queen 50.",
        r#"{"id":"x-2","name":"Score","brief":"Score 70 points",
            "pieces":[{"kind":"white","x":-20000,"y":20000},{"kind":"black","x":20000,"y":20000},
                      {"kind":"queen","x":0,"y":5000},{"kind":"white","x":10000,"y":28000},
                      {"kind":"black","x":-12000,"y":-2000}],
            "goal":{"type":"score","points":70},"shots":4,"stars":[4,4,4]}"#,
    ),
];

/// A strike to record: played if legal, recorded as rejected if not.
fn step(state: &mut ChallengeState, shot: ShotInput) -> Value {
    match challenge::apply_shot(state, &shot, |_, _| {}) {
        Ok(outcome) => json!({ "shot": shot, "outcome": outcome, "hash": state_hash(state) }),
        Err(e) => json!({ "shot": shot, "rejected": e.code(), "hash": state_hash(state) }),
    }
}

fn case(name: &str, why: &str, stage: &Stage, shots: &[ShotInput]) -> Value {
    let mut state = ChallengeState::new(stage);
    let start_hash = state_hash(&state);
    let steps: Vec<Value> = shots.iter().map(|&s| step(&mut state, s)).collect();
    let stars = match state.status {
        ChallengeStatus::Won { stars } => stars,
        _ => 0,
    };
    json!({
        "name": name,
        "why": why,
        "stage": stage.id,
        "start_hash": start_hash,
        "steps": steps,
        "final_status": state.status,
        "final_stars": stars,
    })
}

/// Strikes to search for a deliberate outcome, in a fixed order: the stage
/// tool's aims at the coins, then the striker sent straight at each far
/// pocket, then gentle taps from along the baseline.
fn trial_shots(state: &ChallengeState) -> Vec<ShotInput> {
    let mut shots = journey_tool::candidates(state);
    for k in 0..=8 {
        let place = -PARAMS.baseline_half + 2 * PARAMS.baseline_half * k / 8;
        let from = striker_position(SEAT, place);
        for hole in pockets().into_iter().filter(|h| h.y > 0) {
            let local = world_to_seat(SEAT, hole.sub(from));
            for power in [500, 700, 900] {
                shots.push(ShotInput {
                    place,
                    dir_x: local.x / 512,
                    dir_y: local.y / 512,
                    power,
                });
            }
        }
        shots.push(ShotInput {
            place,
            dir_x: 0,
            dir_y: 1000,
            power: 40,
        });
    }
    shots
}

/// The first trial strike from `state` whose outcome passes `want`.
fn find(
    state: &ChallengeState,
    want: impl Fn(&StrikeOutcome, &ChallengeState) -> bool,
) -> Option<ShotInput> {
    trial_shots(state).into_iter().find(|shot| {
        let mut s = state.clone();
        challenge::apply_shot(&mut s, shot, |_, _| {}).is_ok_and(|o| want(&o, &s))
    })
}

fn play(state: &mut ChallengeState, shot: ShotInput) -> ShotInput {
    challenge::apply_shot(state, &shot, |_, _| {}).expect("a found strike is legal");
    shot
}

fn is_miss(o: &StrikeOutcome, _: &ChallengeState) -> bool {
    o.pocketed.is_empty()
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let root = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .canonicalize()?;
    let text = std::fs::read_to_string(journey_tool::journey_path())?;
    let journey = challenge::parse_journey(&text)?;
    journey.check()?;
    let stage = |id: &str| {
        journey
            .stage(id)
            .ok_or_else(|| format!("journey.json has no stage {id}"))
    };

    let mut cases = Vec::new();
    for s in journey.stages() {
        cases.push(case(
            &format!("solution {}", s.id),
            "The stage tool's solution must win, with three stars.",
            s,
            &s.solution,
        ));
    }

    // A foul that sinks a coin: the coin comes back and the foul counts.
    let s = stage("1-2")?;
    let fresh = ChallengeState::new(s);
    let foul = find(&fresh, |o, _| o.foul && o.pocketed.len() > 1)
        .or_else(|| find(&fresh, |o, _| o.foul))
        .ok_or("no foul found on 1-2")?;
    cases.push(case(
        "foul 1-2",
        "A pocketed striker returns whatever fell to the centre and counts a foul.",
        s,
        &[foul],
    ));

    // A clean strike that sinks a forbidden white fails the stage at once,
    // and the strike after it is refused.
    let forbidden = find(&fresh, |_, after| {
        after.status
            == (ChallengeStatus::Failed {
                reason: FailReason::Forbidden,
            })
    })
    .ok_or("no forbidden pot found on 1-2")?;
    cases.push(case(
        "forbidden 1-2",
        "A white falling on a clean strike fails a stage that forbids whites; nothing may follow.",
        s,
        &[forbidden, s.solution[0]],
    ));

    // Misses until the strike limit, then one more.
    let s = stage("1-1")?;
    let mut state = ChallengeState::new(s);
    let mut misses = Vec::new();
    while state.status == ChallengeStatus::Playing {
        let miss = find(&state, is_miss).ok_or("no miss found on 1-1")?;
        misses.push(play(&mut state, miss));
    }
    misses.push(s.solution[0]);
    cases.push(case(
        "out of shots 1-1",
        "Strikes that sink nothing use up the limit and fail the stage; a strike after that is refused.",
        s,
        &misses,
    ));

    // The queen alone goes pending; a strike that sinks nothing returns it.
    // Then the queen alone again, and a foul, which returns it too.
    let s = stage("1-3")?;
    let mut state = ChallengeState::new(s);
    let queen_alone =
        |o: &StrikeOutcome, after: &ChallengeState| !o.foul && after.queen == QueenState::Pending;
    let mut strikes = Vec::new();
    let first = find(&state, queen_alone).ok_or("no lone queen found on 1-3")?;
    strikes.push(play(&mut state, first));
    let miss = find(&state, is_miss).ok_or("no miss found on 1-3")?;
    strikes.push(play(&mut state, miss));
    if let Some(again) = find(&state, queen_alone) {
        strikes.push(play(&mut state, again));
        if let Some(foul) = find(&state, |o, _| o.foul) {
            strikes.push(play(&mut state, foul));
        }
    }
    cases.push(case(
        "queen returned 1-3",
        "A queen that falls alone waits for cover; a strike without a coin, or a foul, puts it back.",
        s,
        &strikes,
    ));

    // Two fixed layouts for the single-strike and score goals. Their stage
    // travels inside the case.
    for (why, def) in SYNTHETIC {
        let stage: Stage = serde_json::from_str(def)?;
        stage.check()?;
        let line = journey_tool::solve(&stage)
            .ok_or_else(|| format!("synthetic stage {} has no solution", stage.id))?;
        let mut c = case(&format!("synthetic {}", stage.id), why, &stage, &line);
        c["stage_def"] = serde_json::to_value(&stage)?;
        cases.push(c);
    }

    // A slow direct nudge that sinks a coin and records no striker event at
    // all (the contact is under min_event_speed): it is not a cushion pot.
    let nudge: Stage = serde_json::from_str(
        r#"{"id":"x-3","name":"Nudge","brief":"Pot a coin off a cushion",
            "pieces":[{"kind":"white","x":32254,"y":32254}],
            "goal":{"type":"cushion_pot","count":1},"shots":3,"stars":[1,2,3]}"#,
    )?;
    nudge.check()?;
    // The same nudge as challenge.rs's slow-pot test.
    let slow = ShotInput {
        place: 13_529_600,
        dir_x: 281_640,
        dir_y: 600_000,
        power: 277,
    };
    let mut c = case(
        "synthetic x-3",
        "No striker Cushion event before its first piece means no cushion pot, even when the contact was too slow to record a Hit.",
        &nudge,
        &[slow],
    );
    c["stage_def"] = serde_json::to_value(&nudge)?;
    cases.push(c);

    // Values no absolute value can hold are refused like any other out of
    // range, and the stage plays on.
    let s = stage("1-1")?;
    let ok = s.solution[0];
    cases.push(case(
        "extreme values 1-1",
        "place and dir_x of i64::MIN or i64::MAX are refused (abs() would wrap or throw), then the solution still wins.",
        s,
        &[
            ShotInput {
                place: i64::MIN,
                ..ok
            },
            ShotInput {
                dir_x: i64::MIN,
                ..ok
            },
            ShotInput {
                dir_x: i64::MAX,
                ..ok
            },
            ShotInput {
                dir_y: i64::MIN,
                ..ok
            },
            ok,
        ],
    ));

    let doc = json!({
        "generated_by": "cd core-rs && cargo run --release --example gen_journey_corpus",
        "authority": "carrom-core (Rust). The C# twin must match every hash and every outcome exactly.",
        "journey_version": journey.version,
        "cases": cases,
    });
    let out = root.join("conformance/journey_corpus.json");
    std::fs::write(&out, format!("{}\n", serde_json::to_string_pretty(&doc)?))?;
    println!("wrote {} cases to {}", cases.len(), out.display());
    Ok(())
}
