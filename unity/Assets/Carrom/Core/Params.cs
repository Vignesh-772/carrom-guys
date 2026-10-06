// Mirror of core-rs/src/params.rs. The conformance test compares these
// values with the ones embedded in conformance/corpus.json, so a tuning
// change made only on the Rust side fails here by name.
using static Carrom.Core.Fixed;

namespace Carrom.Core
{
    public static class Params
    {
        public static readonly long BoardHalf = Mm(370);
        public static readonly long CoinRadius = Mm100(1800);
        public static readonly long StrikerRadius = Mm100(2300);
        public const long CoinMass = 5_500;
        public const long StrikerMass = 15_000;
        public static readonly long PocketInset = Mm100(2500);
        public static readonly long PocketCapture = Mm100(2500);
        public const long EPiece = Q16 * 85 / 100;
        public const long ECushion = Q16 * 65 / 100;
        public const long Friction = 384;
        public const long MaxSpeed = 1_228_800;
        public const int MaxSteps = 20_000;
        public static readonly long BaselineOffset = Mm(252);
        public static readonly long BaselineHalf = Mm(219);
        public static readonly long Pitch = Mm100(3620);
        public const long MinEventSpeed = 5_120;
    }
}
