//! Board dimensions and tuning constants.
//!
//! The board follows the ICF specification. The pieces do not: on a phone ICF
//! coins read as crumbs, so coins, striker and pockets are drawn and played
//! about a quarter larger: 40 mm coins against ICF's 31.8 (owner, 6 October
//! 2026, then 22 October: the board already fills the phone's width, so only
//! bigger pieces read bigger). The striker, the pockets and the opening's
//! pitch grow in step with the coin, so everything keeps its size against the
//! coin; on the same board that leaves a pot's aim window about a quarter
//! wider (docs/research/physics.md, "Bigger coins"). The dynamic constants
//! (friction, restitution, top speed) are tuned for feel and will move during
//! playtesting — every change regenerates `conformance/corpus.json` and must
//! be copied to `Carrom.Core.Params` (C#). The corpus embeds these values, so
//! a C# copy that was forgotten fails its conformance test by name.

use serde::Serialize;

use crate::fixed::{Q16, mm, mm100};

/// Which rules this core plays: the physics, these constants, the rule sets,
/// the opening layout and the Journey stages, everything a server replay of a
/// shot or a stage depends on. Two cores agree on a shot only if they carry
/// the same number, so it is what the phone sends the server and what the
/// server keeps each match, room and Journey claim on (docs/api.md, "Rules
/// versions").
///
/// 1 is the core every build released before versions existed has played
/// since the 6 October piece change; the server keeps it, frozen, as
/// `core-rs-v1`. (Builds 1–5, from before that change, play an older core that
/// no server keeps.) 2 is this release: three players, and the physics work
/// and 40 mm coins that land with it. Once a version is in players' hands its
/// behaviour never changes again, so the next change to anything above is
/// a bump, and a bump first freezes this core the way v1 was (CLAUDE.md). The
/// corpus embeds the number and the C# twin compares it, so a one-sided bump
/// fails by name.
pub const RULES_VERSION: u32 = 2;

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
    /// Coefficient of restitution between pieces, Q16. 0.85: wooden coins
    /// (crokinole data fits ~0.8), lively without rattling.
    pub e_piece: i64,
    /// Coefficient of restitution against the cushion, Q16. 0.65 keeps a
    /// medium shot to about two cushion hits.
    pub e_cushion: i64,
    /// Sliding deceleration in units/step². 1 m/s² is 256. Real powdered
    /// boards are floatier (~0.45-0.6 m/s²); 1.5 m/s² deliberately compresses
    /// time the way mobile carrom does: a full break settles in about 1.1 s
    /// and follow-ups in about 1 s, while full power still clears the ICF
    /// board-speed rule (3.5 runs). See docs/research/physics.md and
    /// `cargo run --release --example feel`.
    pub friction: i64,
    /// Striker speed at full power, units/step. 1 m/s is 256_000. 4.8 m/s, down
    /// from 6 (owner, 6 October 2026: full power was too easy a fix for a bad
    /// angle). That takes full power just under the ICF board-speed rule (3.2
    /// runs, not 3.5): keeping the rule would have allowed only a 4% cut,
    /// because cushion losses, not speed, decide how far a hard shot goes.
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
    coin_radius: mm100(2000),
    striker_radius: mm100(2556),
    coin_mass: 5_500,
    striker_mass: 15_000,
    pocket_inset: mm100(2778),
    pocket_capture: mm100(2778),
    e_piece: Q16 * 85 / 100,
    e_cushion: Q16 * 65 / 100,
    friction: 384,
    max_speed: 1_228_800,
    max_steps: 20_000,
    baseline_offset: mm(252),
    baseline_half: mm(219),
    pitch: mm100(4022),
    min_event_speed: 5_120,
};

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_striker_the_pockets_and_the_opening_grow_with_the_coin() {
        // The proportions playtesting judged on 6 October 2026: an 18 mm coin,
        // a 23 mm striker, pockets that capture at 25 mm and sit as far in, and
        // a 36.2 mm opening pitch. A resize keeps them (22 October: 20 mm
        // coins): the pockets, the striker and the opening keep their size
        // against the coin, and the opening still leaves a hair between coins.
        // One size changed alone changes the game, not just the look.
        let coin = PARAMS.coin_radius as f64;
        for (name, size, at_18) in [
            ("striker_radius", PARAMS.striker_radius, 23.0),
            ("pocket_capture", PARAMS.pocket_capture, 25.0),
            ("pocket_inset", PARAMS.pocket_inset, 25.0),
            ("pitch", PARAMS.pitch, 36.2),
        ] {
            let want = coin * at_18 / 18.0;
            assert!(
                ((size as f64 - want) / want).abs() < 1e-3,
                "{name} is {:.2} mm beside a {:.2} mm coin radius; keep it {at_18}/18 of the \
                 coin radius ({:.2} mm), rounded to a hundredth of a millimetre",
                size as f64 / 256_000.0,
                coin / 256_000.0,
                want / 256_000.0
            );
        }
    }
}
