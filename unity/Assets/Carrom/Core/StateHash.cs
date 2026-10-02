// Mirror of core-rs/src/hash.rs: FNV-1a 64 over a fixed little-endian
// encoding of the whole game state. Add fields only at the end, on both sides.
using System;

namespace Carrom.Core
{
    /// <summary>FNV-1a 64, shared with the Journey stage hash (Challenge.Hash).</summary>
    internal sealed class Fnv
    {
        const ulong Offset = 0xcbf29ce484222325UL;
        const ulong Prime = 0x00000100000001b3UL;

        ulong _h = Offset;

        public void Byte(byte b)
        {
            _h ^= b;
            _h = unchecked(_h * Prime);
        }

        public void I64(long v)
        {
            for (int i = 0; i < 8; i++) Byte((byte)((ulong)v >> (8 * i)));
        }

        public void I32(int v)
        {
            for (int i = 0; i < 4; i++) Byte((byte)((uint)v >> (8 * i)));
        }

        /// <summary>The 16 lowercase hex characters both cores print.</summary>
        public string Hex() => _h.ToString("x16");
    }

    public static class StateHash
    {
        public static string Of(GameState s)
        {
            var h = new Fnv();
            foreach (var p in s.Pieces)
            {
                h.Byte(p.OnBoard ? (byte)1 : (byte)0);
                h.I64(p.X);
                h.I64(p.Y);
            }
            h.Byte((byte)s.Turn);
            h.I32(unchecked((int)(uint)s.ShotNumber));
            foreach (int score in s.Scores) h.I32(score);
            foreach (int due in s.Dues) h.Byte((byte)due);
            foreach (int c in s.CreditedTo) h.Byte(unchecked((byte)(sbyte)c));
            byte tag = s.Queen.State switch
            {
                QueenState.OnBoard => 0,
                QueenState.Pending => 1,
                _ => 2,
            };
            h.Byte(tag);
            h.Byte(s.Queen.State == QueenState.OnBoard ? (byte)0 : (byte)s.Queen.By);
            if (!s.Status.Over)
            {
                h.Byte(0);
            }
            else
            {
                h.Byte(1);
                h.Byte((byte)s.Status.Winners.Count);
                foreach (int w in s.Status.Winners) h.Byte((byte)w);
            }
            return h.Hex();
        }
    }
}
