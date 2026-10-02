//! The Journey stage pipeline. It owns every computed field of
//! `unity/Assets/Carrom/Resources/Carrom/Data/journey.json`: `solution`,
//! `par`, `stars`, `robustness` and `difficulty`. Those are never
//! hand-edited; author the layout, goal and strike limit and run this.
//!
//! For each stage it:
//! 1. **validates** the layout (on the board, no overlaps, clear of the
//!    baseline strip and the pockets, ids within limits, a goal it can meet);
//! 2. **solves** it with a beam search over strikes: ghost-ball aims at
//!    every useful coin for every pocket (banked off a cushion too for
//!    cushion goals), from several placements at several powers, keeping the
//!    boards with the most goal progress, one strike deeper at a time. The
//!    first depth with a clean win is the shortest solution; of the wins at
//!    that depth the most forgiving is kept;
//! 3. **measures** it: every shot of the solution is played with a wobbly
//!    hand (placement ±2 mm, direction ±0.4°, power ±2%) 50 times, and
//!    `robustness` is the share of those attempts that still win. Under 30%
//!    the stage needs a kinder layout or more strikes;
//! 4. writes back `solution`, `par`, `stars` (`[best, best + 1, shots]`),
//!    `robustness` and `difficulty`, and prints a table.
//!
//! `generate` builds the whole Journey from the chapter plans below (the
//! four hand-made stages of chapter 1 are kept as they are) and runs the
//! same pipeline on every stage. The committed `journey.json` is its output.
//!
//! Floats only pick candidates and wobble the hand; every strike is played by
//! the integer core, which alone says whether a stage is won.
//!
//!   cargo run --release --example journey_tool                 (from core-rs/)
//!   cargo run --release --example journey_tool -- 2-5 3-1     (only these)
//!   cargo run --release --example journey_tool -- --check     (validate, measure, write nothing)
//!   cargo run --release --example journey_tool -- generate    (rebuild all 72 stages)

use std::collections::HashSet;
use std::path::PathBuf;

use carrom_core::ShotInput;
use carrom_core::challenge::{
    self, ChallengeState, ChallengeStatus, Chapter, Goal, Journey, PieceKind, QueenState, SEAT,
    Stage, StagePiece, state_hash,
};
use carrom_core::fixed::{UNITS_PER_MM, V2};
use carrom_core::layout::{BODY_COUNT, QUEEN, pockets, striker_position, world_to_seat};
use carrom_core::params::PARAMS;
use carrom_core::rules::{DIR_LIMIT, MAX_POWER};

/// Baseline placements every aim is tried from, evenly spaced end to end.
const PLACEMENTS: i64 = 13;
/// Boards carried from one depth to the next.
const BEAM: usize = 32;
/// Multiples of the estimated power tried for every aim.
const POWER_SWEEP: [f64; 6] = [0.85, 1.0, 1.2, 1.45, 1.8, 2.3];
/// Wins at the shortest depth kept to choose the most forgiving from.
const WINS_KEPT: usize = 24;
/// The strike limit the search may use when a plan leaves it open.
pub const MAX_SHOTS: u32 = 6;

/// The wobbly hand of the robustness check.
pub const HAND_PLACE_MM: f64 = 2.0;
pub const HAND_DIR_DEG: f64 = 0.4;
pub const HAND_POWER: f64 = 0.02;
/// Attempts per measurement.
pub const TRIALS: u32 = 50;
/// A stage under this robustness (percent) needs a kinder layout.
pub const MIN_ROBUSTNESS: u32 = 30;
/// Aims a wobbly player weighs when choosing its own strike.
const REPLAN: usize = 16;
/// Hands `k` times as wobbly as the robustness check's, for `difficulty`.
const DIFFICULTY_SCALES: [f64; 4] = [1.0, 2.0, 3.0, 4.0];

pub fn journey_path() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../unity/Assets/Carrom/Resources/Carrom/Data/journey.json")
}

#[derive(Clone, Copy, Debug)]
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
    fn dot(self, o: P) -> f64 {
        self.x * o.x + self.y * o.y
    }
}

// ---------------------------------------------------------------------------
// Candidate strikes
// ---------------------------------------------------------------------------

/// Every on-board piece, aimed at with banks: the widest net, used by the
/// corpus generator to find deliberate outcomes (fouls, forbidden pots).
pub fn candidates(state: &ChallengeState) -> Vec<ShotInput> {
    let all: Vec<usize> = (1..BODY_COUNT)
        .filter(|&id| state.pieces[id].on_board)
        .collect();
    aims(state, &all, true)
        .into_iter()
        .map(|a| a.shot)
        .collect()
}

/// Pieces worth aiming at for the stage's goal. Forbidden kinds never are.
fn targets(state: &ChallengeState) -> Vec<usize> {
    let allowed = |id: usize| !state.stage.forbid.iter().any(|k| k.is(id));
    let on = |id: usize| state.pieces[id].on_board && allowed(id);
    let coins = || (1..QUEEN).filter(|&id| on(id));
    match &state.stage.goal {
        Goal::PocketAll { kinds } | Goal::PocketCount { kinds, .. } => {
            // A pending queen of the goal's kinds needs a cover first.
            if state.queen == QueenState::Pending && kinds.contains(&PieceKind::Queen) {
                return coins().collect();
            }
            (1..BODY_COUNT)
                .filter(|&id| on(id) && kinds.iter().any(|k| k.is(id)))
                .collect()
        }
        Goal::QueenCover => {
            if state.pieces[QUEEN].on_board {
                // The queen, or a coin and the queen together.
                std::iter::once(QUEEN).chain(coins()).collect()
            } else {
                coins().collect()
            }
        }
        Goal::CushionPot { .. } | Goal::SingleStrike { .. } => coins().collect(),
        Goal::Score { .. } => (1..BODY_COUNT).filter(|&id| on(id)).collect(),
    }
}

/// Placements for aims at `ghost`: the even sweep, plus the spots from which
/// the striker meets the coin full on (`ghost` and the coin in line) and a
/// little either side of it.
fn placements(state: &ChallengeState, ghost: P, u: P) -> Vec<i64> {
    let mut out: Vec<i64> = (0..PLACEMENTS)
        .map(|k| -PARAMS.baseline_half + 2 * PARAMS.baseline_half * k / (PLACEMENTS - 1))
        .collect();
    let base_y = -(PARAMS.baseline_offset as f64);
    if u.y > 0.05 {
        let t = (ghost.y - base_y) / u.y;
        let x = ghost.x - u.x * t;
        for off in [0.0, -15.0, 15.0, -40.0, 40.0] {
            let place = (x + off * UNITS_PER_MM as f64).round() as i64;
            if place.abs() <= PARAMS.baseline_half {
                out.push(place);
            }
        }
    }
    out.retain(|&p| state.check_placement(p).is_ok());
    out
}

/// A candidate strike and how easy it looks before it is played: a fuller
/// hit and a shorter path are easier, a bank is harder.
#[derive(Clone, Copy, Debug)]
pub struct Aim {
    pub shot: ShotInput,
    pub ease: f64,
}

/// Ghost-ball strikes at `targets` for every pocket, straight and (with
/// `banks`) off the left, right and top cushions, at every power multiple.
fn aims(state: &ChallengeState, targets: &[usize], banks: bool) -> Vec<Aim> {
    let contact = (PARAMS.striker_radius + PARAMS.coin_radius) as f64;
    // Where the striker's centre turns at each cushion it can bank off.
    let wall = (PARAMS.board_half - PARAMS.striker_radius) as f64;
    let e = PARAMS.e_cushion as f64 / 65_536.0;
    let span = 2.0 * PARAMS.board_half as f64;
    let mut seen = HashSet::new();
    let mut out = Vec::new();

    for &t in targets {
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
            for place in placements(state, g, u) {
                let s = P::of(striker_position(SEAT, place));
                // Straight at the ghost, then via each cushion. A cushion
                // keeps the along-wall speed and returns e of the rest, so
                // the turning point splits the path in the ratio that makes
                // the outgoing leg meet the ghost.
                let mut via = vec![g];
                if banks {
                    if g.x > -wall && s.x > -wall {
                        let (a, b) = (g.x + wall, e * (s.x + wall));
                        via.push(P {
                            x: -wall,
                            y: (b * g.y + a * s.y) / (a + b),
                        });
                    }
                    if g.x < wall && s.x < wall {
                        let (a, b) = (wall - g.x, e * (wall - s.x));
                        via.push(P {
                            x: wall,
                            y: (b * g.y + a * s.y) / (a + b),
                        });
                    }
                    if g.y < wall {
                        let (a, b) = (wall - g.y, e * (wall - s.y));
                        via.push(P {
                            x: (b * g.x + a * s.x) / (a + b),
                            y: wall,
                        });
                    }
                }
                for (i, aim) in via.into_iter().enumerate() {
                    let first_leg = aim.sub(s);
                    let travel = first_leg.len() + if i == 0 { 0.0 } else { g.sub(aim).len() };
                    // The striker's direction as it reaches the ghost.
                    let arrive = if i == 0 { first_leg } else { g.sub(aim) };
                    let cut = arrive.dot(u) / arrive.len().max(1.0);
                    if cut < 0.3 {
                        continue;
                    }
                    let local =
                        world_to_seat(SEAT, V2::new(first_leg.x as i64, first_leg.y as i64));
                    let (dir_x, dir_y) = (local.x / 512, local.y / 512);
                    if dir_y <= 0 || dir_x.abs() > DIR_LIMIT || dir_y > DIR_LIMIT {
                        continue;
                    }
                    let ease = 2.0 * cut
                        - (travel + 2.0 * to_pocket) / span
                        - if i == 0 { 0.0 } else { 0.5 };
                    let estimate = power_for(travel, to_pocket, cut, i > 0);
                    for m in POWER_SWEEP {
                        let power = ((estimate * m).round() as i32).clamp(60, MAX_POWER);
                        if seen.insert((place, dir_x, dir_y, power)) {
                            out.push(Aim {
                                shot: ShotInput {
                                    place,
                                    dir_x,
                                    dir_y,
                                    power,
                                },
                                ease,
                            });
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

// ---------------------------------------------------------------------------
// The search
// ---------------------------------------------------------------------------

/// How far along the goal a board is, queen state included: a strike keeps
/// to a line when it reaches at least the line's progress.
fn progress_key(s: &ChallengeState) -> (u32, u8) {
    let (have, _) = s.progress();
    let queen = match s.queen {
        QueenState::OnBoard => 0,
        QueenState::Pending => 1,
        QueenState::Covered => 2,
    };
    (have, queen)
}

/// How promising an unfinished board is, for keeping it in the beam.
fn promise(s: &ChallengeState) -> (u32, u8, i64, u32) {
    let (have, queen) = progress_key(s);
    let coins_left = (1..QUEEN).filter(|&id| s.pieces[id].on_board).count() as u32;
    // For pocket goals fewer coins left is progress; for the others, coins
    // left are chances still to come.
    let pocket_goal = matches!(
        s.stage.goal,
        Goal::PocketAll { .. } | Goal::PocketCount { .. }
    );
    let spare = if pocket_goal { 0 } else { coins_left };
    (have, queen, -i64::from(s.fouls), spare)
}

/// Play every `(board, strike)` pair on every core, in order.
fn play_all(jobs: &[(usize, ShotInput)], boards: &[ChallengeState]) -> Vec<Option<ChallengeState>> {
    let threads = std::thread::available_parallelism().map_or(4, |n| n.get());
    let chunk = jobs.len().div_ceil(threads).max(1);
    std::thread::scope(|scope| {
        let handles: Vec<_> = jobs
            .chunks(chunk)
            .map(|part| {
                scope.spawn(move || {
                    part.iter()
                        .map(|(b, shot)| {
                            let mut next = boards[*b].clone();
                            challenge::apply_shot(&mut next, shot, |_, _| {})
                                .ok()
                                .map(|_| next)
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

/// Clean wins at the shallowest depth the beam reaches one, in candidate
/// order (at most [`WINS_KEPT`]). Empty when nothing wins within the limit.
fn search(stage: &Stage, banks: bool) -> Vec<Vec<ShotInput>> {
    let mut open = stage.clone();
    // Any clean win within the limit is a three-star win while searching.
    open.stars = [open.shots; 3];
    let mut layer: Vec<(Vec<ShotInput>, ChallengeState)> =
        vec![(Vec::new(), ChallengeState::new(&open))];
    for _depth in 1..=open.shots {
        let mut jobs = Vec::new();
        let boards: Vec<ChallengeState> = layer.iter().map(|(_, s)| s.clone()).collect();
        for (b, (_, state)) in layer.iter().enumerate() {
            let use_banks = banks || matches!(state.stage.goal, Goal::CushionPot { .. });
            for aim in aims(state, &targets(state), use_banks) {
                jobs.push((b, aim.shot));
            }
        }
        let results = play_all(&jobs, &boards);
        let mut wins = Vec::new();
        let mut next = Vec::new();
        let mut seen = HashSet::new();
        for ((b, shot), after) in jobs.iter().zip(results) {
            let Some(after) = after else { continue };
            let mut line = layer[*b].0.clone();
            line.push(*shot);
            match after.status {
                ChallengeStatus::Won { stars: 3 } => {
                    if wins.len() < WINS_KEPT {
                        wins.push(line);
                    }
                }
                ChallengeStatus::Won { .. } | ChallengeStatus::Failed { .. } => {}
                ChallengeStatus::Playing => {
                    // A strike that loses ground (a foul) is never part of a
                    // shortest clean line.
                    if after.fouls == 0 && seen.insert(state_hash(&after)) {
                        next.push((line, after));
                    }
                }
            }
        }
        if !wins.is_empty() {
            return wins;
        }
        // Stable: equally promising boards keep their candidate order.
        next.sort_by_key(|(_, s)| std::cmp::Reverse(promise(s)));
        next.truncate(BEAM);
        if next.is_empty() {
            break;
        }
        layer = next;
    }
    Vec::new()
}

/// Clean wins at the shortest depth found: straight aims first, banks only
/// if those find nothing (cushion goals always bank).
pub fn solve_all(stage: &Stage) -> Vec<Vec<ShotInput>> {
    let wins = search(stage, false);
    if wins.is_empty() {
        search(stage, true)
    } else {
        wins
    }
}

/// The shortest clean win the search finds, if any.
pub fn solve(stage: &Stage) -> Option<Vec<ShotInput>> {
    solve_all(stage).into_iter().next()
}

// ---------------------------------------------------------------------------
// Measurement
// ---------------------------------------------------------------------------

/// SplitMix64: a tiny integer generator, so every machine draws the same wobbles.
struct Rng(u64);

impl Rng {
    fn new(seed: u64) -> Self {
        Self(seed)
    }
    fn next(&mut self) -> u64 {
        self.0 = self.0.wrapping_add(0x9E37_79B9_7F4A_7C15);
        let mut z = self.0;
        z = (z ^ (z >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
        z = (z ^ (z >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
        z ^ (z >> 31)
    }
    /// Uniform in [-1, 1).
    fn signed(&mut self) -> f64 {
        (self.next() >> 11) as f64 / (1u64 << 52) as f64 - 1.0
    }
    /// Uniform in [0, n).
    fn below(&mut self, n: usize) -> usize {
        (self.next() % n as u64) as usize
    }
}

fn seed_of(text: &str) -> u64 {
    text.bytes().fold(0xcbf2_9ce4_8422_2325, |h, b| {
        (h ^ u64::from(b)).wrapping_mul(0x0100_0000_01b3)
    })
}

/// `shot` played by a hand `scale` times as wobbly as the robustness check's.
fn wobble(shot: &ShotInput, scale: f64, rng: &mut Rng) -> ShotInput {
    let place =
        shot.place + (rng.signed() * HAND_PLACE_MM * scale * UNITS_PER_MM as f64).round() as i64;
    let angle = (rng.signed() * HAND_DIR_DEG * scale).to_radians();
    let (sin, cos) = angle.sin_cos();
    let (x, y) = (shot.dir_x as f64, shot.dir_y as f64);
    let power = (f64::from(shot.power) * (1.0 + rng.signed() * HAND_POWER * scale)).round();
    ShotInput {
        place: place.clamp(-PARAMS.baseline_half, PARAMS.baseline_half),
        dir_x: (x * cos - y * sin).round() as i64,
        dir_y: ((x * sin + y * cos).round() as i64).max(1),
        power: (power as i32).clamp(1, MAX_POWER),
    }
}

/// The wobbly player's own choice once a strike has left the line: of the
/// [`REPLAN`] easiest-looking aims, the one whose clean result goes furthest
/// toward the goal (a foul or a failed stage never does).
fn replan(state: &ChallengeState) -> Option<ShotInput> {
    let use_banks = matches!(state.stage.goal, Goal::CushionPot { .. });
    let mut options = aims(state, &targets(state), use_banks);
    // Stable: equally easy aims keep their order.
    options.sort_by(|a, b| b.ease.total_cmp(&a.ease));
    let mut best: Option<((u8, u32, u8), ShotInput)> = None;
    for aim in options.iter().take(REPLAN) {
        let mut next = state.clone();
        let Ok(outcome) = challenge::apply_shot(&mut next, &aim.shot, |_, _| {}) else {
            continue;
        };
        let (have, queen) = progress_key(&next);
        let score = match next.status {
            ChallengeStatus::Won { .. } => (2, have, queen),
            ChallengeStatus::Playing if !outcome.foul => (1, have, queen),
            _ => (0, 0, 0),
        };
        if best.as_ref().is_none_or(|(b, _)| score > *b) {
            best = Some((score, aim.shot));
        }
    }
    best.map(|(_, shot)| shot)
}

/// One attempt by a wobbly hand that knows the line. It plays the line's
/// strikes in turn while each keeps up with the line (no foul, at least the
/// line's progress); once one does not, it picks its own strikes
/// ([`replan`]) until the stage ends. A strike the rules refuse, or a board
/// with nothing to aim at, loses the attempt.
fn attempt(
    stage: &Stage,
    line: &[ShotInput],
    marks: &[(u32, u8)],
    scale: f64,
    rng: &mut Rng,
) -> ChallengeStatus {
    let lost = ChallengeStatus::Failed {
        reason: challenge::FailReason::OutOfShots,
    };
    let mut state = ChallengeState::new(stage);
    let mut on_line = true;
    let mut i = 0;
    while state.status == ChallengeStatus::Playing {
        let planned = if on_line && i < line.len() {
            line[i]
        } else {
            match replan(&state) {
                Some(shot) => shot,
                None => return lost,
            }
        };
        let shot = wobble(&planned, scale, rng);
        let Ok(outcome) = challenge::apply_shot(&mut state, &shot, |_, _| {}) else {
            return lost;
        };
        if on_line && (outcome.foul || progress_key(&state) < marks[i]) {
            on_line = false;
        }
        i += 1;
    }
    state.status
}

/// The line's progress after each of its strikes.
fn marks(stage: &Stage, line: &[ShotInput]) -> Vec<(u32, u8)> {
    let mut state = ChallengeState::new(stage);
    line.iter()
        .map(|shot| {
            challenge::apply_shot(&mut state, shot, |_, _| {}).expect("the line is legal");
            progress_key(&state)
        })
        .collect()
}

/// Of [`TRIALS`] attempts at `scale`: how many won, and how many won with
/// three stars. Each attempt draws from its own seed, so the result does not
/// depend on how the attempts are spread over threads.
fn measure(stage: &Stage, line: &[ShotInput], scale: f64) -> (u32, u32) {
    let marks = marks(stage, line);
    let seed = seed_of(&stage.id) ^ scale.to_bits();
    let threads = std::thread::available_parallelism().map_or(4, |n| n.get());
    let trials: Vec<u32> = (0..TRIALS).collect();
    let chunk = trials.len().div_ceil(threads).max(1);
    let results: Vec<ChallengeStatus> = std::thread::scope(|scope| {
        let handles: Vec<_> = trials
            .chunks(chunk)
            .map(|part| {
                let marks = &marks;
                scope.spawn(move || {
                    part.iter()
                        .map(|&t| {
                            let mut rng = Rng::new(seed.wrapping_add(u64::from(t) << 32));
                            attempt(stage, line, marks, scale, &mut rng)
                        })
                        .collect::<Vec<_>>()
                })
            })
            .collect();
        handles
            .into_iter()
            .flat_map(|h| h.join().expect("measure thread"))
            .collect()
    });
    let wins = results
        .iter()
        .filter(|s| matches!(s, ChallengeStatus::Won { .. }))
        .count() as u32;
    let three = results
        .iter()
        .filter(|s| matches!(s, ChallengeStatus::Won { stars: 3 }))
        .count() as u32;
    (wins, three)
}

/// Percent of wobbly attempts that win.
pub fn robustness(stage: &Stage, line: &[ShotInput]) -> u32 {
    let (wins, _) = measure(stage, line, 1.0);
    wins * 100 / TRIALS
}

/// 1..=100: how often hands from the robustness check's up to four times as
/// wobbly fail to clear the stage, or to three-star it, averaged.
pub fn difficulty(stage: &Stage, line: &[ShotInput]) -> u32 {
    let mut lost = 0;
    for scale in DIFFICULTY_SCALES {
        let (wins, three) = measure(stage, line, scale);
        lost += 2 * TRIALS - wins - three;
    }
    let total = 2 * TRIALS * DIFFICULTY_SCALES.len() as u32;
    (lost * 100 / total).clamp(1, 100)
}

// ---------------------------------------------------------------------------
// The pipeline
// ---------------------------------------------------------------------------

/// What the pipeline found for a stage.
#[derive(Clone, Debug)]
pub struct Solved {
    pub solution: Vec<ShotInput>,
    pub robustness: u32,
    pub difficulty: u32,
}

/// Validate: the core's layout rules, plus the tool's own limits.
pub fn validate(stage: &Stage) -> Result<(), String> {
    stage.check()?;
    if stage.name.is_empty() || stage.name.chars().count() > 24 {
        return Err("a name of 1 to 24 characters".into());
    }
    if stage.brief.is_empty() || stage.brief.chars().count() > 60 {
        return Err("a brief of 1 to 60 characters".into());
    }
    if stage.shots > MAX_SHOTS {
        return Err(format!("at most {MAX_SHOTS} strikes"));
    }
    Ok(())
}

/// How forgiving a line is, best first: three-star wins by the robustness
/// check's hand, then by a hand twice as wobbly, then wins of any kind.
fn forgiveness(stage: &Stage, line: &[ShotInput]) -> (u32, u32, u32) {
    let (wins, three) = measure(stage, line, 1.0);
    let (_, three2) = measure(stage, line, 2.0);
    (three, three2, wins)
}

/// Whether `line` still wins `stage` cleanly in exactly its own length.
fn wins_cleanly(stage: &Stage, line: &[ShotInput]) -> bool {
    challenge::replay(stage, line).is_ok_and(|end| {
        end.status == ChallengeStatus::Won { stars: 3 } && end.shots_used as usize == line.len()
    })
}

/// Small changes to one strike, for centring a line in its window.
fn nudges(shot: &ShotInput) -> Vec<ShotInput> {
    let mut out = Vec::new();
    for deg in [-0.3_f64, -0.15, 0.15, 0.3] {
        let (sin, cos) = deg.to_radians().sin_cos();
        let (x, y) = (shot.dir_x as f64, shot.dir_y as f64);
        out.push(ShotInput {
            dir_x: (x * cos - y * sin).round() as i64,
            dir_y: ((x * sin + y * cos).round() as i64).max(1),
            ..*shot
        });
    }
    for mm in [-3.0_f64, -1.5, 1.5, 3.0] {
        let place = shot.place + (mm * UNITS_PER_MM as f64).round() as i64;
        if place.abs() <= PARAMS.baseline_half {
            out.push(ShotInput { place, ..*shot });
        }
    }
    for m in [0.92_f64, 1.08] {
        let power = ((f64::from(shot.power) * m).round() as i32).clamp(1, MAX_POWER);
        out.push(ShotInput { power, ..*shot });
    }
    out
}

/// Hill-climb each strike of `line` toward the middle of the window of
/// strikes that still work, so a stage is judged by its layout rather than
/// by where in that window the search happened to land.
fn centre(stage: &Stage, mut line: Vec<ShotInput>) -> Vec<ShotInput> {
    let mut score = forgiveness(stage, &line);
    for _pass in 0..2 {
        let mut improved = false;
        for i in 0..line.len() {
            let mut best: Option<((u32, u32, u32), ShotInput)> = None;
            for shot in nudges(&line[i]) {
                let mut trial = line.clone();
                trial[i] = shot;
                if !wins_cleanly(stage, &trial) {
                    continue;
                }
                let s = forgiveness(stage, &trial);
                if s > score && best.as_ref().is_none_or(|(b, _)| s > *b) {
                    best = Some((s, shot));
                }
            }
            if let Some((s, shot)) = best {
                line[i] = shot;
                score = s;
                improved = true;
            }
        }
        if !improved {
            break;
        }
    }
    line
}

/// Solve and measure `stage` as it stands (its `shots` are kept).
pub fn solve_and_measure(stage: &Stage) -> Result<Solved, String> {
    validate(stage).map_err(|e| format!("stage {}: {e}", stage.id))?;
    finish(stage, solve_all(stage))
}

/// Measure `stage` given the search's shortest wins: the most forgiving is
/// kept (ties keep the search's order) and centred in its window before it
/// is measured. The wins of a search with a higher strike limit are the same,
/// so a plan may search once before it settles the limit.
pub fn finish(stage: &Stage, wins: Vec<Vec<ShotInput>>) -> Result<Solved, String> {
    if wins.is_empty() {
        return Err(format!(
            "stage {}: no solution within {} strikes",
            stage.id, stage.shots
        ));
    }
    let mut scored = stage.clone();
    scored.stars = stars_for(wins[0].len() as u32, stage.shots);
    let mut pick: Option<((u32, u32, u32), Vec<ShotInput>)> = None;
    for line in wins {
        let f = forgiveness(&scored, &line);
        if pick.as_ref().is_none_or(|(best, _)| f > *best) {
            pick = Some((f, line));
        }
    }
    let (_, line) = pick.expect("at least one win");
    let solution = centre(&scored, line);
    Ok(Solved {
        robustness: robustness(&scored, &solution),
        difficulty: difficulty(&scored, &solution),
        solution,
    })
}

/// `[s3, s2, s1]` for a solution of `best` strikes and a limit of `shots`.
pub fn stars_for(best: u32, shots: u32) -> [u32; 3] {
    [best, (best + 1).min(shots), shots]
}

/// Write a pipeline result into its stage, and prove it.
pub fn apply(stage: &mut Stage, solved: Solved) -> Result<(), String> {
    let best = solved.solution.len() as u32;
    stage.par = best;
    stage.stars = stars_for(best, stage.shots);
    stage.solution = solved.solution;
    stage.robustness = solved.robustness;
    stage.difficulty = solved.difficulty;
    let end = challenge::replay(stage, &stage.solution)
        .map_err(|(i, e)| format!("stage {}: strike {i} rejected: {e}", stage.id))?;
    if end.status != (ChallengeStatus::Won { stars: 3 }) {
        return Err(format!(
            "stage {}: solution ends {:?}",
            stage.id, end.status
        ));
    }
    Ok(())
}

fn goal_text(goal: &Goal) -> String {
    let kinds = |ks: &[PieceKind]| {
        ks.iter()
            .map(|k| match k {
                PieceKind::White => "W",
                PieceKind::Black => "B",
                PieceKind::Queen => "Q",
            })
            .collect::<String>()
    };
    match goal {
        Goal::PocketAll { kinds: k } => format!("all {}", kinds(k)),
        Goal::PocketCount { kinds: k, count } => format!("{count} of {}", kinds(k)),
        Goal::QueenCover => "queen+cover".into(),
        Goal::CushionPot { count } => format!("{count} off cushion"),
        Goal::SingleStrike { count } => format!("{count} in one"),
        Goal::Score { points } => format!("score {points}"),
    }
}

/// The stage table, one row per stage.
pub fn table(j: &Journey) -> String {
    let mut o = format!(
        "{:<5} {:<22} {:<14} {:<7} {:>5} {:>5} {:>4}\n",
        "id", "name", "goal", "forbid", "s3/s1", "robust", "diff"
    );
    for s in j.stages() {
        let forbid = s
            .forbid
            .iter()
            .map(|k| format!("{k:?}").to_lowercase())
            .collect::<Vec<_>>()
            .join(",");
        o += &format!(
            "{:<5} {:<22} {:<14} {:<7} {:>5} {:>5}% {:>4}\n",
            s.id,
            s.name,
            goal_text(&s.goal),
            forbid,
            format!("{}/{}", s.stars[0], s.shots),
            s.robustness,
            s.difficulty
        );
    }
    o
}

/// Problems with the Journey as a whole: weak stages and a difficulty that
/// does not rise.
pub fn audit(j: &Journey) -> Vec<String> {
    let mut problems = Vec::new();
    let mut last = 0;
    for chapter in &j.chapters {
        for s in &chapter.stages {
            if s.robustness < MIN_ROBUSTNESS {
                problems.push(format!(
                    "{}: robustness {}% is under {MIN_ROBUSTNESS}%: move the pieces or allow more strikes",
                    s.id, s.robustness
                ));
            }
            if s.difficulty < last {
                problems.push(format!(
                    "{}: difficulty {} falls below the stage before ({last})",
                    s.id, s.difficulty
                ));
            }
            last = s.difficulty;
        }
    }
    problems
}

// ---------------------------------------------------------------------------
// Generating the Journey
// ---------------------------------------------------------------------------

const UNIT: f64 = UNITS_PER_MM as f64;
/// Coin and striker radii, and where pocket centres sit, in millimetres.
const COIN_MM: f64 = PARAMS.coin_radius as f64 / UNIT;
const STRIKER_MM: f64 = PARAMS.striker_radius as f64 / UNIT;
const POCKET_MM: f64 = (PARAMS.board_half - PARAMS.pocket_inset) as f64 / UNIT;
const BASELINE_MM: f64 = PARAMS.baseline_offset as f64 / UNIT;
const BASELINE_HALF_MM: f64 = PARAMS.baseline_half as f64 / UNIT;
/// Goal coins sit at least this far apart, centre to centre.
const SPREAD_MM: f64 = 100.0;
/// How much further from its pocket each later pair of goal coins sits.
const RANK_STEP_MM: f64 = 110.0;

#[derive(Clone, Copy, Debug)]
struct Spot {
    kind: PieceKind,
    x: f64,
    y: f64,
}

type Lane = ((f64, f64), (f64, f64));

fn seg_dist(p: (f64, f64), (a, b): Lane) -> f64 {
    let (vx, vy) = (b.0 - a.0, b.1 - a.1);
    let len2 = (vx * vx + vy * vy).max(1e-9);
    let t = (((p.0 - a.0) * vx + (p.1 - a.1) * vy) / len2).clamp(0.0, 1.0);
    (p.0 - a.0 - t * vx).hypot(p.1 - a.1 - t * vy)
}

/// A spot `l` mm from a top pocket, `a` degrees below the horizontal,
/// toward the middle of the board.
fn off_pocket(right: bool, l: f64, a: f64) -> (f64, f64) {
    let (s, c) = a.to_radians().sin_cos();
    let x = POCKET_MM - l * c;
    (if right { x } else { -x }, POCKET_MM - l * s)
}

/// A layout being drawn, with the lanes its goal coins travel kept clear.
#[derive(Default)]
struct Board {
    spots: Vec<Spot>,
    lanes: Vec<Lane>,
}

impl Board {
    /// Whether a coin at `(x, y)` fits: on the board, well clear of the
    /// pockets and the baseline strip, and not touching another piece.
    fn room(&self, x: f64, y: f64) -> bool {
        let edge = POCKET_MM + (PARAMS.pocket_inset as f64 / UNIT) - COIN_MM - 1.0;
        if x.abs() > edge || y.abs() > edge {
            return false;
        }
        let capture = PARAMS.pocket_capture as f64 / UNIT;
        for (px, py) in [(1.0, 1.0), (-1.0, 1.0), (1.0, -1.0), (-1.0, -1.0)] {
            if (x - px * POCKET_MM).hypot(y - py * POCKET_MM) < capture + 12.0 {
                return false;
            }
        }
        if (y + BASELINE_MM).abs() < COIN_MM + STRIKER_MM + 3.0
            && x.abs() <= BASELINE_HALF_MM + STRIKER_MM + 3.0
        {
            return false;
        }
        self.spots
            .iter()
            .all(|s| (s.x - x).hypot(s.y - y) >= 2.0 * COIN_MM + 3.0)
    }

    fn put(&mut self, kind: PieceKind, (x, y): (f64, f64)) -> bool {
        let ok = self.room(x, y);
        if ok {
            self.spots.push(Spot { kind, x, y });
        }
        ok
    }

    /// A goal coin `l` mm from a top pocket at `a` degrees. Its path to the
    /// pocket and the striker's straight approach become lanes; it must not
    /// sit in an existing lane, nor its lanes cross a piece.
    fn target(&mut self, kind: PieceKind, right: bool, l: f64, a: f64, straight: bool) -> bool {
        let c = off_pocket(right, l, a);
        let p = (if right { POCKET_MM } else { -POCKET_MM }, POCKET_MM);
        let mut lanes = vec![(c, p)];
        if straight {
            // The striker's line: back from the ghost to the baseline.
            let (ux, uy) = ((p.0 - c.0) / l, (p.1 - c.1) / l);
            let g = (
                c.0 - ux * (COIN_MM + STRIKER_MM),
                c.1 - uy * (COIN_MM + STRIKER_MM),
            );
            let t = (g.1 + BASELINE_MM) / uy.max(0.05);
            let sx = (g.0 - ux * t).clamp(-BASELINE_HALF_MM, BASELINE_HALF_MM);
            lanes.push((g, (sx, -BASELINE_MM)));
        }
        // Goal coins keep apart and out of each other's lanes, so that no
        // strike takes two by accident and the shortest line is the one the
        // stage teaches.
        let clear = self
            .lanes
            .iter()
            .all(|&lane| seg_dist(c, lane) > 2.0 * COIN_MM + 6.0)
            && self.spots.iter().all(|s| {
                (s.x - c.0).hypot(s.y - c.1) > SPREAD_MM
                    && lanes
                        .iter()
                        .all(|&lane| seg_dist((s.x, s.y), lane) > 2.0 * COIN_MM + 6.0)
            });
        if clear && self.put(kind, c) {
            self.lanes.extend(lanes);
            true
        } else {
            false
        }
    }

    /// A coin away from every lane, anywhere on the striker's side of the
    /// top cushion.
    fn scatter(&mut self, kind: PieceKind, rng: &mut Rng) -> bool {
        for _ in 0..400 {
            let x = rng.signed() * 330.0;
            let y = -180.0 + (rng.signed() + 1.0) * 255.0;
            let clear = self
                .lanes
                .iter()
                .all(|&lane| seg_dist((x, y), lane) > 2.0 * COIN_MM + 14.0);
            if clear && self.put(kind, (x, y)) {
                return true;
            }
        }
        false
    }

    /// A coin `gap` mm (centre to line) beside a random lane, partway along
    /// it: a guard that a careless strike knocks in or that blocks a line.
    fn guard(&mut self, kind: PieceKind, gap: f64, rng: &mut Rng) -> bool {
        if self.lanes.is_empty() {
            return false;
        }
        for _ in 0..400 {
            let (a, b) = self.lanes[rng.below(self.lanes.len())];
            let t = 0.25 + 0.65 * (rng.signed() + 1.0) / 2.0;
            let (vx, vy) = (b.0 - a.0, b.1 - a.1);
            let len = vx.hypot(vy).max(1e-9);
            let side = if rng.signed() < 0.0 { -1.0 } else { 1.0 };
            let (x, y) = (
                a.0 + vx * t - side * vy / len * gap,
                a.1 + vy * t + side * vx / len * gap,
            );
            // Close to its lane, but never inside any lane.
            let clear = self
                .lanes
                .iter()
                .all(|&lane| seg_dist((x, y), lane) > gap - 1.0);
            if clear && self.put(kind, (x, y)) {
                return true;
            }
        }
        false
    }
}

/// How the goal coins of a plan lie.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Lie {
    /// On a line the striker can follow straight into the pocket.
    Straight,
    /// Off every straight line: a cut.
    Cut,
    /// Either, by the draw.
    Any,
}

/// What a stage of a chapter plan asks, before its layout is drawn.
#[derive(Clone, Copy, Debug)]
enum Make {
    /// Clear `n` coins of `kind` (whites and blacks in turn when None),
    /// `cuts` of them cut, among `decoys` other pieces.
    Clear {
        kind: Option<PieceKind>,
        n: usize,
        cuts: usize,
        decoys: usize,
    },
    /// Pot `need` of `n` coins of `kinds` (white and black when `kind` is None).
    Count {
        kind: Option<PieceKind>,
        n: usize,
        need: u32,
        decoys: usize,
    },
    /// Pot `need` of `kind`, while `guards` coins of `avoid` sit by the lanes.
    Guarded {
        kind: PieceKind,
        n: usize,
        need: u32,
        avoid: PieceKind,
        guards: usize,
    },
    /// `need` coins, each on a strike that banks the striker first, from
    /// `n` on the cushions, among `decoys` coins away from every lane.
    Cushion { n: usize, need: u32, decoys: usize },
    /// Pot and cover the queen with one of `covers`; `guards` forbidden blacks.
    Queen { covers: usize, guards: usize },
    /// Two coins with one strike, among `n`.
    Double { n: usize, guards: usize },
    /// Reach `points`; `guards` forbidden blacks stand by the lanes.
    Score {
        whites: usize,
        blacks: usize,
        queen: bool,
        points: u32,
        guards: usize,
    },
}

/// A stage of a chapter plan.
struct Slot {
    name: &'static str,
    make: Make,
}

struct ChapterPlan {
    name: &'static str,
    board: &'static str,
    slots: Vec<Slot>,
}

/// A drawn layout, its goal and the strikes to spare over the solution.
struct Draft {
    pieces: Vec<Spot>,
    goal: Goal,
    forbid: Vec<PieceKind>,
    slack: u32,
}

fn lerp(a: f64, b: f64, h: f64) -> f64 {
    a + (b - a) * h
}

/// Distance from the pocket for a goal coin at hardness `h`.
fn reach(h: f64, rng: &mut Rng) -> f64 {
    lerp(55.0, 300.0, h) * (1.0 + 0.08 * rng.signed())
}

/// Degrees below the horizontal for a coin of `lie` at hardness `h`, and
/// whether the striker can follow it straight in from the baseline.
fn angle(lie: Lie, h: f64, rng: &mut Rng) -> (f64, bool) {
    let u = (rng.signed() + 1.0) / 2.0;
    match lie {
        Lie::Straight => (lerp(54.0, 70.0, u), true),
        // Off the straight band, on either side; deeper cuts as h rises.
        Lie::Cut if rng.signed() < -0.4 => (lerp(79.0, 85.0, h) + rng.signed(), false),
        Lie::Cut => (lerp(40.0, 20.0, h) + 3.0 * rng.signed(), false),
        Lie::Any => {
            let a = lerp(15.0, 86.0, u);
            (a, (54.0..=70.0).contains(&a))
        }
    }
}

/// Place goal coins: `kinds[i]` with `lies[i]`, alternating pockets, each
/// pair a step further out than the last.
fn targets_on(board: &mut Board, kinds: &[PieceKind], lies: &[Lie], h: f64, rng: &mut Rng) -> bool {
    let first_right = rng.signed() < 0.0;
    for (i, &kind) in kinds.iter().enumerate() {
        let right = first_right ^ (i % 2 == 1);
        let rank = (i / 2) as f64;
        let placed = (0..80).any(|_| {
            let l = reach(h, rng) + RANK_STEP_MM * rank;
            let (a, straight) = angle(lies[i], h, rng);
            board.target(kind, right, l, a, straight)
        });
        if !placed {
            return false;
        }
    }
    true
}

/// Coins resting on the cushions near the top pockets, each pair a step
/// further down the rail: the natural targets for a striker that banks
/// first. They sit further from the pocket, and further off the rail, as
/// `h` rises.
fn rails_on(board: &mut Board, kinds: &[PieceKind], h: f64, rng: &mut Rng) -> bool {
    let edge = POCKET_MM + PARAMS.pocket_inset as f64 / UNIT - COIN_MM - 1.5;
    let first_right = rng.signed() < 0.0;
    for (i, &kind) in kinds.iter().enumerate() {
        let right = first_right ^ (i % 2 == 1);
        let sign = if right { 1.0 } else { -1.0 };
        let rank = (i / 2) as f64;
        let placed = (0..80).any(|_| {
            let l = lerp(60.0, 260.0, h) * (1.0 + 0.1 * rng.signed()) + RANK_STEP_MM * rank;
            let off = lerp(0.0, 40.0, h) * (rng.signed() + 1.0) / 2.0;
            let spot = if rng.signed() < 0.3 {
                // Along the top cushion.
                (sign * (POCKET_MM - l), edge - off)
            } else {
                // Down the side cushion.
                (sign * (edge - off), POCKET_MM - l)
            };
            let pocket = (sign * POCKET_MM, POCKET_MM);
            let apart = board
                .spots
                .iter()
                .all(|s| (s.x - spot.0).hypot(s.y - spot.1) > SPREAD_MM);
            let clear = board
                .spots
                .iter()
                .all(|s| seg_dist((s.x, s.y), (spot, pocket)) > 2.0 * COIN_MM + 6.0);
            if apart && clear && board.put(kind, spot) {
                board.lanes.push((spot, pocket));
                true
            } else {
                false
            }
        });
        if !placed {
            return false;
        }
    }
    true
}

fn lies(n: usize, cuts: usize) -> Vec<Lie> {
    (0..n)
        .map(|i| {
            if i < n - cuts {
                Lie::Straight
            } else {
                Lie::Cut
            }
        })
        .collect()
}

/// `n` coins of `kind`, or whites and blacks in turn.
fn mixed(kind: Option<PieceKind>, n: usize) -> Vec<PieceKind> {
    (0..n)
        .map(|i| {
            kind.unwrap_or(if i % 2 == 0 {
                PieceKind::White
            } else {
                PieceKind::Black
            })
        })
        .collect()
}

fn slack_for(h: f64) -> u32 {
    if h < 0.45 { 2 } else { 1 }
}

/// Guards stand closer to the lanes as `h` rises.
fn guard_gap(h: f64) -> f64 {
    lerp(62.0, 37.0, h)
}

/// Coins outside the goal, away from every lane: the other colour, or for a
/// goal of both colours the queen, of which there is only one.
fn decoys_on(b: &mut Board, kind: Option<PieceKind>, decoys: usize, rng: &mut Rng) -> Option<()> {
    let other = match kind {
        Some(PieceKind::White) => PieceKind::Black,
        Some(_) => PieceKind::White,
        None if decoys > 1 => return None,
        None => PieceKind::Queen,
    };
    for _ in 0..decoys {
        b.scatter(other, rng).then_some(())?;
    }
    Some(())
}

/// Draw a layout for `make` at hardness `h` (0 easy, 1 hard).
fn draw(make: Make, h: f64, rng: &mut Rng) -> Option<Draft> {
    use PieceKind::{Black, Queen, White};
    let mut b = Board::default();
    let (goal, forbid, slack) = match make {
        Make::Clear {
            kind,
            n,
            cuts,
            decoys,
        } => {
            let kinds = mixed(kind, n);
            if !targets_on(&mut b, &kinds, &lies(n, cuts), h, rng) {
                return None;
            }
            decoys_on(&mut b, kind, decoys, rng)?;
            let goal_kinds = kind.map_or(vec![White, Black], |k| vec![k]);
            (Goal::PocketAll { kinds: goal_kinds }, vec![], slack_for(h))
        }
        Make::Count {
            kind,
            n,
            need,
            decoys,
        } => {
            let kinds = mixed(kind, n);
            if !targets_on(&mut b, &kinds, &vec![Lie::Any; n], h, rng) {
                return None;
            }
            decoys_on(&mut b, kind, decoys, rng)?;
            let goal_kinds = kind.map_or(vec![White, Black], |k| vec![k]);
            (
                Goal::PocketCount {
                    kinds: goal_kinds,
                    count: need,
                },
                vec![],
                slack_for(h),
            )
        }
        Make::Guarded {
            kind,
            n,
            need,
            avoid,
            guards,
        } => {
            if !targets_on(&mut b, &vec![kind; n], &vec![Lie::Any; n], h, rng) {
                return None;
            }
            for _ in 0..guards {
                b.guard(avoid, guard_gap(h), rng).then_some(())?;
            }
            let goal = if need as usize == n {
                Goal::PocketAll { kinds: vec![kind] }
            } else {
                Goal::PocketCount {
                    kinds: vec![kind],
                    count: need,
                }
            };
            (goal, vec![avoid], slack_for(h))
        }
        Make::Cushion { n, need, decoys } => {
            if !rails_on(&mut b, &mixed(None, n), h, rng) {
                return None;
            }
            for kind in mixed(None, n + decoys).into_iter().skip(n) {
                b.scatter(kind, rng).then_some(())?;
            }
            (Goal::CushionPot { count: need }, vec![], slack_for(h * 0.8))
        }
        Make::Queen { covers, guards } => {
            let mut kinds = vec![Queen];
            kinds.extend((0..covers).map(|i| if i % 2 == 0 { White } else { Black }));
            if guards > 0 {
                kinds.truncate(1);
                kinds.extend(std::iter::repeat_n(White, covers));
            }
            if !targets_on(&mut b, &kinds, &vec![Lie::Any; kinds.len()], h, rng) {
                return None;
            }
            for _ in 0..guards {
                b.guard(Black, guard_gap(h), rng).then_some(())?;
            }
            let forbid = if guards > 0 { vec![Black] } else { vec![] };
            (Goal::QueenCover, forbid, slack_for(h))
        }
        Make::Double { n, guards } => {
            // Two coins near one top pocket: one along the top cushion and
            // one along the side, so a single strike can take both.
            let right = rng.signed() < 0.0;
            let near = lerp(48.0, 120.0, h);
            let first = off_pocket(
                right,
                near * (1.0 + 0.2 * rng.signed()),
                lerp(8.0, 30.0, (rng.signed() + 1.0) / 2.0),
            );
            let second = off_pocket(
                right,
                near * (1.0 + 0.2 * rng.signed()),
                lerp(60.0, 82.0, (rng.signed() + 1.0) / 2.0),
            );
            (b.put(White, first) && b.put(Black, second)).then_some(())?;
            for i in 2..n {
                b.scatter(if i % 2 == 0 { White } else { Black }, rng)
                    .then_some(())?;
            }
            for _ in 0..guards {
                b.scatter(Queen, rng).then_some(())?;
            }
            let forbid = if guards > 0 { vec![Queen] } else { vec![] };
            (Goal::SingleStrike { count: 2 }, forbid, slack_for(h) + 1)
        }
        Make::Score {
            whites,
            blacks,
            queen,
            points,
            guards,
        } => {
            let mut kinds = Vec::new();
            if queen {
                kinds.push(Queen);
            }
            kinds.extend(std::iter::repeat_n(White, whites));
            kinds.extend(std::iter::repeat_n(Black, blacks));
            if !targets_on(&mut b, &kinds, &vec![Lie::Any; kinds.len()], h, rng) {
                return None;
            }
            for _ in 0..guards {
                b.guard(Black, guard_gap(h), rng).then_some(())?;
            }
            let forbid = if guards > 0 { vec![Black] } else { vec![] };
            (Goal::Score { points }, forbid, slack_for(h))
        }
    };
    Some(Draft {
        pieces: b.spots,
        goal,
        forbid,
        slack,
    })
}

/// The goal in one plain line: the fullest wording that fits in 60 characters.
fn brief(goal: &Goal, forbid: &[PieceKind], pieces: &[StagePiece]) -> String {
    let count = |k: PieceKind| pieces.iter().filter(|p| p.kind == k).count();
    let noun = |k: PieceKind, n: usize| {
        let word = match k {
            PieceKind::White => "white",
            PieceKind::Black => "black",
            PieceKind::Queen => "queen",
        };
        if n == 1 {
            word.to_string()
        } else {
            format!("{word}s")
        }
    };
    let all = |k: PieceKind| match count(k) {
        1 => format!("the {}", noun(k, 1)),
        2 => format!("both {}", noun(k, 2)),
        n => format!("all {n} {}", noun(k, n)),
    };
    // Each goal's wordings, fullest first.
    let texts: Vec<String> = match goal {
        Goal::PocketAll { kinds } if kinds.len() == 1 => vec![format!("Pot {}", all(kinds[0]))],
        Goal::PocketAll { kinds } if kinds.contains(&PieceKind::Queen) => vec![
            format!(
                "Pot the queen and {}, covering the queen",
                all(PieceKind::White)
            ),
            format!("Pot and cover the queen, and pot {}", all(PieceKind::White)),
        ],
        Goal::PocketAll { .. } => match count(PieceKind::White) + count(PieceKind::Black) {
            2 => vec!["Pot both coins".into()],
            n => vec![format!("Pot all {n} coins")],
        },
        Goal::PocketCount { kinds, count: need } => {
            let n = *need as usize;
            let have: usize = kinds.iter().map(|&k| count(k)).sum();
            let (one, many) = match kinds.as_slice() {
                [k] => (noun(*k, 1), noun(*k, have)),
                _ => ("coin".to_string(), "coins".to_string()),
            };
            let short = if n == 1 {
                format!("Pot a {one}")
            } else {
                format!("Pot {n} {many}")
            };
            if n < have {
                vec![format!("Pot {n} of the {have} {many}"), short]
            } else {
                vec![short]
            }
        }
        Goal::QueenCover => vec![
            "Pot the queen, then cover it with a coin".into(),
            "Pot the queen, then cover it".into(),
        ],
        Goal::CushionPot { count: 1 } => vec![
            "Bank the striker off a cushion and pot a coin".into(),
            "Pot a coin off a cushion".into(),
        ],
        Goal::CushionPot { count } => vec![
            format!("Pot {count} coins, banking the striker first"),
            format!("Pot {count} coins off a cushion"),
        ],
        Goal::SingleStrike { count } => vec![format!("Pot {count} coins with one strike")],
        Goal::Score { points } if count(PieceKind::Queen) > 0 => vec![
            format!("Score {points}: white 20, black 10, covered queen 50"),
            format!("Score {points} points"),
        ],
        Goal::Score { points } => vec![
            format!("Score {points} points: white 20, black 10"),
            format!("Score {points} points"),
        ],
    };
    let leave = if forbid.is_empty() {
        String::new()
    } else {
        let names: Vec<String> = forbid
            .iter()
            .map(|&k| format!("the {}", noun(k, count(k))))
            .collect();
        format!(" and leave {} alone", names.join(" and "))
    };
    let fits = |t: &String| t.chars().count() + leave.chars().count() <= 60;
    let text = texts
        .iter()
        .find(|t| fits(t))
        .unwrap_or(&texts[texts.len() - 1]);
    format!("{text}{leave}")
}

/// The six chapters: the mentor's drills, one technique a chapter, in the
/// order they are played. Chapter 1 opens with the four hand-made stages
/// already in journey.json.
fn plans() -> Vec<ChapterPlan> {
    use Make::{Clear, Count, Cushion, Double, Guarded, Queen, Score};
    use PieceKind::{Black, White};
    let slot = |name, make| Slot { name, make };
    let clear = |kind, n, cuts, decoys| Clear {
        kind,
        n,
        cuts,
        decoys,
    };
    let count = |kind, n, need, decoys| Count {
        kind,
        n,
        need,
        decoys,
    };
    let guarded = |kind, n, need, avoid, guards| Guarded {
        kind,
        n,
        need,
        avoid,
        guards,
    };
    let cushion = |n, need, decoys| Cushion { n, need, decoys };
    let queen = |covers, guards| Queen { covers, guards };
    let double = |n, guards| Double { n, guards };
    let score = |whites, blacks, queen, points, guards| Score {
        whites,
        blacks,
        queen,
        points,
        guards,
    };
    vec![
        ChapterPlan {
            name: "Chennai Terrace",
            board: "board.chennai",
            slots: vec![
                slot("Kite Over the Wall", clear(Some(White), 1, 0, 0)),
                slot("Filter Coffee", clear(Some(Black), 1, 0, 1)),
                slot("Jasmine String", clear(Some(White), 2, 0, 0)),
                slot("Kolam Line", clear(Some(White), 1, 1, 1)),
                slot("Tamarind Shade", clear(Some(Black), 1, 1, 2)),
                slot("Water Tank", clear(Some(Black), 2, 1, 0)),
                slot("Marina Breeze", clear(Some(White), 2, 1, 2)),
                slot("Terrace Champion", clear(Some(White), 2, 2, 1)),
            ],
        },
        ChapterPlan {
            name: "Mumbai Chawl",
            board: "board.mumbai",
            slots: vec![
                slot("Chawl Corridor", clear(None, 2, 0, 0)),
                slot("Cutting Chai", clear(Some(White), 1, 1, 1)),
                slot("Dabba Run", clear(Some(Black), 2, 1, 1)),
                slot("Local Train", count(None, 3, 2, 0)),
                slot("Monsoon Drip", clear(Some(White), 2, 2, 0)),
                slot("Dhobi Lines", clear(None, 2, 1, 1)),
                slot("Vada Pav Corner", clear(Some(Black), 2, 1, 2)),
                slot("Ganpati Lane", clear(Some(Black), 2, 2, 2)),
                slot("Balcony Gossip", clear(None, 2, 2, 1)),
                slot("Gully Cricket", count(None, 3, 2, 1)),
                slot("Marine Drive", clear(Some(White), 2, 2, 2)),
                slot("Mill Siren", clear(Some(Black), 2, 2, 3)),
            ],
        },
        ChapterPlan {
            name: "Kolkata Para Club",
            board: "board.kolkata",
            slots: vec![
                slot("Para Adda", cushion(2, 1, 0)),
                slot("Hooghly Bank", cushion(3, 1, 0)),
                slot("Tram Lines", cushion(1, 1, 0)),
                slot("Rosogolla Rebound", cushion(2, 1, 1)),
                slot("College Street", cushion(1, 1, 1)),
                slot("Rainy Afternoon", cushion(2, 1, 2)),
                slot("Howrah Bridge", cushion(3, 1, 1)),
                slot("Club Room", cushion(1, 1, 2)),
                slot("Phuchka Stall", cushion(2, 1, 2)),
                slot("Football Derby", cushion(1, 1, 3)),
                slot("Durga Puja", cushion(2, 1, 3)),
                slot("Victoria Memorial", cushion(3, 1, 2)),
            ],
        },
        ChapterPlan {
            name: "Goa Shack",
            board: "board.goa",
            slots: vec![
                slot("Sunset Queen", queen(2, 0)),
                slot("Beach Shack", queen(3, 0)),
                slot("Susegad", queen(1, 0)),
                slot("Fishing Boats", queen(1, 1)),
                slot("Feni and Fish Curry", queen(2, 0)),
                slot("Old Goa Chapel", queen(2, 1)),
                slot("Coconut Grove", queen(3, 1)),
                slot("Calangute Night", queen(2, 2)),
                slot("Monsoon Tide", queen(2, 2)),
                slot("Ferry Crossing", queen(1, 1)),
                slot("Carnival Queen", queen(3, 2)),
                slot("Feast of the Queen", queen(2, 3)),
            ],
        },
        ChapterPlan {
            name: "Jaipur Haveli",
            board: "board.jaipur",
            slots: vec![
                slot("Pink City Gate", guarded(Black, 2, 2, White, 2)),
                slot("Jharokha", guarded(Black, 2, 2, White, 1)),
                slot("Block Print", guarded(White, 2, 2, Black, 2)),
                slot("Courtyard Guards", guarded(Black, 3, 2, White, 2)),
                slot("Stepwell", guarded(Black, 2, 2, White, 3)),
                slot("Hawa Mahal", guarded(White, 2, 2, PieceKind::Queen, 1)),
                slot("Mirror Palace", guarded(White, 2, 2, Black, 3)),
                slot("Elephant Gate", guarded(Black, 2, 2, White, 4)),
                slot("Puppet Show", guarded(Black, 3, 2, White, 4)),
                slot("Desert Wind", guarded(White, 2, 2, Black, 3)),
                slot("Royal Treasury", guarded(Black, 3, 2, White, 4)),
                slot("Amber Fort", guarded(Black, 3, 2, White, 4)),
            ],
        },
        ChapterPlan {
            name: "Kerala Houseboat",
            board: "board.kerala",
            slots: vec![
                slot("Twin Oars", double(3, 0)),
                slot("Backwater Score", score(3, 2, false, 60, 0)),
                slot("Coir Rope", double(3, 0)),
                slot("Spice Market", cushion(2, 2, 0)),
                slot("Snake Boat", double(2, 0)),
                slot("Lantern Night", score(3, 0, false, 60, 2)),
                slot("Toddy Shop", double(3, 1)),
                slot("Kathakali", score(2, 2, true, 100, 0)),
                slot("Chinese Nets", guarded(White, 3, 2, Black, 4)),
                slot("Coconut Harvest", queen(1, 1)),
                slot("Vallam Kali", double(4, 1)),
                slot("Velu Anna's Board", score(3, 0, true, 110, 2)),
            ],
        },
    ]
}

/// Stages in the Journey.
const STAGES: usize = 72;
/// The difficulty the last stage aims for.
const LAST_TARGET: f64 = 75.0;
/// Hardness steps a planned stage is drawn at, evenly from 0 to 1, and the
/// draws made at each.
const SURVEY_STEPS: u32 = 9;
const SURVEY_DRAWS: u32 = 2;
/// What one unit of falling difficulty costs the selection, against the
/// squared distance from the ramp: enough that it falls only when nothing
/// else was drawn.
const FALL_COST: f64 = 1.0e6;

/// The difficulty the `k`th stage of the Journey aims for: the hand-made
/// stages' own, then a straight ramp from the last of them to
/// [`LAST_TARGET`] at the last stage.
fn target(k: usize, seeds: &[u32]) -> f64 {
    if let Some(&d) = seeds.get(k) {
        return f64::from(d);
    }
    let from = seeds.len().saturating_sub(1);
    let start = seeds.last().map_or(0.0, |&d| f64::from(d));
    lerp(
        start,
        LAST_TARGET,
        (k - from) as f64 / (STAGES - 1 - from) as f64,
    )
}

/// The fewest strikes a planned stage should need: one per coin it asks for,
/// and two for a queen and its cover. A layout the search wins in fewer
/// hides a lucky double, which is another lesson, so it is not used.
fn intended_par(make: Make) -> u32 {
    match make {
        Make::Clear { n, .. } => n as u32,
        Make::Count { need, .. } | Make::Guarded { need, .. } | Make::Cushion { need, .. } => need,
        Make::Queen { .. } => 2,
        Make::Double { .. } | Make::Score { .. } => 1,
    }
}

/// A stage for `slot` from one draw at hardness `h`, solved and measured,
/// or why it cannot be used.
fn candidate(id: &str, slot: &Slot, h: f64, seed: &str) -> Result<Stage, String> {
    let mut rng = Rng::new(seed_of(seed));
    let draft = draw(slot.make, h, &mut rng).ok_or("no room for the layout")?;
    let pieces: Vec<StagePiece> = draft
        .pieces
        .iter()
        .map(|s| StagePiece {
            kind: s.kind,
            x: (s.x * 100.0).round() as i64,
            y: (s.y * 100.0).round() as i64,
        })
        .collect();
    let mut stage = Stage {
        id: id.to_string(),
        name: slot.name.to_string(),
        brief: brief(&draft.goal, &draft.forbid, &pieces),
        pieces,
        goal: draft.goal,
        forbid: draft.forbid,
        shots: MAX_SHOTS,
        stars: [MAX_SHOTS; 3],
        par: 0,
        robustness: 0,
        difficulty: 0,
        solution: Vec::new(),
    };
    validate(&stage)?;
    let wins = solve_all(&stage);
    let par = wins.first().map(|w| w.len() as u32).ok_or("unsolved")?;
    if par < intended_par(slot.make) {
        return Err(format!("par {par} hides a lucky double"));
    }
    if par >= MAX_SHOTS {
        return Err(format!("par {par} leaves no strike to spare"));
    }
    stage.shots = (par + draft.slack).min(MAX_SHOTS);
    let solved = finish(&stage, wins)?;
    apply(&mut stage, solved)?;
    if stage.robustness < MIN_ROBUSTNESS {
        return Err(format!("robustness {}%", stage.robustness));
    }
    Ok(stage)
}

/// A usable stage and the hardness it was drawn at.
#[derive(Clone, Debug, serde::Serialize, serde::Deserialize)]
struct Drawn {
    h: f64,
    stage: Stage,
}

/// Draw at `h` and keep the stage if it is usable.
fn draw_into(pool: &mut Vec<Drawn>, id: &str, slot: &Slot, h: f64, seed: &str) {
    match candidate(id, slot, h, seed) {
        Ok(stage) => {
            eprintln!(
                "  {id} h {h:.3}: par {}/{} robustness {}% difficulty {}",
                stage.par, stage.shots, stage.robustness, stage.difficulty
            );
            pool.push(Drawn { h, stage });
        }
        Err(e) => eprintln!("  {id} h {h:.3}: {e}"),
    }
}

/// Every usable stage for `slot`, drawn across the range of hardness.
fn survey(id: &str, slot: &Slot) -> Vec<Drawn> {
    let mut pool = Vec::new();
    for step in 0..SURVEY_STEPS {
        let h = f64::from(step) / f64::from(SURVEY_STEPS - 1);
        for n in 0..SURVEY_DRAWS {
            draw_into(&mut pool, id, slot, h, &format!("{id}/{step}/{n}"));
        }
    }
    pool
}

/// Draws within [`NEAR`] of the ramp a pool should hold.
const NEAR: f64 = 3.0;
const NEAR_WANTED: usize = 4;
/// Rounds of extra draws at most, and the steps in hardness of each round's
/// draws around each of the two draws that came closest.
const REFINE_ROUNDS: u32 = 10;
const REFINE_STEPS: [f64; 4] = [0.0, 1.0 / 16.0, 1.0 / 8.0, -1.0 / 16.0];

/// The draws for one planned stage, and how many rounds of [`refine`] made
/// some of them. A cached pool resumes refining where it stopped, so it ends
/// as a run without the cache would.
#[derive(Clone, Debug, Default, serde::Serialize, serde::Deserialize)]
struct Pool {
    rounds: u32,
    draws: Vec<Drawn>,
}

/// Draw more where the ramp needs it: while the pool holds fewer than
/// [`NEAR_WANTED`] stages within [`NEAR`] of `aim`, draw again around the
/// hardness of the two draws that came closest, stepping toward the aim.
/// Difficulty varies a lot between draws at one hardness, so a survey alone
/// leaves gaps that a ramp that never falls cannot cross.
fn refine(id: &str, slot: &Slot, pool: &mut Pool, aim: f64) {
    let miss = |d: &Drawn| f64::from(d.stage.difficulty) - aim;
    while pool.rounds < REFINE_ROUNDS {
        if pool.draws.iter().filter(|d| miss(d).abs() <= NEAR).count() >= NEAR_WANTED {
            break;
        }
        let round = pool.rounds;
        let mut closest: Vec<(f64, f64)> = pool.draws.iter().map(|d| (miss(d), d.h)).collect();
        // Stable: equally close draws keep their order.
        closest.sort_by(|a, b| a.0.abs().total_cmp(&b.0.abs()));
        for (j, &(off, h)) in closest.iter().take(2).enumerate() {
            // Too hard steps the hardness down, too easy steps it up.
            let toward = if off > 0.0 { -1.0 } else { 1.0 };
            for (n, step) in REFINE_STEPS.iter().enumerate() {
                let h = (h + toward * step).clamp(0.0, 1.0);
                draw_into(
                    &mut pool.draws,
                    id,
                    slot,
                    h,
                    &format!("{id}/refine{round}/{j}/{n}"),
                );
            }
        }
        pool.rounds += 1;
    }
}

/// One stage from each pool, so that difficulty never falls, each chapter's
/// last stage (`strict`) is harder than the one before, and the whole stays
/// as close as it can to the ramp ([`target`]). Dynamic programming over
/// (stage, candidate); a fall is priced at [`FALL_COST`] a unit, so it
/// happens only where the pools leave no other way, and `audit` reports it.
fn select(seeds: &[u32], pools: &[Vec<Stage>], strict: &[bool]) -> Vec<Stage> {
    let start = seeds.last().copied().unwrap_or(0);
    let fall = |prev: u32, d: u32, strict: bool| {
        let need = if strict { prev + 1 } else { prev };
        f64::from(need.saturating_sub(d)) * FALL_COST
    };
    // cost[k][c]: the cheapest way to end stage k on candidate c, and the
    // candidate of stage k - 1 it came from.
    let mut cost: Vec<Vec<(f64, usize)>> = Vec::new();
    for (k, pool) in pools.iter().enumerate() {
        let aim = target(seeds.len() + k, seeds);
        let row = pool
            .iter()
            .map(|s| {
                let off = f64::from(s.difficulty) - aim;
                let here = off * off;
                if k == 0 {
                    return (here + fall(start, s.difficulty, strict[k]), 0);
                }
                let mut best = (f64::INFINITY, 0);
                for (p, prev) in pools[k - 1].iter().enumerate() {
                    let c = cost[k - 1][p].0 + fall(prev.difficulty, s.difficulty, strict[k]);
                    if c < best.0 {
                        best = (c, p);
                    }
                }
                (best.0 + here, best.1)
            })
            .collect();
        cost.push(row);
    }
    let mut picks = vec![0; pools.len()];
    if let Some(last) = cost.last() {
        let mut at = 0;
        for (c, &(v, _)) in last.iter().enumerate() {
            if v < last[at].0 {
                at = c;
            }
        }
        for k in (0..pools.len()).rev() {
            picks[k] = at;
            at = cost[k][at].1;
        }
    }
    picks
        .iter()
        .zip(pools)
        .map(|(&c, pool)| pool[c].clone())
        .collect()
}

/// Surveyed pools, kept between runs while the plans are tuned: a JSON map
/// from "id name make" to the pool. Set `JT_CACHE` to a file to use it, and
/// delete the file after changing how layouts are drawn or measured.
type Cache = std::collections::BTreeMap<String, Pool>;

fn cache_key(id: &str, slot: &Slot) -> String {
    format!("{id} {} {:?}", slot.name, slot.make)
}

fn read_cache() -> Cache {
    std::env::var("JT_CACHE")
        .ok()
        .and_then(|path| std::fs::read_to_string(path).ok())
        .and_then(|t| serde_json::from_str(&t).ok())
        .unwrap_or_default()
}

fn write_cache(cache: &Cache) {
    if let (Ok(path), Ok(text)) = (std::env::var("JT_CACHE"), serde_json::to_string(cache)) {
        let _ = std::fs::write(path, text);
    }
}

/// Build the Journey: chapter 1's hand-made stages, re-solved and measured,
/// then for every planned stage a pool of layouts drawn across the range of
/// hardness, of which [`select`] keeps the ones that make the smoothest ramp.
fn generate(j: &Journey) -> Result<Journey, String> {
    let mut seeds: Vec<Stage> = j
        .chapters
        .first()
        .map(|c| c.stages.iter().take(4).cloned().collect())
        .unwrap_or_default();
    if seeds.len() != 4 {
        return Err("chapter 1 must keep its four hand-made stages".into());
    }
    for seed in &mut seeds {
        let solved = solve_and_measure(seed)?;
        apply(seed, solved)?;
        eprintln!("{}: kept, difficulty {}", seed.id, seed.difficulty);
    }
    let seed_difficulty: Vec<u32> = seeds.iter().map(|s| s.difficulty).collect();
    let plans = plans();
    let mut pools = Vec::new();
    let mut strict = Vec::new();
    let mut empty = Vec::new();
    let mut cache = read_cache();
    let mut kept = Cache::new();
    for (ci, plan) in plans.iter().enumerate() {
        let first = if ci == 0 { seeds.len() + 1 } else { 1 };
        for (si, slot) in plan.slots.iter().enumerate() {
            let n = first + si;
            let id = format!("{}-{n}", ci + 1);
            let key = cache_key(&id, slot);
            let mut pool = cache.remove(&key).unwrap_or_else(|| Pool {
                rounds: 0,
                draws: survey(&id, slot),
            });
            let aim = target(seed_difficulty.len() + pools.len(), &seed_difficulty);
            refine(&id, slot, &mut pool, aim);
            eprintln!(
                "{id} {}: {} usable layouts after {} rounds, aim {aim:.1}",
                slot.name,
                pool.draws.len(),
                pool.rounds
            );
            if pool.draws.is_empty() {
                empty.push(format!("{id} ({})", slot.name));
            }
            pools.push(pool.draws.iter().map(|d| d.stage.clone()).collect());
            strict.push(n == 12);
            // Written as it goes, so an interrupted run loses one stage at
            // most; pools of stages the plans no longer have are dropped.
            kept.insert(key, pool);
            let mut all = kept.clone();
            all.extend(cache.iter().map(|(k, v)| (k.clone(), v.clone())));
            write_cache(&all);
        }
    }
    write_cache(&kept);
    if !empty.is_empty() {
        return Err(format!(
            "no layout drawn for {} was solved with robustness of {MIN_ROBUSTNESS}% or more",
            empty.join(", ")
        ));
    }
    // Briefs are worded afresh, so a cached pool never keeps an old wording.
    let mut picks = select(&seed_difficulty, &pools, &strict)
        .into_iter()
        .map(|mut s| {
            s.brief = brief(&s.goal, &s.forbid, &s.pieces);
            s
        });
    let mut chapters = Vec::new();
    for (ci, plan) in plans.iter().enumerate() {
        let mut stages = if ci == 0 { seeds.clone() } else { Vec::new() };
        stages.extend(picks.by_ref().take(plan.slots.len()));
        chapters.push(Chapter {
            number: ci as u32 + 1,
            name: plan.name.to_string(),
            board: plan.board.to_string(),
            stages,
        });
    }
    let out = Journey {
        version: j.version,
        chapters,
    };
    out.check()?;
    if out.stages().count() != STAGES {
        return Err(format!(
            "the plans make {} stages, not {STAGES}",
            out.stages().count()
        ));
    }
    Ok(out)
}

// ---------------------------------------------------------------------------
// The file
// ---------------------------------------------------------------------------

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
            o += &format!("          \"robustness\": {},\n", s.robustness);
            o += &format!("          \"difficulty\": {},\n", s.difficulty);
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

/// `sample <chapter-stage> h...`: draw a planned stage at each hardness and
/// report what it measures, for tuning the plans.
fn sample(args: &[&String]) -> Result<(), Box<dyn std::error::Error>> {
    let id = args.first().ok_or("sample <chapter-stage> h...")?;
    let (c, n) = id.split_once('-').ok_or("an id like 3-5")?;
    let (c, n): (usize, usize) = (c.parse()?, n.parse()?);
    let plans = plans();
    let offset = if c == 1 { 5 } else { 1 };
    let slot = plans
        .get(c - 1)
        .and_then(|p| p.slots.get(n.wrapping_sub(offset)))
        .ok_or("no such planned stage")?;
    for h in &args[1..] {
        let h: f64 = h.parse()?;
        for attempt in 0..3 {
            let mut rng = Rng::new(seed_of(&format!("{id}/sample{attempt}")));
            let Some(draft) = draw(slot.make, h, &mut rng) else {
                println!("h {h}: no layout");
                continue;
            };
            let pieces: Vec<StagePiece> = draft
                .pieces
                .iter()
                .map(|s| StagePiece {
                    kind: s.kind,
                    x: (s.x * 100.0).round() as i64,
                    y: (s.y * 100.0).round() as i64,
                })
                .collect();
            let mut stage = Stage {
                id: id.to_string(),
                name: slot.name.into(),
                brief: brief(&draft.goal, &draft.forbid, &pieces),
                pieces,
                goal: draft.goal,
                forbid: draft.forbid,
                shots: MAX_SHOTS,
                stars: [MAX_SHOTS; 3],
                par: 0,
                robustness: 0,
                difficulty: 0,
                solution: Vec::new(),
            };
            validate(&stage)?;
            let started = std::time::Instant::now();
            let wins = solve_all(&stage);
            let Some(par) = wins.first().map(|w| w.len() as u32) else {
                println!("h {h}: unsolved ({:.1} s)", started.elapsed().as_secs_f64());
                continue;
            };
            stage.shots = (par + draft.slack).min(MAX_SHOTS);
            let solved = finish(&stage, wins)?;
            println!(
                "h {h}: par {par}/{} robustness {}% difficulty {} ({:.1} s) {}",
                stage.shots,
                solved.robustness,
                solved.difficulty,
                started.elapsed().as_secs_f64(),
                stage.brief
            );
        }
    }
    Ok(())
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let check_only = args.iter().any(|a| a == "--check");
    let file = args
        .iter()
        .position(|a| a == "--file")
        .and_then(|i| args.get(i + 1))
        .map(PathBuf::from);
    let only: Vec<&String> = args
        .iter()
        .filter(|a| !a.starts_with("--") && Some(PathBuf::from(a)) != file)
        .collect();
    let path = file.clone().unwrap_or_else(journey_path);
    let mut j = challenge::parse_journey(&std::fs::read_to_string(&path)?)?;
    j.check()?;

    if only.first().is_some_and(|a| *a == "sample") {
        return sample(&only[1..]);
    }
    if only.first().is_some_and(|a| *a == "generate") {
        j = generate(&j)?;
        print!("{}", table(&j));
        for problem in audit(&j) {
            println!("warning: {problem}");
        }
        std::fs::write(&path, write_journey(&j))?;
        println!("wrote {}", path.display());
        return Ok(());
    }

    for chapter in &mut j.chapters {
        for stage in &mut chapter.stages {
            if !only.is_empty() && !only.contains(&&stage.id) {
                continue;
            }
            let started = std::time::Instant::now();
            let solved = solve_and_measure(stage)?;
            eprintln!(
                "{}: {} of {} strikes, robustness {}%, difficulty {} ({:.1} s)",
                stage.id,
                solved.solution.len(),
                stage.shots,
                solved.robustness,
                solved.difficulty,
                started.elapsed().as_secs_f64()
            );
            if std::env::var("JT_DETAIL").is_ok() {
                let mut scored = stage.clone();
                scored.stars = stars_for(solved.solution.len() as u32, stage.shots);
                for scale in [0.5, 1.0, 1.5, 2.0, 3.0, 4.0, 6.0] {
                    let (w, t) = measure(&scored, &solved.solution, scale);
                    eprint!("  x{scale}: {w}/{t}");
                }
                eprintln!();
            }
            if !check_only {
                apply(stage, solved)?;
            }
        }
    }
    j.check()?;
    print!("{}", table(&j));
    for problem in audit(&j) {
        println!("warning: {problem}");
    }
    if !check_only {
        std::fs::write(&path, write_journey(&j))?;
        println!("wrote {}", path.display());
    }
    Ok(())
}
