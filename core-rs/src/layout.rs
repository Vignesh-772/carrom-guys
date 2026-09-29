//! Where things are on the board: piece ids, the opening hexagon, pockets,
//! seats, and where a returned coin goes.
//!
//! Coordinates: origin at the board centre, +x to the right and +y away from
//! seat 0 (the bottom player). Seats go counter-clockwise: 0 bottom, 1 right,
//! 2 top, 3 left.

use crate::fixed::{V2, isqrt};
use crate::params::PARAMS;

pub const STRIKER: usize = 0;
pub const QUEEN: usize = 19;
pub const BODY_COUNT: usize = 20;
pub const COINS_PER_COLOUR: usize = 9;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Kind {
    Striker,
    White,
    Black,
    Queen,
}

/// Ids: 0 striker, 1–9 white, 10–18 black, 19 queen.
#[must_use]
pub const fn kind(id: usize) -> Kind {
    match id {
        0 => Kind::Striker,
        1..=9 => Kind::White,
        10..=18 => Kind::Black,
        _ => Kind::Queen,
    }
}

#[must_use]
pub const fn radius(id: usize) -> i64 {
    if id == STRIKER {
        PARAMS.striker_radius
    } else {
        PARAMS.coin_radius
    }
}

#[must_use]
pub const fn mass(id: usize) -> i64 {
    if id == STRIKER {
        PARAMS.striker_mass
    } else {
        PARAMS.coin_mass
    }
}

/// Pocket centres, in the fixed order bottom-left, bottom-right, top-right, top-left.
#[must_use]
pub const fn pockets() -> [V2; 4] {
    let c = PARAMS.board_half - PARAMS.pocket_inset;
    [
        V2::new(-c, -c),
        V2::new(c, -c),
        V2::new(c, c),
        V2::new(-c, c),
    ]
}

/// Rotate a seat-local vector into board coordinates. Seat-local +y points
/// away from the player; rotations are exact quarter turns.
#[must_use]
pub const fn seat_to_world(seat: u8, v: V2) -> V2 {
    match seat % 4 {
        0 => v,
        1 => V2::new(-v.y, v.x),
        2 => V2::new(-v.x, -v.y),
        _ => V2::new(v.y, -v.x),
    }
}

/// Inverse of [`seat_to_world`].
#[must_use]
pub const fn world_to_seat(seat: u8, v: V2) -> V2 {
    match seat % 4 {
        0 => v,
        1 => V2::new(v.y, -v.x),
        2 => V2::new(-v.x, -v.y),
        _ => V2::new(-v.y, v.x),
    }
}

/// Striker centre for a placement `place` along `seat`'s baseline.
#[must_use]
pub const fn striker_position(seat: u8, place: i64) -> V2 {
    seat_to_world(seat, V2::new(place, -PARAMS.baseline_offset))
}

/// Axial hex directions, in the order the ring walk uses them.
const HEX_DIRS: [(i64, i64); 6] = [(1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1)];

/// Axial coordinates of hex ring `k` around the origin, in walk order.
/// Ring 0 is the centre; ring k has 6k cells.
#[must_use]
pub fn hex_ring(k: i64) -> Vec<(i64, i64)> {
    if k == 0 {
        return vec![(0, 0)];
    }
    let mut out = Vec::with_capacity(6 * k as usize);
    // Start k steps along direction 4, then walk each of the six sides.
    let (mut q, mut r) = (HEX_DIRS[4].0 * k, HEX_DIRS[4].1 * k);
    for &(dq, dr) in &HEX_DIRS {
        for _ in 0..k {
            out.push((q, r));
            q += dq;
            r += dr;
        }
    }
    out
}

/// Board position of an axial hex cell on the opening lattice.
#[must_use]
pub fn hex_to_board(q: i64, r: i64) -> V2 {
    let pitch = PARAMS.pitch;
    let row_height = isqrt(3 * pitch * pitch / 4);
    V2::new(pitch * (2 * q + r) / 2, row_height * r)
}

/// The opening position: queen in the centre, whites and blacks alternating
/// round the inner ring, whites on the outer ring's corners and blacks on
/// its edges. Returns the centre of every coin by id (the striker's slot is
/// unused and left at the origin).
#[must_use]
pub fn opening() -> [V2; BODY_COUNT] {
    let mut pos = [V2::ZERO; BODY_COUNT];
    pos[QUEEN] = hex_to_board(0, 0);
    let (mut white, mut black) = (1usize, 10usize);
    for ring in 1..=2 {
        for (i, (q, r)) in hex_ring(ring).into_iter().enumerate() {
            let p = hex_to_board(q, r);
            if i % 2 == 0 {
                pos[white] = p;
                white += 1;
            } else {
                pos[black] = p;
                black += 1;
            }
        }
    }
    debug_assert_eq!(white, 10, "opening must place nine whites");
    debug_assert_eq!(black, 19, "opening must place nine blacks");
    pos
}

/// Candidate spots for a coin returned to the centre, nearest first: the
/// centre, then each hex ring outwards. The first spot that overlaps nothing wins.
#[must_use]
pub fn centre_candidates() -> Vec<V2> {
    (0..=6)
        .flat_map(hex_ring)
        .map(|(q, r)| hex_to_board(q, r))
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn opening_has_no_overlapping_coins() {
        let pos = opening();
        let min = 2 * PARAMS.coin_radius;
        for i in 1..BODY_COUNT {
            for j in (i + 1)..BODY_COUNT {
                let d2 = pos[i].sub(pos[j]).len2();
                assert!(d2 >= min * min, "coins {i} and {j} overlap in the opening");
            }
        }
    }

    #[test]
    fn seat_rotation_round_trips() {
        let v = V2::new(123, -4567);
        for seat in 0..4 {
            assert_eq!(
                world_to_seat(seat, seat_to_world(seat, v)),
                v,
                "seat {seat} rotation must be invertible"
            );
        }
    }

    #[test]
    fn every_seat_shoots_toward_the_centre() {
        for seat in 0..4 {
            let base = striker_position(seat, 0);
            let forward = seat_to_world(seat, V2::new(0, 1));
            let to_centre = V2::ZERO.sub(base);
            assert!(
                forward.x * to_centre.x + forward.y * to_centre.y > 0,
                "seat {seat}'s forward must point at the board centre"
            );
        }
    }

    #[test]
    fn ring_k_has_six_k_distinct_cells() {
        for k in 1..=4 {
            let ring = hex_ring(k);
            assert_eq!(ring.len(), 6 * k as usize, "ring {k} size");
            let mut sorted = ring.clone();
            sorted.sort_unstable();
            sorted.dedup();
            assert_eq!(sorted.len(), ring.len(), "ring {k} repeats a cell");
        }
    }
}
