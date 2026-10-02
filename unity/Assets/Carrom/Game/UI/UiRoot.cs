// The one UIDocument. Two layers: a full-screen touch layer under everything
// that feeds the board's aim input, and an overlay for screens and sheets.
// Anything not covered by a screen lets touches fall through to the board.
using System;
using Carrom.Game.Play;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public sealed class UiRoot : MonoBehaviour
    {
        UIDocument _doc;
        VisualElement _root, _touch, _overlay;
        public Hud Hud { get; private set; }
        /// <summary>The panel, so tests can render the UI into a texture.</summary>
        public PanelSettings Panel => _doc != null ? _doc.panelSettings : null;
        public VisualElement Overlay => _overlay;
        /// <summary>The document root: the whole panel, ignoring the safe-area padding.</summary>
        public VisualElement Root => _root;
        /// <summary>Set on elements that run their own entrance (Show and Push then leave them alone).</summary>
        public const string NoEntrance = "carrom-own-entrance";
        public AimInput Aim { get; set; }
        public event Action BackPressed;

        public void Build()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1080, 1920);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0f;
            settings.clearColor = false;
            // An empty theme: every style is set in code (Ui.cs), and without a
            // theme at all UI Toolkit warns on every panel it creates.
            settings.themeStyleSheet = ScriptableObject.CreateInstance<ThemeStyleSheet>();
            // Add the document while inactive and give it its panel before it is
            // enabled: UIDocument builds its root in OnEnable, from the panel it has then.
            var host = new GameObject("UI");
            host.transform.SetParent(transform, false);
            host.SetActive(false);
            _doc = host.AddComponent<UIDocument>();
            _doc.panelSettings = settings;
            host.SetActive(true);
            _root = _doc.rootVisualElement;
            // UI Toolkit's default theme is what stretches a document's root over
            // the panel; with no theme the root has no size, and every screen
            // collapses into a strip at the top. Size it ourselves.
            _root.Fill();
            // The body face for anything that does not choose one (Fonts falls back to
            // LegacyRuntime if the file is missing, so text never goes invisible).
            _root.style.unityFontDefinition = Fonts.Body;
            _root.style.color = Ui.Ink;

            _touch = new VisualElement().Fill();
            _touch.pickingMode = PickingMode.Position;
            _touch.RegisterCallback<PointerDownEvent>(e =>
            {
                _touch.CapturePointer(e.pointerId);
                Aim?.PointerDown(ToScreen(e.position));
            });
            _touch.RegisterCallback<PointerMoveEvent>(e => Aim?.PointerMove(ToScreen(e.position)));
            _touch.RegisterCallback<PointerUpEvent>(e =>
            {
                _touch.ReleasePointer(e.pointerId);
                Aim?.PointerUp(ToScreen(e.position));
            });
            _root.Add(_touch);

            _overlay = new VisualElement().Fill();
            _overlay.pickingMode = PickingMode.Ignore;
            _root.Add(_overlay);
            ApplySafeArea();

            Hud = new Hud(this);
        }

        void Update()
        {
            ApplySafeArea();
#if ENABLE_INPUT_SYSTEM
            // Android's back button arrives as Escape.
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) BackPressed?.Invoke();
#endif
        }

        Rect _lastSafe;

        void ApplySafeArea()
        {
            if (_overlay == null) return;
            var safe = Screen.safeArea;
            if (safe == _lastSafe || Screen.width == 0) return;
            _lastSafe = safe;
            float scale = 1080f / Screen.width;
            _overlay.style.paddingTop = (Screen.height - safe.yMax) * scale;
            _overlay.style.paddingBottom = safe.yMin * scale;
            _overlay.style.paddingLeft = safe.xMin * scale;
            _overlay.style.paddingRight = (Screen.width - safe.xMax) * scale;
        }

        /// <summary>Panel coordinates (top-left origin, reference pixels) to screen pixels (bottom-left origin).</summary>
        Vector2 ToScreen(Vector2 panel)
        {
            float w = Mathf.Max(1, _root.layout.width), h = Mathf.Max(1, _root.layout.height);
            return new Vector2(panel.x / w * Screen.width, Screen.height - panel.y / h * Screen.height);
        }

        /// <summary>Replace whatever screen is showing; the new one fades and rises in.</summary>
        public void Show(VisualElement screen)
        {
            _overlay.Clear();
            if (screen == null) return;
            _overlay.Add(screen);
            if (!screen.ClassListContains(NoEntrance))
            {
                if (screen.ClassListContains(Ui.SheetClass)) Tween.SlideUp(screen);
                else Tween.ScreenIn(screen);
            }
        }

        /// <summary>
        /// Swap a screen for a fresh copy of itself in place (a redraw after a claim), keeping
        /// whatever popups sit above it. Falls back to Show when the old screen is gone.
        /// </summary>
        public void Replace(VisualElement old, VisualElement fresh)
        {
            if (old == null || old.parent != _overlay)
            {
                Show(fresh);
                return;
            }
            int index = _overlay.IndexOf(old);
            _overlay.Insert(index, fresh);
            old.RemoveFromHierarchy();
        }

        /// <summary>
        /// Add a sheet or popup above the current screen, over a dimming scrim; returns a
        /// function that removes it. Sheets slide up, anything else pops in (0.85 → 1, 180 ms).
        /// </summary>
        public Action Push(VisualElement sheet)
        {
            var scrim = new VisualElement().Fill().Bg(Ui.Scrim);
            scrim.style.justifyContent = Justify.Center;
            scrim.style.alignItems = Align.Center;
            scrim.Add(sheet);
            _overlay.Add(scrim);
            Tween.Fade(scrim, 0, 1, 160);
            if (!sheet.ClassListContains(NoEntrance))
            {
                if (sheet.ClassListContains(Ui.SheetClass)) Tween.SlideUp(sheet);
                else Tween.PopIn(sheet);
            }
            bool closed = false;
            return () =>
            {
                if (closed) return;
                closed = true;
                scrim.pickingMode = PickingMode.Ignore;
                Tween.Fade(scrim, 1, 0, 140, done: () => scrim.RemoveFromHierarchy());
            };
        }

        /// <summary>A transient message in the middle of the screen.</summary>
        public void Toast(string text, float seconds = 1.8f)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.Skin("toast");
            box.style.position = Position.Absolute;
            box.style.top = new Length(40, LengthUnit.Percent);
            box.style.left = new Length(12, LengthUnit.Percent);
            box.style.right = new Length(12, LengthUnit.Percent);
            box.Pad(30, 48);
            var label = Ui.Body(text, 40, Ui.Ink, semibold: true);
            box.Add(label);
            _overlay.Add(box);
            Tween.PopIn(box);
            box.schedule.Execute(() => Tween.Fade(box, 1, 0, 200, done: () => box.RemoveFromHierarchy()))
                .StartingIn((long)(seconds * 1000));
        }
    }
}
