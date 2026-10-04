package in.vickyapp.carromguys.playgames;

import android.app.Activity;

import com.google.android.gms.common.ConnectionResult;
import com.google.android.gms.common.GoogleApiAvailability;
import com.google.android.gms.common.api.ApiException;
import com.google.android.gms.common.api.CommonStatusCodes;
import com.google.android.gms.games.AuthenticationResult;
import com.google.android.gms.games.GamesSignInClient;
import com.google.android.gms.games.PlayGames;
import com.google.android.gms.games.PlayGamesSdk;
import com.google.android.gms.tasks.Task;

/**
 * Google Play Games Services v2 for the game's C# side (Game/Services/PlayGames.cs),
 * which calls these statics through JNI and hears back through {@link Callback}, an
 * AndroidJavaProxy. Every call answers exactly once, with one of the status strings
 * below, and never throws back into Unity: Play Games is a nicety, and a phone
 * without it still plays.
 */
public final class PlayGamesBridge {
    /** Implemented in C#. Called on the Android main thread; the C# side moves to Unity's. */
    public interface Callback {
        void onResult(String status, String value, String message);
    }

    public static final String OK = "ok";
    public static final String NOT_SIGNED_IN = "not_signed_in";
    public static final String CANCELLED = "cancelled";
    public static final String UNAVAILABLE = "unavailable";
    public static final String FAILED = "failed";

    private static boolean initialised;

    private PlayGamesBridge() {}

    /** True when Google Play services is usable here. Unity's thread may ask; nothing is initialised on it. */
    public static boolean isAvailable(Activity activity) {
        try {
            return GoogleApiAvailability.getInstance().isGooglePlayServicesAvailable(activity) == ConnectionResult.SUCCESS;
        } catch (Throwable t) {
            return false;
        }
    }

    /** Whether Play Games has signed the player in (it tries by itself at launch). Never shows anything. */
    public static void isAuthenticated(final Activity activity, final Callback callback) {
        run(activity, callback, () -> client(activity).isAuthenticated()
                .addOnCompleteListener(task -> authenticated(task, callback, NOT_SIGNED_IN)));
    }

    /** The sign-in the player asked for: Play Games may show its own screen. Closing it answers "cancelled". */
    public static void signIn(final Activity activity, final Callback callback) {
        run(activity, callback, () -> client(activity).signIn()
                .addOnCompleteListener(task -> authenticated(task, callback, CANCELLED)));
    }

    /**
     * A one-time server auth code for the game's web OAuth client. The server trades it with
     * Google for the player's id, once: every request that carries a code needs a new one.
     */
    public static void requestServerAuthCode(final Activity activity, final String webClientId, final Callback callback) {
        run(activity, callback, () -> client(activity).requestServerSideAccess(webClientId, false)
                .addOnCompleteListener(task -> {
                    if (task.isSuccessful() && task.getResult() != null && !task.getResult().isEmpty()) {
                        callback.onResult(OK, task.getResult(), null);
                    } else {
                        failed(task.getException(), callback, "no server auth code");
                    }
                }));
    }

    private static void authenticated(Task<AuthenticationResult> task, Callback callback, String whenNot) {
        if (task.isSuccessful()) {
            AuthenticationResult result = task.getResult();
            boolean signedIn = result != null && result.isAuthenticated();
            callback.onResult(signedIn ? OK : whenNot, null, null);
        } else {
            failed(task.getException(), callback, "Play Games did not answer");
        }
    }

    private static void failed(Exception e, Callback callback, String fallback) {
        String message = e != null && e.getMessage() != null ? e.getMessage() : fallback;
        if (e instanceof ApiException) {
            int status = ((ApiException) e).getStatusCode();
            if (status == CommonStatusCodes.CANCELED) {
                callback.onResult(CANCELLED, null, message);
                return;
            }
            if (status == CommonStatusCodes.SIGN_IN_REQUIRED) {
                callback.onResult(NOT_SIGNED_IN, null, message);
                return;
            }
        }
        callback.onResult(FAILED, null, message);
    }

    private static void run(final Activity activity, final Callback callback, final Runnable work) {
        if (activity == null) {
            callback.onResult(UNAVAILABLE, null, "no activity");
            return;
        }
        activity.runOnUiThread(() -> {
            try {
                initialise(activity);
                work.run();
            } catch (Throwable t) {
                callback.onResult(FAILED, null, String.valueOf(t.getMessage()));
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
}
