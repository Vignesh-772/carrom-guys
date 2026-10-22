//! Writes one golden JSON sample per wire message to `conformance/wire/`.
//!
//! The C# twin parses every file and must write it back byte-for-byte
//! equivalent (as JSON values). That is the whole protocol test: if a field
//! is renamed here, the C# side fails by file name.
//!
//! Run with: `cargo run --example gen_wire_golden` (from core-rs/)

use std::path::PathBuf;

use carrom_core::params::RULES_VERSION;
use carrom_core::wire::{
    ClientMsg, EndReason, Grant, GrantReward, MatchKind, PlayerView, RatingChange, Rewards,
    RoomScore, SeatView, ServerMsg,
};
use carrom_core::{GameConfig, GameState, Mode, ShotInput, apply_shot, state_hash};
use serde::Serialize;

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let dir = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../conformance/wire");
    std::fs::create_dir_all(&dir)?;
    for entry in std::fs::read_dir(&dir)? {
        let path = entry?.path();
        if path.extension().is_some_and(|e| e == "json") {
            std::fs::remove_file(path)?;
        }
    }

    let shot = ShotInput {
        place: 12_800_000,
        dir_x: -150,
        dir_y: 1000,
        power: 870,
    };
    let mut state = GameState::new(GameConfig::new(Mode::Classic, 2));
    let outcome = apply_shot(&mut state, &shot, |_, _| {})?;
    let hash = state_hash(&state);
    let players = vec![
        PlayerView {
            player: 0,
            public_id: "k7q2m9".into(),
            name: "Vicky".into(),
            striker_skin: Some("striker.gold".into()),
        },
        PlayerView {
            player: 1,
            public_id: "p3x8n4".into(),
            name: "Guest 4821".into(),
            striker_skin: None,
        },
    ];

    let client = vec![
        ClientMsg::QueueJoin {
            mode: Mode::Freestyle,
            players: 2,
        },
        ClientMsg::QueueLeave,
        ClientMsg::RoomStart {
            room_id: "r_01HZX".into(),
            mode: Some(Mode::Freestyle),
        },
        ClientMsg::Aim {
            turn: 4,
            place: -2_560_000,
            dir_x: 120,
            dir_y: 1000,
            power: 640,
        },
        ClientMsg::Shoot { turn: 4, shot },
        ClientMsg::Emote { id: 3 },
        ClientMsg::Resign,
        ClientMsg::StateRequest,
        ClientMsg::Ping,
    ];
    let server = vec![
        ServerMsg::MatchFound {
            match_id: "m_01HZX".into(),
            you: 1,
            players: players.clone(),
            state: GameState::new(GameConfig::new(Mode::Classic, 2)),
            turn_seconds: 20,
            room_code: Some("QX7KD".into()),
            kind: Some(MatchKind::Friendly),
            rules: Some(RULES_VERSION),
        },
        ServerMsg::RoomUpdate {
            room_id: "r_01HZX".into(),
            code: "QX7KD".into(),
            host: 0,
            seats: vec![
                SeatView {
                    seat: 0,
                    player: Some(players[0].clone()),
                    ready: true,
                },
                SeatView {
                    seat: 1,
                    player: None,
                    ready: false,
                },
            ],
            scoreboard: vec![RoomScore {
                public_id: "k7q2m9".into(),
                name: "Vicky".into(),
                wins: 2,
                games: 3,
            }],
        },
        ServerMsg::Turn {
            turn: 4,
            player: 0,
            remaining_ms: 19_250,
        },
        ServerMsg::OpponentAim {
            player: 0,
            place: -2_560_000,
            dir_x: 120,
            dir_y: 1000,
            power: 640,
        },
        ServerMsg::ShotResult {
            turn: 0,
            player: 0,
            shot,
            outcome,
            state: state.clone(),
            hash: hash.clone(),
        },
        ServerMsg::ShotRejected {
            turn: 4,
            reason: "overlap".into(),
        },
        ServerMsg::TurnSkipped {
            turn: 5,
            player: 1,
            state: state.clone(),
            hash,
        },
        ServerMsg::Emote { player: 1, id: 3 },
        ServerMsg::PlayerDisconnected {
            player: 1,
            grace_seconds: 60,
        },
        ServerMsg::PlayerReconnected { player: 1 },
        ServerMsg::StateResume {
            match_id: "m_01HZX".into(),
            you: 0,
            players,
            state,
            turn_seconds: 20,
            remaining_ms: 8_000,
            kind: Some(MatchKind::Quick),
            rules: Some(RULES_VERSION),
        },
        ServerMsg::GameOver {
            match_id: "m_01HZX".into(),
            winners: vec![0],
            reason: EndReason::Finished,
            rewards: Some(Rewards { coins: 50 }),
            rating: Some(RatingChange {
                before: 1290,
                after: 1306,
                division: "gold".into(),
            }),
            grants: vec![
                Grant {
                    source: "match".into(),
                    title: "Victory".into(),
                    reward: GrantReward {
                        coins: 0,
                        room_cards: 0,
                        xp: 145,
                        items: vec![],
                    },
                    badge: None,
                },
                Grant {
                    source: "division".into(),
                    title: "Gold Division".into(),
                    reward: GrantReward {
                        coins: 250,
                        ..GrantReward::default()
                    },
                    badge: Some("division_gold".into()),
                },
            ],
        },
        ServerMsg::WalletUpdate {
            coins: 1_250,
            room_cards: 3,
        },
        ServerMsg::OfferBotGame,
        ServerMsg::Pong,
        ServerMsg::Error {
            code: "not_your_turn".into(),
            message: "Wait for your turn.".into(),
        },
    ];

    let mut n = 0;
    n += write_all(&dir, "client", &client)?;
    n += write_all(&dir, "server", &server)?;
    println!("wrote {n} golden messages to {}", dir.display());
    Ok(())
}

fn write_all<T: Serialize>(
    dir: &std::path::Path,
    side: &str,
    msgs: &[T],
) -> Result<usize, Box<dyn std::error::Error>> {
    for msg in msgs {
        let value = serde_json::to_value(msg)?;
        let tag = value["t"].as_str().ok_or("message has no `t`")?.to_owned();
        let path = dir.join(format!("{side}_{tag}.json"));
        std::fs::write(path, format!("{}\n", serde_json::to_string_pretty(&value)?))?;
    }
    Ok(msgs.len())
}
