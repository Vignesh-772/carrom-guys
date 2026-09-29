//! Board dimensions and tuning constants.
//!
//! Dimensions follow the ICF specification. The dynamic constants (friction,
//! restitution, top speed) are tuned for feel and will move during
//! playtesting — every change regenerates `conformance/corpus.json` and must
//! be copied to `Carrom.Core.Params` (C#). The corpus embeds these values, so
//! a C# copy that was forgotten fails its conformance test by name.

use serde::Serialize;

use crate::fixed::{Q16, mm, mm100};

/// Simulation substep: 1 ms. Velocities are "units per step".
pub const STEP_MS: i64 = 1;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub struct Params {
    /// Half the playing surface: cushions sit at ±board_half.
    pub board_half: i64,
    pub coin_radius: i64,
    pub striker_radius: i64,
    /// Masses in milligrams. Only their ratio matters.
    pub coin_mass: i64,
    pub striker_mass: i64,
    /// Pocket centres sit this far in from both cushions of their corner.
    pub pocket_inset: i64,
    /// A piece falls when its centre comes within this distance of a pocket centre.
    pub pocket_capture: i64,
    /// Coefficient of restitution between pieces, Q16.
    pub e_piece: i64,
    /// Coefficient of restitution against the cushion, Q16.
    pub e_cushion: i64,
    /// Sliding deceleration in units/step². 1 m/s² is 256. 0.6 m/s² is a
    /// powdered board: a full break settles in ~2.2 s with the coins spread
    /// across it (`cargo run --release --example feel` prints the numbers).
    pub friction: i64,
    /// Striker speed at full power, units/step. 1 m/s is 256_000.
    pub max_speed: i64,
    /// Hard stop for a shot, in steps. A shot this long is a bug, not a shot.
    pub max_steps: u32,
    /// Distance from the board centre to each baseline's centre line.
    pub baseline_offset: i64,
    /// The striker's centre may be placed anywhere within ±baseline_half along its baseline.
    pub baseline_half: i64,
    /// Centre-to-centre spacing of the opening hexagon (coin diameter plus a hair).
    pub pitch: i64,
    /// Collisions slower than this are not reported as events (they still happen).
    pub min_event_speed: i64,
}

pub const PARAMS: Params = Params {
    board_half: mm(370),
    coin_radius: mm100(1590),
    striker_radius: mm100(2065),
    coin_mass: 5_500,
    striker_mass: 15_000,
    pocket_inset: mm100(2225),
    pocket_capture: mm100(2225),
    e_piece: Q16 * 90 / 100,
    e_cushion: Q16 * 72 / 100,
    friction: 154,
    max_speed: 1_536_000,
    max_steps: 20_000,
    baseline_offset: mm(252),
    baseline_half: mm(219),
    pitch: mm(32),
    min_event_speed: 5_120,
};
