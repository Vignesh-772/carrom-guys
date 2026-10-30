package in.vickyapp.carromguys.ads;

import android.app.Activity;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import com.google.android.gms.ads.AdError;
import com.google.android.gms.ads.AdRequest;
import com.google.android.gms.ads.AgeRestrictedTreatment;
import com.google.android.gms.ads.FullScreenContentCallback;
import com.google.android.gms.ads.LoadAdError;
import com.google.android.gms.ads.MobileAds;
import com.google.android.gms.ads.RequestConfiguration;
import com.google.android.gms.ads.rewarded.RewardedAd;
import com.google.android.gms.ads.rewarded.RewardedAdLoadCallback;
import com.google.android.gms.ads.rewarded.ServerSideVerificationOptions;
import com.google.android.ump.ConsentInformation;
import com.google.android.ump.ConsentRequestParameters;
import com.google.android.ump.FormError;
import com.google.android.ump.UserMessagingPlatform;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/**
 * AdMob rewarded ads and Google's consent (UMP) for the game's C# side
 * (Game/Services/Online/AndroidAdNetwork.cs), which calls these statics through JNI
 * and hears back through {@link Callback}, an AndroidJavaProxy. Every call answers
 * exactly once, with one of the status strings below, and never throws back into
 * Unity: an ad that fails costs the player a reward, never the game.
 *
 * <p>The reward itself is not this class's business. The ad carries the server's
 * ticket as server-side-verification custom data, AdMob tells the server when it
 * was watched, and the server credits the wallet. "earned" here only means the
 * player sat through it.
 *
 * <p>This file is compiled only into a build that carries an AdMob app id
 * (build.gradle); a build without one has no class of this name at all.
 */
public final class AdsBridge {
    /** Implemented in C#. Called on the Android main thread; the C# side moves to Unity's. */
    public interface Callback {
        void onResult(String status, String value, String message);
    }

    public static final String OK = "ok";
    public static final String EARNED = "earned";
    public static final String DISMISSED = "dismissed";
    public static final String NO_FILL = "no_fill";
    public static final String NOT_READY = "not_ready";
    public static final String UNAVAILABLE = "unavailable";
    public static final String FAILED = "failed";

    private static final String APP_ID_KEY = "com.google.android.gms.ads.APPLICATION_ID";
    /** AdMob drops a loaded rewarded ad after an hour; showing one this old risks an expired ad. */
    private static final long LOADED_LIFETIME_MS = 55L * 60L * 1000L;
    /**
     * The reward callback normally comes before the dismissal; a little grace keeps a late one
     * from turning a watched ad into "closed early".
     */
    private static final long EARNED_GRACE_MS = 400L;

    private static final Handler MAIN = new Handler(Looper.getMainLooper());

    // All state below is touched on the Android main thread only, except the volatile reads
    // that Unity's thread makes through isLoaded.
    private static boolean initialised;
    private static volatile RewardedAd loaded;
    private static volatile String loadedKey;
    private static long loadedAt;
    /** The calls waiting on each load in flight, by unit and audience. */
    private static final Map<String, List<Callback>> waitingForLoad = new HashMap<>();

    private AdsBridge() {}

    /** The AdMob app id the manifest carries, or null. Any thread. */
    public static String appId(Activity activity) {
        try {
            ApplicationInfo info = activity.getPackageManager()
                    .getApplicationInfo(activity.getPackageName(), PackageManager.GET_META_DATA);
            Bundle meta = info.metaData;
            return meta == null ? null : meta.getString(APP_ID_KEY);
        } catch (Throwable t) {
            return null;
        }
    }

    /**
     * Brings Google's view of this player's consent up to date. With {@code mayShowForm}, Google's
     * consent form is shown when this player must answer it (the EEA and UK, the first time).
     * Answers "ok" with value "true" when ads may be requested. A failed update still answers
     * from what the player chose before, as Google's own samples do.
     */
    public static void gatherConsent(final Activity activity, final boolean underAgeOfConsent,
                                     final boolean mayShowForm, final Callback callback) {
        run(activity, callback, once -> {
            final ConsentInformation info = UserMessagingPlatform.getConsentInformation(activity);
            ConsentRequestParameters parameters = new ConsentRequestParameters.Builder()
                    .setTagForUnderAgeOfConsent(underAgeOfConsent)
                    .build();
            info.requestConsentInfoUpdate(activity, parameters,
                    () -> {
                        if (!mayShowForm) {
                            once.onResult(OK, String.valueOf(info.canRequestAds()), null);
                            return;
                        }
                        UserMessagingPlatform.loadAndShowConsentFormIfRequired(activity,
                                error -> once.onResult(OK, String.valueOf(info.canRequestAds()), describe(error)));
                    },
                    error -> once.onResult(OK, String.valueOf(info.canRequestAds()), describe(error)));
        });
    }

    /** Whether Settings must offer "Privacy choices" (Google says so where the law asks for it). Any thread. */
    public static boolean privacyOptionsRequired(Activity activity) {
        try {
            return UserMessagingPlatform.getConsentInformation(activity).getPrivacyOptionsRequirementStatus()
                    == ConsentInformation.PrivacyOptionsRequirementStatus.REQUIRED;
        } catch (Throwable t) {
            return false;
        }
    }

    /** Google's privacy options form, where the player can change what they chose. */
    public static void showPrivacyOptions(final Activity activity, final Callback callback) {
        run(activity, callback, once -> UserMessagingPlatform.showPrivacyOptionsForm(activity,
                error -> once.onResult(error == null ? OK : FAILED, null, describe(error))));
    }

    /** True when an ad for this unit and audience is loaded and fresh. Any thread. */
    public static boolean isLoaded(String adUnitId, String audience) {
        return loaded != null && key(adUnitId, audience).equals(loadedKey)
                && SystemClock.elapsedRealtime() - loadedAt < LOADED_LIFETIME_MS;
    }

    /**
     * Loads one rewarded ad. {@code audience} is "child" (under 13), "teen" (13 to 17) or
     * "adult", from the account's age bracket; it sets the request configuration every ad
     * request carries. Asking again while a load runs waits for that load.
     */
    public static void load(final Activity activity, final String adUnitId, final String audience, final Callback callback) {
        run(activity, callback, once -> {
            final String key = key(adUnitId, audience);
            if (isLoaded(adUnitId, audience)) {
                once.onResult(OK, null, null);
                return;
            }
            List<Callback> waiting = waitingForLoad.get(key);
            if (waiting != null) {
                waiting.add(once);
                return;
            }
            waiting = new ArrayList<>();
            waiting.add(once);
            waitingForLoad.put(key, waiting);
            try {
                // Before the SDK starts too: MobileAds.initialize reads the child-directed and
                // under-age tags, so a child's first ad must not start the SDK without them.
                MobileAds.setRequestConfiguration(configuration(audience));
                initialise(activity, () -> request(activity, adUnitId, audience, key));
            } catch (Throwable t) {
                // Answers every call waiting on this load, not just this one, or they wait for ever.
                loadFinished(key, FAILED, null, String.valueOf(t.getMessage()));
            }
        });
    }

    /** The ad request itself, once the SDK is up. Main thread. */
    private static void request(final Activity activity, final String adUnitId, final String audience, final String key) {
        try {
            // Set just before this request: the configuration is global, and another
            // audience's load may have set its own since this one was asked for.
            MobileAds.setRequestConfiguration(configuration(audience));
            RewardedAd.load(activity, adUnitId, new AdRequest.Builder().build(), new RewardedAdLoadCallback() {
                @Override
                public void onAdLoaded(RewardedAd ad) {
                    loaded = ad;
                    loadedKey = key;
                    loadedAt = SystemClock.elapsedRealtime();
                    loadFinished(key, OK, null, null);
                }

                @Override
                public void onAdFailedToLoad(LoadAdError error) {
                    int code = error.getCode();
                    boolean noFill = code == AdRequest.ERROR_CODE_NO_FILL || code == AdRequest.ERROR_CODE_MEDIATION_NO_FILL;
                    loadFinished(key, noFill ? NO_FILL : FAILED, String.valueOf(code), error.getMessage());
                }
            });
        } catch (Throwable t) {
            loadFinished(key, FAILED, null, String.valueOf(t.getMessage()));
        }
    }

    /**
     * Shows the loaded ad, carrying the server's ticket for AdMob to hand back to the server.
     * Answers "earned" when the player watched it to the reward and closed it, "dismissed"
     * when they closed it early, "not_ready" when no fresh ad is loaded. An ad shows once.
     */
    public static void show(final Activity activity, final String userId, final String customData, final Callback callback) {
        run(activity, callback, once -> {
            RewardedAd ad = loaded;
            boolean fresh = ad != null && SystemClock.elapsedRealtime() - loadedAt < LOADED_LIFETIME_MS;
            loaded = null;
            loadedKey = null;
            if (!fresh) {
                once.onResult(NOT_READY, null, "no ad loaded");
                return;
            }
            ad.setServerSideVerificationOptions(new ServerSideVerificationOptions.Builder()
                    .setUserId(userId)
                    .setCustomData(customData)
                    .build());
            final boolean[] earned = {false};
            ad.setFullScreenContentCallback(new FullScreenContentCallback() {
                @Override
                public void onAdDismissedFullScreenContent() {
                    if (earned[0]) {
                        once.onResult(EARNED, null, null);
                        return;
                    }
                    new Handler(Looper.getMainLooper()).postDelayed(
                            () -> once.onResult(earned[0] ? EARNED : DISMISSED, null, null), EARNED_GRACE_MS);
                }

                @Override
                public void onAdFailedToShowFullScreenContent(AdError error) {
                    once.onResult(FAILED, String.valueOf(error.getCode()), error.getMessage());
                }
            });
            ad.show(activity, reward -> earned[0] = true);
        });
    }

    /**
     * Who the ads are for. Under 13 is child-directed (COPPA); 13 to 17 is under the age of
     * consent. Neither is ever personalised: India's DPDP Act (s. 9(3)) bars targeted advertising
     * at anyone under 18, not just under 13. Both the tags and AgeRestrictedTreatment, which 25.x
     * adds in their place, are set, so an SDK reading either way sees the same answer; they are
     * separate fields of the builder, so one never overwrites another.
     */
    @SuppressWarnings("deprecation")
    private static RequestConfiguration configuration(String audience) {
        RequestConfiguration.Builder b = MobileAds.getRequestConfiguration().toBuilder();
        if ("child".equals(audience)) {
            b.setAgeRestrictedTreatment(AgeRestrictedTreatment.CHILD)
                    .setTagForChildDirectedTreatment(RequestConfiguration.TAG_FOR_CHILD_DIRECTED_TREATMENT_TRUE)
                    .setTagForUnderAgeOfConsent(RequestConfiguration.TAG_FOR_UNDER_AGE_OF_CONSENT_TRUE)
                    .setPublisherPrivacyPersonalizationState(RequestConfiguration.PublisherPrivacyPersonalizationState.DISABLED)
                    .setMaxAdContentRating(RequestConfiguration.MAX_AD_CONTENT_RATING_G);
        } else if ("teen".equals(audience)) {
            b.setAgeRestrictedTreatment(AgeRestrictedTreatment.TEEN)
                    .setTagForChildDirectedTreatment(RequestConfiguration.TAG_FOR_CHILD_DIRECTED_TREATMENT_FALSE)
                    .setTagForUnderAgeOfConsent(RequestConfiguration.TAG_FOR_UNDER_AGE_OF_CONSENT_TRUE)
                    .setPublisherPrivacyPersonalizationState(RequestConfiguration.PublisherPrivacyPersonalizationState.DISABLED)
                    .setMaxAdContentRating(RequestConfiguration.MAX_AD_CONTENT_RATING_T);
        } else {
            b.setAgeRestrictedTreatment(AgeRestrictedTreatment.UNSPECIFIED)
                    .setTagForChildDirectedTreatment(RequestConfiguration.TAG_FOR_CHILD_DIRECTED_TREATMENT_UNSPECIFIED)
                    .setTagForUnderAgeOfConsent(RequestConfiguration.TAG_FOR_UNDER_AGE_OF_CONSENT_UNSPECIFIED)
                    .setPublisherPrivacyPersonalizationState(RequestConfiguration.PublisherPrivacyPersonalizationState.DEFAULT)
                    .setMaxAdContentRating(RequestConfiguration.MAX_AD_CONTENT_RATING_UNSPECIFIED);
        }
        return b.build();
    }

    private static String key(String adUnitId, String audience) {
        return adUnitId + "|" + audience;
    }

    private static void loadFinished(String key, String status, String value, String message) {
        List<Callback> waiting = waitingForLoad.remove(key);
        if (waiting == null) return;
        for (Callback c : waiting) c.onResult(status, value, message);
    }

    // The SDK starts its WebView here, not at launch: only the first ad request pays for it, and
    // the consent asked for just before has been given (DELAY_APP_MEASUREMENT_INIT in the manifest).
    private static void initialise(Activity activity, Runnable then) {
        if (initialised) {
            then.run();
            return;
        }
        // Called again while the first is still starting, the SDK answers each listener once it is up.
        // The SDK may start on a thread of its own and answer there; an ad must be requested on the
        // main thread, which is also the only one that touches this class's state.
        MobileAds.initialize(activity.getApplicationContext(), status -> MAIN.post(() -> {
            initialised = true;
            then.run();
        }));
    }

    private static String describe(FormError error) {
        return error == null ? null : error.getErrorCode() + ": " + error.getMessage();
    }

    private interface Work {
        void run(Callback once);
    }

    private static void run(final Activity activity, final Callback callback, final Work work) {
        final Callback once = new Once(callback);
        if (activity == null) {
            once.onResult(UNAVAILABLE, null, "no activity");
            return;
        }
        activity.runOnUiThread(() -> {
            try {
                work.run(once);
            } catch (Throwable t) {
                once.onResult(FAILED, null, String.valueOf(t.getMessage()));
            }
        });
    }

    /** Passes on the first answer only: the C# side completes one awaitable per call. */
    private static final class Once implements Callback {
        private final Callback inner;
        private boolean answered;

        Once(Callback inner) {
            this.inner = inner;
        }

        @Override
        public void onResult(String status, String value, String message) {
            synchronized (this) {
                if (answered) return;
                answered = true;
            }
            try {
                inner.onResult(status, value, message);
            } catch (Throwable ignored) {
                // The proxy is gone (Unity shutting down); nobody is left to tell.
            }
        }
    }
}
