// What the player sees from the first frame until the home screen is ready:
// the launch colour (the same as Android's splash and the iOS launch screen,
// so nothing changes when the engine takes over from the OS), the lobby's
// logo and a thin bar. App builds the table, the sound and the home screen
// behind it a step a frame, and fades it out once the home screen has been
// drawn under it (its pictures uploaded, its text laid out).
//
// It is deliberately not marked opaque (UiRoot.MarkOpaque): while it is up
// the camera draws the table behind it, which makes the driver build the
// table's pipelines before the first match needs them. It takes every touch,
// so nothing under it can be pressed half built.
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public sealed class LoadingScreen
    {
        /// <summary>
        /// The launch colour, #231F20: Android's static splash and its Android 12 splash
        /// (PlayerSettings' splash background), the iOS launch screen's background and the
        /// camera's clear until the table draws. ProjectSettings must say the same (a test checks).
        /// </summary>
        public const string LaunchHex = "#231F20";

        public static readonly Color Colour = new Color(0x23 / 255f, 0x1F / 255f, 0x20 / 255f, 1f);

        public const string ViewName = "carrom-loading";

        /// <summary>The full-screen view.</summary>
        public VisualElement View { get; }

        readonly VisualElement _fill;
        float _progress;

        LoadingScreen()
        {
            View = new VisualElement { name = ViewName, pickingMode = PickingMode.Position }.Fill().Bg(Colour);
            View.style.alignItems = Align.Center;
            View.style.justifyContent = Justify.Center;

            var column = Ui.Column().NoPick();
            column.style.alignItems = Align.Center;
            // A little above the middle, where the lobby's logo sits on a tall phone.
            column.style.marginBottom = 260;
            column.Add(HomeScreen.Logo(compact: false));

            var track = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(new Color(0f, 0f, 0f, 0.4f)).Round(9);
            track.Size(460, 18);
            track.style.marginTop = 56;
            track.style.overflow = Overflow.Hidden;
            _fill = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Accent).Round(9);
            _fill.style.height = Length.Percent(100);
            _fill.style.width = Length.Percent(0);
            track.Add(_fill);
            column.Add(track);
            View.Add(column);
        }

        /// <summary>Put the loading view over everything on <paramref name="ui"/>'s panel.</summary>
        public static LoadingScreen Show(UiRoot ui)
        {
            var screen = new LoadingScreen();
            // On the root, above the screens' layer and the touch layer: it covers the safe
            // area's edges too (a camera cutout shows the launch colour, not the table).
            ui.Root.Add(screen.View);
            return screen;
        }

        /// <summary>How far the launch has got, 0 to 1; the bar never goes back.</summary>
        public float Progress
        {
            get => _progress;
            set
            {
                _progress = Mathf.Max(_progress, Mathf.Clamp01(value));
                _fill.style.width = Length.Percent(_progress * 100f);
            }
        }

        /// <summary>On a panel now.</summary>
        public bool Shown => View.panel != null;

        /// <summary>Begin to let the screen under it through: touches first, then (by <see cref="Fade"/>) the pixels.</summary>
        public void Release() => View.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);

        public void Fade(float opacity) => View.style.opacity = Mathf.Clamp01(opacity);

        public void Remove() => View.RemoveFromHierarchy();
    }
}
