// How the table answers the player, beyond the gesture: a frame hitch slows a
// shot's playback instead of skipping it (coins seemed to teleport into
// pockets on older phones), and the left-handed slider moves the striker the
// way the finger goes (it went the opposite way).
using Carrom.Game.Play;
using Carrom.Game.UI;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class TableFeelTests
    {
        [Test]
        public void AHitchSlowsAShotDownInsteadOfSkippingIt()
        {
            Assert.That(ShotPlayer.PlaybackMs(1f / 60f, 1f, 1f), Is.EqualTo(1000f / 60f).Within(1e-3f), "a 60 fps frame plays its own length");
            Assert.That(ShotPlayer.PlaybackMs(0.036f, 1f, 1f), Is.EqualTo(36f).Within(1e-3f), "a slow 30 fps frame still plays in real time");
            Assert.That(ShotPlayer.PlaybackMs(0.3f, 1f, 1f), Is.EqualTo(ShotPlayer.MaxFrameSeconds * 1000f).Within(1e-3f),
                "a 300 ms hitch advances the shot by one long frame, not 300 ms of motion (0.5-1.4 m of a full-power shot)");
            Assert.That(ShotPlayer.PlaybackMs(0.3f, 1f, 0.35f), Is.EqualTo(ShotPlayer.MaxFrameSeconds * 350f).Within(1e-3f), "the hit's slow motion applies on top");
        }

        [Test]
        public void TheLeftHandedSliderMovesTheStrikerTheWayTheFingerGoes()
        {
            // The mirrored slider reads the finger in its own, mirrored, frame: a finger at 20%
            // from the left of the screen reads as 80%.
            float onScreen = 0.2f, read = 1f - onScreen;
            Assert.That(Hud.PlaceFromSlider(read, mirrored: true), Is.LessThan(0f),
                "a finger on the left of a left-handed slider puts the striker on the left (it went right)");
            Assert.That(Hud.PlaceFromSlider(onScreen, mirrored: false), Is.LessThan(0f), "as on the usual slider");
            foreach (bool mirrored in new[] { false, true })
            foreach (float place in new[] { -1f, -0.3f, 0f, 0.6f, 1f })
                Assert.That(Hud.PlaceFromSlider(Hud.SliderFromPlace(place, mirrored), mirrored), Is.EqualTo(place).Within(1e-6f),
                    $"the slider shows the striker's place where it reads it back (mirrored: {mirrored})");
        }
    }
}
