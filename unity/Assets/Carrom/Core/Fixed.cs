// Integer arithmetic shared bit-for-bit with core-rs/src/fixed.rs.
//
// No floating point in the simulation: IL2CPP on ARM64 may fuse a multiply
// and an add into one FMA where the server's x86-64 Rust will not, and the
// two would disagree about where a coin stopped. Every scaling divides with
// `/`, which truncates toward zero in C# exactly as in Rust. Never use `>>`
// on a signed value here — it floors, and mirrored shots stop being mirrored.
using System;

namespace Carrom.Core
{
    public static class Fixed
    {
        /// <summary>Fixed-point units per millimetre: 1 unit = 1/256 µm.</summary>
        public const long UnitsPerMm = 256_000;

        /// <summary>One, in Q16 fixed point.</summary>
        public const long Q16 = 1L << 16;

        public static long Mm(long v) => v * UnitsPerMm;

        public static long Mm100(long v) => v * (UnitsPerMm / 100);

        public static long MulQ16(long a, long q) => a * q / Q16;

        /// <summary>Floor square root; exact for every non-negative long.</summary>
        public static long Isqrt(long n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), n, "isqrt of a negative number");
            if (n < 2) return n;
            ulong x = (ulong)n;
            ulong result = 0;
            ulong bit = 1UL << 62;
            while (bit > x) bit >>= 2;
            while (bit != 0)
            {
                if (x >= result + bit)
                {
                    x -= result + bit;
                    result = (result >> 1) + bit;
                }
                else
                {
                    result >>= 1;
                }
                bit >>= 2;
            }
            return (long)result;
        }

        /// <summary>Millimetres from fixed units, for rendering only. Never feed this back into the simulation.</summary>
        public static float ToMetres(long units) => (float)(units / (double)UnitsPerMm / 1000.0);
    }

    public struct V2 : IEquatable<V2>
    {
        public long X;
        public long Y;

        public static readonly V2 Zero = new V2(0, 0);

        public V2(long x, long y)
        {
            X = x;
            Y = y;
        }

        public long Len2 => X * X + Y * Y;
        public bool IsZero => X == 0 && Y == 0;

        public V2 Add(V2 o) => new V2(X + o.X, Y + o.Y);
        public V2 Sub(V2 o) => new V2(X - o.X, Y - o.Y);

        /// <summary>Scale a Q16 unit vector by a length.</summary>
        public V2 ScaleQ16(long len) => new V2(Fixed.MulQ16(len, X), Fixed.MulQ16(len, Y));

        public bool Equals(V2 other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is V2 v && Equals(v);
        public override int GetHashCode() => HashCode.Combine(X, Y);
        public override string ToString() => $"({X}, {Y})";
    }
}
