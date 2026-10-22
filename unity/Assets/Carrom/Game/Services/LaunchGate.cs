// When the loading view gives way to the home screen. Not at the first
// frame the home screen exists: a screen shown the frame it is built pops its
// pictures and text in a frame late on a slow phone, which is the "flash" the
// loading view is there to hide. And never later than a timeout, whatever is
// still missing: a loading view that can hang is worse than a table whose
// arena is still a flat colour.
namespace Carrom.Game.Services
{
    public static class LaunchGate
    {
        /// <summary>Frames the home screen is drawn under the loading view before it shows: its textures are uploaded and its text laid out by then.</summary>
        public const int FramesUnderCover = 2;

        /// <summary>
        /// Reveal the home screen now? Yes once it is built and has been drawn
        /// <see cref="FramesUnderCover"/> times under the loading view, with the table's own
        /// launch paint (the arena) <paramref name="painted"/>; or, whatever is missing, once
        /// <paramref name="waitedSeconds"/> (since the last start-up step finished) reaches
        /// <paramref name="timeoutSeconds"/>.
        /// </summary>
        public static bool Reveal(bool homeBuilt, int framesDrawn, bool painted, float waitedSeconds, float timeoutSeconds) =>
            (homeBuilt && framesDrawn >= FramesUnderCover && painted) || waitedSeconds >= timeoutSeconds;

        /// <summary>The share of the bar a launch at step <paramref name="done"/> of <paramref name="steps"/> shows: the last part is the wait for the paint.</summary>
        public static float Progress(int done, int steps) => steps <= 0 ? 1f : 0.9f * done / steps;
    }
}
