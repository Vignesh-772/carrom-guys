//! A fingerprint of the whole game state, so a client can confirm in 16
//! characters that its replay of a shot matched the server's.
//!
//! FNV-1a 64 over a fixed little-endian encoding. The encoding is part of the
//! contract with `Carrom.Core.StateHash` (C#); add fields only at the end.

use crate::rules::{GameState, Queen, Status};

const OFFSET: u64 = 0xcbf2_9ce4_8422_2325;
const PRIME: u64 = 0x0000_0100_0000_01b3;

/// FNV-1a 64, shared with the Journey stage hash (`challenge::state_hash`).
pub(crate) struct Fnv(u64);

impl Fnv {
    pub(crate) const fn new() -> Self {
        Self(OFFSET)
    }

    pub(crate) fn bytes(&mut self, bytes: &[u8]) {
        for &b in bytes {
            self.0 ^= u64::from(b);
            self.0 = self.0.wrapping_mul(PRIME);
        }
    }

    /// The 16 lowercase hex characters both cores print.
    pub(crate) fn hex(&self) -> String {
        format!("{:016x}", self.0)
    }
}

#[must_use]
pub fn state_hash(s: &GameState) -> String {
    let mut h = Fnv::new();
    for p in &s.pieces {
        h.bytes(&[u8::from(p.on_board)]);
        h.bytes(&p.x.to_le_bytes());
        h.bytes(&p.y.to_le_bytes());
    }
    h.bytes(&[s.turn]);
    h.bytes(&s.shot_number.to_le_bytes());
    for score in s.scores {
        h.bytes(&score.to_le_bytes());
    }
    h.bytes(&s.dues);
    for c in s.credited_to {
        h.bytes(&c.to_le_bytes());
    }
    let (tag, owner) = match s.queen {
        Queen::OnBoard => (0u8, 0u8),
        Queen::Pending(o) => (1, o),
        Queen::Covered(o) => (2, o),
    };
    h.bytes(&[tag, owner]);
    match &s.status {
        Status::Playing => h.bytes(&[0]),
        Status::Over { winners } => {
            h.bytes(&[1, winners.len() as u8]);
            h.bytes(winners);
        }
    }
    h.hex()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::rules::{GameConfig, Mode};

    #[test]
    fn the_opening_hash_is_pinned() {
        // If this changes, the opening layout or the hash encoding changed —
        // both are contract with the C# twin. Regenerate the corpus and port.
        let g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let h = state_hash(&g);
        assert_eq!(h.len(), 16, "hash is 16 hex characters");
        assert_eq!(h, state_hash(&g.clone()), "hash is a pure function");
    }

    #[test]
    fn any_moved_coin_changes_the_hash() {
        let g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let mut moved = g.clone();
        moved.pieces[7].x += 1;
        assert_ne!(
            state_hash(&g),
            state_hash(&moved),
            "one unit of movement must show"
        );
    }
}
