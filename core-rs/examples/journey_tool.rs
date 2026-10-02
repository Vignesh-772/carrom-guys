//! The Journey stage tool: finds a solution for every stage in
//! `unity/Assets/Carrom/Resources/Carrom/Data/journey.json` and writes back
//! its `solution`, `par` and `stars` (`[best, best + 1, shots]`). Those
//! fields are never hand-edited; author the layout, goal and strike limit and
//! run this.
//!
//! The search proposes strikes the way the computer opponent does
//! (`Carrom.Core/ShotPlanner.cs`): from a sweep of baseline placements, aim
//! the striker at the "ghost" spot behind a coin that sends it to a pocket —
//! straight, or banked off a side or top cushion — over a sweep of powers.
//! It goes breadth first, one strike deeper at a time, keeping the most
//! promising boards, up to the stage's strike limit. Floats only pick
//! candidates; every candidate is played by the integer core, which alone
//! says whether the stage is won.
//!
//! Run with: `cargo run --release --example journey_tool [stage-id ...]`
//! (from core-rs/). With no ids, every stage is solved.

use std::collections::HashSet;
use std::path::PathBuf;

use carrom_core::ShotInput;
use carrom_core::challenge::{
    self, ChallengeState, ChallengeStatus, Goal, Journey, QueenState, SEAT, Stage, state_hash,
};
use carrom_core::fixed::V2;
use carrom_core::layout::{BODY_COUNT, QUEEN, pockets, striker_position, world_to_seat};
use carrom_core::params::PARAMS;
use carrom_core::rules::{DIR_LIMIT, MAX_POWER};

/// Baseline placements tried, evenly spaced from end to end.
const PLACEMENTS: i64 = 15;
/// Boards carried from one depth to the next.
const BEAM: usize = 24;
/// Multiples of the estimated power tried for every aim.
const POWER_SWEEP: [f64; 4] = [0.8, 1.0, 1.3, 1.7];

pub fn journey_path() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../unity/Assets/Carrom/Resources/Carrom/Data/journey.json")
}

#[derive(Clone, Copy)]
struct P {
    x: f64,
    y: f64,
}

impl P {
    fn of(v: V2) -> Self {
        Self {
            x: v.x as f64,
            y: v.y as f64,
        }
    }
    fn sub(self, o: P) -> P {
        P {
            x: self.x - o.x,
            y: self.y - o.y,
        }
    }
    fn len(self) -> f64 {
        self.x.hypot(self.y)
    }
}

/// Candidate strikes from this board, in a fixed order.
pub fn candidates(state: &ChallengeState) -> Vec<ShotInput> {
    let contact = (PARAMS.striker_radius + PARAMS.coin_radius) as f64;
    // Where the striker's centre turns at each cushion it can bank off.
    let wall = (PARAMS.board_half - PARAMS.striker_radius) as f64;
    let e = PARAMS.e_cushion as f64 / 65_536.0;
    let targets: Vec<usize> = (1..BODY_COUNT)
        .filter(|&id| state.pieces[id].on_board)
        .collect();
    let mut seen = HashSet::new();
    let mut out = Vec::new();

    for k in 0..PLACEMENTS {
        let place = -PARAMS.baseline_half + 2 * PARAMS.baseline_half * k / (PLACEMENTS - 1);
        if state.check_placement(place).is_err() {
            continue;
        }
        let s = P::of(striker_position(SEAT, place));
        for &t in &targets {
            let tp = P::of(V2::new(state.pieces[t].x, state.pieces[t].y));
            for hole in pockets() {
                let to_hole = P::of(hole).sub(tp);
                let to_pocket = to_hole.len();
                if to_pocket < 1.0 {
                    continue;
                }
                let u = P {
                    x: to_hole.x / to_pocket,
                    y: to_hole.y / to_pocket,
                };
                let g = P {
                    x: tp.x - u.x * contact,
                    y: tp.y - u.y * contact,
                };
                // Straight at the ghost, then via each cushion. A cushion
                // keeps the along-wall speed and returns e of the rest, so
                // the turning point splits the path in the ratio that makes
                // the outgoing leg meet the ghost.
                let mut aims = vec![g];
                if g.x > -wall && s.x > -wall {
                    let (a, b) = (g.x + wall, e * (s.x + wall));
                    aims.push(P {
                        x: -wall,
                        y: (b * g.y + a * s.y) / (a + b),
                    });
                }
                if g.x < wall && s.x < wall {
                    let (a, b) = (wall - g.x, e * (wall - s.x));
                    aims.push(P {
                        x: wall,
                        y: (b * g.y + a * s.y) / (a + b),
                    });
                }
                if g.y < wall {
                    let (a, b) = (wall - g.y, e * (wall - s.y));
                    aims.push(P {
                        x: (b * g.x + a * s.x) / (a + b),
                        y: wall,
                    });
                }
                for (i, aim) in aims.into_iter().enumerate() {
                    let first_leg = aim.sub(s);
                    let travel = first_leg.len() + if i == 0 { 0.0 } else { g.sub(aim).len() };
                    // The striker's direction as it reaches the ghost.
                    let arrive = if i == 0 { first_leg } else { g.sub(aim) };
                    let cut = (arrive.x * u.x + arrive.y * u.y) / arrive.len().max(1.0);
                    if cut < 0.3 {
                        continue;
                    }
                    let local =
                        world_to_seat(SEAT, V2::new(first_leg.x as i64, first_leg.y as i64));
                    let (dir_x, dir_y) = (local.x / 512, local.y / 512);
                    if dir_y <= 0 || dir_x.abs() > DIR_LIMIT || dir_y > DIR_LIMIT {
                        continue;
                    }
                    let estimate = power_for(travel, to_pocket, cut, i > 0);
                    for m in POWER_SWEEP {
                        let power = ((estimate * m).round() as i32).clamp(60, MAX_POWER);
                        let shot = ShotInput {
                            place,
                            dir_x,
                            dir_y,
                            power,
                        };
                        if seen.insert((place, dir_x, dir_y, power)) {
                            out.push(shot);
                        }
                    }
                }
            }
        }
    }
    out
}

/// Power that gets the coin to the pocket: the striker must still be moving
/// fast enough at the ghost after sliding (and, for a bank, losing speed to
/// the cushion). ShotPlanner.PowerFor, with a crude allowance for the bank.
fn power_for(travel: f64, to_pocket: f64, cut: f64, banked: bool) -> f64 {
    let decel = PARAMS.friction as f64;
    let coin_speed = (2.0 * decel * to_pocket).sqrt() * 1.25 + 2.0 * decel;
    let restitution = PARAMS.e_piece as f64 / 65_536.0;
    let (ms, mc) = (PARAMS.striker_mass as f64, PARAMS.coin_mass as f64);
    let transfer = (1.0 + restitution) * ms / (ms + mc);
    let mut impact = coin_speed / (cut * transfer).max(0.3);
    if banked {
        impact /= 0.8;
    }
    let launch = (impact * impact + 2.0 * decel * travel).sqrt();
    launch / PARAMS.max_speed as f64 * f64::from(MAX_POWER)
}

/// How promising an unfinished board is, for keeping it in the beam.
fn promise(s: &ChallengeState) -> (u32, u32, i64, u32) {
    let (have, _) = s.progress();
    let pending =
        u32::from(matches!(s.stage.goal, Goal::QueenCover) && s.queen == QueenState::Pending);
    let coins_left = (1..QUEEN).filter(|&id| s.pieces[id].on_board).count() as u32;
    // For pocket goals fewer coins left is progress; for the others, coins
    // left are chances still to come.
    let pocket_goal = matches!(
        s.stage.goal,
        Goal::PocketAll { .. } | Goal::PocketCount { .. }
    );
    let spare = if pocket_goal { 0 } else { coins_left };
    (have, pending, -(i64::from(s.fouls)), spare)
}

/// Play every candidate from `state`, using every core.
fn expand(state: &ChallengeState) -> Vec<(ShotInput, ChallengeState)> {
    let shots = candidates(state);
    let threads = std::thread::available_parallelism().map_or(4, |n| n.get());
    let chunk = shots.len().div_ceil(threads).max(1);
    std::thread::scope(|scope| {
        let handles: Vec<_> = shots
            .chunks(chunk)
            .map(|part| {
                scope.spawn(move || {
                    part.iter()
                        .filter_map(|shot| {
                            let mut next = state.clone();
                            challenge::apply_shot(&mut next, shot, |_, _| {})
                                .ok()
                                .map(|_| (*shot, next))
                        })
                        .collect::<Vec<_>>()
                })
            })
            .collect();
        handles
            .into_iter()
            .flat_map(|h| h.join().expect("search thread"))
            .collect()
    })
}

/// The shortest winning strikes the search finds, preferring a clean win.
pub fn solve(stage: &Stage) -> Option<Vec<ShotInput>> {
    let mut layer = vec![(Vec::new(), ChallengeState::new(stage))];
    for _depth in 1..=stage.shots {
        let mut next = Vec::new();
        let mut seen = HashSet::new();
        let mut fallback = None;
        for (path, state) in &layer {
            for (shot, after) in expand(state) {
                let mut line: Vec<ShotInput> = path.clone();
                line.push(shot);
                match after.status {
                    ChallengeStatus::Won { stars: 3 } => return Some(line),
                    ChallengeStatus::Won { .. } => {
                        fallback.get_or_insert(line);
                    }
                    ChallengeStatus::Failed { .. } => {}
                    ChallengeStatus::Playing => {
                        if seen.insert(state_hash(&after)) {
                            next.push((line, after));
                        }
                    }
                }
            }
        }
        if fallback.is_some() {
            return fallback;
        }
        // Stable: equally promising boards keep their candidate order.
        next.sort_by_key(|(_, s)| std::cmp::Reverse(promise(s)));
        next.truncate(BEAM);
        layer = next;
    }
    None
}

/// The file layout: one piece, goal and strike per line.
pub fn write_journey(j: &Journey) -> String {
    let q = |s: &str| serde_json::to_string(s).expect("string");
    let mut o = String::from("{\n");
    o += &format!("  \"version\": {},\n  \"chapters\": [\n", j.version);
    for (ci, c) in j.chapters.iter().enumerate() {
        o += "    {\n";
        o += &format!("      \"number\": {},\n", c.number);
        o += &format!("      \"name\": {},\n", q(&c.name));
        o += &format!("      \"board\": {},\n", q(&c.board));
        o += "      \"stages\": [\n";
        for (si, s) in c.stages.iter().enumerate() {
            o += "        {\n";
            o += &format!("          \"id\": {},\n", q(&s.id));
            o += &format!("          \"name\": {},\n", q(&s.name));
            o += &format!("          \"brief\": {},\n", q(&s.brief));
            o += &list("pieces", s.pieces.iter().map(one).collect());
            o += &format!("          \"goal\": {},\n", one(&s.goal));
            o += &format!("          \"forbid\": {},\n", one(&s.forbid));
            o += &format!("          \"shots\": {},\n", s.shots);
            o += &format!("          \"stars\": {},\n", one(&s.stars));
            o += &format!("          \"par\": {},\n", s.par);
            let solution = list("solution", s.solution.iter().map(one).collect());
            o += solution.trim_end_matches(",\n");
            o += "\n";
            o += if si + 1 < c.stages.len() {
                "        },\n"
            } else {
                "        }\n"
            };
        }
        o += "      ]\n";
        o += if ci + 1 < j.chapters.len() {
            "    },\n"
        } else {
            "    }\n"
        };
    }
    o += "  ]\n}\n";
    o
}

fn list(key: &str, items: Vec<String>) -> String {
    if items.is_empty() {
        return format!("          \"{key}\": [],\n");
    }
    let body: Vec<String> = items
        .into_iter()
        .map(|i| format!("            {i}"))
        .collect();
    format!(
        "          \"{key}\": [\n{}\n          ],\n",
        body.join(",\n")
    )
}

/// `{"a":1,"b":[2,3]}` → `{ "a": 1, "b": [2, 3] }`.
fn spaced(compact: &str) -> String {
    let mut out = String::new();
    let (mut in_str, mut escaped) = (false, false);
    for ch in compact.chars() {
        if in_str {
            out.push(ch);
            if escaped {
                escaped = false;
            } else if ch == '\\' {
                escaped = true;
            } else if ch == '"' {
                in_str = false;
            }
            continue;
        }
        match ch {
            '"' => {
                in_str = true;
                out.push(ch);
            }
            '{' => out.push_str("{ "),
            '}' => out.push_str(" }"),
            ':' => out.push_str(": "),
            ',' => out.push_str(", "),
            _ => out.push(ch),
        }
    }
    out
}

/// One value on one line.
fn one<T: serde::Serialize + ?Sized>(v: &T) -> String {
    spaced(&serde_json::to_string(v).expect("serializable"))
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let only: Vec<String> = std::env::args().skip(1).collect();
    let path = journey_path();
    let mut j = challenge::parse_journey(&std::fs::read_to_string(&path)?)?;
    j.check()?;

    for chapter in &mut j.chapters {
        for stage in &mut chapter.stages {
            if !only.is_empty() && !only.contains(&stage.id) {
                continue;
            }
            let started = std::time::Instant::now();
            let solution = solve(stage).ok_or_else(|| {
                format!(
                    "stage {}: no solution within {} strikes — move the pieces",
                    stage.id, stage.shots
                )
            })?;
            let best = solution.len() as u32;
            stage.par = best;
            stage.stars = [best, (best + 1).min(stage.shots), stage.shots];
            stage.solution = solution;
            let end = challenge::replay(stage, &stage.solution)
                .map_err(|(i, e)| format!("stage {}: strike {i} rejected: {e}", stage.id))?;
            if end.status != (ChallengeStatus::Won { stars: 3 }) {
                return Err(format!("stage {}: solution ends {:?}", stage.id, end.status).into());
            }
            println!(
                "{}: solved in {best} of {} strikes, stars {:?} ({:.1} s)",
                stage.id,
                stage.shots,
                stage.stars,
                started.elapsed().as_secs_f64()
            );
        }
    }
    j.check()?;
    std::fs::write(&path, write_journey(&j))?;
    println!("wrote {}", path.display());
    Ok(())
}
