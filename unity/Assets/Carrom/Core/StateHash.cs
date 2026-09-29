// Mirror of core-rs/src/hash.rs: FNV-1a 64 over a fixed little-endian
// encoding of the whole game state. Add fields only at the end, on both sides.
using System;

namespace Carrom.Core
{
    public static class StateHash
    {
        const ulong Offset = 0xcbf29ce484222325UL;
        const ulong Prime = 0x00000100000001b3UL;

        public static string Of(GameState s)
        {
            ulong h = Offset;
            void Byte(byte b)
            {
                h ^= b;
                h = unchecked(h * Prime);
            }
            void I64(long v)
            {
                for (int i = 0; i < 8; i++) Byte((byte)((ulong)v >> (8 * i)));
            }
            void I32(int v)
            {
                for (int i = 0; i < 4; i++) Byte((byte)((uint)v >> (8 * i)));
            }

            foreach (var p in s.Pieces)
            {
                Byte(p.OnBoard ? (byte)1 : (byte)0);
                I64(p.X);
                I64(p.Y);
            }
            Byte((byte)s.Turn);
            I32(unchecked((int)(uint)s.ShotNumber));
            foreach (int score in s.Scores) I32(score);
            foreach (int due in s.Dues) Byte((byte)due);
            foreach (int c in s.CreditedTo) Byte(unchecked((byte)(sbyte)c));
            byte tag = s.Queen.State switch
            {
                QueenState.OnBoard => 0,
                QueenState.Pending => 1,
                _ => 2,
            };
            Byte(tag);
            Byte(s.Queen.State == QueenState.OnBoard ? (byte)0 : (byte)s.Queen.By);
            if (!s.Status.Over)
            {
                Byte(0);
            }
            else
            {
                Byte(1);
                Byte((byte)s.Status.Winners.Count);
                foreach (int w in s.Status.Winners) Byte((byte)w);
            }
            return h.ToString("x16");
        }
    }
}
