// AdMob on the iPhone through Assets/Plugins/iOS/CarromAds.mm, the way
// AndroidAdNetwork reaches Ads.androidlib: no Unity plugin, only
// [DllImport("__Internal")]. The plugin answers each call later; this side
// polls for the answer once a frame, as Sign in with Apple does, so no callback
// crosses into managed code and every answer is read on Unity's main thread.
//
// What only the iPhone has is Apple's tracking prompt (AdTracking): an adult is
// asked once, on a tap of WATCH, after Google's consent and before the first ad
// request, and only an adult who allowed tracking gets personalised ads. A
// preload never asks, so it waits for that tap.
//
// A build without an AdMob app id has no ads SDK (IosBuild adds the Swift
// packages only with one): the plugin then says so, Available is false, and no
// offer is shown. Off an iPhone, and in the editor, the plugin is not there at
// all and answers the same way.
using System;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using UnityEngine;

namespace Carrom.Game.Services.Online
{
    /// <summary>CarromAds.mm's calls, one for one. Tests hand <see cref="IosAdNetwork"/> a stand-in.</summary>
    public interface IIosAdsPlugin
    {
        /// <summary>The AdMob app id in Info.plist when the ads SDK is in this build; else null.</summary>
        string AppId { get; }

        /// <summary>Starts Google's consent update (and form, with <paramref name="mayShowForm"/>); the call's number.</summary>
        int GatherConsent(bool underAgeOfConsent, bool mayShowForm);

        bool PrivacyOptionsRequired { get; }

        int ShowPrivacyOptions();

        /// <summary>What iOS says about tracking for this app now.</summary>
        TrackingStatus Tracking { get; }

        /// <summary>Shows Apple's tracking prompt (iOS shows it once per install); the call's number.</summary>
        int RequestTracking();

        bool IsLoaded(string unitId, string audience, bool personalised);

        int Load(string unitId, string audience, bool personalised);

        int Show(string userId, string customData);

        /// <summary>A call's answer, "status\tvalue\tmessage", once it has one (then forgotten); null while it runs.</summary>
        string Take(int call);

        /// <summary>Stops waiting for a call: a late answer is dropped.</summary>
        void Forget(int call);
    }

    public sealed class IosAdNetwork : IAdNetwork
    {
        /// <summary>The longest a player waits for an ad to load; a slower one is kept for the next tap.</summary>
        const float LoadSeconds = 15f;

        /// <summary>PlayerPrefs: this install has shown Apple's tracking prompt, and never shows it again.</summary>
        public const string TrackingAskedKey = "ads.tracking_asked";

        readonly IIosAdsPlugin _plugin;
        readonly Func<bool> _askedBefore;
        readonly Action _markAsked;
        bool? _available;
        string _appId;

        public IosAdNetwork() : this(new IosAdsPlugin(), () => PlayerPrefs.GetInt(TrackingAskedKey, 0) == 1, () =>
        {
            PlayerPrefs.SetInt(TrackingAskedKey, 1);
            PlayerPrefs.Save();
        })
        {
        }

        public IosAdNetwork(IIosAdsPlugin plugin, Func<bool> askedBefore, Action markAsked)
        {
            _plugin = plugin;
            _askedBefore = askedBefore;
            _markAsked = markAsked;
        }

        public bool Available
        {
            get
            {
                if (_available == null)
                {
                    try
                    {
                        _appId = _plugin.AppId;
                    }
                    catch (Exception e)
                    {
                        Debug.Log("[ads] no AdMob in this build: " + e.Message);
                        _appId = null;
                    }
                    _available = !string.IsNullOrEmpty(_appId);
                }
                return _available.Value;
            }
        }

        public string AppId => Available ? _appId : null;

        public bool PrivacyOptionsRequired => Available && Safe(() => _plugin.PrivacyOptionsRequired);

        public async Awaitable<AdNetworkResult> GatherConsent(AdAudience audience, bool mayShowForm)
        {
            if (!Available) return NoSdk;
            var consent = await Wait(() => _plugin.GatherConsent(AdAudiences.UnderAgeOfConsent(audience), mayShowForm), 0);
            if (!consent.MayRequestAds) return consent;
            var status = Tracking;
            if (!AdTracking.ShouldAsk(audience, status, Safe(_askedBefore))) return consent;
            // An adult iOS has no answer for yet: Apple's prompt comes before the first ad request,
            // and only on a tap, so a preload waits.
            if (!mayShowForm) return new AdNetworkResult(AdNetworkStatus.Ok, "false", "tracking not asked yet: waiting for a tap");
            // Remembered before asking, so the prompt is asked for once whatever happens next.
            try
            {
                _markAsked();
            }
            catch (Exception e)
            {
                Debug.Log("[ads] could not remember the tracking prompt: " + e.Message);
            }
            var asked = await Wait(() => _plugin.RequestTracking(), 0);
            Debug.Log($"[ads] tracking: {Tracking} ({asked})");
            return consent;
        }

        public Awaitable<AdNetworkResult> ShowPrivacyOptions() => Available ? Wait(() => _plugin.ShowPrivacyOptions(), 0) : Done(NoSdk);

        public bool IsLoaded(string unitId, AdAudience audience) =>
            Available && unitId != null && Safe(() => _plugin.IsLoaded(unitId, AdAudiences.Wire(audience), Personalised(audience)));

        public Awaitable<AdNetworkResult> Load(string unitId, AdAudience audience) =>
            Available ? Wait(() => _plugin.Load(unitId, AdAudiences.Wire(audience), Personalised(audience)), LoadSeconds) : Done(NoSdk);

        public Awaitable<AdNetworkResult> Show(string userId, string customData) =>
            Available ? Wait(() => _plugin.Show(userId ?? "", customData ?? ""), 0) : Done(NoSdk);

        TrackingStatus Tracking
        {
            get
            {
                try
                {
                    return _plugin.Tracking;
                }
                catch (Exception e)
                {
                    Debug.Log("[ads] tracking status: " + e.Message);
                    return TrackingStatus.Unavailable;
                }
            }
        }

        bool Personalised(AdAudience audience) => AdTracking.Personalised(audience, Tracking);

        static readonly AdNetworkResult NoSdk = new AdNetworkResult(AdNetworkStatus.Unavailable, null, "no AdMob in this build");

#pragma warning disable CS1998 // Answers at once.
        static async Awaitable<AdNetworkResult> Done(AdNetworkResult result) => result;
#pragma warning restore CS1998

        static bool Safe(Func<bool> ask)
        {
            try
            {
                return ask();
            }
            catch (Exception e)
            {
                Debug.Log("[ads] " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Starts a plugin call and waits for its answer, a frame at a time; past
        /// <paramref name="timeoutSeconds"/> (when above zero) a NoFill in its place.
        /// </summary>
        async Awaitable<AdNetworkResult> Wait(Func<int> start, float timeoutSeconds)
        {
            try
            {
                int call = start();
                if (call <= 0) return NoSdk;
                float started = Time.realtimeSinceStartup;
                string answer;
                while ((answer = _plugin.Take(call)) == null)
                {
                    if (timeoutSeconds > 0 && Time.realtimeSinceStartup - started > timeoutSeconds)
                    {
                        _plugin.Forget(call);
                        return new AdNetworkResult(AdNetworkStatus.NoFill, null, $"no ad within {timeoutSeconds:0} s");
                    }
                    await Awaitable.NextFrameAsync();
                }
                return Parse(answer);
            }
            catch (Exception e)
            {
                return new AdNetworkResult(AdNetworkStatus.Failed, null, e.Message);
            }
        }

        /// <summary>The plugin's "status\tvalue\tmessage"; empty fields are null.</summary>
        public static AdNetworkResult Parse(string answer)
        {
            var parts = (answer ?? "").Split('\t');
            string Field(int i) => i < parts.Length && parts[i].Length > 0 ? parts[i] : null;
            return new AdNetworkResult(AdNetworkResult.StatusOf(Field(0)), Field(1), Field(2));
        }
    }

    /// <summary>
    /// CarromAds.mm, reached through [DllImport("__Internal")] in an iPhone player only. Anywhere
    /// else there is nothing to call: no app id, so <see cref="IosAdNetwork"/> is unavailable.
    /// </summary>
    public sealed class IosAdsPlugin : IIosAdsPlugin
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int CarromAdsAvailable();
        [DllImport("__Internal")] static extern string CarromAdsAppId();
        [DllImport("__Internal")] static extern string CarromAdsTake(int call);
        [DllImport("__Internal")] static extern void CarromAdsForget(int call);
        [DllImport("__Internal")] static extern int CarromAdsGatherConsent(int underAgeOfConsent, int mayShowForm);
        [DllImport("__Internal")] static extern int CarromAdsPrivacyOptionsRequired();
        [DllImport("__Internal")] static extern int CarromAdsShowPrivacyOptions();
        [DllImport("__Internal")] static extern int CarromAdsTrackingStatus();
        [DllImport("__Internal")] static extern int CarromAdsRequestTracking();
        [DllImport("__Internal")] static extern int CarromAdsIsLoaded(string unit, string audience, int personalised);
        [DllImport("__Internal")] static extern int CarromAdsLoad(string unit, string audience, int personalised);
        [DllImport("__Internal")] static extern int CarromAdsShow(string userId, string customData);

        public string AppId => CarromAdsAvailable() != 0 ? CarromAdsAppId() : null;
        public int GatherConsent(bool underAgeOfConsent, bool mayShowForm) => CarromAdsGatherConsent(underAgeOfConsent ? 1 : 0, mayShowForm ? 1 : 0);
        public bool PrivacyOptionsRequired => CarromAdsPrivacyOptionsRequired() != 0;
        public int ShowPrivacyOptions() => CarromAdsShowPrivacyOptions();
        public TrackingStatus Tracking => AdTracking.FromNative(CarromAdsTrackingStatus());
        public int RequestTracking() => CarromAdsRequestTracking();
        public bool IsLoaded(string unitId, string audience, bool personalised) => CarromAdsIsLoaded(unitId, audience, personalised ? 1 : 0) != 0;
        public int Load(string unitId, string audience, bool personalised) => CarromAdsLoad(unitId, audience, personalised ? 1 : 0);
        public int Show(string userId, string customData) => CarromAdsShow(userId, customData);
        public string Take(int call) => CarromAdsTake(call);
        public void Forget(int call) => CarromAdsForget(call);
#else
        public string AppId => null;
        public int GatherConsent(bool underAgeOfConsent, bool mayShowForm) => 0;
        public bool PrivacyOptionsRequired => false;
        public int ShowPrivacyOptions() => 0;
        public TrackingStatus Tracking => TrackingStatus.Unavailable;
        public int RequestTracking() => 0;
        public bool IsLoaded(string unitId, string audience, bool personalised) => false;
        public int Load(string unitId, string audience, bool personalised) => 0;
        public int Show(string userId, string customData) => 0;
        public string Take(int call) => "unavailable\t\tno iPhone";
        public void Forget(int call) { }
#endif
    }
}
