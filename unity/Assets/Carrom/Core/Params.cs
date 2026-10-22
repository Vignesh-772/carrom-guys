// Mirror of core-rs/src/params.rs. The conformance test compares these
// values with the ones embedded in conformance/corpus.json, so a tuning
// change made only on the Rust side fails here by name.
using static Carrom.Core.Fixed;

namespace Carrom.Core
{
    public static class Params
    {
        /// <summary>
        /// core-rs's RULES_VERSION: which physics, constants, rules and Journey
        /// stages this core plays. The phone sends it to the server, which plays
        /// each match, room and Journey claim on that version's own core; a claim
        /// keeps the version it was played on. Bumped only with core-rs.
        /// </summary>
        public const int RulesVersion = 2;

        public static readonly long BoardHalf = Mm(370);
        public static readonly long CoinRadius = Mm100(2000);
        public static readonly long StrikerRadius = Mm100(2556);
        public const long CoinMass = 5_500;
        public const long StrikerMass = 15_000;
        public static readonly long PocketInset = Mm100(2778);
        public static readonly long PocketCapture = Mm100(2778);
        public const long EPiece = Q16 * 85 / 100;
        public const long ECushion = Q16 * 65 / 100;
        public const long Friction = 384;
        public const long MaxSpeed = 1_228_800;
        public const int MaxSteps = 20_000;
        public static readonly long BaselineOffset = Mm(252);
        public static readonly long BaselineHalf = Mm(219);
        public static readonly long Pitch = Mm100(4022);
        public const long MinEventSpeed = 5_120;
    }
}
