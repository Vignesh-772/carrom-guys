package in.vickyapp.carromguys.playgames;

import android.app.Activity;
import android.app.Application;
import android.content.pm.PackageInfo;
import android.os.Bundle;
import android.os.SystemClock;
import android.util.Log;

import com.google.android.gms.common.GoogleApiAvailability;
import com.google.android.gms.common.api.ApiException;
import com.google.android.gms.games.AuthenticationResult;
import com.google.android.gms.games.GamesSignInClient;
import com.google.android.gms.games.PlayGames;
import com.google.android.gms.games.PlayGamesSdk;
import com.google.android.gms.games.gamessignin.AuthResponse;
import com.google.android.gms.games.gamessignin.AuthScope;
import com.google.android.gms.tasks.Task;

import java.util.Collections;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Google Play Games Services v2 for the game's C# side (Game/Services/PlayGames.cs),
 * which calls these statics through JNI and hears back through {@link Callback}, an
 * AndroidJavaProxy. Every call answers exactly once and never throws back into Unity:
 * Play Games is a nicety, and a phone without it still plays.
 *
 * The bridge reports facts, not verdicts: what the task said, Google's status code,
 * how long the game was hidden behind another screen and how long the call took.
 * Play Games v2 ends most failed sign-ins (a wrong signing key, a player who is not a
 * tester, an old Play Store) with the same bare "not authenticated" as a player
 * backing out, so only the C# side (PlayGamesFacts) decides which it was, where
 * EditMode tests reach the rule.
 *
 * Every answer is also logged at INFO under the tag CarromPlayGames, which release
 * builds keep: docs/signin-checklist.md has the logcat recipe.
 */
public final class PlayGamesBridge {
    /** Implemented in C#. Called on the Android main thread; the C# side moves to Unity's. */
    public interface Callback {
        /**
         * @param status    one of the statuses below
         * @param value     the server auth code, for requestServerAuthCode; null otherwise
         * @param code      Google's status code (ApiException.getStatusCode), or -1
         * @param awayMs    how long the game's activity was hidden behind another (Google's own screens), 0 if never
         * @param elapsedMs from the call to this answer
         * @param detail    the exception's class and message, or what else happened; for the log only
         */
        void onResult(String status, String value, int code, long awayMs, long elapsedMs, String detail);
    }

    public static final String OK = "ok";
    /** The task succeeded but nobody is signed in. Play Games says no more than that. */
    public static final String NOT_AUTHENTICATED = "not_authenticated";
    /** The task failed: code and detail say how. */
    public static final String ERROR = "error";
    /** requestServerSideAccess succeeded with no code in it. */
    public static final String EMPTY = "empty";
    /** No activity to run on. */
    public static final String UNAVAILABLE = "unavailable";

    private static final String TAG = "CarromPlayGames";

    private static boolean initialised;

    private PlayGamesBridge() {}

    /**
     * GoogleApiAvailability's ConnectionResult code for this phone (0 is SUCCESS), or -1 if
     * asking failed. Unity's thread may ask; nothing is initialised on it.
     */
    public static int playServicesStatus(Activity activity) {
        try {
            return GoogleApiAvailability.getInstance().isGooglePlayServicesAvailable(activity);
        } catch (Throwable t) {
            Log.w(TAG, "playServicesStatus: " + describe(t));
            return -1;
        }
    }

    /**
     * An installed package's versionCode, or -1 if it is not installed (or not visible). Play
     * Games' own manifest declares queries for com.google.android.gms and com.android.vending,
     * the two this is asked about, and compares their int versionCode the same way.
     */
    @SuppressWarnings("deprecation")
    public static int packageVersion(Activity activity, String packageName) {
        try {
            PackageInfo info = activity.getPackageManager().getPackageInfo(packageName, 0);
            return info.versionCode;
        } catch (Throwable t) {
            return -1;
        }
    }

    /** Whether Play Games has signed the player in (it tries by itself at launch). Never shows anything. */
    public static void isAuthenticated(final Activity activity, final Callback callback) {
        run("isAuthenticated", activity, callback, true, answer -> client(activity).isAuthenticated()
                .addOnCompleteListener(task -> authenticated(task, answer)));
    }

    /** The sign-in the player asked for: Play Games may show its own screens. */
    public static void signIn(final Activity activity, final Callback callback) {
        run("signIn", activity, callback, true, answer -> client(activity).signIn()
                .addOnCompleteListener(task -> authenticated(task, answer)));
    }

    /**
     * A one-time server auth code for the game's web OAuth client. The server trades it with
     * Google for the player's id, once: every request that carries a code needs a new one.
     * The code itself is never logged.
     *
     * @param forceRefresh Play Games' forceRefreshToken, asked for only after it handed back a
     *                     code the game had already spent, so that the next one is new
     * @param openId       also ask for the OPEN_ID scope, so the server's token answer carries an
     *                     id_token and it can record the player's Google identity. Google shows a
     *                     one-time consent screen for an added scope, which is why only codes the
     *                     player asked for set it; a player who declines still gets a code
     */
    public static void requestServerAuthCode(final Activity activity, final String webClientId, final boolean forceRefresh, final boolean openId,
                                             final Callback callback) {
        if (!openId) {
            run("requestServerSideAccess", activity, callback, true, answer -> client(activity).requestServerSideAccess(webClientId, forceRefresh)
                    .addOnCompleteListener(task -> {
                        try {
                            if (!task.isSuccessful()) answer.failed(task.getException());
                            else code(answer, task.getResult(), null);
                        } catch (Throwable t) {
                            answer.send(ERROR, null, -1, describe(t));
                        }
                    }));
            return;
        }
        run("requestServerSideAccess+openid", activity, callback, true, answer -> client(activity)
                .requestServerSideAccess(webClientId, forceRefresh, Collections.singletonList(AuthScope.OPEN_ID))
                .addOnCompleteListener(task -> {
                    try {
                        if (!task.isSuccessful()) {
                            answer.failed(task.getException());
                            return;
                        }
                        AuthResponse response = task.getResult();
                        String granted = response == null || response.getGrantedScopes() == null ? "none"
                                : String.valueOf(response.getGrantedScopes().contains(AuthScope.OPEN_ID));
                        code(answer, response == null ? null : response.getAuthCode(), "openid granted=" + granted);
                    } catch (Throwable t) {
                        answer.send(ERROR, null, -1, describe(t));
                    }
                }));
    }

    private static void code(Answer answer, String code, String detail) {
        if (code == null || code.isEmpty()) answer.send(EMPTY, null, -1, "no server auth code");
        else answer.send(OK, code, -1, detail);
    }

    /**
     * Google's own prompt to update, enable or install Google Play services. Answers once
     * services are usable, or with the reason they are not.
     */
    public static void updatePlayServices(final Activity activity, final Callback callback) {
        run("makeGooglePlayServicesAvailable", activity, callback, false, answer -> GoogleApiAvailability.getInstance()
                .makeGooglePlayServicesAvailable(activity)
                .addOnCompleteListener(task -> {
                    try {
                        if (task.isSuccessful()) answer.send(OK, null, -1, null);
                        else answer.failed(task.getException());
                    } catch (Throwable t) {
                        answer.send(ERROR, null, -1, describe(t));
                    }
                }));
    }

    private static void authenticated(Task<AuthenticationResult> task, Answer answer) {
        try {
            if (task.isSuccessful()) {
                AuthenticationResult result = task.getResult();
                boolean signedIn = result != null && result.isAuthenticated();
                answer.send(signedIn ? OK : NOT_AUTHENTICATED, null, -1, null);
            } else {
                answer.failed(task.getException());
            }
        } catch (Throwable t) {
            answer.send(ERROR, null, -1, describe(t));
        }
    }

    private interface Work {
        void start(Answer answer);
    }

    /**
     * @param games whether the call needs Play Games initialised; the Play services prompt must
     *              not, since it is shown exactly when Play Games cannot start
     */
    private static void run(String method, final Activity activity, Callback callback, final boolean games, final Work work) {
        final Answer answer = new Answer(method, activity, callback);
        if (activity == null) {
            answer.send(UNAVAILABLE, null, -1, "no activity");
            return;
        }
        activity.runOnUiThread(() -> {
            try {
                if (games) initialise(activity);
                answer.watch();
                work.start(answer);
            } catch (Throwable t) {
                answer.send(ERROR, null, -1, describe(t));
            }
        });
    }

    private static GamesSignInClient client(Activity activity) {
        return PlayGames.getGamesSignInClient(activity);
    }

    // The SDK's own PlayGamesInitProvider normally has done this before the game starts; doing it
    // again on the main thread is free, and covers a merged manifest that lost the provider.
    private static synchronized void initialise(Activity activity) {
        if (initialised) return;
        PlayGamesSdk.initialize(activity.getApplicationContext());
        initialised = true;
    }

    private static String describe(Throwable t) {
        if (t == null) return "no exception";
        return t.getClass().getName() + ": " + t.getMessage();
    }

    /**
     * One call's answer, sent once. While the call runs it watches the game's activity:
     * Google's sign-in screens are activities of their own, so the game being paused is how
     * the bridge knows the player saw one. Lifecycle callbacks and task listeners both run on
     * the main thread.
     */
    private static final class Answer implements Application.ActivityLifecycleCallbacks {
        private final String method;
        private final Activity activity;
        private final Callback callback;
        private final long started = SystemClock.elapsedRealtime();
        private final AtomicBoolean answered = new AtomicBoolean();
        private boolean watching;
        private long hiddenSince = -1;
        private long away;

        Answer(String method, Activity activity, Callback callback) {
            this.method = method;
            this.activity = activity;
            this.callback = callback;
        }

        void watch() {
            if (answered.get()) return;
            activity.getApplication().registerActivityLifecycleCallbacks(this);
            watching = true;
        }

        void failed(Exception e) {
            int code = e instanceof ApiException ? ((ApiException) e).getStatusCode() : -1;
            send(ERROR, null, code, describe(e));
        }

        void send(String status, String value, int code, String detail) {
            if (!answered.compareAndSet(false, true)) return;
            long now = SystemClock.elapsedRealtime();
            if (watching) {
                try {
                    activity.getApplication().unregisterActivityLifecycleCallbacks(this);
                } catch (Throwable ignored) {
                    // The watch only ever fed the log and the C# verdict.
                }
                watching = false;
            }
            long awayMs = away + (hiddenSince >= 0 ? now - hiddenSince : 0);
            long elapsedMs = now - started;
            Log.i(TAG, method + " status=" + status + " code=" + code + " away=" + awayMs + "ms elapsed=" + elapsedMs + "ms"
                    + (detail == null ? "" : " detail=" + detail));
            try {
                callback.onResult(status, value, code, awayMs, elapsedMs, detail);
            } catch (Throwable t) {
                // On the main thread an escaped throwable would end the app; the C# side times out instead.
                Log.w(TAG, method + ": the game did not take the answer", t);
            }
        }

        @Override
        public void onActivityPaused(Activity a) {
            if (a == activity && hiddenSince < 0) hiddenSince = SystemClock.elapsedRealtime();
        }

        @Override
        public void onActivityResumed(Activity a) {
            if (a == activity && hiddenSince >= 0) {
                away += SystemClock.elapsedRealtime() - hiddenSince;
                hiddenSince = -1;
            }
        }

        @Override
        public void onActivityCreated(Activity a, Bundle state) {}

        @Override
        public void onActivityStarted(Activity a) {}

        @Override
        public void onActivityStopped(Activity a) {}

        @Override
        public void onActivitySaveInstanceState(Activity a, Bundle state) {}

        @Override
        public void onActivityDestroyed(Activity a) {}
    }
}
