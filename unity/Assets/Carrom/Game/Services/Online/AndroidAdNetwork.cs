// AdMob through Assets/Plugins/Android/Ads.androidlib (AdsBridge.java), the way
// PlayGames.cs reaches Play Games: no Unity plugin, only JNI and an
// AndroidJavaProxy. A build made without an AdMob app id has no AdsBridge at
// all; Available then says false and no offer is shown.
//
// Runtime platform checks rather than #if UNITY_ANDROID, so the compile harness
// (which defines no platform) compiles every line of it.
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Scripting;

namespace Carrom.Game.Services.Online
{
    public sealed class AndroidAdNetwork : IAdNetwork
    {
        const string BridgeClass = "in.vickyapp.carromguys.ads.AdsBridge";

        // AdsBridge's statics, by name: JNI finds them by these strings alone.
        const string AppIdCall = "appId", ConsentCall = "gatherConsent", PrivacyRequiredCall = "privacyOptionsRequired",
            PrivacyFormCall = "showPrivacyOptions", LoadedCall = "isLoaded", LoadCall = "load", ShowCall = "show";

        /// <summary>Every AdsBridge static this class calls, for the test that holds AdsBridge.java to them.</summary>
        public static readonly string[] BridgeMethods = { AppIdCall, ConsentCall, PrivacyRequiredCall, PrivacyFormCall, LoadedCall, LoadCall, ShowCall };

        /// <summary>The longest a player waits for an ad to load; a slower one is kept for the next tap.</summary>
        const float LoadSeconds = 15f;

        bool? _available;
        string _appId;

        public bool Available
        {
            get
            {
                if (_available == null) Probe();
                return _available.Value;
            }
        }

        public string AppId => Available ? _appId : null;

        void Probe()
        {
            _available = false;
            if (Application.platform != RuntimePlatform.Android) return;
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                _appId = bridge.CallStatic<string>(AppIdCall, activity);
                _available = !string.IsNullOrEmpty(_appId);
            }
            catch (Exception e)
            {
                // What a build made without an AdMob app id says: there is no bridge class.
                Debug.Log("[ads] no AdMob in this build: " + e.Message);
            }
        }

        public bool PrivacyOptionsRequired => Available && Ask(true, PrivacyRequiredCall);

        public bool IsLoaded(string unitId, AdAudience audience) =>
            Available && unitId != null && Ask(false, LoadedCall, unitId, AdAudiences.Wire(audience));

        public Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm) =>
            Call(ConsentCall, 0, AdAudiences.UnderAgeOfConsent(audience), mayShowForm);

        public Awaitable<AdNetworkResult> ShowPrivacyOptions() => Call(PrivacyFormCall, 0);

        public Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience) =>
            Call(LoadCall, LoadSeconds, unitId, AdAudiences.Wire(audience));

        public Awaitable<AdNetworkResult> Show(string userId, string customData) => Call(ShowCall, 0, userId, customData);

        /// <summary>The bridge's status word as a status; a word this side does not know is a failure.</summary>
        public static AdNetworkStatus ParseStatus(string status) => status switch
        {
            "ok" => AdNetworkStatus.Ok,
            "earned" => AdNetworkStatus.Earned,
            "dismissed" => AdNetworkStatus.Dismissed,
            "no_fill" => AdNetworkStatus.NoFill,
            "not_ready" => AdNetworkStatus.NotReady,
            "unavailable" => AdNetworkStatus.Unavailable,
            _ => AdNetworkStatus.Failed,
        };

        static AndroidJavaObject Activity()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return player.GetStatic<AndroidJavaObject>("currentActivity");
        }

        /// <summary>A bridge question answered on the spot (no callback); false if it could not be asked.</summary>
        static bool Ask(bool withActivity, string method, params object[] arguments)
        {
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                if (!withActivity) return bridge.CallStatic<bool>(method, arguments);
                using var activity = Activity();
                return bridge.CallStatic<bool>(method, Prepend(activity, arguments));
            }
            catch (Exception e)
            {
                Debug.Log($"[ads] {method}: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Calls AdsBridge.method(activity, arguments…, callback). The answer comes back on Unity's
        /// main thread, or, past <paramref name="timeoutSeconds"/> (when above zero), a NoFill in its place.
        /// </summary>
        Awaitable<AdNetworkResult> Call(string method, float timeoutSeconds, params object[] arguments)
        {
            var answer = new Answer();
            if (!Available)
            {
                answer.Set(new AdNetworkResult(AdNetworkStatus.Unavailable, null, "no AdMob in this build"));
                return answer.Result;
            }
            try
            {
                using var bridge = new AndroidJavaClass(BridgeClass);
                using var activity = Activity();
                var args = Prepend(activity, arguments);
                Array.Resize(ref args, args.Length + 1);
                args[args.Length - 1] = new Callback(SynchronizationContext.Current, answer);
                bridge.CallStatic(method, args);
            }
            catch (Exception e)
            {
                answer.Set(new AdNetworkResult(AdNetworkStatus.Failed, null, e.Message));
            }
            if (timeoutSeconds > 0) TimeOut(answer, timeoutSeconds);
            return answer.Result;
        }

        static object[] Prepend(object first, object[] rest)
        {
            var all = new object[rest.Length + 1];
            all[0] = first;
            Array.Copy(rest, 0, all, 1, rest.Length);
            return all;
        }

        static async void TimeOut(Answer answer, float seconds)
        {
            await Awaitable.WaitForSecondsAsync(seconds);
            answer.Set(new AdNetworkResult(AdNetworkStatus.NoFill, null, $"no ad within {seconds:0} s"));
        }

        /// <summary>
        /// One call's answer, completed once: by the bridge or by the time limit, whichever is
        /// first. Main thread only. The completion source is never touched again once set,
        /// because a completed awaitable goes back to Unity's pool.
        /// </summary>
        sealed class Answer
        {
            readonly AwaitableCompletionSource<AdNetworkResult> _source = new AwaitableCompletionSource<AdNetworkResult>();
            bool _done;

            public Answer() => Result = _source.Awaitable;

            public Awaitable<AdNetworkResult> Result { get; }

            public void Set(AdNetworkResult result)
            {
                if (_done) return;
                _done = true;
                _source.SetResult(result);
            }
        }

        /// <summary>
        /// AdsBridge.Callback. Java calls it on Android's main thread, which is not Unity's: the
        /// answer is posted to the context the call was made from, so whatever awaits it carries on
        /// on Unity's main thread (after the ad, once Unity has resumed).
        /// </summary>
        [Preserve]
        sealed class Callback : AndroidJavaProxy
        {
            readonly SynchronizationContext _context;
            readonly Answer _answer;

            public Callback(SynchronizationContext context, Answer answer) : base(BridgeClass + "$Callback")
            {
                _context = context;
                _answer = answer;
            }

            // Dispatched here rather than left to AndroidJavaProxy's reflection, which picks the
            // method by the arguments' runtime types and so never matches a call with a null in it.
            public override AndroidJavaObject Invoke(string methodName, object[] args)
            {
                if (methodName != "onResult" || args == null || args.Length != 3) return base.Invoke(methodName, args);
                var result = new AdNetworkResult(ParseStatus(args[0] as string), args[1] as string, args[2] as string);
                if (_context != null) _context.Post(_ => _answer.Set(result), null);
                else _answer.Set(result);
                return null;
            }
        }
    }
}
