//! The shot simulation: fixed 1 ms substeps of move → piece contacts →
//! cushions → pockets → friction, until everything is at rest.
//!
//! A step moves every piece its whole step first, so pieces that met during
//! it are found overlapping at its end. Each contact is resolved where the
//! pair touched, not where the step left them: the pair is rewound along
//! its paths to the moment of touch, the impulse takes its normal from the
//! line of centres there, and both finish the step on their new velocities.
//! Contacts go earliest touch first, so a break plays out in the order the
//! pieces met, never in the order of their ids. Taking the normal after the
//! overlap instead thinned every full-power cut by up to 10° and let a fixed
//! id order decide where a break's energy went.
//!
//! The order of operations, the order contacts are resolved in (earliest
//! touch first; equal times go to the lower i, then the lower j) and every
//! rounding are part of the contract with the C# twin. Reordering two lines
//! here is a behaviour change even when it "can't matter" mathematically.

use serde::{Deserialize, Serialize};

use crate::fixed::{Q16, V2, isqrt, mul_q16};
use crate::layout::{BODY_COUNT, STRIKER, mass, pockets, radius};
use crate::params::PARAMS;

/// A pair is resolved at most this many times in one step. Pieces that keep
/// meeting within a millisecond are jammed; the next step sorts them out.
const MAX_PAIR_CONTACTS: u8 = 3;

/// The quadratic for the moment of touch is solved in micrometres (this many
/// units): see [`touch`] for why every product then fits in i64.
const MICROMETRE: i64 = 256;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Body {
    pub pos: V2,
    pub vel: V2,
    pub on_board: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub enum Event {
    /// Two pieces met. `speed` is the closing speed along the contact normal.
    Hit { step: u32, a: u8, b: u8, speed: i64 },
    /// A piece met a cushion.
    Cushion { step: u32, id: u8, speed: i64 },
    /// A piece dropped into pocket `pocket` (see [`pockets`] for the order).
    Pocketed { step: u32, id: u8, pocket: u8 },
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct SimResult {
    pub events: Vec<Event>,
    /// Ids in the order they fell.
    pub pocketed: Vec<u8>,
    /// The first piece the striker touched, if any.
    pub first_contact: Option<u8>,
    /// Steps simulated until everything stopped (or `max_steps`).
    pub steps: u32,
}

/// Run a shot to rest. `on_step` sees the bodies after every step, which is
/// how the client records frames for rendering; the server passes a no-op.
pub fn simulate(
    bodies: &mut [Body; BODY_COUNT],
    mut on_step: impl FnMut(u32, &[Body; BODY_COUNT]),
) -> SimResult {
    let mut result = SimResult::default();
    let mut step = 0;
    while step < PARAMS.max_steps {
        step += 1;
        let moving = advance(bodies, step, &mut result);
        on_step(step, bodies);
        if !moving {
            break;
        }
    }
    if step >= PARAMS.max_steps {
        // A runaway shot is stopped where it is rather than left sliding.
        for b in bodies.iter_mut() {
            b.vel = V2::ZERO;
        }
    }
    result.steps = step;
    result
}

/// One substep. Returns whether anything is still moving.
pub fn advance(bodies: &mut [Body; BODY_COUNT], step: u32, result: &mut SimResult) -> bool {
    // 1. Move. A contact rewinds a piece along `path` (where it went this
    // step), but only as far as `free` (Q16 of the step, counted back from
    // its end) since it last changed course.
    let mut path = [V2::ZERO; BODY_COUNT];
    let mut free = [Q16; BODY_COUNT];
    for (b, p) in bodies.iter_mut().zip(path.iter_mut()) {
        if b.on_board && !b.vel.is_zero() {
            b.pos = b.pos.add(b.vel);
            *p = b.vel;
        }
    }

    // 2. Piece contacts, earliest touch first. Only a pair with a moving
    // piece can have met, and late in a shot most pieces are still, so the
    // search pairs each moving piece with every piece after it and each
    // still piece with the moving ones after it.
    let mut movers = [0usize; BODY_COUNT];
    let mut moving_count = 0;
    for (id, b) in bodies.iter().enumerate() {
        if b.on_board && !b.vel.is_zero() {
            movers[moving_count] = id;
            moving_count += 1;
        }
    }
    let mut touches = Vec::new();
    let mut later = 0;
    for i in 0..BODY_COUNT {
        if later < moving_count && movers[later] == i {
            later += 1;
            for j in (i + 1)..BODY_COUNT {
                touches.extend(touch(bodies, i, j, &path, &free));
            }
        } else if bodies[i].on_board {
            for &j in &movers[later..moving_count] {
                touches.extend(touch(bodies, i, j, &path, &free));
            }
        }
    }
    if !touches.is_empty() {
        contacts(bodies, step, result, &mut path, &mut free, touches);
    }

    // 3. Cushions.
    let h = PARAMS.board_half;
    for (id, b) in bodies.iter_mut().enumerate() {
        if !b.on_board {
            continue;
        }
        let r = radius(id);
        let mut hit_speed = 0;
        // A piece that went `over` the cushion line met it partway through
        // the step and has been coming back since, at the rebound speed.
        // Stopping it on the line instead shifted every bank by up to 3 mm,
        // by where in the step the hit fell. A piece pushed into the
        // cushion without moving towards it just stops on the line.
        if b.pos.x - r < -h {
            let over = -h + r - b.pos.x;
            b.pos.x = -h + r;
            if b.vel.x < 0 {
                hit_speed = hit_speed.max(-b.vel.x);
                b.vel.x = -mul_q16(b.vel.x, PARAMS.e_cushion);
                b.pos.x += mul_q16(over, PARAMS.e_cushion);
            }
        } else if b.pos.x + r > h {
            let over = b.pos.x + r - h;
            b.pos.x = h - r;
            if b.vel.x > 0 {
                hit_speed = hit_speed.max(b.vel.x);
                b.vel.x = -mul_q16(b.vel.x, PARAMS.e_cushion);
                b.pos.x -= mul_q16(over, PARAMS.e_cushion);
            }
        }
        if b.pos.y - r < -h {
            let over = -h + r - b.pos.y;
            b.pos.y = -h + r;
            if b.vel.y < 0 {
                hit_speed = hit_speed.max(-b.vel.y);
                b.vel.y = -mul_q16(b.vel.y, PARAMS.e_cushion);
                b.pos.y += mul_q16(over, PARAMS.e_cushion);
            }
        } else if b.pos.y + r > h {
            let over = b.pos.y + r - h;
            b.pos.y = h - r;
            if b.vel.y > 0 {
                hit_speed = hit_speed.max(b.vel.y);
                b.vel.y = -mul_q16(b.vel.y, PARAMS.e_cushion);
                b.pos.y -= mul_q16(over, PARAMS.e_cushion);
            }
        }
        if hit_speed >= PARAMS.min_event_speed {
            result.events.push(Event::Cushion {
                step,
                id: id as u8,
                speed: hit_speed,
            });
        }
    }

    // 4. Pockets.
    let capture2 = PARAMS.pocket_capture * PARAMS.pocket_capture;
    let holes = pockets();
    for (id, b) in bodies.iter_mut().enumerate() {
        if !b.on_board {
            continue;
        }
        for (p, hole) in holes.iter().enumerate() {
            if b.pos.sub(*hole).len2() < capture2 {
                b.on_board = false;
                b.vel = V2::ZERO;
                result.pocketed.push(id as u8);
                result.events.push(Event::Pocketed {
                    step,
                    id: id as u8,
                    pocket: p as u8,
                });
                break;
            }
        }
    }

    // 5. Friction: constant sliding deceleration along the direction of travel.
    let mut moving = false;
    for b in bodies.iter_mut() {
        if !b.on_board || b.vel.is_zero() {
            continue;
        }
        let speed = isqrt(b.vel.len2());
        if speed <= PARAMS.friction {
            b.vel = V2::ZERO;
        } else {
            let slower = speed - PARAMS.friction;
            b.vel = V2::new(b.vel.x * slower / speed, b.vel.y * slower / speed);
            moving = true;
        }
    }
    moving
}

/// Two pieces found overlapping at the end of a step.
#[derive(Debug, Clone, Copy)]
struct Touch {
    /// How far back from the end of the step they touched, Q16 of a step.
    back: i64,
    i: usize,
    j: usize,
}

impl Touch {
    /// The contract's order: earliest touch first; equal times go to the
    /// lower i, then the lower j.
    fn before(self, other: Touch) -> bool {
        if self.back != other.back {
            return self.back > other.back;
        }
        (self.i, self.j) < (other.i, other.j)
    }
}

/// Resolve every contact of a step that has at least one. A contact moves
/// only its own two pieces, so after one only their pairs with the other
/// pieces are looked at again; everything else already in `touches` still
/// stands. The pair itself waits until one of its pieces meets a third:
/// until then the two are separating, and any overlap they still show is
/// rounding, which the push has taken care of.
fn contacts(
    bodies: &mut [Body; BODY_COUNT],
    step: u32,
    result: &mut SimResult,
    path: &mut [V2; BODY_COUNT],
    free: &mut [i64; BODY_COUNT],
    mut touches: Vec<Touch>,
) {
    let mut met = [[0u8; BODY_COUNT]; BODY_COUNT];
    while let Some(first) = touches
        .iter()
        .copied()
        .reduce(|a, b| if b.before(a) { b } else { a })
    {
        let (i, j) = (first.i, first.j);
        touches.retain(|t| t.i != i && t.i != j && t.j != i && t.j != j);
        met[i][j] += 1;
        collide(bodies, first, step, result, path, free);
        for (moved, partner) in [(i, j), (j, i)] {
            for other in 0..BODY_COUNT {
                if other == moved || other == partner {
                    continue;
                }
                let (a, b) = if moved < other {
                    (moved, other)
                } else {
                    (other, moved)
                };
                if met[a][b] < MAX_PAIR_CONTACTS {
                    touches.extend(touch(bodies, a, b, path, free));
                }
            }
        }
    }
}

/// Whether pieces `i` < `j` overlap at the end of the step and, if so, when
/// they touched: the `back` (Q16 of a step) at which `d - dv·back`, the line
/// of centres rewound along both paths, is exactly as long as their reach.
///
/// That is `a·back² - 2·bq·back + c = 0` with `a = dv·dv`, `bq = d·dv` and
/// `c = d·d - reach²`, whose positive root is `(bq + √(bq² - a·c)) / a`
/// (`c < 0` while they overlap). It is solved in micrometres. Overlapping
/// means `|d| < reach ≤ 45.56 mm` (striker on coin), and no piece outruns the
/// striker's whole energy (`√(m_striker/m_coin)` × 4.8 m/s ≈ 7.9 mm a step),
/// so `|dv| ≤ 16 mm`: `bq²` and `a·|c|` are each at most
/// (45_560 × 16_000)² ≈ 5.3e17, and `bq² - a·c` (a sum, as `c < 0`) at most
/// 1.1e18, an eighth of i64. In 1/256 µm units the same squares would be
/// 65536 times larger. Bigger pieces or a faster striker move this bound;
/// the two tests named `the_touch_quadratic_fits_in_i64_*` take it from
/// `PARAMS`, so they follow.
/// Rounding to micrometres turns the normal by a few thousandths of a
/// degree at most.
fn touch(
    bodies: &[Body; BODY_COUNT],
    i: usize,
    j: usize,
    path: &[V2; BODY_COUNT],
    free: &[i64; BODY_COUNT],
) -> Option<Touch> {
    let (bi, bj) = (&bodies[i], &bodies[j]);
    if !bi.on_board || !bj.on_board || (bi.vel.is_zero() && bj.vel.is_zero()) {
        return None;
    }
    let d = bj.pos.sub(bi.pos);
    let reach = radius(i) + radius(j);
    // Cheap reject before squaring: keeps every product far from overflow.
    if d.x.abs() >= reach || d.y.abs() >= reach || d.len2() >= reach * reach {
        return None;
    }
    // Neither can be rewound past the moment it last changed course.
    let latest = free[i].min(free[j]);
    let dv = path[j].sub(path[i]);
    let (dx, dy) = (d.x / MICROMETRE, d.y / MICROMETRE);
    let (vx, vy) = (dv.x / MICROMETRE, dv.y / MICROMETRE);
    let r = reach / MICROMETRE;
    let a = vx * vx + vy * vy;
    let back = if a == 0 {
        // Under a micrometre apart in a whole step: they were already
        // overlapping when it began.
        latest
    } else {
        let bq = dx * vx + dy * vy;
        let c = dx * dx + dy * dy - r * r;
        let root = isqrt((bq * bq - a * c).max(0));
        // Overlap under a micrometre can round to a touch just after the
        // end of the step; that is the end of the step.
        ((bq + root) * Q16 / a).clamp(0, latest)
    };
    Some(Touch { back, i, j })
}

/// `v` scaled by a Q16 fraction of a step.
const fn during(v: V2, back: i64) -> V2 {
    V2::new(mul_q16(v.x, back), mul_q16(v.y, back))
}

fn collide(
    bodies: &mut [Body; BODY_COUNT],
    t: Touch,
    step: u32,
    result: &mut SimResult,
    path: &mut [V2; BODY_COUNT],
    free: &mut [i64; BODY_COUNT],
) {
    let (i, j) = (t.i, t.j);
    let reach = radius(i) + radius(j);
    // Where they were when they touched.
    let at_i = bodies[i].pos.sub(during(path[i], t.back));
    let at_j = bodies[j].pos.sub(during(path[j], t.back));
    let d = at_j.sub(at_i);
    let dist = isqrt(d.len2());
    // Unit normal from i to j, Q16. Coincident centres push along +x.
    let n = if dist == 0 {
        V2::new(Q16, 0)
    } else {
        V2::new(d.x * Q16 / dist, d.y * Q16 / dist)
    };

    let (mi, mj) = (mass(i), mass(j));
    let total = mi + mj;

    // Closing speed along the normal: negative when approaching.
    let rel = bodies[j].vel.sub(bodies[i].vel);
    let vn = (rel.x * n.x + rel.y * n.y) / Q16;
    if vn < 0 {
        let k = mul_q16(vn, Q16 + PARAMS.e_piece);
        let ji = k * mj / total;
        let jj = k * mi / total;
        bodies[i].vel = bodies[i].vel.add(n.scale_q16(ji));
        bodies[j].vel = bodies[j].vel.sub(n.scale_q16(jj));
        if i == STRIKER && result.first_contact.is_none() {
            result.first_contact = Some(j as u8);
        }
        if -vn >= PARAMS.min_event_speed {
            result.events.push(Event::Hit {
                step,
                a: i as u8,
                b: j as u8,
                speed: -vn,
            });
        }
        // Both finish the step from the touch on their new courses.
        for (id, at) in [(i, at_i), (j, at_j)] {
            bodies[id].pos = at.add(during(bodies[id].vel, t.back));
            path[id] = bodies[id].vel;
            free[id] = t.back;
        }
    }

    // Separate what overlap is left (they overlapped when the step began,
    // they are already separating, or rounding), heavier piece moving less.
    let d = bodies[j].pos.sub(bodies[i].pos);
    let dist2 = d.len2();
    if dist2 >= reach * reach {
        return;
    }
    let dist = isqrt(dist2);
    let n = if dist == 0 {
        V2::new(Q16, 0)
    } else {
        V2::new(d.x * Q16 / dist, d.y * Q16 / dist)
    };
    let overlap = reach - dist;
    let push_i = overlap * mj / total;
    let push_j = overlap - push_i;
    bodies[i].pos = bodies[i].pos.sub(n.scale_q16(push_i));
    bodies[j].pos = bodies[j].pos.add(n.scale_q16(push_j));
}

/// Kinetic energy in arbitrary units (mass × speed²), for invariant tests.
#[must_use]
pub fn kinetic_energy(bodies: &[Body; BODY_COUNT]) -> i128 {
    bodies
        .iter()
        .enumerate()
        .filter(|(_, b)| b.on_board)
        .map(|(id, b)| mass(id) as i128 * b.vel.len2() as i128)
        .sum()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::fixed::mm;
    use crate::layout::{QUEEN, opening, striker_position};
    use crate::rules::{DIR_LIMIT, MAX_POWER, ShotInput, launch_velocity};

    fn empty() -> [Body; BODY_COUNT] {
        [Body::default(); BODY_COUNT]
    }

    fn at(x: i64, y: i64) -> Body {
        Body {
            pos: V2::new(x, y),
            vel: V2::ZERO,
            on_board: true,
        }
    }

    /// The opening, with the striker launched from seat 0's baseline as a
    /// shot of this placement, aim and power would launch it.
    fn break_shot(place: i64, dir_x: i64, dir_y: i64, power: i32) -> [Body; BODY_COUNT] {
        let mut b = empty();
        let open = opening();
        for id in 1..BODY_COUNT {
            b[id] = at(open[id].x, open[id].y);
        }
        let shot = ShotInput {
            place,
            dir_x,
            dir_y,
            power,
        };
        let start = striker_position(0, place);
        b[STRIKER] = at(start.x, start.y);
        b[STRIKER].vel = launch_velocity(0, &shot);
        b
    }

    fn coins_pocketed(r: &SimResult) -> usize {
        r.pocketed
            .iter()
            .filter(|&&id| id as usize != STRIKER)
            .count()
    }

    #[test]
    fn a_lone_coin_slides_to_a_stop_in_a_straight_line() {
        let mut b = empty();
        b[1] = at(0, 0);
        let v = 128_000; // 0.5 m/s
        b[1].vel = V2::new(0, v);
        let r = simulate(&mut b, |_, _| {});
        assert!(
            r.steps < PARAMS.max_steps,
            "a gentle slide must stop on its own"
        );
        assert_eq!(b[1].pos.x, 0, "nothing pushed it sideways");
        // Constant deceleration: distance = v² / 2a, whatever friction is tuned to.
        let expected = v * v / (2 * PARAMS.friction);
        let travelled = b[1].pos.y;
        assert!(
            (travelled - expected).abs() * 20 < expected,
            "0.5 m/s should slide v²/2a = {expected} units (±5%), got {travelled}"
        );
        assert!(b[1].vel.is_zero(), "at rest at the end");
    }

    #[test]
    fn full_power_still_makes_three_runs_of_the_board() {
        // ICF Laws A.1 asks for three and a half runs (about 2.35 m on our
        // geometry). The owner cut full power below that on 6 October 2026
        // (see `max_speed`); what must survive is a striker that still crosses
        // the board three times, about 2 m, or the board has gone dead.
        let mut b = empty();
        b[STRIKER] = at(0, -PARAMS.baseline_offset);
        b[STRIKER].vel = V2::new(0, PARAMS.max_speed);
        let mut distance = 0i64;
        let mut last = b[STRIKER].pos;
        let r = simulate(&mut b, |_, bodies| {
            distance += isqrt(bodies[STRIKER].pos.sub(last).len2());
            last = bodies[STRIKER].pos;
        });
        let hits = r
            .events
            .iter()
            .filter(|e| matches!(e, Event::Cushion { id: 0, .. }))
            .count();
        assert!(
            distance >= mm(2000),
            "full power must carry the striker >= 2.0 m (3 runs); got {} mm — the board is tuned too dead",
            distance / mm(1)
        );
        assert!(
            hits >= 3,
            "full power must reach at least three frame hits; got {hits}"
        );
    }

    #[test]
    fn a_head_on_hit_moves_the_target_forward() {
        let mut b = empty();
        b[STRIKER] = at(0, -mm(200));
        b[STRIKER].vel = V2::new(0, 1_000_000);
        b[1] = at(0, 0);
        let r = simulate(&mut b, |_, _| {});
        assert_eq!(
            r.first_contact,
            Some(1),
            "the striker's first contact is the coin"
        );
        assert!(b[1].pos.y > 0, "the coin was pushed away from the striker");
    }

    #[test]
    fn a_coin_sent_at_a_pocket_drops_in() {
        let mut b = empty();
        b[5] = at(0, 0);
        // Straight at the top-right pocket.
        b[5].vel = V2::new(1_000_000, 1_000_000);
        let r = simulate(&mut b, |_, _| {});
        assert_eq!(
            r.pocketed,
            vec![5],
            "the coin should fall into the pocket it was aimed at"
        );
        assert!(!b[5].on_board, "a pocketed coin leaves the board");
    }

    #[test]
    fn collisions_never_create_energy() {
        // Breaks from across the baseline, at every power from a tap to full.
        for k in 0..24i64 {
            let power = (40 + 960 * k / 23) as i32;
            let mut b = break_shot(mm(-200 + 17 * k), -120 + 11 * k, 1000, power);
            let mut previous = kinetic_energy(&b);
            let mut result = SimResult::default();
            for step in 1..=PARAMS.max_steps {
                let moving = advance(&mut b, step, &mut result);
                let now = kinetic_energy(&b);
                // Rounding may add at most a few units per body per step.
                assert!(
                    now <= previous + 1_000_000_000,
                    "break {k}: energy rose at step {step}: {previous} → {now}"
                );
                previous = now;
                if !moving {
                    break;
                }
            }
        }
    }

    #[test]
    fn the_same_break_twice_is_identical() {
        let run = || {
            let mut b = empty();
            let open = opening();
            for id in 1..BODY_COUNT {
                b[id] = at(open[id].x, open[id].y);
            }
            b[STRIKER] = at(0, -PARAMS.baseline_offset);
            b[STRIKER].vel = V2::new(0, PARAMS.max_speed);
            let r = simulate(&mut b, |_, _| {});
            (b.map(|x| (x.pos, x.on_board)), r)
        };
        assert_eq!(
            run(),
            run(),
            "the simulation must be a pure function of its input"
        );
    }

    #[test]
    fn mirrored_single_coin_shots_land_mirrored() {
        // Striker x, its velocity and the coin's spot, for shots right of
        // centre: a firm cut, a full-power thin cut, a coin sent into the
        // side cushion and a striker that banks off it after the hit.
        let shots = [
            (mm(60), V2::new(-300_000, 1_200_000), V2::new(mm(20), 0)),
            (
                mm(150),
                V2::new(-160_000, PARAMS.max_speed - 20_000),
                V2::new(mm(140), mm(60)),
            ),
            (mm(-40), V2::new(400_000, 900_000), V2::new(mm(170), mm(10))),
            (
                mm(100),
                V2::new(500_000, 1_100_000),
                V2::new(mm(230), -mm(80)),
            ),
        ];
        for (k, &(x, vel, coin)) in shots.iter().enumerate() {
            let run = |sign: i64| {
                let mut b = empty();
                b[STRIKER] = at(sign * x, -PARAMS.baseline_offset);
                b[STRIKER].vel = V2::new(sign * vel.x, vel.y);
                b[QUEEN] = at(sign * coin.x, coin.y);
                let r = simulate(&mut b, |_, _| {});
                (b[STRIKER], b[QUEEN], r.pocketed)
            };
            let (s, q, pocketed) = run(1);
            let (ms, mq, mirror_pocketed) = run(-1);
            assert_eq!(
                (ms.pos.x, ms.pos.y),
                (-s.pos.x, s.pos.y),
                "shot {k}: striker must land on its mirror image"
            );
            assert_eq!(
                (mq.pos.x, mq.pos.y),
                (-q.pos.x, q.pos.y),
                "shot {k}: queen must land on its mirror image"
            );
            assert_eq!(
                pocketed, mirror_pocketed,
                "shot {k}: mirror shots pocket the same pieces"
            );
        }
    }

    /// How far the direction `v` is turned from `towards`, in units where
    /// 1 is a millionth of a radian (0.000057°).
    fn turned_microradians(v: V2, towards: V2) -> i64 {
        let cross = (v.x as i128 * towards.y as i128 - v.y as i128 * towards.x as i128).abs();
        let lengths = isqrt(v.len2()) as i128 * isqrt(towards.len2()) as i128;
        (cross * 1_000_000 / lengths) as i64
    }

    #[test]
    fn a_cut_leaves_along_the_line_of_centres_at_full_power() {
        // A struck coin leaves along the line of centres at the moment the
        // two touched: that is the line the aim guide draws. Sweeping the
        // coin's spot along the striker's path sweeps where in a step the
        // touch falls; taking the normal after the step's overlap instead
        // thinned these cuts by up to 6.6° (striker) and 10.2° (coin).
        let fastest_coin = PARAMS.max_speed * 65 / 48; // a coin hit square at full power
        for (shooter, speed) in [(STRIKER, PARAMS.max_speed), (2, fastest_coin)] {
            let reach = radius(shooter) + radius(1);
            for percent in [0, 25, 50, 75, 90, 95, 99] {
                let offset = reach * percent / 100;
                // At touch the coin is `offset` to the side and this far ahead.
                let ahead = isqrt(reach * reach - offset * offset);
                let normal = V2::new(offset, ahead);
                for phase in 0..100 {
                    let mut b = empty();
                    b[shooter] = at(0, -mm(200));
                    b[shooter].vel = V2::new(0, speed);
                    b[1] = at(offset, phase * mm(7) / 100);
                    let mut result = SimResult::default();
                    let mut step = 0;
                    while b[1].vel.is_zero() {
                        step += 1;
                        assert!(step < 1000, "shooter {shooter} never reached the coin");
                        advance(&mut b, step, &mut result);
                    }
                    let error = turned_microradians(b[1].vel, normal);
                    assert!(
                        error <= 175,
                        "shooter {shooter} at {speed} units/step, offset {percent}% of reach, phase {phase}: \
                         the coin left {:.4}° off the line of centres at touch (allowed 0.01°)",
                        error as f64 * 0.000_057_3
                    );
                }
            }
        }
    }

    #[test]
    fn a_ghost_ball_cut_at_full_power_pots() {
        // Aim the striker's centre at the ghost ball (one reach behind the
        // coin on the line to the pocket) and the coin must drop, at any cut
        // up to 75° and at full power. Before contacts were resolved at the
        // touch, 12-22% of 45-75° cuts like these missed.
        let holes = pockets();
        let reach = radius(STRIKER) + radius(1);
        let cos_75 = Q16 * 2588 / 10_000;
        let (mut tried, mut missed) = (0, Vec::new());
        for cx in (-240..=240).step_by(40) {
            for cy in (-100..=240).step_by(34) {
                for place in [-200, -100, 0, 100, 200] {
                    for (pocket, hole) in holes.iter().enumerate().skip(2) {
                        let coin = V2::new(mm(cx), mm(cy));
                        let start = striker_position(0, mm(place));
                        if coin.sub(start).len2() < 4 * reach * reach {
                            continue;
                        }
                        let to_hole = hole.sub(coin);
                        let len = isqrt(to_hole.len2());
                        let u = V2::new(to_hole.x * Q16 / len, to_hole.y * Q16 / len);
                        let aim = coin.sub(u.scale_q16(reach)).sub(start);
                        let aim_len = isqrt(aim.len2());
                        let cos_cut = (aim.x * u.x + aim.y * u.y) / aim_len;
                        if aim.y <= 0 || cos_cut < cos_75 {
                            continue;
                        }
                        let scale = aim.x.abs().max(aim.y);
                        let shot = ShotInput {
                            place: mm(place),
                            dir_x: aim.x * DIR_LIMIT / scale,
                            dir_y: aim.y * DIR_LIMIT / scale,
                            power: MAX_POWER,
                        };
                        let mut b = empty();
                        b[STRIKER] = at(start.x, start.y);
                        b[STRIKER].vel = launch_velocity(0, &shot);
                        b[1] = at(coin.x, coin.y);
                        let r = simulate(&mut b, |_, _| {});
                        tried += 1;
                        let potted = r.events.iter().any(|e| {
                            matches!(e, Event::Pocketed { id: 1, pocket: p, .. } if *p as usize == pocket)
                        });
                        if !potted {
                            missed.push((cx, cy, place, pocket));
                        }
                    }
                }
            }
        }
        assert!(
            tried >= 200,
            "the sample should hold real cuts, got {tried}"
        );
        assert!(
            missed.is_empty(),
            "{} of {tried} ghost-ball cuts at full power missed their pocket \
             (coin x mm, y mm, placement mm, pocket): {missed:?}",
            missed.len()
        );
    }

    #[test]
    fn a_full_power_centre_break_is_not_a_guaranteed_pot() {
        // Resolving the pack's contacts in id order made every full-power
        // break from near the centre pot (2.3 coins a break), whatever the
        // aim within a degree; a finer time step showed that was the solver,
        // not carrom (about 44%).
        let (mut breaks, mut potting) = (0, 0);
        for place in (-10..=10).step_by(2) {
            for dir_x in (-17..=17).step_by(3) {
                let mut b = break_shot(mm(place), dir_x, 1000, MAX_POWER);
                let r = simulate(&mut b, |_, _| {});
                breaks += 1;
                if coins_pocketed(&r) > 0 {
                    potting += 1;
                }
            }
        }
        assert!(
            potting * 100 <= breaks * 60,
            "{potting} of {breaks} full-power breaks within 10 mm and 1° of the centre potted a \
             coin; a break should not be a free pot (at most 60%)"
        );
    }

    #[test]
    fn relabelling_the_coins_does_not_change_the_break() {
        // Every coin is the same disc, so which id sits where must not
        // decide where they go. Contacts resolve earliest touch first, and
        // ids break only exact ties. Resolving them in id order instead
        // changed the pocketed coins in 77% of these breaks.
        let (mut breaks, mut differ) = (0, 0);
        for place in (-100..=100).step_by(20) {
            for dir_x in (-140..=140).step_by(20) {
                let mut b = break_shot(mm(place), dir_x, 1000, MAX_POWER);
                let mut relabelled = b;
                for id in 1..BODY_COUNT {
                    relabelled[BODY_COUNT - id] = b[id];
                }
                let r = simulate(&mut b, |_, _| {});
                let rr = simulate(&mut relabelled, |_, _| {});
                let mut fell: Vec<usize> = r
                    .pocketed
                    .iter()
                    .map(|&id| if id == 0 { 0 } else { BODY_COUNT - id as usize })
                    .collect();
                let mut fell_relabelled: Vec<usize> =
                    rr.pocketed.iter().map(|&id| id as usize).collect();
                fell.sort_unstable();
                fell_relabelled.sort_unstable();
                breaks += 1;
                if fell != fell_relabelled {
                    differ += 1;
                }
            }
        }
        assert!(
            differ * 100 <= breaks * 5,
            "relabelling the coins changed what {differ} of {breaks} full-power breaks pocketed \
             (allowed 5%, from exact ties): the contact order depends on ids"
        );
    }

    #[test]
    fn a_bank_rebounds_from_where_it_met_the_cushion() {
        // Whatever part of a step the cushion hit fell in, the rebound line
        // passes through the point the incoming line met the cushion line.
        // Stopping the piece on the cushion instead moved banks by up to 3 mm.
        let line = PARAMS.board_half - PARAMS.striker_radius;
        // Off the cushion's normal by about 10°, 30° and 45°.
        for (vx, vy) in [
            (1_210_000, 213_000),
            (1_064_000, 614_000),
            (868_000, 868_000),
        ] {
            for phase in 0..50 {
                let mut b = empty();
                b[STRIKER] = at(phase * mm(5) / 50, -mm(200));
                b[STRIKER].vel = V2::new(vx, vy);
                let mut result = SimResult::default();
                let mut step = 0;
                loop {
                    step += 1;
                    assert!(step < 1000, "the striker never reached the cushion");
                    let before = b[STRIKER];
                    advance(&mut b, step, &mut result);
                    let after = b[STRIKER];
                    if after.vel.x >= 0 {
                        continue;
                    }
                    // Where each line crosses x = line, in i128 for the products.
                    let (bx, by) = (before.pos.x as i128, before.pos.y as i128);
                    let met =
                        by + before.vel.y as i128 * (line as i128 - bx) / before.vel.x as i128;
                    let (ax, ay) = (after.pos.x as i128, after.pos.y as i128);
                    let left = ay + after.vel.y as i128 * (line as i128 - ax) / after.vel.x as i128;
                    assert!(
                        (met - left).abs() <= mm(1) as i128 / 100,
                        "phase {phase}, velocity ({vx}, {vy}): the rebound line crosses the cushion \
                         {} µm from where the striker met it (allowed 10 µm)",
                        (met - left).abs() / 256
                    );
                    break;
                }
            }
        }
    }

    #[test]
    fn the_touch_quadratic_fits_in_i64_at_the_fastest_approach() {
        // Debug builds trap overflow. Two coins meeting head-on, each at the
        // most any piece can carry (the striker's whole full-power energy,
        // about 7.9 m/s), and the striker at full power into a third: the
        // micrometre quadratic must not overflow at the deepest overlap.
        // Each start sits a twentieth of a step's closing further back, so
        // the twenty sweep where in its step each pair touches, down to the
        // start of one: the deepest overlap. Spacing is taken from the radii,
        // so the sweep holds at any piece size.
        let fastest = PARAMS.max_speed * 165 / 100;
        let (coins, striker) = (
            2 * PARAMS.coin_radius,
            PARAMS.striker_radius + PARAMS.coin_radius,
        );
        for phase in 0..20 {
            let mut b = empty();
            let apart = coins + mm(20) + phase * 2 * fastest / 20;
            b[1] = at(-apart / 2, 0);
            b[1].vel = V2::new(fastest, 0);
            b[2] = at(apart - apart / 2, 0);
            b[2].vel = V2::new(-fastest, 0);
            b[3] = at(0, -mm(150));
            b[STRIKER] = at(
                0,
                -mm(150) - striker - mm(10) - phase * PARAMS.max_speed / 20,
            );
            b[STRIKER].vel = V2::new(0, PARAMS.max_speed);
            let r = simulate(&mut b, |_, _| {});
            assert!(
                r.events
                    .iter()
                    .filter(|e| matches!(e, Event::Hit { .. }))
                    .count()
                    >= 2,
                "phase {phase}: both meetings happened"
            );
        }
    }

    #[test]
    fn the_touch_quadratic_fits_in_i64_at_its_documented_bound() {
        // The bound `touch` documents, fed to it directly: the widest reach
        // (striker on coin), every overlap from coincident centres to a
        // graze, and a 16 mm-a-step closing speed from every direction.
        // `bq² - a·c` is `|dv|²·reach² - (d × dv)²`, so it peaks at
        // (16 mm × 45.56 mm)² in micrometres, about 5.3e17; debug builds trap
        // any overflow on the way.
        let reach = radius(STRIKER) + radius(1);
        // Unit directions, Q16, around the whole circle.
        let mut directions = Vec::new();
        for x in -4i64..=4 {
            for y in -4i64..=4 {
                if x != 0 || y != 0 {
                    let len = isqrt((x * x + y * y) * Q16 * Q16);
                    directions.push(V2::new(x * Q16 * Q16 / len, y * Q16 * Q16 / len));
                }
            }
        }
        let path = [V2::ZERO; BODY_COUNT];
        let free = [Q16; BODY_COUNT];
        for &facing in &directions {
            // Coincident centres, then ever shallower, to a graze 10 µm deep.
            for depth in (0..16).map(|k| reach * k / 16).chain([reach - mm(1) / 100]) {
                let d = facing.scale_q16(depth);
                for &heading in &directions {
                    let dv = heading.scale_q16(mm(16));
                    let mut b = empty();
                    b[STRIKER] = at(0, 0);
                    b[1] = at(d.x, d.y);
                    b[1].vel = dv;
                    let mut moved = path;
                    moved[1] = dv;
                    let t = touch(&b, STRIKER, 1, &moved, &free)
                        .expect("an overlapping pair with a moving piece has a touch");
                    assert!(
                        (0..=Q16).contains(&t.back),
                        "d {d:?}, dv {dv:?}: touch {} is outside the step",
                        t.back
                    );
                }
            }
        }
    }
}
