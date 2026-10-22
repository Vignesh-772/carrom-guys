// The one UIDocument. Two layers: a full-screen touch layer under everything
// that feeds the board's aim input, and an overlay for screens and sheets.
// Anything not covered by a screen lets touches fall through to the board.
using System;
using System.Collections.Generic;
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

            // Every finger has its own pointer id; AimInput lets the first own the drag. A
            // touch the OS takes back (a notification, the shade, a call, palm rejection)
            // arrives as PointerCancel, not PointerUp, and ends the drag with no shot.
            _touch = new VisualElement().Fill();
            _touch.pickingMode = PickingMode.Position;
            _touch.RegisterCallback<PointerDownEvent>(e =>
            {
                _touch.CapturePointer(e.pointerId);
                Aim?.PointerDown(e.pointerId, ToScreen(e.position));
            });
            _touch.RegisterCallback<PointerMoveEvent>(e => Aim?.PointerMove(e.pointerId, ToScreen(e.position)));
            _touch.RegisterCallback<PointerUpEvent>(e =>
            {
                _touch.ReleasePointer(e.pointerId);
                Aim?.PointerUp(e.pointerId, ToScreen(e.position));
            });
            _touch.RegisterCallback<PointerCancelEvent>(e =>
            {
                _touch.ReleasePointer(e.pointerId);
                Aim?.PointerCancel(e.pointerId);
            });
            // Something else took the pointer: its lift will never come here. (After a lift the
            // drag is already over, and this does nothing.)
            _touch.RegisterCallback<PointerCaptureOutEvent>(e => Aim?.PointerCancel(e.pointerId));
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

        // Leaving the app mid-drag can swallow the touch's end; a drag must not outlive it.
        void OnApplicationFocus(bool focused)
        {
            if (!focused) Aim?.CancelDrag();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) Aim?.CancelDrag();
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

        /// <summary>
        /// Replace whatever screen is showing; the new one fades and rises in. A
        /// <paramref name="name"/> (snake_case: "home", "shop") is the screen_view analytics
        /// sees; a loading page or a redraw passes none.
        /// </summary>
        public void Show(VisualElement screen, string name = null)
        {
            _overlay.Clear();
            if (screen == null) return;
            _overlay.Add(screen);
            if (!screen.ClassListContains(NoEntrance))
            {
                if (screen.ClassListContains(Ui.SheetClass)) Tween.SlideUp(screen);
                else Tween.ScreenIn(screen);
            }
            if (name != null) Viewed(name);
        }

        static void Viewed(string name)
        {
            Analytics.Screen(name);
            if (name == "home") StartupTimings.Home();
        }

        /// <summary>
        /// Swap a screen for a fresh copy of itself in place (a redraw after a claim), keeping
        /// whatever popups sit above it. Falls back to Show when the old screen is gone, which
        /// then reports <paramref name="name"/> as a screen_view; a redraw in place reports none.
        /// </summary>
        public void Replace(VisualElement old, VisualElement fresh, string name = null)
        {
            if (old == null || old.parent != _overlay)
            {
                Show(fresh, name);
                return;
            }
            int index = _overlay.IndexOf(old);
            _overlay.Insert(index, fresh);
            old.RemoveFromHierarchy();
            // A page redrawn under an open popup keeps its chrome out of the way too.
            if (_covering > 0) HideChrome(fresh, 0);
        }

        // ---- chrome under popups ------------------------------------------------------------------

        /// <summary>
        /// Marks a page's own furniture (header, top bar, navigation, docked buttons): it steps
        /// aside while a popup or sheet is open, so only the popup's action is on screen.
        /// </summary>
        public const string ChromeClass = "carrom-chrome";
        int _covering;
        readonly List<VisualElement> _hiddenChrome = new List<VisualElement>();

        /// <summary>Fade out every chrome element under <paramref name="root"/>.</summary>
        void HideChrome(VisualElement root, int ms)
        {
            root.Query(className: ChromeClass).ForEach(e =>
            {
                if (_hiddenChrome.Contains(e)) return;
                _hiddenChrome.Add(e);
                if (ms > 0) Tween.Fade(e, 1, 0, ms, Ease.OutQuad, done: () => { if (_hiddenChrome.Contains(e)) e.style.visibility = Visibility.Hidden; });
                else
                {
                    e.style.opacity = 0;
                    e.style.visibility = Visibility.Hidden;
                }
            });
        }

        void RestoreChrome()
        {
            foreach (var e in _hiddenChrome)
            {
                Tween.Stop(e, "opacity");
                e.style.visibility = StyleKeyword.Null;
                if (e.panel != null) Tween.Fade(e, 0, 1, 160, Ease.OutQuad);
                else e.style.opacity = 1;
            }
            _hiddenChrome.Clear();
        }

        /// <summary>Hide the chrome inside a page drawn behind a sheet (setup, settings).</summary>
        public static void HideChromeIn(VisualElement page)
        {
            page?.Query(className: ChromeClass).ForEach(e => e.style.visibility = Visibility.Hidden);
        }

        /// <summary>
        /// Add a sheet or popup above the current screen, over a dimming scrim; returns a
        /// function that removes it. Sheets slide up, anything else pops in (0.85 → 1, 180 ms).
        /// A <paramref name="name"/> is a screen_view while it is open; closing it views the
        /// screen beneath again.
        /// </summary>
        public Action Push(VisualElement sheet, string name = null)
        {
            string beneath = Analytics.CurrentScreen;
            if (name != null) Viewed(name);
            var scrim = new VisualElement().Fill().Bg(Ui.Scrim);
            scrim.style.justifyContent = Justify.Center;
            scrim.style.alignItems = Align.Center;
            scrim.Add(sheet);
            HideChrome(_overlay, 160);
            _covering++;
            _overlay.Add(scrim);
            Tween.Fade(scrim, 0, 1, 160);
            if (!sheet.ClassListContains(NoEntrance))
            {
                if (sheet.ClassListContains(Ui.SheetClass)) Tween.SlideUp(sheet);
                else Tween.PopIn(sheet);
            }
            bool closed = false;
            void Uncover()
            {
                if (closed) return;
                closed = true;
                _covering = Math.Max(0, _covering - 1);
                if (_covering == 0) RestoreChrome();
                if (name != null && beneath != null && Analytics.CurrentScreen == name) Analytics.Screen(beneath);
            }
            // A screen change can take the popup without its close: the chrome count still drops.
            scrim.RegisterCallback<DetachFromPanelEvent>(_ => Uncover());
            return () =>
            {
                if (closed) return;
                Uncover();
                scrim.pickingMode = PickingMode.Ignore;
                Tween.Fade(scrim, 1, 0, 140, done: () => scrim.RemoveFromHierarchy());
            };
        }

        /// <summary>
        /// A transient message: a gold-rimmed chip with an icon medallion. In the menus it sits
        /// a little above the middle; during a match it drops in at the top, in the HUD's own
        /// band, so it never covers the board.
        /// </summary>
        public void Toast(string text, float seconds = 1.8f)
        {
            bool inMatch = Hud != null && Hud.Screen != null && Hud.Screen.panel != null;
            // During play the toast stands in for the match's title plate, exactly over it.
            var plate = inMatch ? Hud.Screen.Q(Hud.PlateName) : null;
            var holder = new VisualElement { pickingMode = PickingMode.Ignore };
            holder.style.position = Position.Absolute;
            holder.style.left = holder.style.right = 0;
            holder.style.alignItems = Align.Center;
            if (plate != null && plate.layout.height > 0)
            {
                var at = _overlay.WorldToLocal(plate.worldBound.center);
                holder.style.top = at.y - 55;
                holder.style.height = 110;
                holder.style.justifyContent = Justify.Center;
                Tween.Fade(plate, plate.resolvedStyle.opacity, 0, 120, Ease.OutQuad);
                holder.RegisterCallback<DetachFromPanelEvent>(_ => Tween.Fade(plate, plate.resolvedStyle.opacity, 1, 160, Ease.OutQuad));
            }
            else if (inMatch) holder.style.top = 26;
            else holder.style.top = new Length(38, LengthUnit.Percent);

            var box = Ui.Row().NoPick();
            box.Skin("toast");
            box.style.maxWidth = 900;
            box.style.minHeight = 110;
            box.style.paddingLeft = 22;
            box.style.paddingRight = 48;
            box.style.paddingTop = box.style.paddingBottom = 14;
            var medal = new VisualElement { pickingMode = PickingMode.Ignore };
            medal.Size(82, 82);
            medal.style.alignItems = Align.Center;
            medal.style.justifyContent = Justify.Center;
            // Good news on a green disc with a star, trouble on red, anything else on the primary gold.
            string icon = ToastIcon(text);
            string disc = icon == "star" ? "disc_claim" : icon == "error" ? "disc_danger" : "disc_primary";
            medal.Skin(disc, 82f / 120f);
            var glyph = Ui.Icon(icon, 46, Color.white);
            glyph.style.marginBottom = 6;
            glyph.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = icon == "star" ? Ui.Hex("#1c6614", 0.9f) : icon == "error" ? Ui.Hex("#80140b", 0.9f) : Ui.Hex("#8a3a00", 0.9f) };
            medal.Add(glyph);
            box.Add(medal);
            var label = Ui.Title(text, 44, Ui.Ink, TextAnchor.MiddleLeft);
            label.style.marginLeft = 22;
            label.style.flexShrink = 1;
            box.Add(label);
            holder.Add(box);
            _overlay.Add(holder);
            if (inMatch) Tween.Move(box, new Vector2(0, -60), Vector2.zero, 280, Ease.OutBack);
            else Tween.PopIn(box);
            holder.schedule.Execute(() => Tween.Fade(holder, 1, 0, 200, done: () => holder.RemoveFromHierarchy()))
                .StartingIn((long)(seconds * 1000));
        }

        /// <summary>An icon for a toast, from what it says.</summary>
        public static string ToastIcon(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            if (t.Contains("queen")) return "crown";
            if (t.Contains("nice") || t.Contains("great") || t.Contains("again!") || t.Contains("shoot again") || t.Contains("well played") || t.Contains("perfect")) return "star";
            if (t.Contains("foul") || t.Contains("fail") || t.Contains("couldn't") || t.Contains("error") || t.Contains("no ad")) return "error";
            if (t.Contains("copied")) return "content_copy";
            if (t.Contains("unlock") || t.Contains("win ") || t.Contains("clear")) return "lock";
            if (t.Contains("coin") || t.Contains("reward") || t.Contains("collected")) return "redeem";
            if (t.Contains("turn") || t.Contains("thinking")) return "schedule";
            if (t.Contains("soon")) return "hourglass_top";
            return "info";
        }
    }
}
