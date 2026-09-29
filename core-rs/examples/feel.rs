//! Prints how long typical shots take to settle and how far a break spreads
//! the coins, for tuning PARAMS by numbers rather than by guess.
//! Run with: `cargo run --release --example feel`
use carrom_core::fixed::isqrt;
use carrom_core::layout::BODY_COUNT;
use carrom_core::params::PARAMS;
use carrom_core::{GameConfig, GameState, Mode, ShotInput, apply_shot};

fn main() {
    println!(
        "friction {} (={:.2} m/s²), max speed {:.1} m/s, e_cushion {:.2}",
        PARAMS.friction,
        PARAMS.friction as f64 / 256.0,
        PARAMS.max_speed as f64 / 256_000.0,
        PARAMS.e_cushion as f64 / 65536.0
    );
    for power in [300, 600, 1000] {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let o = apply_shot(
            &mut g,
            &ShotInput {
                place: 0,
                dir_x: 0,
                dir_y: 1000,
                power,
            },
            |_, _| {},
        )
        .unwrap();
        let spread: i64 = (1..BODY_COUNT)
            .filter(|&i| g.pieces[i].on_board)
            .map(|i| isqrt(g.pieces[i].x * g.pieces[i].x + g.pieces[i].y * g.pieces[i].y))
            .sum::<i64>()
            / 18;
        println!(
            "break power {power:4}: settles in {:.2} s, pocketed {:?}, mean distance from centre {:.0} mm",
            o.steps as f64 / 1000.0,
            o.pocketed,
            spread as f64 / 256_000.0
        );
    }
    let mut total = 0u64;
    let mut n = 0u64;
    let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
    apply_shot(
        &mut g,
        &ShotInput {
            place: 0,
            dir_x: 0,
            dir_y: 1000,
            power: 1000,
        },
        |_, _| {},
    )
    .unwrap();
    for power in [200, 400, 600] {
        let mut t = g.clone();
        if let Ok(o) = apply_shot(
            &mut t,
            &ShotInput {
                place: -25_600_000,
                dir_x: 150,
                dir_y: 1000,
                power,
            },
            |_, _| {},
        ) {
            total += o.steps as u64;
            n += 1;
            println!("follow-up power {power}: {:.2} s", o.steps as f64 / 1000.0);
        }
    }
    if n > 0 {
        println!("mean follow-up {:.2} s", total as f64 / n as f64 / 1000.0);
    }
}
