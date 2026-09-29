// Mirror of core-rs/src/layout.rs: piece ids, the opening hexagon, pockets,
// seats. Origin at the board centre, +y away from seat 0; seats go
// counter-clockwise (0 bottom, 1 right, 2 top, 3 left).
using System.Collections.Generic;

namespace Carrom.Core
{
    public enum Kind
    {
        Striker,
        White,
        Black,
        Queen,
    }

    public static class Layout
    {
        public const int Striker = 0;
        public const int Queen = 19;
        public const int BodyCount = 20;
        public const int CoinsPerColour = 9;

        public static Kind KindOf(int id) => id switch
        {
            0 => Kind.Striker,
            >= 1 and <= 9 => Kind.White,
            >= 10 and <= 18 => Kind.Black,
            _ => Kind.Queen,
        };

        public static long Radius(int id) => id == Striker ? Params.StrikerRadius : Params.CoinRadius;

        public static long Mass(int id) => id == Striker ? Params.StrikerMass : Params.CoinMass;

        /// <summary>Pocket centres: bottom-left, bottom-right, top-right, top-left.</summary>
        public static V2[] Pockets()
        {
            long c = Params.BoardHalf - Params.PocketInset;
            return new[] { new V2(-c, -c), new V2(c, -c), new V2(c, c), new V2(-c, c) };
        }

        public static V2 SeatToWorld(int seat, V2 v) => (seat % 4) switch
        {
            0 => v,
            1 => new V2(-v.Y, v.X),
            2 => new V2(-v.X, -v.Y),
            _ => new V2(v.Y, -v.X),
        };

        public static V2 WorldToSeat(int seat, V2 v) => (seat % 4) switch
        {
            0 => v,
            1 => new V2(v.Y, -v.X),
            2 => new V2(-v.X, -v.Y),
            _ => new V2(-v.Y, v.X),
        };

        public static V2 StrikerPosition(int seat, long place) =>
            SeatToWorld(seat, new V2(place, -Params.BaselineOffset));

        static readonly (long q, long r)[] HexDirs = { (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1) };

        public static List<(long q, long r)> HexRing(long k)
        {
            var output = new List<(long, long)>();
            if (k == 0)
            {
                output.Add((0, 0));
                return output;
            }
            long q = HexDirs[4].q * k, r = HexDirs[4].r * k;
            foreach (var (dq, dr) in HexDirs)
            {
                for (long j = 0; j < k; j++)
                {
                    output.Add((q, r));
                    q += dq;
                    r += dr;
                }
            }
            return output;
        }

        public static V2 HexToBoard(long q, long r)
        {
            long pitch = Params.Pitch;
            long rowHeight = Fixed.Isqrt(3 * pitch * pitch / 4);
            return new V2(pitch * (2 * q + r) / 2, rowHeight * r);
        }

        public static V2[] Opening()
        {
            var pos = new V2[BodyCount];
            pos[Queen] = HexToBoard(0, 0);
            int white = 1, black = 10;
            for (long ring = 1; ring <= 2; ring++)
            {
                var cells = HexRing(ring);
                for (int i = 0; i < cells.Count; i++)
                {
                    var p = HexToBoard(cells[i].q, cells[i].r);
                    if (i % 2 == 0) pos[white++] = p;
                    else pos[black++] = p;
                }
            }
            return pos;
        }

        static List<V2> _centreCandidates;

        public static IReadOnlyList<V2> CentreCandidates()
        {
            if (_centreCandidates != null) return _centreCandidates;
            var list = new List<V2>();
            for (long k = 0; k <= 6; k++)
                foreach (var (q, r) in HexRing(k))
                    list.Add(HexToBoard(q, r));
            _centreCandidates = list;
            return list;
        }
    }
}
