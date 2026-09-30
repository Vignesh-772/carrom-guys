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
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null) _root.style.unityFontDefinition = FontDefinition.FromFont(font);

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

        /// <summary>Replace whatever screen is showing.</summary>
        public void Show(VisualElement screen)
        {
            _overlay.Clear();
            if (screen != null) _overlay.Add(screen);
        }

        /// <summary>Add a sheet above the current screen; returns a function that removes it.</summary>
        public Action Push(VisualElement sheet)
        {
            var scrim = new VisualElement().Fill().Bg(Ui.Scrim);
            scrim.Add(sheet);
            _overlay.Add(scrim);
            return () => scrim.RemoveFromHierarchy();
        }

        /// <summary>A transient message in the middle of the screen.</summary>
        public void Toast(string text, float seconds = 1.8f)
        {
            var box = Ui.Text(text, 46, Ui.Ink, bold: true).Bg(new Color(0, 0, 0, 0.62f)).Pad(28).Round(36);
            box.style.position = Position.Absolute;
            box.style.alignSelf = Align.Center;
            box.style.top = new Length(38, LengthUnit.Percent);
            box.style.left = new Length(10, LengthUnit.Percent);
            box.style.right = new Length(10, LengthUnit.Percent);
            _overlay.Add(box);
            box.schedule.Execute(() => box.RemoveFromHierarchy()).StartingIn((long)(seconds * 1000));
        }
    }
}
