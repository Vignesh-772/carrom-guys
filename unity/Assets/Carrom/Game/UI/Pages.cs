// The frame every full screen past the lobby shares: the wood backdrop, a
// header with a back disc and the screen's title plate, a body that scrolls
// by dragging, and (for the five tabs) the bottom navigation. Also the
// gold-rimmed popup panel with its ribbon title, and DragScroll itself.
//
// DragScroll exists because UI Toolkit's ScrollView takes its layout and its
// scrollbars from the default theme, and this project ships none (Ui.cs).
// Here the viewport clips, the content moves by translate, a drag past a
// small threshold takes the pointer from whatever button it started on (so
// a swipe never presses a card), and a released fling coasts and springs
// back at the ends.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public sealed class DragScroll : VisualElement
    {
        const float Threshold = 14f;
        readonly VisualElement _content;
        readonly FlingTracker _fling = new FlingTracker();
        float _offset, _velocity;
        int _pointer = -1;
        bool _dragging, _swallowClick;
        VisualElement _watched;
        float _startX, _startY, _startOffset, _lastY;
        double _lastMoveAt, _lastStepAt;

        public override VisualElement contentContainer => _content;
        public VisualElement Content => _content;
        public float Offset => _offset;
        public float MaxOffset => Mathf.Max(0, _content.layout.height - layout.height);

        public DragScroll()
        {
            style.overflow = Overflow.Hidden;
            style.flexGrow = 1;
            style.flexShrink = 1;
            pickingMode = PickingMode.Position;
            _content = new VisualElement { name = "drag-scroll-content", pickingMode = PickingMode.Ignore };
            // Moved as one on the GPU, as ScrollView's content is: otherwise every step of a
            // scroll re-transforms the whole page's vertices on the CPU.
            _content.usageHints = UsageHints.GroupTransform;
            _content.style.position = Position.Absolute;
            _content.style.left = _content.style.right = _content.style.top = 0;
            _content.style.flexDirection = FlexDirection.Column;
            _content.style.alignItems = Align.Stretch;
            hierarchy.Add(_content);

            RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
            RegisterCallback<PointerDownEvent>(_ => Follow());
            RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
            RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
            RegisterCallback<PointerCancelEvent>(OnCancel, TrickleDown.TrickleDown);
            // A drag that ended over a button must not also click it.
            RegisterCallback<ClickEvent>(e =>
            {
                if (!_swallowClick) return;
                _swallowClick = false;
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            RegisterCallback<WheelEvent>(e =>
            {
                _velocity = 0;
                Apply(Mathf.Clamp(_offset + e.delta.y * 60f, 0, MaxOffset));
                e.StopPropagation();
            });
            RegisterCallback<GeometryChangedEvent>(_ => Settle());
            _content.RegisterCallback<GeometryChangedEvent>(_ => Settle());
            schedule.Execute(Step).Every(16);
        }

        static double Now => Time.realtimeSinceStartupAsDouble;

        void OnDown(PointerDownEvent e)
        {
            if (_pointer >= 0) Release();
            _pointer = e.pointerId;
            _dragging = false;
            _swallowClick = false;
            _velocity = 0;
            _startX = e.position.x;
            _startY = _lastY = e.position.y;
            _startOffset = _offset;
            _lastMoveAt = Now;
            _fling.Reset(e.position.y, _lastMoveAt);
            // A button under the finger takes the pointer as this event reaches it, and from
            // then on the pointer's events go to that button alone. Find it once it has.
            schedule.Execute(Follow);
        }

        /// <summary>Listen on whatever captured the pointer (a card's button) until the finger moves far enough to scroll.</summary>
        void Follow()
        {
            if (_pointer < 0 || _dragging || panel == null) return;
            var capturer = panel.GetCapturingElement(_pointer) as VisualElement;
            if (capturer == null || capturer == this || capturer == _watched || capturer is HScroll) return;
            Unwatch();
            _watched = capturer;
            capturer.RegisterCallback<PointerMoveEvent>(OnMove);
            capturer.RegisterCallback<PointerUpEvent>(OnUp);
            capturer.RegisterCallback<PointerCancelEvent>(OnCancel);
        }

        void Unwatch()
        {
            if (_watched == null) return;
            _watched.UnregisterCallback<PointerMoveEvent>(OnMove);
            _watched.UnregisterCallback<PointerUpEvent>(OnUp);
            _watched.UnregisterCallback<PointerCancelEvent>(OnCancel);
            _watched = null;
        }

        void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer) return;
            // A shelf scrolling sideways has the pointer: the page stays put.
            if (!_dragging && panel?.GetCapturingElement(e.pointerId) is HScroll) return;
            float dy = e.position.y - _startY;
            float dx = e.position.x - _startX;
            if (!_dragging && Mathf.Abs(dy) > Threshold && Mathf.Abs(dy) >= Mathf.Abs(dx))
            {
                _dragging = true;
                Unwatch();
                // Taking the pointer cancels the press on the card the finger started on.
                this.CapturePointer(e.pointerId);
            }
            if (!_dragging) return;
            float max = MaxOffset;
            float target = _startOffset - dy;
            if (target < 0) target *= 0.45f;
            else if (target > max) target = max + (target - max) * 0.45f;
            double now = Now;
            _fling.Add(e.position.y, now);
            _velocity = _fling.Velocity;
            _lastY = e.position.y;
            _lastMoveAt = now;
            Apply(target);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            if (_dragging)
            {
                _swallowClick = true;
                // A finger that stopped before lifting should not fling.
                if (Now - _lastMoveAt > 0.08) _velocity = 0;
                e.StopPropagation();
            }
            Release();
        }

        void OnCancel(PointerCancelEvent e)
        {
            if (e.pointerId == _pointer) Release();
        }

        void Release()
        {
            if (_pointer >= 0 && this.HasPointerCapture(_pointer)) this.ReleasePointer(_pointer);
            Unwatch();
            _pointer = -1;
            _dragging = false;
        }

        void Step()
        {
            double now = Now;
            float dt = _lastStepAt <= 0 ? 0.016f : Mathf.Clamp((float)(now - _lastStepAt), 0.001f, 0.05f);
            _lastStepAt = now;
            if (_pointer >= 0) return;
            float max = MaxOffset;
            if (_offset < 0 || _offset > max)
            {
                _velocity = 0;
                float target = Mathf.Clamp(_offset, 0, max);
                float next = Mathf.Lerp(_offset, target, 1 - Mathf.Pow(0.001f, dt * 2.2f));
                Apply(Mathf.Abs(next - target) < 0.5f ? target : next);
                return;
            }
            if (Mathf.Abs(_velocity) < 8f)
            {
                _velocity = 0;
                return;
            }
            Apply(_offset + _velocity * dt);
            _velocity *= Mathf.Pow(0.06f, dt);
        }

        void Settle()
        {
            if (_pointer < 0 && (_offset > MaxOffset || _offset < 0)) Apply(Mathf.Clamp(_offset, 0, MaxOffset));
        }

        void Apply(float offset)
        {
            // A coasting fling is motion: drawn at the full rate (FramePace).
            if (offset != _offset) Play.FramePace.Poke();
            _offset = offset;
            _content.style.translate = new Translate(0, -offset);
        }

        /// <summary>Scroll so an element of the content sits at <paramref name="anchor"/> of the view's height.</summary>
        public void ScrollTo(VisualElement child, float anchor = 0.4f)
        {
            float y = child.layout.height / 2;
            for (var e = child; e != null && e != _content; e = e.hierarchy.parent) y += e.layout.y;
            _velocity = 0;
            Apply(Mathf.Clamp(y - layout.height * anchor, 0, MaxOffset));
        }

        /// <summary>Scroll to the very end (the last card above whatever is docked at the bottom).</summary>
        public void ScrollToEnd()
        {
            _velocity = 0;
            Apply(MaxOffset);
        }

        /// <summary>Jump to an offset once layout has run (a screen redrawn in place keeps its scroll).</summary>
        public void JumpWhenReady(float offset)
        {
            void Once(GeometryChangedEvent _)
            {
                if (_content.layout.height <= 0 || layout.height <= 0) return;
                _content.UnregisterCallback<GeometryChangedEvent>(Once);
                _velocity = 0;
                Apply(Mathf.Clamp(offset, 0, MaxOffset));
            }
            _content.RegisterCallback<GeometryChangedEvent>(Once);
        }

        /// <summary>Once layout has run, scroll just far enough that an element is fully in view (if it is not).</summary>
        public void RevealWhenReady(VisualElement child, float margin = 40)
        {
            void Once(GeometryChangedEvent _)
            {
                if (_content.layout.height <= 0 || layout.height <= 0) return;
                _content.UnregisterCallback<GeometryChangedEvent>(Once);
                float y = child.layout.height;
                for (var e = child; e != null && e != _content; e = e.hierarchy.parent) y += e.layout.y;
                if (y + margin > layout.height) Apply(Mathf.Clamp(y + margin - layout.height, 0, MaxOffset));
            }
            _content.RegisterCallback<GeometryChangedEvent>(Once);
        }

        /// <summary>Scroll to an element once layout has run (call right after building).</summary>
        public void ScrollToWhenReady(VisualElement child, float anchor = 0.4f)
        {
            void Once(GeometryChangedEvent _)
            {
                if (_content.layout.height <= 0 || layout.height <= 0) return;
                _content.UnregisterCallback<GeometryChangedEvent>(Once);
                ScrollTo(child, anchor);
            }
            _content.RegisterCallback<GeometryChangedEvent>(Once);
        }
    }

    /// <summary>
    /// The speed of a drag, for the fling when the finger lifts. A phone reports several
    /// touch moves per frame, all stamped with nearly the same time; measured between two of
    /// them, a 20 px step read as 20,000 px/s and a quick flick threw the list to its end
    /// (the "fast scroll jumps to the top" bug). Speed is measured over at least a frame's
    /// worth of movement, and capped.
    /// </summary>
    public sealed class FlingTracker
    {
        /// <summary>The fastest fling, in panel pixels per second (about two screens a second).</summary>
        public const float MaxSpeed = 5000f;
        const double Window = 1.0 / 60;
        float _y, _sampleY;
        double _sampleAt;

        public float Velocity { get; private set; }

        public void Reset(float y, double at)
        {
            _y = _sampleY = y;
            _sampleAt = at;
            Velocity = 0;
        }

        /// <summary>A finger position at a time (seconds). Positive velocity scrolls the content up.</summary>
        public void Add(float y, double at)
        {
            _y = y;
            double elapsed = at - _sampleAt;
            if (elapsed < Window) return;
            float v = -(_y - _sampleY) / (float)elapsed;
            Velocity = Mathf.Clamp(Mathf.Lerp(Velocity, v, 0.6f), -MaxSpeed, MaxSpeed);
            _sampleY = _y;
            _sampleAt = at;
        }
    }

    /// <summary>
    /// A row that scrolls sideways by dragging: a shelf of shop items. Inside a DragScroll,
    /// a drag that starts mostly sideways belongs to the row and one that starts mostly up or
    /// down belongs to the page. Like DragScroll, it takes the pointer from a card once the
    /// finger has moved far enough, so a swipe never buys anything.
    /// </summary>
    public sealed class HScroll : VisualElement
    {
        const float Threshold = 14f;
        readonly VisualElement _content;
        readonly FlingTracker _fling = new FlingTracker();
        float _offset, _velocity;
        int _pointer = -1;
        bool _dragging, _swallowClick;
        VisualElement _watched;
        float _startX, _startY, _startOffset, _lastX;
        double _lastMoveAt, _lastStepAt;

        public override VisualElement contentContainer => _content;
        public VisualElement Content => _content;
        public float Offset => _offset;

        /// <summary>How far the row can move: its children overflow the view (they never shrink).</summary>
        public float MaxOffset
        {
            get
            {
                float right = 0;
                foreach (var c in _content.Children()) right = Mathf.Max(right, c.layout.xMax + c.resolvedStyle.marginRight);
                return Mathf.Max(0, right + _content.resolvedStyle.paddingRight - layout.width);
            }
        }

        public HScroll()
        {
            style.overflow = Overflow.Hidden;
            style.flexShrink = 0;
            pickingMode = PickingMode.Position;
            _content = new VisualElement { name = "hscroll-content", pickingMode = PickingMode.Ignore };
            _content.usageHints = UsageHints.GroupTransform;
            _content.style.flexDirection = FlexDirection.Row;
            _content.style.alignItems = Align.Stretch;
            _content.style.flexShrink = 0;
            hierarchy.Add(_content);

            RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
            RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
            RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
            RegisterCallback<PointerCancelEvent>(OnCancel, TrickleDown.TrickleDown);
            RegisterCallback<ClickEvent>(e =>
            {
                if (!_swallowClick) return;
                _swallowClick = false;
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            RegisterCallback<GeometryChangedEvent>(_ => Settle());
            _content.RegisterCallback<GeometryChangedEvent>(_ => Settle());
            schedule.Execute(Step).Every(16);
        }

        static double Now => Time.realtimeSinceStartupAsDouble;

        void OnDown(PointerDownEvent e)
        {
            if (_pointer >= 0) Release();
            _pointer = e.pointerId;
            _dragging = false;
            _swallowClick = false;
            _velocity = 0;
            _startX = _lastX = e.position.x;
            _startY = e.position.y;
            _startOffset = _offset;
            _lastMoveAt = Now;
            _fling.Reset(e.position.x, _lastMoveAt);
            schedule.Execute(Follow);
        }

        void Follow()
        {
            if (_pointer < 0 || _dragging || panel == null) return;
            var capturer = panel.GetCapturingElement(_pointer) as VisualElement;
            if (capturer == null || capturer == this || capturer == _watched || capturer is DragScroll) return;
            Unwatch();
            _watched = capturer;
            capturer.RegisterCallback<PointerMoveEvent>(OnMove);
            capturer.RegisterCallback<PointerUpEvent>(OnUp);
            capturer.RegisterCallback<PointerCancelEvent>(OnCancel);
        }

        void Unwatch()
        {
            if (_watched == null) return;
            _watched.UnregisterCallback<PointerMoveEvent>(OnMove);
            _watched.UnregisterCallback<PointerUpEvent>(OnUp);
            _watched.UnregisterCallback<PointerCancelEvent>(OnCancel);
            _watched = null;
        }

        void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer) return;
            float dx = e.position.x - _startX;
            float dy = e.position.y - _startY;
            if (!_dragging)
            {
                // The page took it (an up-or-down drag): this row lets go.
                if (panel?.GetCapturingElement(e.pointerId) is DragScroll || (Mathf.Abs(dy) > Threshold && Mathf.Abs(dy) >= Mathf.Abs(dx)))
                {
                    Release();
                    return;
                }
                if (Mathf.Abs(dx) <= Threshold) return;
                _dragging = true;
                Unwatch();
                this.CapturePointer(e.pointerId);
            }
            float max = MaxOffset;
            float target = _startOffset - dx;
            if (target < 0) target *= 0.45f;
            else if (target > max) target = max + (target - max) * 0.45f;
            double now = Now;
            _fling.Add(e.position.x, now);
            _velocity = _fling.Velocity;
            _lastX = e.position.x;
            _lastMoveAt = now;
            Apply(target);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            if (_dragging)
            {
                _swallowClick = true;
                if (Now - _lastMoveAt > 0.08) _velocity = 0;
                e.StopPropagation();
            }
            Release();
        }

        void OnCancel(PointerCancelEvent e)
        {
            if (e.pointerId == _pointer) Release();
        }

        void Release()
        {
            if (_pointer >= 0 && this.HasPointerCapture(_pointer)) this.ReleasePointer(_pointer);
            Unwatch();
            _pointer = -1;
            _dragging = false;
        }

        void Step()
        {
            double now = Now;
            float dt = _lastStepAt <= 0 ? 0.016f : Mathf.Clamp((float)(now - _lastStepAt), 0.001f, 0.05f);
            _lastStepAt = now;
            // The page took a drag that started on this row: the row never saw it end.
            if (_pointer >= 0 && !_dragging && panel?.GetCapturingElement(_pointer) is DragScroll) Release();
            if (_pointer >= 0) return;
            float max = MaxOffset;
            if (_offset < 0 || _offset > max)
            {
                _velocity = 0;
                float target = Mathf.Clamp(_offset, 0, max);
                float next = Mathf.Lerp(_offset, target, 1 - Mathf.Pow(0.001f, dt * 2.2f));
                Apply(Mathf.Abs(next - target) < 0.5f ? target : next);
                return;
            }
            if (Mathf.Abs(_velocity) < 8f)
            {
                _velocity = 0;
                return;
            }
            Apply(_offset + _velocity * dt);
            _velocity *= Mathf.Pow(0.06f, dt);
        }

        void Settle()
        {
            if (_pointer < 0 && (_offset > MaxOffset || _offset < 0)) Apply(Mathf.Clamp(_offset, 0, MaxOffset));
        }

        void Apply(float offset)
        {
            if (offset != _offset) Play.FramePace.Poke();
            _offset = offset;
            _content.style.translate = new Translate(-offset, 0);
        }
    }

    public static class Page
    {
        public const float HeaderHeight = 176;

        public sealed class View
        {
            /// <summary>The whole screen, for UiRoot.Show.</summary>
            public VisualElement Screen;
            public VisualElement Header;
            /// <summary>Where the screen's content goes (inside the scroller when there is one).</summary>
            public VisualElement Body;
            public DragScroll Scroll;
            public VisualElement Nav;
        }

        /// <summary>
        /// A full screen: backdrop, header (back disc, title plate, an optional element on the
        /// right), a drag-scrolled body and, for the five tabs, the bottom navigation. The
        /// device's back key calls <paramref name="back"/> while the screen is up.
        /// </summary>
        public static View Build(string title, Action back, BottomNav.Tab? tab = null, VisualElement right = null, bool scroll = true)
        {
            var view = new View();
            var screen = new VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            screen.Add(HomeScreen.Backdrop());
            // Pages sit a shade darker than the lobby wall, so their wood cards stand off it.
            screen.Add(new VisualElement { pickingMode = PickingMode.Ignore }.Fill().Bg(Ui.Hex("#0c0502", 0.42f)));
            view.Screen = screen;

            var header = Ui.Row();
            header.style.height = HeaderHeight;
            header.style.flexShrink = 0;
            header.style.paddingLeft = header.style.paddingRight = 24;
            header.style.paddingBottom = 6;
            header.pickingMode = PickingMode.Ignore;
            header.Skin("topbar");
            header.AddToClassList(UiRoot.ChromeClass);
            var backButton = Ui.IconButton("arrow_back", () => back?.Invoke(), "wood", 120);
            header.Add(backButton);
            var middle = Ui.Row().NoPick().Grow();
            middle.style.justifyContent = Justify.Center;
            middle.style.marginLeft = middle.style.marginRight = 18;
            var plate = Widgets.Plate(title, 116, 50);
            plate.style.minWidth = 420;
            middle.Add(plate);
            header.Add(middle);
            if (right != null) header.Add(right);
            else header.Add(Ui.Space(120));
            view.Header = header;

            if (scroll)
            {
                // The viewport starts under the header band, whose shadow falls on the cards.
                var sc = new DragScroll();
                sc.style.marginTop = HeaderHeight;
                sc.Content.style.paddingLeft = sc.Content.style.paddingRight = 32;
                sc.Content.style.paddingTop = 30;
                sc.Content.style.paddingBottom = 90;
                view.Scroll = sc;
                view.Body = sc.Content;
                screen.Add(sc);
            }
            else
            {
                var body = Ui.Column().Grow();
                body.style.paddingLeft = body.style.paddingRight = 32;
                body.style.marginTop = HeaderHeight;
                body.pickingMode = PickingMode.Ignore;
                view.Body = body;
                screen.Add(body);
            }
            // Added after the body, so its shadow lies over cards scrolling beneath it.
            screen.Add(header);
            header.style.position = Position.Absolute;
            header.style.left = header.style.right = header.style.top = 0;

            if (tab != null)
            {
                view.Nav = BottomNav.Build(tab.Value);
                screen.Add(view.Nav);
            }

            if (back != null) OnBackKey(screen, back);
            return view;
        }

        /// <summary>Run the house entrance: header drops, cards rise one by one, the nav slides up.</summary>
        public static void Enter(View view)
        {
            Tween.Move(view.Header, new Vector2(0, -60), Vector2.zero, 320, Ease.OutCubic);
            Tween.Stagger(view.Body, 60, 60);
            if (view.Nav != null) Tween.Move(view.Nav, new Vector2(0, 120), Vector2.zero, 360, Ease.OutCubic, 100);
        }

        // Back goes to whatever is on top: a popup before the page under it.
        static readonly List<(VisualElement owner, Action back)> BackStack = new List<(VisualElement, Action)>();
        static UiRoot _backSource;

        /// <summary>The device's back key calls <paramref name="back"/> while <paramref name="screen"/> is the topmost one listening.</summary>
        public static void OnBackKey(VisualElement screen, Action back)
        {
            void Listen()
            {
                var ui = App.Instance != null ? App.Instance.Ui : null;
                if (ui != null && ui != _backSource)
                {
                    _backSource = ui;
                    BackStack.Clear();
                    ui.BackPressed += Back;
                }
                BackStack.RemoveAll(b => b.owner == screen);
                BackStack.Add((screen, back));
            }
            screen.RegisterCallback<AttachToPanelEvent>(_ => Listen());
            screen.RegisterCallback<DetachFromPanelEvent>(_ => BackStack.RemoveAll(b => b.owner == screen));
            // Popups are pushed before they ask: they are already on screen.
            if (screen.panel != null) Listen();
        }

        static void Back()
        {
            BackStack.RemoveAll(b => b.owner.panel == null);
            if (BackStack.Count > 0) BackStack[BackStack.Count - 1].back();
        }

        /// <summary>A gold small-caps label with rules either side, between groups of cards.</summary>
        public static VisualElement Section(string text, string icon = null)
        {
            var row = Ui.Row().NoPick();
            row.style.marginTop = 40;
            row.style.marginBottom = 18;
            row.Add(Rule().Grow());
            if (icon != null)
            {
                var i = Ui.Icon(icon, 38, Ui.Gold);
                i.style.marginLeft = 18;
                row.Add(i);
            }
            var l = Ui.Body(text, 28, Ui.Gold, semibold: true);
            l.style.letterSpacing = 5;
            l.style.marginLeft = icon != null ? 10 : 18;
            l.style.marginRight = 18;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            row.Add(l);
            row.Add(Rule().Grow());
            return row;
        }

        static VisualElement Rule()
        {
            var r = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#ffd257", 0.28f));
            r.style.height = 3;
            r.style.borderBottomWidth = 2;
            r.style.borderBottomColor = Ui.Hex("#000000", 0.35f);
            return r;
        }
    }

    /// <summary>The gold-rimmed popup: a panel with a ribbon title and a close disc.</summary>
    public static class PopupPanel
    {
        /// <summary>
        /// Builds a popup box (a column holding the panel); add content to <paramref name="content"/>,
        /// then call <see cref="Open"/>.
        /// </summary>
        public static VisualElement Build(string title, out VisualElement content, string ribbon = "gold", float width = 940, bool closeButton = true)
        {
            var box = Ui.Column();
            box.style.width = width;
            box.style.alignItems = Align.Center;
            box.style.paddingTop = 90;
            var panel = new Kit.Surface("panel");
            panel.style.width = width - 40;
            panel.style.paddingTop = 112;
            panel.style.paddingBottom = 52;
            panel.style.paddingLeft = panel.style.paddingRight = 52;
            // With a close disc the ribbon stops short of the corner, so the two never touch.
            float ribW = closeButton ? width - 300 : width - 20;
            var rib = Widgets.Ribbon(title, ribbon, ribW, title.Length > 14 ? 52 : 62);
            rib.style.position = Position.Absolute;
            rib.style.top = -80;
            rib.style.left = (width - 40 - ribW) / 2;
            panel.hierarchy.Add(rib);
            if (closeButton)
            {
                var x = Ui.IconButton("close", () => Close(box, null), "danger", 120);
                x.style.position = Position.Absolute;
                x.style.right = -30;
                x.style.top = -50;
                panel.hierarchy.Add(x);
            }
            box.Add(panel);
            content = panel;
            Tween.Scale(rib, 0.4f, 1f, 360, Ease.OutBack, 120);
            return box;
        }

        /// <summary>
        /// Push the box over a scrim; tapping the scrim closes it too when allowed. <paramref name="onClose"/>
        /// runs once however the popup goes, including when a screen change takes it or there is no
        /// screen to show it on.
        /// </summary>
        /// <param name="screen">The popup's screen_view name, if it is one ("help", "age_gate").</param>
        public static Action Open(VisualElement box, bool tapOutsideCloses = true, Action onClose = null, string screen = null)
        {
            var ui = App.Instance != null ? App.Instance.Ui : null;
            if (ui == null)
            {
                onClose?.Invoke();
                return () => { };
            }
            var close = ui.Push(box, screen);
            Action closeAll = () =>
            {
                close();
                onClose?.Invoke();
            };
            box.userData = closeAll;
            // Ui.Show takes every popup without its close. A flow awaiting this one's answer (the age
            // gate, a Play Games prompt) would otherwise wait for good, holding the sign-in button's lock.
            if (onClose != null)
                box.RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    if (!ReferenceEquals(box.userData, closeAll)) return;
                    box.userData = null;
                    onClose();
                });
            var scrim = box.parent;
            if (tapOutsideCloses && scrim != null)
                scrim.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.target == scrim) Close(box, null);
                });
            Page.OnBackKey(box, () => Close(box, null));
            return () => Close(box, null);
        }

        /// <summary>Close a box opened with Open (safe to call twice).</summary>
        public static void Close(VisualElement box, Action then)
        {
            if (box.userData is Action close)
            {
                box.userData = null;
                close();
            }
            then?.Invoke();
        }
    }
}
