//! Measures how shots feel, so PARAMS are tuned by numbers rather than by guess.
//! Run with: `cargo run --release --example feel`
//!
//! - break: full-power breaks from several placements (settle time, spread, pots)
//! - follow-ups: random legal shots from post-break boards (settle times)
//! - coin travel: a centred coin hit full-on at 25% / 50% power, with the
//!   striker lifted off the board at contact so only the coin's run counts
//! - min power to pot: a coin 10-45 cm short of a pocket on the striker's line
//! - ICF runs: the striker alone at full power (the Laws require >= 3.5 runs)

use carrom_core::fixed::{V2, isqrt, mm};
use carrom_core::layout::{BODY_COUNT, STRIKER, pockets, striker_position};
use carrom_core::params::PARAMS;
use carrom_core::physics::{self, Body, Event, SimResult};
use carrom_core::{GameConfig, GameState, Mode, ShotInput, apply_shot};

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

fn secs(steps: u32) -> f64 {
    f64::from(steps) / 1000.0
}

fn break_shot(place_mm: i64, dx: i64) -> ShotInput {
    ShotInput {
        place: mm(place_mm),
        dir_x: dx,
        dir_y: 1000,
        power: 1000,
    }
}

/// A random legal shot: placement within ±200 mm, aim within ±60°, power 10-100%.
fn random_shot(state: &GameState, rng: &mut Lcg) -> Option<ShotInput> {
    for _ in 0..50 {
        let place = rng.range(-mm(200), mm(200));
        if state.check_placement(place).is_err() {
            continue;
        }
        let angle = rng.range(-60, 60) as f64 * std::f64::consts::PI / 180.0;
        let shot = ShotInput {
            place,
            dir_x: (angle.sin() * 100_000.0) as i64,
            dir_y: (angle.cos() * 100_000.0) as i64,
            power: rng.range(100, 1000) as i32,
        };
        if state.validate(&shot).is_ok() {
            return Some(shot);
        }
    }
    None
}

/// Steps until rest, plus total distance and cushion hits of one body.
fn run_tracking(bodies: &mut [Body; BODY_COUNT], who: usize) -> (u32, i64, usize) {
    let mut distance = 0i64;
    let mut last = bodies[who].pos;
    let r = physics::simulate(bodies, |_, b| {
        distance += isqrt(b[who].pos.sub(last).len2());
        last = b[who].pos;
    });
    let hits = r
        .events
        .iter()
        .filter(|e| matches!(e, Event::Cushion { id, .. } if usize::from(*id) == who))
        .count();
    (r.steps, distance, hits)
}

fn coin_travel(power: i32) -> (f64, usize) {
    let mut b = [Body::default(); BODY_COUNT];
    b[1] = Body {
        pos: V2::ZERO,
        vel: V2::ZERO,
        on_board: true,
    };
    let start = striker_position(0, 0);
    let speed = PARAMS.max_speed * i64::from(power) / 1000;
    b[STRIKER] = Body {
        pos: start,
        vel: V2::new(0, speed),
        on_board: true,
    };
    let mut result = SimResult::default();
    let mut step = 0;
    let mut lifted = false;
    let mut distance = 0i64;
    let mut last = b[1].pos;
    while step < PARAMS.max_steps {
        step += 1;
        let moving = physics::advance(&mut b, step, &mut result);
        if !lifted && result.first_contact.is_some() {
            b[STRIKER].on_board = false;
            lifted = true;
        }
        distance += isqrt(b[1].pos.sub(last).len2());
        last = b[1].pos;
        if !moving {
            break;
        }
    }
    let hits = result
        .events
        .iter()
        .filter(|e| matches!(e, Event::Cushion { id: 1, .. }))
        .count();
    (distance as f64 / 256_000_000.0, hits)
}

/// Lowest power (per mille) that pots a coin placed `short_mm` short of the
/// top-left pocket on the line from the striker's centre spot.
fn min_power_to_pot(short_mm: i64) -> Option<i32> {
    let target = pockets()[3];
    let from = striker_position(0, 0);
    let d = target.sub(from);
    let len = isqrt(d.len2());
    let coin = V2::new(
        target.x - d.x * mm(short_mm) / len,
        target.y - d.y * mm(short_mm) / len,
    );
    let pots = |power: i32| {
        let mut b = [Body::default(); BODY_COUNT];
        b[1] = Body {
            pos: coin,
            vel: V2::ZERO,
            on_board: true,
        };
        let speed = PARAMS.max_speed * i64::from(power) / 1000;
        let unit = V2::new(d.x * 65_536 / len, d.y * 65_536 / len);
        b[STRIKER] = Body {
            pos: from,
            vel: unit.scale_q16(speed),
            on_board: true,
        };
        physics::simulate(&mut b, |_, _| {}).pocketed.contains(&1)
    };
    let (mut lo, mut hi) = (1, 1000);
    if !pots(hi) {
        return None;
    }
    while lo < hi {
        let mid = (lo + hi) / 2;
        if pots(mid) { hi = mid } else { lo = mid + 1 }
    }
    Some(lo)
}

fn main() {
    println!(
        "PARAMS: friction {} ({:.2} m/s²), max speed {:.1} m/s, e_piece {:.2}, e_cushion {:.2}",
        PARAMS.friction,
        PARAMS.friction as f64 / 256.0,
        PARAMS.max_speed as f64 / 256_000.0,
        PARAMS.e_piece as f64 / 65_536.0,
        PARAMS.e_cushion as f64 / 65_536.0
    );

    // Breaks.
    let mut break_steps = Vec::new();
    let mut boards = Vec::new();
    let mut pots = 0usize;
    for (place, dx) in [
        (0, 0),
        (-60, 40),
        (60, -40),
        (-120, 90),
        (120, -90),
        (30, 0),
        (-30, 15),
        (90, -60),
    ] {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let o = apply_shot(&mut g, &break_shot(place, dx), |_, _| {}).expect("legal break");
        break_steps.push(o.steps);
        pots += o.pocketed.iter().filter(|&&id| id != 0).count();
        boards.push(g);
    }
    let mean = break_steps.iter().map(|&s| secs(s)).sum::<f64>() / break_steps.len() as f64;
    let max = secs(*break_steps.iter().max().unwrap());
    println!(
        "break         : settles {mean:.2} s mean, {max:.2} s max; {:.2} coins potted per break",
        pots as f64 / break_steps.len() as f64
    );

    // Follow-ups.
    let mut rng = Lcg(0xC0FFEE);
    let mut follow = Vec::new();
    for board in &boards {
        for _ in 0..40 {
            let mut g = board.clone();
            if let Some(shot) = random_shot(&g, &mut rng)
                && let Ok(o) = apply_shot(&mut g, &shot, |_, _| {})
            {
                follow.push(o.steps);
            }
        }
    }
    follow.sort_unstable();
    let n = follow.len();
    let fmean = follow.iter().map(|&s| secs(s)).sum::<f64>() / n as f64;
    let p90 = secs(follow[n * 9 / 10]);
    let over = follow.iter().filter(|&&s| s > 1500).count() as f64 / n as f64 * 100.0;
    println!(
        "follow-ups    : {n} shots, mean {fmean:.2} s, p90 {p90:.2} s, max {:.2} s, {over:.0}% over 1.5 s",
        secs(follow[n - 1])
    );

    // Coin travel.
    for power in [250, 500] {
        let (m, hits) = coin_travel(power);
        println!(
            "coin at {:>3}%  : travels {m:.2} m, {hits} cushion hits",
            power / 10
        );
    }

    // Minimum power to pot.
    let mins: Vec<String> = [100, 200, 300, 450]
        .iter()
        .map(|&d| match min_power_to_pot(d) {
            Some(p) => format!("{d}mm:{:.1}%", p as f64 / 10.0),
            None => format!("{d}mm:none"),
        })
        .collect();
    println!("min power pot : {}", mins.join("  "));

    // ICF runs: striker alone, full power, straight.
    let mut b = [Body::default(); BODY_COUNT];
    b[STRIKER] = Body {
        pos: striker_position(0, 0),
        vel: V2::new(0, PARAMS.max_speed),
        on_board: true,
    };
    let (steps, distance, hits) = run_tracking(&mut b, STRIKER);
    let first = PARAMS.board_half - PARAMS.striker_radius + PARAMS.baseline_offset;
    let run = 2 * (PARAMS.board_half - PARAMS.striker_radius);
    let runs = if distance > first {
        1.0 + (distance - first) as f64 / run as f64
    } else {
        distance as f64 / first as f64
    };
    println!(
        "ICF runs      : striker alone travels {:.2} m, {hits} cushion hits, {:.2} s, {runs:.1} runs (Laws: >= 3.5)",
        distance as f64 / 256_000_000.0,
        secs(steps)
    );
}
