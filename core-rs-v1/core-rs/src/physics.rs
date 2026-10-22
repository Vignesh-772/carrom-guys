//! The shot simulation: fixed 1 ms substeps of move → piece contacts →
//! cushions → pockets → friction, until everything is at rest.
//!
//! The order of operations, the pair iteration order (i ascending, then j
//! ascending) and every rounding are part of the contract with the C# twin.
//! Reordering two lines here is a behaviour change even when it "can't
//! matter" mathematically.

use serde::{Deserialize, Serialize};

use crate::fixed::{Q16, V2, isqrt, mul_q16};
use crate::layout::{BODY_COUNT, STRIKER, mass, pockets, radius};
use crate::params::PARAMS;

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
    // 1. Move.
    for b in bodies.iter_mut() {
        if b.on_board && !b.vel.is_zero() {
            b.pos = b.pos.add(b.vel);
        }
    }

    // 2. Piece contacts, in fixed pair order.
    for i in 0..BODY_COUNT {
        for j in (i + 1)..BODY_COUNT {
            if !bodies[i].on_board || !bodies[j].on_board {
                continue;
            }
            if bodies[i].vel.is_zero() && bodies[j].vel.is_zero() {
                continue;
            }
            collide(bodies, i, j, step, result);
        }
    }

    // 3. Cushions.
    let h = PARAMS.board_half;
    for (id, b) in bodies.iter_mut().enumerate() {
        if !b.on_board {
            continue;
        }
        let r = radius(id);
        let mut hit_speed = 0;
        if b.pos.x - r < -h {
            b.pos.x = -h + r;
            if b.vel.x < 0 {
                hit_speed = hit_speed.max(-b.vel.x);
                b.vel.x = -mul_q16(b.vel.x, PARAMS.e_cushion);
            }
        } else if b.pos.x + r > h {
            b.pos.x = h - r;
            if b.vel.x > 0 {
                hit_speed = hit_speed.max(b.vel.x);
                b.vel.x = -mul_q16(b.vel.x, PARAMS.e_cushion);
            }
        }
        if b.pos.y - r < -h {
            b.pos.y = -h + r;
            if b.vel.y < 0 {
                hit_speed = hit_speed.max(-b.vel.y);
                b.vel.y = -mul_q16(b.vel.y, PARAMS.e_cushion);
            }
        } else if b.pos.y + r > h {
            b.pos.y = h - r;
            if b.vel.y > 0 {
                hit_speed = hit_speed.max(b.vel.y);
                b.vel.y = -mul_q16(b.vel.y, PARAMS.e_cushion);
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

fn collide(bodies: &mut [Body; BODY_COUNT], i: usize, j: usize, step: u32, result: &mut SimResult) {
    let d = bodies[j].pos.sub(bodies[i].pos);
    let reach = radius(i) + radius(j);
    // Cheap reject before squaring: keeps every product far from overflow.
    if d.x.abs() >= reach || d.y.abs() >= reach {
        return;
    }
    let dist2 = d.len2();
    if dist2 >= reach * reach {
        return;
    }
    let dist = isqrt(dist2);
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
    }

    // Separate the overlap, heavier piece moving less.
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
    use crate::layout::{QUEEN, opening};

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
        let mut b = empty();
        let open = opening();
        for id in 1..BODY_COUNT {
            b[id] = at(open[id].x, open[id].y);
        }
        b[STRIKER] = at(mm(15), -PARAMS.baseline_offset);
        b[STRIKER].vel = V2::new(-30_000, PARAMS.max_speed);
        let mut previous = kinetic_energy(&b);
        let mut result = SimResult::default();
        for step in 1..=PARAMS.max_steps {
            let moving = advance(&mut b, step, &mut result);
            let now = kinetic_energy(&b);
            // Rounding may add at most a few units per body per step.
            assert!(
                now <= previous + 1_000_000_000,
                "energy rose at step {step}: {previous} → {now}"
            );
            previous = now;
            if !moving {
                break;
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
    fn mirrored_single_coin_shot_lands_mirrored() {
        let run = |sign: i64| {
            let mut b = empty();
            b[STRIKER] = at(sign * mm(60), -PARAMS.baseline_offset);
            b[STRIKER].vel = V2::new(sign * -300_000, 1_200_000);
            b[QUEEN] = at(sign * mm(20), 0);
            simulate(&mut b, |_, _| {});
            (
                b[STRIKER].pos,
                b[QUEEN].pos,
                b[STRIKER].on_board,
                b[QUEEN].on_board,
            )
        };
        let (s, q, s_on, q_on) = run(1);
        let (ms, mq, ms_on, mq_on) = run(-1);
        assert_eq!(
            (ms.x, ms.y),
            (-s.x, s.y),
            "striker must land on its mirror image"
        );
        assert_eq!(
            (mq.x, mq.y),
            (-q.x, q.y),
            "queen must land on its mirror image"
        );
        assert_eq!(
            (s_on, q_on),
            (ms_on, mq_on),
            "mirror shots pocket the same pieces"
        );
    }
}
