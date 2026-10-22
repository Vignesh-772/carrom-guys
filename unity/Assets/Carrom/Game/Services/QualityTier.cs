// The graphics tier in force on this phone: the player's pick in Settings,
// or Auto's (DeviceTier.Detect), no higher than any step-down the phone has
// earned by playing slowly (FramePace measures). It is worked out once, when
// the table is first built, and changes only when the player picks another
// tier or a step-down is put in force between matches: a table that changed
// its look mid-game for any other reason would read as a glitch.
//
// A step-down is kept until the next app version, which may draw faster. It
// never steps back up on its own, and never touches a tier the player chose.
using System;
using UnityEngine;

namespace Carrom.Game.Services
{
    public static class QualityTier
    {
        const string CapKey = "tier_cap", CapVersionKey = "tier_cap_version";

        static bool _resolved;
        static Quality _detected, _current, _cap;

        /// <summary>Auto's tier for this phone, before any step-down.</summary>
        public static Quality Detected
        {
            get
            {
                Ensure();
                return _detected;
            }
        }

        /// <summary>The tier in force: never Auto.</summary>
        public static Quality Current
        {
            get
            {
                Ensure();
                return _current;
            }
        }

        public static TierLook Look => TierLook.For(Current);

        /// <summary>Raised when the tier in force changes (Settings, or a step-down).</summary>
        public static event Action<Quality> Changed;

        /// <summary>
        /// The step-down this phone earned in this app version (Auto: none). Kept in
        /// PlayerPrefs with the version it was earned in, read once.
        /// </summary>
        public static Quality Cap
        {
            get
            {
                Ensure();
                return _cap;
            }
        }

        static Quality SavedCap()
        {
            if (PlayerPrefs.GetString(CapVersionKey, "") != Application.version) return Quality.Auto;
            var q = (Quality)PlayerPrefs.GetInt(CapKey, (int)Quality.Auto);
            return Enum.IsDefined(typeof(Quality), q) ? q : Quality.Auto;
        }

        static void Ensure()
        {
            if (_resolved) return;
            _resolved = true;
            var facts = ThisDevice();
            _detected = DeviceTier.Detect(facts, ClientConfig.Current, out string why);
            _cap = SavedCap();
            _current = DeviceTier.Resolve(Settings.Quality, _detected, _cap);
            Debug.Log($"[carrom] graphics tier {_current} (Auto: {_detected}, because {why}; {facts}; chosen {Settings.Quality}, cap {_cap})");
            Settings.QualityChanged -= OnChosen;
            Settings.QualityChanged += OnChosen;
            ApplyRenderSize(_current);
        }

        /// <summary>
        /// What the OS says about this phone. Main thread. Anywhere but a phone the screen is
        /// unknown: a desk monitor or a batch editor's display says nothing about a phone, and
        /// a small one would put every test on Low.
        /// </summary>
        public static DeviceFacts ThisDevice()
        {
            int shortSide = 0;
            if (OnPhone)
            {
                var d = Display.main;
                shortSide = d != null ? Mathf.Min(d.systemWidth, d.systemHeight) : Mathf.Min(Screen.width, Screen.height);
            }
            return new DeviceFacts(SystemInfo.systemMemorySize, SystemInfo.processorCount, SystemInfo.graphicsDeviceName, shortSide);
        }

        static void OnChosen()
        {
            // The player asked: the render size follows at once, as everything else does.
            Recompute(renderSize: true);
        }

        /// <summary>
        /// Auto has been slow for long enough: one tier down on this phone, kept until the
        /// next app version. False (and nothing changes) when the player chose the tier, it
        /// is already Low, or this is not a phone (an editor's frame times say nothing about
        /// one, and the cap would outlive the test that earned it). The table keeps its look
        /// until <see cref="Refresh"/>, which the frame pacer calls once no match is on
        /// screen: a table that changed mid-shot would read as a glitch. The render size
        /// follows from the next launch.
        /// </summary>
        public static bool StepDown()
        {
            Ensure();
            if (!OnPhone || Settings.Quality != Quality.Auto) return false;
            var from = DeviceTier.Resolve(Quality.Auto, _detected, _cap);
            if (from == Quality.Low) return false;
            var to = DeviceTier.Below(from);
            _cap = to;
            _pending = true;
            PlayerPrefs.SetInt(CapKey, (int)to);
            PlayerPrefs.SetString(CapVersionKey, Application.version);
            PlayerPrefs.Save();
            Debug.Log($"[carrom] frames stayed slow on {from}: stepping down to {to}");
            // How often Auto's cut-offs were too generous, by phone: what tunes them in Remote Config.
            Analytics.Event(EventNames.TierStepDown, ("from", from), ("to", to), ("detected", _detected));
            return true;
        }

        static bool _pending;

        /// <summary>A step-down is earned but the table still draws the tier above it. Cheap: asked every frame.</summary>
        public static bool Pending => _pending;

        /// <summary>Put an earned step-down in force (nothing if none is pending).</summary>
        public static void Refresh()
        {
            Ensure();
            _pending = false;
            Recompute(renderSize: false);
        }

        static void Recompute(bool renderSize)
        {
            var q = DeviceTier.Resolve(Settings.Quality, _detected, Cap);
            if (q == _current) return;
            _current = q;
            if (renderSize) ApplyRenderSize(q);
            Changed?.Invoke(q);
        }

        static bool OnPhone => Application.isMobilePlatform && !Application.isEditor;

        /// <summary>
        /// The size the table is drawn at, pixels: on a phone the screen's own, capped by the
        /// tier. Anywhere else the reference phone (1080×2400) or the screen if larger: an
        /// editor's game view says nothing about the phone a capture stands for.
        /// </summary>
        public static (int width, int height) RenderSize
        {
            get
            {
                if (!OnPhone) return (Mathf.Max(Screen.width, 1080), Mathf.Max(Screen.height, 2400));
                return TargetSize(Current) ?? (Screen.width, Screen.height);
            }
        }

        /// <summary>The screen's own size capped by the tier's width (ClientConfig), in the orientation it is in now.</summary>
        static (int width, int height)? TargetSize(Quality tier)
        {
            var d = Display.main;
            if (d == null || d.systemWidth <= 0 || d.systemHeight <= 0) return null;
            int w = d.systemWidth, h = d.systemHeight;
            if ((w < h) != (Screen.width < Screen.height)) (w, h) = (h, w);
            return DeviceTier.RenderSize(w, h, DeviceTier.RenderCap(tier, ClientConfig.Current));
        }

        /// <summary>
        /// Render at most the tier's width across the screen's short side, and let the phone
        /// scale it up. Phones only: the editor's game view is the test's to size.
        /// </summary>
        static void ApplyRenderSize(Quality tier)
        {
            if (!OnPhone) return;
            var size = TargetSize(tier);
            if (size == null || size.Value.width == Screen.width && size.Value.height == Screen.height) return;
            Debug.Log($"[carrom] rendering at {size.Value.width}x{size.Value.height} (screen {Display.main.systemWidth}x{Display.main.systemHeight})");
            Screen.SetResolution(size.Value.width, size.Value.height, Screen.fullScreenMode);
        }
    }
}
