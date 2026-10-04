package in.vickyapp.carromguys.remoteconfig;

import com.google.firebase.remoteconfig.FirebaseRemoteConfig;
import com.google.firebase.remoteconfig.FirebaseRemoteConfigSettings;
import com.google.firebase.remoteconfig.FirebaseRemoteConfigValue;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.Map;

/**
 * The app's settings from Firebase Remote Config, for ClientConfig.cs through JNI.
 *
 * <p>{@link #start} answers twice: first with the values the last fetch activated
 * (kept on the phone by the SDK, so a launch has them at once), then after a
 * fetch with whatever is live now. Each answer holds only the values the
 * template set, as a JSON object of strings: the defaults are the C# side's,
 * so a parameter nobody has published keeps them.
 */
public final class RemoteConfigBridge {
    private RemoteConfigBridge() {}

    /** Implemented in C# by an AndroidJavaProxy. Called on Android's main thread. */
    public interface Callback {
        /** {@code values} is a JSON object, or null when {@code error} says why not. */
        void onValues(String values, String error);
    }

    public static void start(long minimumFetchIntervalSeconds, final Callback callback) {
        final FirebaseRemoteConfig config;
        try {
            config = FirebaseRemoteConfig.getInstance();
        } catch (RuntimeException e) {
            // No FirebaseApp: the google_* resources are missing from this build.
            callback.onValues(null, "Firebase is not set up: " + e.getMessage());
            return;
        }
        FirebaseRemoteConfigSettings settings = new FirebaseRemoteConfigSettings.Builder()
                .setMinimumFetchIntervalInSeconds(minimumFetchIntervalSeconds)
                .build();
        config.setConfigSettingsAsync(settings)
                .continueWithTask(set -> config.ensureInitialized())
                .addOnCompleteListener(ready -> {
                    if (ready.isSuccessful()) callback.onValues(published(config), null);
                    config.fetchAndActivate().addOnCompleteListener(fetched -> {
                        if (fetched.isSuccessful()) callback.onValues(published(config), null);
                        else callback.onValues(null, describe(fetched.getException()));
                    });
                });
    }

    private static String published(FirebaseRemoteConfig config) {
        JSONObject values = new JSONObject();
        for (Map.Entry<String, FirebaseRemoteConfigValue> e : config.getAll().entrySet()) {
            if (e.getValue().getSource() != FirebaseRemoteConfig.VALUE_SOURCE_REMOTE) continue;
            try {
                values.put(e.getKey(), e.getValue().asString());
            } catch (JSONException ignored) {
                // Only a null key throws, and Remote Config has none.
            }
        }
        return values.toString();
    }

    private static String describe(Exception e) {
        if (e == null) return "fetch failed";
        Throwable cause = e.getCause();
        return cause == null ? e.toString() : e + " (" + cause + ")";
    }
}
