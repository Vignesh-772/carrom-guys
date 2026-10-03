// Where a player stands in one career event: the round reached and, in a
// best-of match, the boards won and lost so far. A board's result moves it on
// (the next board, the next round, the title) or, on a lost match, back to the
// first round: losing a round ends that run, and re-entry is free.
using System;
using Carrom.Core;

namespace Carrom.Game.Career
{
    public enum RunStep
    {
        /// <summary>The match is still undecided: play the next board.</summary>
        NextBoard,
        /// <summary>The round is won and another follows.</summary>
        NextRound,
        /// <summary>The last round is won: the Street match, the title or the championship.</summary>
        EventWon,
        /// <summary>The match is lost; the run starts again from the first round.</summary>
        Lost,
    }

    /// <summary>What one board decided, and the tally it left in the round it was played in.</summary>
    public sealed class BoardResult
    {
        public RunStep Step;
        public bool BoardWon;
        /// <summary>The round the board was played in (0-based).</summary>
        public int RoundIndex;
        public int Boards;
        public int BoardsWon;
        public int BoardsLost;
    }

    public sealed class CareerRun
    {
        public CareerTable.Event Event { get; }
        public int Round { get; private set; }
        public int BoardsWon { get; private set; }
        public int BoardsLost { get; private set; }

        /// <summary>A saved position; anything that no longer fits the event (data edited since) starts it again.</summary>
        public CareerRun(CareerTable.Event e, int round = 0, int boardsWon = 0, int boardsLost = 0)
        {
            Event = e ?? throw new ArgumentNullException(nameof(e));
            Round = round;
            BoardsWon = boardsWon;
            BoardsLost = boardsLost;
            if (Round < 0 || Round >= e.Rounds.Count || BoardsWon < 0 || BoardsLost < 0
                || BoardsWon >= Majority || BoardsLost >= Majority)
                Reset();
        }

        public CareerTable.Round CurrentRound => Event.Rounds[Round];
        public int Boards => Math.Max(1, CurrentRound.Boards);
        /// <summary>Boards needed to take the match: 1 of 1, 2 of 3.</summary>
        public int Majority => Boards / 2 + 1;
        /// <summary>The board about to be played, from 1.</summary>
        public int BoardNumber => BoardsWon + BoardsLost + 1;
        public bool IsLastRound => Round == Event.Rounds.Count - 1;
        /// <summary>Nothing played yet: the first board of the first round.</summary>
        public bool Fresh => Round == 0 && BoardsWon == 0 && BoardsLost == 0;

        public BoardResult Record(bool won)
        {
            var r = new BoardResult { BoardWon = won, RoundIndex = Round, Boards = Boards };
            if (won) BoardsWon++;
            else BoardsLost++;
            r.BoardsWon = BoardsWon;
            r.BoardsLost = BoardsLost;
            if (BoardsWon >= Majority)
            {
                if (IsLastRound)
                {
                    r.Step = RunStep.EventWon;
                    Reset();
                }
                else
                {
                    r.Step = RunStep.NextRound;
                    Round++;
                    BoardsWon = BoardsLost = 0;
                }
            }
            else if (BoardsLost >= Majority)
            {
                r.Step = RunStep.Lost;
                Reset();
            }
            else
            {
                r.Step = RunStep.NextBoard;
            }
            return r;
        }

        void Reset()
        {
            Round = 0;
            BoardsWon = BoardsLost = 0;
        }
    }
}
