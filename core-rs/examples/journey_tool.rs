//! The Journey stage pipeline. It owns every computed field of
//! `unity/Assets/Carrom/Resources/Carrom/Data/journey.json`: `solution`,
//! `par`, `stars`, `robustness`, `replay` and `difficulty`. Those are never
//! hand-edited; author the layout, goal and strike limit and run this.
//! docs/design/journey.md ("The stage tool") is the full description.
//!
//! For each stage it:
//! 1. **validates** the layout (on the board, no overlaps, clear of the
//!    baseline strip and the pockets, ids within limits, a goal it can meet);
//! 2. **solves** it with a beam search over strikes: ghost-ball aims at
//!    every useful coin for every pocket (banked off a cushion too for
//!    cushion goals), from several placements at several powers, keeping the
//!    boards with the most goal progress, one strike deeper at a time;
//! 3. **chooses** a three-star line of `par` strikes from the search's wins:
//!    the most forgiving under plain wobbled replays, each strike moved to
//!    the middle of the window of strikes that still win;
//! 4. **measures** it on attempts that took no part in choosing it, by a
//!    wobbly hand (placement ±2 mm, direction ±0.4°, power ±2%): `replay` is
//!    the share of plain replays of the line that win with three stars (under
//!    50% the line is a knife-edge), `robustness` the share of attempts by a
//!    hand that recovers once it falls behind that win at all (under 30% the
//!    stage needs a kinder layout), and `difficulty` counts the failures and
//!    missed third stars of hands one to four times as wobbly;
//! 5. writes back `solution`, `par`, `stars` (`[par, par + 1, par + 2]`),
//!    `robustness`, `replay` and `difficulty`, and prints a table.
//!
//! `generate` builds the whole Journey: chapter 1's four hand-made stages,
//! then every stage of the chapter plans below, drawn across the range of
//! hardness, drawn again near the difficulty ramp, and selected so that
//! difficulty climbs through each chapter to a finale well above the rest.
//! The committed `journey.json` is its output.
//!
//! Floats only pick candidates, draw layouts and wobble the hand; every
//! strike is played by the integer core, which alone says whether a stage
//! is won.
//!
//!   cargo run --release --example journey_tool                 (from core-rs/)
//!   cargo run --release --example journey_tool -- 2-5 3-1     (only these)
//!   cargo run --release --example journey_tool -- --check     (validate, measure, write nothing)
//!   cargo run --release --example journey_tool -- --fresh     (re-measure on unseen attempts)
//!   cargo run --release --example journey_tool -- generate    (rebuild all 72 stages)
//!   cargo run --release --example journey_tool -- sample 3-5 0.2 0.8
//!                                     (draw a planned stage at these hardnesses)
//!
//! `--file <path>` works on another copy of the file. `JT_CACHE=<file>`
//! keeps `generate`'s draws between runs (see `Cache`).

use std::collections::{BTreeMap, HashSet};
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
/// Wins kept at each depth the search collects, to choose the most
/// forgiving from.
const WINS_KEPT: usize = 24;
/// The strike limit the search may use when a plan leaves it open.
pub const MAX_SHOTS: u32 = 6;

/// The wobbly hand of the robustness check.
pub const HAND_PLACE_MM: f64 = 2.0;
pub const HAND_DIR_DEG: f64 = 0.4;
pub const HAND_POWER: f64 = 0.02;
/// Attempts per hand: for a drawn layout's numbers (which build the ramp),
/// for the numbers written to the file, and for each judgement while a
/// solution is chosen and centred.
pub const TRIALS: u32 = 200;
pub const CONFIRM_TRIALS: u32 = 400;
const TUNE_TRIALS: u32 = 48;
/// Hands, as multiples of the robustness check's, that judge how forgiving
/// a line is while a solution is chosen.
const TUNE_SCALES: [f64; 3] = [1.0, 2.0, 3.0];
/// The most forgiving search wins that are centred before one is chosen.
const CENTRED: usize = 3;
/// A stage under this robustness (percent) needs a kinder layout.
pub const MIN_ROBUSTNESS: u32 = 30;
/// A three-star line that the plain hand replays with three stars less
/// often than this (percent) is a knife-edge.
pub const MIN_REPLAY: u32 = 50;
/// Strikes every stage allows beyond its solution: three stars at par, two
/// at par + 1, one at par + 2.
pub const SLACK: u32 = 2;
/// Each chapter's stage 12 stands at least this far above its other stages.
pub const FINALE_MARGIN: u32 = 4;
/// A fall within a chapter this small is measurement noise (the published
/// numbers have a standard deviation of about 1) when the Journey is
/// re-measured on fresh attempts.
pub const FALL_TOLERANCE: u32 = 3;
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

/// Goal progress as the search and the recovering hand weigh it: as
/// [`progress_key`], but a pending queen that the goal counts is already
/// worth its share (covering it is the next strike's job), and a board that
/// can never cover a queen its pocket goal needs is worth nothing. Without
/// this, boards that pot the coins first crowd out the ones that pot the
/// queen, and the only lines left end on a lucky queen-and-coin double.
fn value(s: &ChallengeState) -> (u32, u8) {
    let (mut have, queen) = progress_key(s);
    let allowed = |id: usize| !s.stage.forbid.iter().any(|k| k.is(id));
    let cover_left = (1..QUEEN).any(|id| s.pieces[id].on_board && allowed(id));
    match &s.stage.goal {
        Goal::PocketAll { kinds } if kinds.contains(&PieceKind::Queen) => {
            if s.queen != QueenState::Covered && !cover_left {
                return (0, 0);
            }
            if s.queen == QueenState::Pending {
                have += 1;
            }
        }
        Goal::PocketCount { kinds, .. }
            if kinds.contains(&PieceKind::Queen) && s.queen == QueenState::Pending =>
        {
            have += 1;
        }
        Goal::Score { .. } if s.queen == QueenState::Pending => have += challenge::QUEEN_POINTS,
        _ => {}
    }
    (have, queen)
}

/// How promising an unfinished board is, for keeping it in the beam.
fn promise(s: &ChallengeState) -> (u32, u8, i64, u32) {
    let (have, queen) = value(s);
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

/// Clean wins, in candidate order (at most [`WINS_KEPT`] a depth): those at
/// the shallowest depth the beam reaches one, and at every depth after it
/// up to `upto`. Empty when nothing wins within the limit.
fn search(stage: &Stage, banks: bool, upto: u32) -> Vec<Vec<ShotInput>> {
    let mut open = stage.clone();
    // Any clean win within the limit is a three-star win while searching.
    open.stars = [open.shots; 3];
    let mut layer: Vec<(Vec<ShotInput>, ChallengeState)> =
        vec![(Vec::new(), ChallengeState::new(&open))];
    let mut wins = Vec::new();
    for depth in 1..=open.shots {
        let mut jobs = Vec::new();
        let boards: Vec<ChallengeState> = layer.iter().map(|(_, s)| s.clone()).collect();
        for (b, (_, state)) in layer.iter().enumerate() {
            let use_banks = banks || matches!(state.stage.goal, Goal::CushionPot { .. });
            for aim in aims(state, &targets(state), use_banks) {
                jobs.push((b, aim.shot));
            }
        }
        let results = play_all(&jobs, &boards);
        let mut here = Vec::new();
        let mut next = Vec::new();
        let mut seen = HashSet::new();
        for ((b, shot), after) in jobs.iter().zip(results) {
            let Some(after) = after else { continue };
            let mut line = layer[*b].0.clone();
            line.push(*shot);
            match after.status {
                ChallengeStatus::Won { stars: 3 } => {
                    if here.len() < WINS_KEPT {
                        here.push(line);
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
        wins.extend(here);
        if !wins.is_empty() && depth >= upto {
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
    wins
}

/// Clean wins from the shortest depth found up to `upto` strikes: straight
/// aims first, banks only if those find nothing (cushion goals always bank).
pub fn solve_all(stage: &Stage, upto: u32) -> Vec<Vec<ShotInput>> {
    let wins = search(stage, false, upto);
    if wins.is_empty() {
        search(stage, true, upto)
    } else {
        wins
    }
}

/// The shortest clean win the search finds, if any.
pub fn solve(stage: &Stage) -> Option<Vec<ShotInput>> {
    solve_all(stage, 0).into_iter().next()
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

/// Which wobbles a measurement draws. Each purpose has its own seeds, so a
/// number is never reported from the attempts that chose what it measures:
/// `Tune` picks and centres the solution, `Select` gives a draw the numbers
/// the ramp is built from, `Confirm` gives the numbers written to the file,
/// and `Audit` re-measures the file on attempts nothing else has seen.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Seeds {
    Tune,
    Select,
    Confirm,
    Audit,
}

impl Seeds {
    fn base(self, stage: &Stage, what: &str, scale: f64) -> u64 {
        seed_of(&format!("{}/{self:?}/{what}", stage.id)) ^ scale.to_bits()
    }
}

/// `f(trial)` for `n` trials, spread over every core. Each trial draws from
/// its own seed, so results do not depend on how the trials are spread.
fn trials<T: Send>(n: u32, f: impl Fn(u32) -> T + Sync) -> Vec<T> {
    let threads = std::thread::available_parallelism().map_or(4, |n| n.get());
    let all: Vec<u32> = (0..n).collect();
    let chunk = all.len().div_ceil(threads).max(1);
    let f = &f;
    std::thread::scope(|scope| {
        let handles: Vec<_> = all
            .chunks(chunk)
            .map(|part| scope.spawn(move || part.iter().map(|&t| f(t)).collect::<Vec<_>>()))
            .collect();
        handles
            .into_iter()
            .flat_map(|h| h.join().expect("trial thread"))
            .collect()
    })
}

fn trial_rng(base: u64, t: u32) -> Rng {
    Rng::new(base.wrapping_add(u64::from(t) << 32))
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
/// toward the goal (a foul or a failed stage never does). It sees each
/// aim's exact result before it chooses, so it is a skilled player; the
/// plain [`replay_wins`] has no such help.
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
        let (have, queen) = value(&next);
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
        // Past the line's last strike with the stage still on, the hand is on its own.
        if on_line && (i >= marks.len() || outcome.foul || progress_key(&state) < marks[i]) {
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

/// Of `n` attempts by the recovering hand at `scale`: how many won, and how
/// many won with three stars.
fn measure(stage: &Stage, line: &[ShotInput], scale: f64, seeds: Seeds, n: u32) -> (u32, u32) {
    let marks = marks(stage, line);
    let base = seeds.base(stage, "hand", scale);
    let results = trials(n, |t| {
        attempt(stage, line, &marks, scale, &mut trial_rng(base, t))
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

/// Of `n` plain wobbled replays of the line at `scale` (every strike
/// wobbled, no recovery, nothing re-aimed), how many win with three stars.
fn replay_wins(stage: &Stage, line: &[ShotInput], scale: f64, seeds: Seeds, n: u32) -> u32 {
    let base = seeds.base(stage, "replay", scale);
    trials(n, |t| {
        let mut rng = trial_rng(base, t);
        let mut state = ChallengeState::new(stage);
        for shot in line {
            let shot = wobble(shot, scale, &mut rng);
            if challenge::apply_shot(&mut state, &shot, |_, _| {}).is_err()
                || state.status != ChallengeStatus::Playing
            {
                break;
            }
        }
        state.status == ChallengeStatus::Won { stars: 3 }
    })
    .into_iter()
    .filter(|&won| won)
    .count() as u32
}

/// What the tool reports about a stage and its solution.
#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize, serde::Deserialize)]
pub struct Numbers {
    /// Percent of the recovering hand's attempts that clear the stage.
    pub robustness: u32,
    /// Percent of plain replays of the solution that win with three stars.
    pub replay: u32,
    /// Failures and missed third stars of hands one to four times as wobbly.
    pub difficulty: u32,
}

/// The numbers of `line` on `stage`, from `n` attempts per hand on `seeds`.
pub fn numbers(stage: &Stage, line: &[ShotInput], seeds: Seeds, n: u32) -> Numbers {
    let mut lost = 0;
    let mut robustness = 0;
    for scale in DIFFICULTY_SCALES {
        let (wins, three) = measure(stage, line, scale, seeds, n);
        if scale == 1.0 {
            robustness = wins * 100 / n;
        }
        lost += 2 * n - wins - three;
    }
    let total = 2 * n * DIFFICULTY_SCALES.len() as u32;
    Numbers {
        robustness,
        replay: replay_wins(stage, line, 1.0, seeds, n) * 100 / n,
        difficulty: (lost * 100 / total).clamp(1, 100),
    }
}

// ---------------------------------------------------------------------------
// The pipeline
// ---------------------------------------------------------------------------

/// What the pipeline found for a stage.
#[derive(Clone, Debug)]
pub struct Solved {
    pub solution: Vec<ShotInput>,
    pub numbers: Numbers,
    /// Strikes for three stars: at least the solution's length.
    pub par: u32,
}

/// Validate: the core's layout rules, plus the tool's own limits.
pub fn validate(stage: &Stage) -> Result<(), String> {
    stage.check()?;
    if stage.name.is_empty() || stage.name.chars().count() > 24 {
        return Err("a name of 1 to 24 characters".into());
    }
    if stage.brief.is_empty() || stage.brief.chars().count() > 60 {
        return Err(format!(
            "a brief of 1 to 60 characters, not {:?}",
            stage.brief
        ));
    }
    if stage.shots > MAX_SHOTS {
        return Err(format!("at most {MAX_SHOTS} strikes"));
    }
    Ok(())
}

/// How forgiving a line is, on the tuning seeds only: plain replays that
/// win with three stars, summed over hands one to three times as wobbly. A
/// line in the middle of a wide window scores high; one on the edge of its
/// window, or in a window narrower than the hand, scores low.
fn forgiveness(stage: &Stage, line: &[ShotInput]) -> u32 {
    TUNE_SCALES
        .iter()
        .map(|&scale| replay_wins(stage, line, scale, Seeds::Tune, TUNE_TRIALS))
        .sum()
}

/// Whether the rest of a line, from `state`, wins with three stars on its
/// last strike (and not before, which would leave strikes unplayed).
fn wins_from(state: &ChallengeState, rest: &[ShotInput]) -> bool {
    let mut s = state.clone();
    for (i, shot) in rest.iter().enumerate() {
        if challenge::apply_shot(&mut s, shot, |_, _| {}).is_err()
            || (i + 1 < rest.len() && s.status != ChallengeStatus::Playing)
        {
            return false;
        }
    }
    s.status == ChallengeStatus::Won { stars: 3 }
}

/// The three ways a hand misses: along the baseline, in direction, in power.
#[derive(Clone, Copy, Debug)]
enum Axis {
    Place,
    Angle,
    Power,
}

/// Probes either side of a strike when its window is scanned: ±8 mm in
/// 0.25 mm steps, ±1.2° in 0.025° steps, ±15% in steps of 0.5% (at least
/// one unit of power).
const SCAN: [(Axis, i32); 3] = [(Axis::Place, 32), (Axis::Angle, 48), (Axis::Power, 30)];

fn shifted(shot: &ShotInput, axis: Axis, k: i32) -> Option<ShotInput> {
    let k = f64::from(k);
    match axis {
        Axis::Place => {
            let place = shot.place + (k * 0.25 * UNITS_PER_MM as f64).round() as i64;
            (place.abs() <= PARAMS.baseline_half).then_some(ShotInput { place, ..*shot })
        }
        Axis::Angle => {
            let (sin, cos) = (k * 0.025).to_radians().sin_cos();
            let (x, y) = (shot.dir_x as f64, shot.dir_y as f64);
            let dir_x = (x * cos - y * sin).round() as i64;
            let dir_y = (x * sin + y * cos).round() as i64;
            (dir_y > 0 && dir_x.abs() <= DIR_LIMIT && dir_y <= DIR_LIMIT).then_some(ShotInput {
                dir_x,
                dir_y,
                ..*shot
            })
        }
        Axis::Power => {
            let step = (f64::from(shot.power) * 0.005).max(1.0);
            let power = (f64::from(shot.power) + k * step).round() as i32;
            (1..=MAX_POWER)
                .contains(&power)
                .then_some(ShotInput { power, ..*shot })
        }
    }
}

/// Runs of consecutive probes along `axis` at which strike `i` still wins
/// (with the line's other strikes as they are), as `(first, last)` offsets.
fn windows(stage: &Stage, line: &[ShotInput], i: usize, axis: Axis, reach: i32) -> Vec<(i32, i32)> {
    let mut before = ChallengeState::new(stage);
    for shot in &line[..i] {
        challenge::apply_shot(&mut before, shot, |_, _| {}).expect("the line is legal");
    }
    let ok: Vec<bool> = (-reach..=reach)
        .map(|k| {
            shifted(&line[i], axis, k).is_some_and(|shot| {
                let mut rest = vec![shot];
                rest.extend_from_slice(&line[i + 1..]);
                wins_from(&before, &rest)
            })
        })
        .collect();
    let mut runs = Vec::new();
    let mut start = None;
    for (j, &good) in ok.iter().chain([false].iter()).enumerate() {
        let k = j as i32 - reach;
        match (good, start) {
            (true, None) => start = Some(k),
            (false, Some(s)) => {
                runs.push((s, k - 1));
                start = None;
            }
            _ => {}
        }
    }
    runs
}

/// Move each strike of `line` into the middle of the window of strikes that
/// still win. For each strike and each axis the window is scanned; the
/// middle of the run that holds the strike, and of the widest run, are
/// candidates, and a candidate is kept when the whole line then forgives
/// more of the tuning hand's misses. Twice over, as one axis moves the
/// window of another.
fn centre(stage: &Stage, mut line: Vec<ShotInput>) -> Vec<ShotInput> {
    let mut score = forgiveness(stage, &line);
    for _pass in 0..2 {
        let mut improved = false;
        for i in 0..line.len() {
            for (axis, reach) in SCAN {
                let runs = windows(stage, &line, i, axis, reach);
                let mut picks: Vec<i32> = Vec::new();
                if let Some(&(lo, hi)) = runs.iter().find(|(lo, hi)| (*lo..=*hi).contains(&0)) {
                    picks.push((lo + hi).div_euclid(2));
                }
                if let Some(&(lo, hi)) = runs.iter().max_by_key(|(lo, hi)| (hi - lo, -lo.abs())) {
                    picks.push((lo + hi).div_euclid(2));
                }
                picks.retain(|&k| k != 0);
                picks.dedup();
                for k in picks {
                    let Some(shot) = shifted(&line[i], axis, k) else {
                        continue;
                    };
                    let mut trial = line.clone();
                    trial[i] = shot;
                    let s = forgiveness(stage, &trial);
                    if s > score {
                        line = trial;
                        score = s;
                        improved = true;
                    }
                }
            }
        }
        if !improved {
            break;
        }
    }
    line
}

/// Solve and measure `stage` as it stands (its `shots` are kept), with the
/// numbers the file records. Its `par` never drops below the file's: that
/// is the plan's count of strikes, which a lucky double may undercut.
pub fn solve_and_measure(stage: &Stage) -> Result<Solved, String> {
    validate(stage).map_err(|e| format!("stage {}: {e}", stage.id))?;
    let wins = solve_all(stage, stage.par);
    let par = wins.first().map_or(0, |w| w.len() as u32).max(stage.par);
    let solution = choose(stage, par, wins)?;
    let mut scored = stage.clone();
    scored.stars = stars_for(par, stage.shots);
    Ok(Solved {
        numbers: numbers(&scored, &solution, Seeds::Confirm, CONFIRM_TRIALS),
        solution,
        par,
    })
}

/// The solution for `stage`, three stars within `par`, from the search's
/// wins: the few that forgive the tuning hand most are centred in their
/// windows, and the most forgiving of those is kept (ties keep the
/// search's order). Only lines of exactly `par` strikes are weighed when
/// there are any, so the solution shows the stage as planned.
pub fn choose(
    stage: &Stage,
    par: u32,
    wins: Vec<Vec<ShotInput>>,
) -> Result<Vec<ShotInput>, String> {
    if wins.is_empty() {
        return Err(format!(
            "stage {}: no solution within {} strikes",
            stage.id, stage.shots
        ));
    }
    let mut scored = stage.clone();
    scored.stars = stars_for(par, stage.shots);
    // The solution teaches the stage as planned, one piece a strike: a
    // shorter line that leans on a double is kept only when the search
    // found nothing of par's length.
    let mut wins = wins;
    if wins.iter().any(|w| w.len() as u32 == par) {
        wins.retain(|w| w.len() as u32 == par);
    }
    let mut ranked: Vec<(u32, Vec<ShotInput>)> = wins
        .into_iter()
        .map(|line| (forgiveness(&scored, &line), line))
        .collect();
    // Stable: equally forgiving lines keep the search's order.
    ranked.sort_by_key(|(f, _)| std::cmp::Reverse(*f));
    let mut best: Option<(u32, Vec<ShotInput>)> = None;
    for (_, line) in ranked.into_iter().take(CENTRED) {
        let line = centre(&scored, line);
        let f = forgiveness(&scored, &line);
        if best.as_ref().is_none_or(|(b, _)| f > *b) {
            best = Some((f, line));
        }
    }
    Ok(best.expect("at least one win").1)
}

/// `[s3, s2, s1]` for a solution of `best` strikes and a limit of `shots`.
pub fn stars_for(best: u32, shots: u32) -> [u32; 3] {
    [best, (best + 1).min(shots), shots]
}

/// Write a pipeline result into its stage, and prove it.
pub fn apply(stage: &mut Stage, solved: Solved) -> Result<(), String> {
    stage.par = solved.par;
    stage.stars = stars_for(solved.par, stage.shots);
    stage.solution = solved.solution;
    set_numbers(stage, solved.numbers);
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

fn set_numbers(stage: &mut Stage, n: Numbers) {
    stage.robustness = n.robustness;
    stage.replay = n.replay;
    stage.difficulty = n.difficulty;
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
        "{:<5} {:<20} {:<12} {:<6} {:>5} {:>6} {:>6} {:>4}  {}\n",
        "id", "name", "goal", "forbid", "s3/s1", "robust", "replay", "diff", "brief"
    );
    for s in j.stages() {
        let forbid = s
            .forbid
            .iter()
            .map(|k| format!("{k:?}").to_lowercase())
            .collect::<Vec<_>>()
            .join(",");
        o += &format!(
            "{:<5} {:<20} {:<12} {:<6} {:>5} {:>5}% {:>5}% {:>4}  {}\n",
            s.id,
            s.name,
            goal_text(&s.goal),
            forbid,
            format!("{}/{}", s.stars[0], s.shots),
            s.robustness,
            s.replay,
            s.difficulty,
            s.brief
        );
    }
    o
}

/// Problems with the Journey as a whole: weak stages, and a ramp that does
/// not hold (see [`ramp_problems`]).
pub fn audit(j: &Journey) -> Vec<String> {
    let mut problems = Vec::new();
    for s in j.stages() {
        if s.robustness < MIN_ROBUSTNESS {
            problems.push(format!(
                "{}: robustness {}% is under {MIN_ROBUSTNESS}%: move the pieces or allow more strikes",
                s.id, s.robustness
            ));
        }
        if s.replay < MIN_REPLAY {
            problems.push(format!(
                "{}: replay {}% is under {MIN_REPLAY}%: the three-star line is a knife-edge",
                s.id, s.replay
            ));
        }
    }
    let chapters: Vec<Vec<u32>> = j
        .chapters
        .iter()
        .map(|c| c.stages.iter().map(|s| s.difficulty).collect())
        .collect();
    problems.extend(ramp_problems(&chapters, 0, FINALE_MARGIN));
    problems
}

/// Where a Journey's difficulties break the ramp: within a chapter a stage
/// may not fall more than `tolerance` below the one before; each chapter's
/// stage 12 must stand `margin` above every other stage of its chapter;
/// each later chapter opens below the finale before it and climbs to a
/// harder finale of its own.
pub fn ramp_problems(chapters: &[Vec<u32>], tolerance: u32, margin: u32) -> Vec<String> {
    let mut problems = Vec::new();
    let mut last_finale: Option<u32> = None;
    for (c, d) in chapters.iter().enumerate() {
        let id = |n: usize| format!("{}-{}", c + 1, n + 1);
        let Some((&finale, rest)) = d.split_last() else {
            continue;
        };
        for n in 1..rest.len() {
            if rest[n] + tolerance < rest[n - 1] {
                problems.push(format!(
                    "{}: difficulty {} falls more than {tolerance} below {} ({})",
                    id(n),
                    rest[n],
                    id(n - 1),
                    rest[n - 1]
                ));
            }
        }
        let peak = rest.iter().copied().max().unwrap_or(0);
        if finale < peak + margin {
            problems.push(format!(
                "{}: the finale's difficulty {finale} is not {margin} above the chapter's hardest other stage ({peak})",
                id(d.len() - 1)
            ));
        }
        if let Some(prev) = last_finale {
            if rest.first().is_some_and(|&open| open >= prev) {
                problems.push(format!(
                    "{}: chapter {} should open below the finale before it ({prev})",
                    id(0),
                    c + 1
                ));
            }
            if finale <= prev {
                problems.push(format!(
                    "{}: the finale ({finale}) is not harder than the last chapter's ({prev})",
                    id(d.len() - 1)
                ));
            }
        }
        last_finale = Some(finale);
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
    /// `n` on the cushions, among `decoys` coins away from every lane. With
    /// `guards`, the cushion coins are whites and that many forbidden
    /// blacks stand by their lanes.
    Cushion {
        n: usize,
        need: u32,
        decoys: usize,
        guards: usize,
    },
    /// Pot and cover the queen with one of `covers`; `guards` forbidden blacks.
    Queen { covers: usize, guards: usize },
    /// Pot the queen and every one of `whites`, covering the queen.
    QueenClear { whites: usize },
    /// Two coins with one strike, among `n`; `guards` forbidden queens.
    Double { n: usize, guards: usize },
    /// Reach `points` from these pieces, with more on the board than the
    /// target needs, so the player picks which to pot.
    Score {
        whites: usize,
        blacks: usize,
        queen: bool,
        points: u32,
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

/// A drawn layout and its goal.
struct Draft {
    pieces: Vec<Spot>,
    goal: Goal,
    forbid: Vec<PieceKind>,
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
    let (goal, forbid) = match make {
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
            (Goal::PocketAll { kinds: goal_kinds }, vec![])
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
            (goal, vec![avoid])
        }
        Make::Cushion {
            n,
            need,
            decoys,
            guards,
        } => {
            let rails = if guards > 0 {
                vec![White; n]
            } else {
                mixed(None, n)
            };
            if !rails_on(&mut b, &rails, h, rng) {
                return None;
            }
            for kind in mixed(None, n + decoys).into_iter().skip(n) {
                b.scatter(kind, rng).then_some(())?;
            }
            for _ in 0..guards {
                b.guard(Black, guard_gap(h), rng).then_some(())?;
            }
            let forbid = if guards > 0 { vec![Black] } else { vec![] };
            (Goal::CushionPot { count: need }, forbid)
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
            (Goal::QueenCover, forbid)
        }
        Make::QueenClear { whites } => {
            let mut kinds = vec![Queen];
            kinds.extend(std::iter::repeat_n(White, whites));
            if !targets_on(&mut b, &kinds, &vec![Lie::Any; kinds.len()], h, rng) {
                return None;
            }
            (
                Goal::PocketAll {
                    kinds: vec![Queen, White],
                },
                vec![],
            )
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
            (Goal::SingleStrike { count: 2 }, forbid)
        }
        Make::Score {
            whites,
            blacks,
            queen,
            points,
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
            (Goal::Score { points }, vec![])
        }
    };
    Some(Draft {
        pieces: b.spots,
        goal,
        forbid,
    })
}

/// The goal in one plain line of at most 60 characters: what to pot, how
/// many of how many, the point values of a score, that a potted queen must
/// be covered on the next strike, and what to leave alone. The fullest
/// wording that fits is used; `None` if none does, and the draw is dropped.
pub fn brief(goal: &Goal, forbid: &[PieceKind], pieces: &[StagePiece]) -> Option<String> {
    use PieceKind::{Black, Queen, White};
    let count = |k: PieceKind| pieces.iter().filter(|p| p.kind == k).count();
    let noun = |k: PieceKind, n: usize| {
        let word = match k {
            White => "white",
            Black => "black",
            Queen => "queen",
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
    // The coins that may fall, named as precisely as the layout allows: a
    // stage whose only allowed coins are whites asks for "a white".
    let allowed = |k: PieceKind| count(k) > 0 && !forbid.contains(&k);
    let coin = match (allowed(White), allowed(Black)) {
        (true, false) => "white",
        (false, true) => "black",
        _ => "coin",
    };
    let coins = format!("{coin}s");
    let texts: Vec<String> = match goal {
        Goal::PocketAll { kinds } if kinds.contains(&Queen) => {
            let rest: Vec<String> = kinds
                .iter()
                .filter(|&&k| k != Queen)
                .map(|&k| all(k))
                .collect();
            let rest = rest.join(" and ");
            vec![
                format!("Pot the queen, cover it next strike, and pot {rest}"),
                format!("Pot the queen, cover it next strike, pot {rest}"),
            ]
        }
        Goal::PocketAll { kinds } => {
            let parts: Vec<String> = kinds.iter().map(|&k| all(k)).collect();
            vec![format!("Pot {}", parts.join(" and "))]
        }
        Goal::PocketCount { kinds, count: need } => {
            let n = *need as usize;
            let have: usize = kinds.iter().map(|&k| count(k)).sum();
            match kinds.as_slice() {
                [k] if n < have => vec![format!("Pot {n} of the {have} {}", noun(*k, have))],
                [k] if n == 1 => vec![format!("Pot the {}", noun(*k, 1))],
                [k] => vec![format!("Pot {n} {}", noun(*k, n))],
                _ => vec![format!("Pot any {n} whites or blacks")],
            }
        }
        Goal::QueenCover => vec![
            format!("Pot the queen, then cover it with a {coin} on the next strike"),
            "Pot the queen, then cover it on the next strike".into(),
            "Pot the queen, cover it next strike".into(),
        ],
        Goal::CushionPot { count: 1 } => vec![
            format!("Bank the striker off a cushion and pot a {coin}"),
            format!("Bank off a cushion and pot a {coin}"),
        ],
        Goal::CushionPot { count } => vec![
            format!("Pot {count} {coins}, banking the striker off a cushion each time"),
            format!("Pot {count} {coins}, banking off a cushion each time"),
            format!("Pot {count} {coins}, each off a cushion bank"),
            format!("Pot {count} {coins} off cushion banks"),
        ],
        Goal::SingleStrike { count } => vec![format!("Pot {count} {coins} with one strike")],
        Goal::Score { points } if allowed(Queen) => vec![
            format!("Score {points}: white 20, black 10, covered queen 50"),
            format!("Score {points}: W 20, B 10, covered queen 50"),
        ],
        Goal::Score { points } => vec![format!("Score {points} points: white 20, black 10")],
    };
    let names: Vec<String> = forbid
        .iter()
        .map(|&k| format!("the {}", noun(k, count(k))))
        .collect();
    let names = names.join(" and ");
    let leaves: Vec<String> = if forbid.is_empty() {
        vec![String::new()]
    } else {
        vec![
            format!(" and leave {names} alone"),
            format!("; leave {names} alone"),
        ]
    };
    texts
        .iter()
        .flat_map(|t| leaves.iter().map(move |l| format!("{t}{l}")))
        .find(|t| t.chars().count() <= 60)
}

/// The six chapters: the mentor's drills, one technique a chapter, in the
/// order they are played. Chapter 1 opens with the four hand-made stages
/// already in journey.json. Each chapter mixes goals around its technique,
/// and its stage 12 asks for more than any stage before it.
fn plans() -> Vec<ChapterPlan> {
    use Make::{Clear, Count, Cushion, Double, Guarded, Queen, QueenClear, Score};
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
    let cushion = |n, need, decoys, guards| Cushion {
        n,
        need,
        decoys,
        guards,
    };
    let queen = |covers, guards| Queen { covers, guards };
    let queen_clear = |whites| QueenClear { whites };
    let double = |n, guards| Double { n, guards };
    let score = |whites, blacks, queen, points| Score {
        whites,
        blacks,
        queen,
        points,
    };
    vec![
        ChapterPlan {
            name: "Chennai Terrace",
            board: "board.chennai",
            slots: vec![
                slot("Kite Over the Wall", clear(Some(Black), 1, 0, 1)),
                slot("Filter Coffee", clear(Some(White), 2, 0, 0)),
                slot("Jasmine String", clear(None, 2, 0, 0)),
                slot("Kolam Line", clear(Some(White), 1, 1, 1)),
                slot("Tamarind Shade", count(Some(Black), 3, 2, 0)),
                slot("Water Tank", clear(Some(Black), 2, 1, 1)),
                slot("Marina Breeze", count(None, 3, 2, 0)),
                slot("Terrace Champion", clear(Some(White), 3, 1, 0)),
            ],
        },
        ChapterPlan {
            name: "Mumbai Chawl",
            board: "board.mumbai",
            slots: vec![
                slot("Chawl Corridor", clear(None, 2, 1, 0)),
                slot("Cutting Chai", clear(Some(White), 1, 1, 1)),
                slot("Dabba Run", clear(Some(Black), 2, 1, 1)),
                slot("Local Train", count(None, 3, 2, 0)),
                slot("Monsoon Drip", clear(Some(White), 2, 2, 0)),
                slot("Dhobi Lines", count(Some(Black), 3, 2, 1)),
                slot("Vada Pav Corner", score(2, 2, false, 50)),
                slot("Ganpati Lane", clear(Some(Black), 2, 2, 2)),
                slot("Balcony Gossip", count(Some(White), 3, 2, 2)),
                slot("Gully Cricket", count(None, 3, 2, 1)),
                slot("Marine Drive", count(None, 4, 3, 0)),
                slot("Mill Siren", clear(None, 3, 3, 1)),
            ],
        },
        ChapterPlan {
            name: "Kolkata Para Club",
            board: "board.kolkata",
            slots: vec![
                slot("Para Adda", cushion(2, 1, 0, 0)),
                slot("Hooghly Bank", cushion(3, 1, 0, 0)),
                slot("Tram Lines", cushion(1, 1, 1, 0)),
                slot("Rosogolla Rebound", cushion(2, 1, 0, 1)),
                slot("College Street", cushion(2, 1, 2, 0)),
                slot("Rainy Afternoon", cushion(2, 2, 0, 0)),
                slot("Howrah Bridge", cushion(1, 1, 0, 2)),
                slot("Club Room", cushion(3, 2, 1, 0)),
                slot("Phuchka Stall", cushion(2, 1, 3, 0)),
                slot("Football Derby", cushion(2, 2, 0, 1)),
                slot("Durga Puja", cushion(3, 2, 2, 0)),
                slot("Victoria Memorial", cushion(3, 2, 0, 2)),
            ],
        },
        ChapterPlan {
            name: "Goa Shack",
            board: "board.goa",
            slots: vec![
                slot("Sunset Queen", queen(2, 0)),
                slot("Beach Shack", queen(3, 0)),
                slot("Susegad", queen_clear(1)),
                slot("Fishing Boats", queen(1, 1)),
                slot("Feni and Fish Curry", score(2, 1, true, 70)),
                slot("Old Goa Chapel", queen(2, 1)),
                slot("Coconut Grove", queen(3, 1)),
                slot("Calangute Night", queen(2, 2)),
                slot("Monsoon Tide", score(2, 2, true, 80)),
                slot("Ferry Crossing", queen(1, 2)),
                slot("Carnival Queen", queen(3, 3)),
                slot("Feast of the Queen", queen_clear(2)),
            ],
        },
        ChapterPlan {
            name: "Jaipur Haveli",
            board: "board.jaipur",
            slots: vec![
                slot("Pink City Gate", guarded(Black, 2, 2, White, 1)),
                slot("Jharokha", guarded(White, 2, 2, Black, 2)),
                slot("Block Print", guarded(Black, 3, 2, White, 2)),
                slot("Courtyard Guards", guarded(Black, 2, 2, White, 3)),
                slot("Stepwell", cushion(2, 1, 0, 2)),
                slot("Hawa Mahal", guarded(White, 2, 2, PieceKind::Queen, 1)),
                slot("Mirror Palace", queen(2, 3)),
                slot("Elephant Gate", guarded(Black, 2, 2, White, 4)),
                slot("Puppet Show", guarded(White, 3, 2, Black, 4)),
                slot("Desert Wind", cushion(2, 2, 0, 2)),
                slot("Royal Treasury", guarded(White, 2, 2, Black, 4)),
                slot("Amber Fort", guarded(Black, 3, 3, White, 4)),
            ],
        },
        ChapterPlan {
            name: "Kerala Houseboat",
            board: "board.kerala",
            slots: vec![
                slot("Twin Oars", double(3, 0)),
                slot("Backwater Score", score(3, 2, false, 60)),
                slot("Coir Rope", cushion(3, 2, 1, 0)),
                slot("Spice Market", guarded(White, 3, 2, Black, 3)),
                slot("Snake Boat", double(2, 0)),
                slot("Lantern Night", score(2, 2, true, 80)),
                slot("Toddy Shop", queen(3, 2)),
                slot("Kathakali", cushion(2, 2, 2, 1)),
                slot("Chinese Nets", guarded(Black, 3, 3, White, 3)),
                slot("Coconut Harvest", queen_clear(2)),
                slot("Vallam Kali", double(4, 1)),
                slot("Seba Master's Board", score(3, 2, true, 90)),
            ],
        },
    ]
}

/// Stages in the Journey.
const STAGES: usize = 72;
/// The ramp, chapter by chapter: the difficulty its stage 1 and its stage 11
/// aim for (stages between climb evenly); its stage 12 aims [`FINALE_GAP`]
/// above stage 11. Each chapter opens below the finale before it, a
/// breather, and climbs past it. Chapter 1's first four stages are the
/// hand-made ones, and its climb starts from them.
const RAMP: [(f64, f64); 6] = [
    (5.0, 24.0),
    (20.0, 33.0),
    (30.0, 42.0),
    (38.0, 50.0),
    (46.0, 58.0),
    (54.0, 66.0),
];
const FINALE_GAP: f64 = 7.0;
/// Hardness steps a planned stage is drawn at, evenly from 0 to 1, and the
/// draws made at each.
const SURVEY_STEPS: u32 = 9;
const SURVEY_DRAWS: u32 = 2;
/// What one unit of a broken ramp costs the selection, against the squared
/// distance from the ramp: enough that it breaks only when nothing else
/// was drawn.
const FALL_COST: f64 = 1.0e6;

/// The difficulty stage `n` (from 1) of chapter `c` (from 0) aims for. In
/// chapter 1, `seeds` are the hand-made stages' own.
fn target(c: usize, n: usize, seeds: &[u32]) -> f64 {
    if c == 0
        && let Some(&d) = seeds.get(n - 1)
    {
        return f64::from(d);
    }
    let (open, eleven) = RAMP[c];
    let (from, start) = match (c, seeds.last()) {
        (0, Some(&d)) => (seeds.len(), f64::from(d)),
        _ => (1, open),
    };
    if n == 12 {
        return eleven + FINALE_GAP;
    }
    lerp(start, eleven, (n - from) as f64 / (11 - from) as f64)
}

/// What the selection asks of a stage's difficulty `d` after the stage
/// before it (`prev`): within a chapter, never below it; a finale
/// [`FINALE_MARGIN`] above it; a chapter's stage 1 below the finale before.
/// Returns how far `d` misses.
fn ramp_miss(n: usize, prev: u32, d: u32) -> u32 {
    match n {
        1 => (d + 1).saturating_sub(prev),
        12 => (prev + FINALE_MARGIN).saturating_sub(d),
        _ => prev.saturating_sub(d),
    }
}

/// The fewest pieces that reach `points`, the queen counting only with a
/// coin to cover it.
fn fewest_pieces(whites: usize, blacks: usize, queen: bool, points: u32) -> u32 {
    let mut best = u32::MAX;
    for q in 0..=u32::from(queen) {
        for w in 0..=whites as u32 {
            for b in 0..=blacks as u32 {
                if q == 1 && w + b == 0 {
                    continue;
                }
                if 50 * q + 20 * w + 10 * b >= points {
                    best = best.min(q + w + b);
                }
            }
        }
    }
    best
}

/// The strikes a planned stage asks for three stars: one per piece it asks
/// for, with a queen and its cover as two. A layout the search wins in
/// fewer allows a double; three stars still need only one piece a strike.
fn intended_par(make: Make) -> u32 {
    match make {
        Make::Clear { n, .. } => n as u32,
        Make::Count { need, .. } | Make::Guarded { need, .. } | Make::Cushion { need, .. } => need,
        Make::Queen { .. } => 2,
        Make::QueenClear { whites } => whites as u32 + 1,
        Make::Double { .. } => 1,
        Make::Score {
            whites,
            blacks,
            queen,
            points,
        } => fewest_pieces(whites, blacks, queen, points),
    }
}

/// A stage for `slot` from one draw at hardness `h`, solved and measured on
/// the selection seeds, or why it cannot be used.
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
    let brief = brief(&draft.goal, &draft.forbid, &pieces).ok_or("no brief fits")?;
    let mut stage = Stage {
        id: id.to_string(),
        name: slot.name.to_string(),
        brief,
        pieces,
        goal: draft.goal,
        forbid: draft.forbid,
        shots: MAX_SHOTS,
        stars: [MAX_SHOTS; 3],
        par: 0,
        robustness: 0,
        replay: 0,
        difficulty: 0,
        solution: Vec::new(),
    };
    validate(&stage)?;
    let intended = intended_par(slot.make);
    let wins = solve_all(&stage, intended);
    let found = wins.first().map(|w| w.len() as u32).ok_or("unsolved")?;
    // Three stars never ask for more than one strike a piece: a layout
    // that allows a double keeps it as a bonus, not a requirement.
    let par = found.max(intended);
    if par + SLACK > MAX_SHOTS {
        return Err(format!(
            "par {par} leaves no room for {SLACK} spare strikes"
        ));
    }
    stage.shots = par + SLACK;
    let solution = choose(&stage, par, wins)?;
    let mut scored = stage.clone();
    scored.stars = stars_for(par, stage.shots);
    let numbers = numbers(&scored, &solution, Seeds::Select, TRIALS);
    apply(
        &mut stage,
        Solved {
            solution,
            numbers,
            par,
        },
    )?;
    usable(&numbers).map_err(|e| {
        if std::env::var("JT_DUMP").is_ok() {
            println!("{}", one(&stage));
        }
        format!(
            "{e} (par {par}, robustness {}%, difficulty {})",
            numbers.robustness, numbers.difficulty
        )
    })?;
    Ok(stage)
}

/// Whether a stage's numbers clear the floors.
fn usable(n: &Numbers) -> Result<(), String> {
    if n.robustness < MIN_ROBUSTNESS {
        return Err(format!("robustness {}%", n.robustness));
    }
    if n.replay < MIN_REPLAY {
        return Err(format!("replay {}%", n.replay));
    }
    Ok(())
}

/// A usable stage, the hardness it was drawn at, and once it has been
/// confirmed, its numbers on the confirmation seeds.
#[derive(Clone, Debug, serde::Serialize, serde::Deserialize)]
struct Drawn {
    h: f64,
    stage: Stage,
    #[serde(default)]
    confirmed: Option<Numbers>,
}

impl Drawn {
    /// The difficulty the selection believes: the confirmed one once known.
    fn difficulty(&self) -> u32 {
        self.confirmed
            .map_or(self.stage.difficulty, |n| n.difficulty)
    }
    /// Whether it may still be picked: a draw that fails its floors on the
    /// confirmation seeds may not.
    fn eligible(&self) -> bool {
        self.confirmed.is_none_or(|n| usable(&n).is_ok())
    }
}

/// Draw at `h` and keep the stage if it is usable.
fn draw_into(pool: &mut Vec<Drawn>, id: &str, slot: &Slot, h: f64, seed: &str) {
    match candidate(id, slot, h, seed) {
        Ok(stage) => {
            eprintln!(
                "  {id} h {h:.3}: par {}/{} robustness {}% replay {}% difficulty {}",
                stage.par, stage.shots, stage.robustness, stage.replay, stage.difficulty
            );
            pool.push(Drawn {
                h,
                stage,
                confirmed: None,
            });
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
const REFINE_ROUNDS: u32 = 8;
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
/// leaves gaps in the ramp.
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
        if closest.is_empty() {
            // Nothing usable yet: draw across the range again.
            for step in 0..SURVEY_STEPS {
                let h = f64::from(step) / f64::from(SURVEY_STEPS - 1);
                draw_into(
                    &mut pool.draws,
                    id,
                    slot,
                    h,
                    &format!("{id}/again{round}/{step}"),
                );
            }
        }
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

/// Where each planned stage sits: its chapter (from 0) and number (from 1).
struct Place {
    chapter: usize,
    n: usize,
}

/// One draw from each pool, so that the ramp holds ([`ramp_miss`], and each
/// finale stands above the last chapter's) and the whole stays as close as
/// it can to its aims ([`target`]). Dynamic programming over (stage, draw,
/// the last chapter's finale); a broken ramp is priced at [`FALL_COST`] a
/// unit, so it breaks only where the pools leave no other way, and `audit`
/// reports it. Draws that failed confirmation are never picked.
fn select(seeds: &[u32], pools: &[Vec<Drawn>], places: &[Place]) -> Result<Vec<usize>, String> {
    let start = seeds.last().copied().unwrap_or(0);
    // The finale a chapter must beat was picked twelve stages back, so it
    // rides in the state. Without it a hard finale could be picked that the
    // next chapter's pool cannot top (40 mm coins: 5-12 at 73 over a 6-12
    // whose usable draws stop at 64).
    type State = (usize, Option<u32>);
    // layers[k][state]: the cheapest way to end stage k in that state, and
    // the state of stage k - 1 it came from.
    let mut layers: Vec<BTreeMap<State, (f64, State)>> = Vec::new();
    for (k, pool) in pools.iter().enumerate() {
        let at = &places[k];
        let aim = target(at.chapter, at.n, seeds);
        let mut layer = BTreeMap::new();
        for (c, s) in pool.iter().enumerate() {
            if !s.eligible() {
                continue;
            }
            let d = s.difficulty();
            let off = f64::from(d) - aim;
            let here = off * off;
            if k == 0 {
                let first = here + f64::from(ramp_miss(at.n, start, d)) * FALL_COST;
                layer.insert((c, None), (first, (0, None)));
                continue;
            }
            for (&(p, finale), &(before, _)) in &layers[k - 1] {
                let prev = pools[k - 1][p].difficulty();
                // A chapter's stage 1 comes straight after the finale it
                // must later beat.
                let beat = if at.n == 1 { Some(prev) } else { finale };
                let mut miss = ramp_miss(at.n, prev, d);
                if at.n == 12 {
                    miss += beat.map_or(0, |f| (f + 1).saturating_sub(d));
                }
                let total = before + f64::from(miss) * FALL_COST + here;
                let best = layer
                    .entry((c, beat))
                    .or_insert((f64::INFINITY, (p, finale)));
                if total < best.0 {
                    *best = (total, (p, finale));
                }
            }
        }
        if layer.is_empty() {
            return Err(format!(
                "{}-{}: no draw is usable on the confirmation seeds",
                at.chapter + 1,
                at.n
            ));
        }
        layers.push(layer);
    }
    let mut picks = vec![0; pools.len()];
    if let Some(last) = layers.last() {
        let mut at = None;
        for (&state, &(v, _)) in last {
            if at.is_none_or(|(_, best)| v < best) {
                at = Some((state, v));
            }
        }
        let mut state = at.map(|(s, _)| s).unwrap_or((0, None));
        for k in (0..pools.len()).rev() {
            picks[k] = state.0;
            state = layers[k][&state].1;
        }
    }
    Ok(picks)
}

/// Measure every picked draw that has not been confirmed yet on the
/// confirmation seeds. Returns how many were.
fn confirm(pools: &mut [Vec<Drawn>], picks: &[usize]) -> usize {
    let mut done = 0;
    for (pool, &c) in pools.iter_mut().zip(picks) {
        let Some(drawn) = pool.get_mut(c) else {
            continue;
        };
        if drawn.confirmed.is_some() {
            continue;
        }
        let s = &drawn.stage;
        let n = numbers(s, &s.solution, Seeds::Confirm, CONFIRM_TRIALS);
        eprintln!(
            "  confirmed {} (h {:.3}): robustness {}% replay {}% difficulty {} (selection: {}% {}% {})",
            s.id,
            drawn.h,
            n.robustness,
            n.replay,
            n.difficulty,
            s.robustness,
            s.replay,
            s.difficulty
        );
        drawn.confirmed = Some(n);
        done += 1;
    }
    done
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

/// Rounds of select-then-confirm at most.
const CONFIRM_ROUNDS: u32 = 12;

/// Build the Journey: chapter 1's hand-made stages, re-solved and measured,
/// then for every planned stage a pool of layouts drawn across the range of
/// hardness, of which [`select`] keeps the ones that make the ramp. The
/// picks are then measured again on the confirmation seeds, and those are
/// the numbers written; a pick that breaks the ramp or a floor there is
/// judged by its confirmed numbers and the selection runs again.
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
        seed.brief = brief(&seed.goal, &seed.forbid, &seed.pieces)
            .ok_or_else(|| format!("{}: no brief fits", seed.id))?;
        let solved = solve_and_measure(seed)?;
        apply(seed, solved)?;
        eprintln!(
            "{}: kept, robustness {}% replay {}% difficulty {}",
            seed.id, seed.robustness, seed.replay, seed.difficulty
        );
    }
    let seed_difficulty: Vec<u32> = seeds.iter().map(|s| s.difficulty).collect();
    let plans = plans();
    let mut pools: Vec<Vec<Drawn>> = Vec::new();
    let mut places = Vec::new();
    let mut keys = Vec::new();
    let mut rounds = Vec::new();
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
            let aim = target(ci, n, &seed_difficulty);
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
            places.push(Place { chapter: ci, n });
            keys.push(key.clone());
            rounds.push(pool.rounds);
            pools.push(pool.draws.clone());
            // Written as it goes, so an interrupted run loses one stage at
            // most; pools of stages the plans no longer have are dropped.
            kept.insert(key, pool);
            let mut all = kept.clone();
            all.extend(cache.iter().map(|(k, v)| (k.clone(), v.clone())));
            write_cache(&all);
        }
    }
    if !empty.is_empty() {
        return Err(format!(
            "no layout drawn for {} cleared the floors (robustness {MIN_ROBUSTNESS}%, replay {MIN_REPLAY}%)",
            empty.join(", ")
        ));
    }
    let mut picks = select(&seed_difficulty, &pools, &places)?;
    for round in 0..CONFIRM_ROUNDS {
        let confirmed = confirm(&mut pools, &picks);
        let mut cache = Cache::new();
        for ((key, draws), &rounds) in keys.iter().zip(&pools).zip(&rounds) {
            cache.insert(
                key.clone(),
                Pool {
                    rounds,
                    draws: draws.clone(),
                },
            );
        }
        write_cache(&cache);
        let next = select(&seed_difficulty, &pools, &places)?;
        eprintln!(
            "confirmation round {round}: {confirmed} confirmed, {} picks changed",
            next.iter().zip(&picks).filter(|(a, b)| a != b).count()
        );
        if next == picks && confirmed == 0 {
            break;
        }
        picks = next;
    }
    let mut chosen = picks.iter().zip(&pools).map(|(&c, pool)| {
        let drawn = &pool[c];
        let mut s = drawn.stage.clone();
        if let Some(n) = drawn.confirmed {
            set_numbers(&mut s, n);
        }
        // Briefs are worded afresh, so a cached pool never keeps an old wording.
        if let Some(b) = brief(&s.goal, &s.forbid, &s.pieces) {
            s.brief = b;
        }
        s
    });
    let mut chapters = Vec::new();
    for (ci, plan) in plans.iter().enumerate() {
        let mut stages = if ci == 0 { seeds.clone() } else { Vec::new() };
        stages.extend(chosen.by_ref().take(plan.slots.len()));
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
            o += &format!("          \"replay\": {},\n", s.replay);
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
        .get(c.wrapping_sub(1))
        .and_then(|p| p.slots.get(n.wrapping_sub(offset)))
        .ok_or("no such planned stage")?;
    for h in &args[1..] {
        let h: f64 = h.parse()?;
        for attempt in 0..3 {
            let started = std::time::Instant::now();
            match candidate(id, slot, h, &format!("{id}/sample{attempt}")) {
                Ok(s) => {
                    println!(
                        "h {h}: par {}/{} robustness {}% replay {}% difficulty {} ({:.1} s) {}",
                        s.par,
                        s.shots,
                        s.robustness,
                        s.replay,
                        s.difficulty,
                        started.elapsed().as_secs_f64(),
                        s.brief
                    );
                    if std::env::var("JT_DUMP").is_ok() {
                        println!("{}", one(&s));
                    }
                }
                Err(e) => println!("h {h}: {e}"),
            }
        }
    }
    Ok(())
}

/// `--fresh`: measure the file's own solutions again on attempts that took
/// no part in choosing anything, and report where the ramp would not hold
/// on them. A fall of up to [`FALL_TOLERANCE`] is noise, and a finale need
/// only stay the hardest stage of its chapter.
fn fresh(j: &Journey, only: &[&String]) {
    let mut chapters = Vec::new();
    for c in &j.chapters {
        let mut d = Vec::new();
        for s in &c.stages {
            if !only.is_empty() && !only.contains(&&s.id) {
                d.push(s.difficulty);
                continue;
            }
            let n = numbers(s, &s.solution, Seeds::Audit, CONFIRM_TRIALS);
            println!(
                "{:<5} robustness {:>3}% (file {:>3}%)  replay {:>3}% (file {:>3}%)  difficulty {:>3} (file {:>3})",
                s.id, n.robustness, s.robustness, n.replay, s.replay, n.difficulty, s.difficulty
            );
            d.push(n.difficulty);
        }
        chapters.push(d);
    }
    for problem in ramp_problems(&chapters, FALL_TOLERANCE, 1) {
        println!("warning (fresh attempts): {problem}");
    }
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
    if args.iter().any(|a| a == "--fresh") {
        fresh(&j, &only);
        return Ok(());
    }

    for chapter in &mut j.chapters {
        for stage in &mut chapter.stages {
            if !only.is_empty() && !only.contains(&&stage.id) {
                continue;
            }
            let started = std::time::Instant::now();
            let solved = solve_and_measure(stage)?;
            let n = solved.numbers;
            eprintln!(
                "{}: {} of {} strikes, robustness {}%, replay {}%, difficulty {} ({:.1} s)",
                stage.id,
                solved.solution.len(),
                stage.shots,
                n.robustness,
                n.replay,
                n.difficulty,
                started.elapsed().as_secs_f64()
            );
            if std::env::var("JT_DETAIL").is_ok() {
                let mut scored = stage.clone();
                scored.stars = stars_for(solved.solution.len() as u32, stage.shots);
                for scale in [0.5, 1.0, 1.5, 2.0, 3.0, 4.0, 6.0] {
                    let (w, t) = measure(&scored, &solved.solution, scale, Seeds::Audit, TRIALS);
                    let r = replay_wins(&scored, &solved.solution, scale, Seeds::Audit, TRIALS);
                    eprint!("  x{scale}: {w}/{t}/{r}");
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
