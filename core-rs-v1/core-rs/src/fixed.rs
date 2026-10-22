//! Integer arithmetic shared bit-for-bit with `Carrom.Core.Fixed` (C#).
//!
//! No floating point anywhere in the simulation: IL2CPP on ARM64 is free to
//! fuse a multiply and an add into one FMA, x86-64 Rust is not, and the two
//! would drift apart within a single break. Integers give the same answer on
//! every CPU, so the server and every phone agree on where each coin stopped.
//!
//! Rounding rule: every scaling divides with `/`, which truncates toward zero
//! in both Rust and C#. Never use `>>` for a signed scale — it floors, which
//! makes a mirrored shot land a unit away from its mirror image.

use serde::{Deserialize, Serialize};

/// Fixed-point units per millimetre: 1 unit = 1/256 micrometre.
///
/// Chosen so the largest squared distance on the board (740 mm diagonal,
/// ~1.9e8 units) stays near 7e16, comfortably inside i64. Finer units would
/// need i128, which Unity's C# does not have.
pub const UNITS_PER_MM: i64 = 256_000;

/// One, in Q16 fixed point. Used for unit vectors and dimensionless factors.
pub const Q16: i64 = 1 << 16;

#[must_use]
pub const fn mm(v: i64) -> i64 {
    v * UNITS_PER_MM
}

/// Hundredths of a millimetre, for ICF dimensions such as 15.9 mm (`mm100(1590)`).
#[must_use]
pub const fn mm100(v: i64) -> i64 {
    v * (UNITS_PER_MM / 100)
}

/// `a * q / Q16`, truncated toward zero so that `mul_q16(-a, q) == -mul_q16(a, q)`.
#[must_use]
pub const fn mul_q16(a: i64, q: i64) -> i64 {
    a * q / Q16
}

/// Floor of the square root. Exact for every non-negative i64, so any
/// correct implementation — including the C# twin — returns the same value.
#[must_use]
pub fn isqrt(n: i64) -> i64 {
    assert!(n >= 0, "isqrt of a negative number: {n}");
    if n < 2 {
        return n;
    }
    let mut x = n as u64;
    let mut result: u64 = 0;
    let mut bit: u64 = 1 << 62;
    while bit > x {
        bit >>= 2;
    }
    while bit != 0 {
        if x >= result + bit {
            x -= result + bit;
            result = (result >> 1) + bit;
        } else {
            result >>= 1;
        }
        bit >>= 2;
    }
    result as i64
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default, Serialize, Deserialize)]
pub struct V2 {
    pub x: i64,
    pub y: i64,
}

impl V2 {
    pub const ZERO: V2 = V2 { x: 0, y: 0 };

    #[must_use]
    pub const fn new(x: i64, y: i64) -> Self {
        Self { x, y }
    }

    #[must_use]
    pub const fn len2(self) -> i64 {
        self.x * self.x + self.y * self.y
    }

    #[must_use]
    pub const fn is_zero(self) -> bool {
        self.x == 0 && self.y == 0
    }

    #[must_use]
    pub const fn add(self, o: V2) -> V2 {
        V2::new(self.x + o.x, self.y + o.y)
    }

    #[must_use]
    pub const fn sub(self, o: V2) -> V2 {
        V2::new(self.x - o.x, self.y - o.y)
    }

    /// Scale a Q16 unit vector by a length: `self * len / Q16` per component.
    #[must_use]
    pub const fn scale_q16(self, len: i64) -> V2 {
        V2::new(mul_q16(len, self.x), mul_q16(len, self.y))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn isqrt_is_the_exact_floor_square_root() {
        let samples: Vec<i64> = (0..10_000)
            .chain([
                (1 << 31) - 1,
                1 << 40,
                (1 << 52) + 12345,
                7_200_000_000_000_000,
                i64::MAX,
            ])
            .collect();
        for n in samples {
            let r = isqrt(n);
            assert!(r * r <= n, "isqrt({n}) = {r} is too large");
            let next = (r + 1) as i128;
            assert!(next * next > n as i128, "isqrt({n}) = {r} is too small");
        }
    }

    #[test]
    fn scaling_is_symmetric_under_negation() {
        for a in [-1_792_000_i64, -12_345, -1, 1, 777, 1_792_000] {
            for q in [1, 45_875, 58_982, Q16 - 1] {
                assert_eq!(
                    mul_q16(-a, q),
                    -mul_q16(a, q),
                    "mirror shots must land on mirror positions (a={a}, q={q})"
                );
            }
        }
    }
}
