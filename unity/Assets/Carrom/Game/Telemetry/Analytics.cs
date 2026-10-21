// Firebase Analytics events, the game's side. Names and values are checked
// against GA4's limits here, where a test can see them, rather than left to
// the SDK, which drops a bad event without a word: names are snake_case,
// start with a letter, at most 40 characters and not reserved; at most 25
// parameters; strings cut to 100 characters. Values become what Firebase
// stores: strings, longs (bools as 0/1) and doubles.
//
// Safe from any thread and never throws. Nothing is sent until TelemetryBoot
// has decided the player's consent; events refused then are simply dropped.
// Event names are contract with the GA4 custom definitions (docs/analytics.md).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace Carrom.Game
{
    public static class Analytics
    {
        public const int MaxNameLength = 40;
        public const int MaxParameters = 25;
        public const int MaxStringValue = 100;
        public const int MaxUserPropertyName = 24;
        public const int MaxUserPropertyValue = 36;

        /// <summary>Firebase's own events; logging one of these by hand is refused.</summary>
        public static readonly IReadOnlyCollection<string> ReservedEvents = new HashSet<string>
        {
            "ad_activeview", "ad_click", "ad_exposure", "ad_impression", "ad_query", "ad_reward", "adunit_exposure",
            "app_background", "app_clear_data", "app_exception", "app_remove", "app_store_refund",
            "app_store_subscription_cancel", "app_store_subscription_convert", "app_store_subscription_renew",
            "app_update", "app_upgrade", "dynamic_link_app_open", "dynamic_link_app_update", "dynamic_link_first_open",
            "error", "first_open", "first_visit", "in_app_purchase", "notification_dismiss", "notification_foreground",
            "notification_open", "notification_receive", "os_update", "session_start", "session_start_with_rollout",
            "user_engagement",
        };

        /// <summary>Firebase's own user properties.</summary>
        public static readonly IReadOnlyCollection<string> ReservedUserProperties = new HashSet<string>
        {
            "first_open_time", "first_visit_time", "last_deep_link_referrer", "user_id", "first_open_after_install",
        };

        static readonly string[] ReservedPrefixes = { "firebase_", "google_", "ga_" };

        static int _refused;
        static volatile string _screen;

        /// <summary>Events and parameters refused for a bad name since launch (a test asks for none).</summary>
        public static int Refused => _refused;
        /// <summary>The last name refused, for the developer reading the count.</summary>
        public static string LastRefused { get; private set; }
        /// <summary>The screen last shown (screen_view), or null before the first.</summary>
        public static string CurrentScreen => _screen;

        /// <summary>Forget the screen and the refusals (tests).</summary>
        public static void Reset()
        {
            _screen = null;
            Interlocked.Exchange(ref _refused, 0);
            LastRefused = null;
        }

        public static bool IsValidEventName(string name) => IsName(name, MaxNameLength) && !((HashSet<string>)ReservedEvents).Contains(name);
        public static bool IsValidParameterName(string name) => IsName(name, MaxNameLength);
        public static bool IsValidUserPropertyName(string name) => IsName(name, MaxUserPropertyName) && !((HashSet<string>)ReservedUserProperties).Contains(name);

        static bool IsName(string name, int max)
        {
            if (string.IsNullOrEmpty(name) || name.Length > max) return false;
            if (name[0] < 'a' || name[0] > 'z') return false;
            foreach (char c in name)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) return false;
            foreach (var prefix in ReservedPrefixes)
                if (name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// One event. A bad name drops the event; a bad parameter name, a null or a value that is
        /// not a number drops only that parameter; past 25 the rest are dropped.
        /// </summary>
        public static void Event(string name, params (string name, object value)[] parameters)
        {
            if (!Telemetry.Active) return;
            try
            {
                if (!IsValidEventName(name))
                {
                    Refuse(name);
                    return;
                }
                var list = new List<KeyValuePair<string, object>>(parameters?.Length ?? 0);
                if (parameters != null)
                    foreach (var (key, raw) in parameters)
                    {
                        if (list.Count >= MaxParameters) break;
                        if (!IsValidParameterName(key))
                        {
                            Refuse(name + "." + key);
                            continue;
                        }
                        var value = Value(raw);
                        if (value != null) list.Add(new KeyValuePair<string, object>(key, value));
                    }
                Telemetry.EnqueueAnalytics(sink => sink.Event(name, list));
            }
            catch (Exception)
            {
                // Decoration.
            }
        }

        /// <summary>
        /// The screen now showing: a screen_view (only when it changed), the Crashlytics key
        /// "screen", and a breadcrumb. Names are snake_case like events.
        /// </summary>
        public static void Screen(string screenName)
        {
            if (!Telemetry.Active || screenName == _screen) return;
            if (!IsValidParameterName(screenName))
            {
                Refuse("screen:" + screenName);
                return;
            }
            _screen = screenName;
            Event(EventNames.ScreenView, ("screen_name", screenName), ("screen_class", "carrom"));
            Crash.Key("screen", screenName);
            Crash.Log("screen " + screenName);
        }

        /// <summary>A user property (GA4's audience dimension): name at most 24 characters, value at most 36.</summary>
        public static void UserProperty(string name, string value)
        {
            if (!Telemetry.Active) return;
            if (!IsValidUserPropertyName(name))
            {
                Refuse("user." + name);
                return;
            }
            if (value != null && value.Length > MaxUserPropertyValue) value = value.Substring(0, MaxUserPropertyValue);
            Telemetry.EnqueueAnalytics(sink => sink.UserProperty(name, value));
        }

        static void Refuse(string what)
        {
            Interlocked.Increment(ref _refused);
            LastRefused = what;
        }

        /// <summary>A value as Firebase stores it: string (at most 100 characters), long or double; null when it cannot be one.</summary>
        public static object Value(object v)
        {
            switch (v)
            {
                case null: return null;
                case string s: return s.Length > MaxStringValue ? s.Substring(0, MaxStringValue) : s;
                case bool b: return b ? 1L : 0L;
                case int i: return (long)i;
                case long l: return l;
                case short s: return (long)s;
                case byte b: return (long)b;
                case uint u: return (long)u;
                case ulong u: return u > long.MaxValue ? long.MaxValue : (long)u;
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? null : (object)(double)f;
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? null : (object)d;
                case decimal m: return (double)m;
                case Enum e: return Snake(e.ToString());
                default:
                    string text = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
                    return text.Length > MaxStringValue ? text.Substring(0, MaxStringValue) : text;
            }
        }

        /// <summary>"PassAndPlay" → "pass_and_play": enum values read as the event names do.</summary>
        public static string Snake(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length + 4);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && s[i - 1] != '_') sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
