package in.vickyapp.carromguys.telemetry;

import android.content.Context;
import android.os.Bundle;
import android.os.Process;
import android.os.SystemClock;
import android.util.Log;

import com.google.firebase.FirebaseApp;
import com.google.firebase.analytics.FirebaseAnalytics;
import com.google.firebase.crashlytics.CustomKeysAndValues;
import com.google.firebase.crashlytics.FirebaseCrashlytics;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.Iterator;

/**
 * Firebase Analytics and Crashlytics for AndroidTelemetrySink.cs through JNI.
 *
 * <p>The C# side gathers a frame's telemetry into one JSON array and calls
 * {@link #apply} once (TelemetryBatch.cs documents the operations). Nothing here
 * throws into Unity: telemetry is decoration, and a failure costs only the
 * operation that failed.
 */
public final class TelemetryBridge {
    private static final String TAG = "CarromTelemetry";

    private TelemetryBridge() {}

    /**
     * A C# exception as Crashlytics records it: the C# type and message, and the C#
     * frames as its stack, so issues group by the game's own code. Its own Java
     * stack would only ever say "TelemetryBridge.apply".
     */
    static final class ManagedException extends RuntimeException {
        private static final long serialVersionUID = 1L;

        ManagedException(String message) {
            super(message);
        }

        @Override
        public synchronized Throwable fillInStackTrace() {
            return this;
        }
    }

    /** One batch of operations from C#. Any thread the caller attached to the JVM. */
    public static void apply(String batch) {
        JSONArray ops;
        try {
            ops = new JSONArray(batch);
        } catch (Throwable t) {
            Log.w(TAG, "unreadable batch: " + t);
            return;
        }
        for (int i = 0; i < ops.length(); i++) {
            JSONObject op = ops.optJSONObject(i);
            if (op == null) continue;
            try {
                run(op);
            } catch (Throwable t) {
                Log.w(TAG, op.optString("op") + " failed: " + t);
            }
        }
    }

    private static void run(JSONObject op) {
        switch (op.optString("op")) {
            case "config":
                configure(op.optBoolean("analytics"), op.optBoolean("crashes"), text(op, "user"));
                break;
            case "event": {
                FirebaseAnalytics analytics = analytics();
                if (analytics != null) analytics.logEvent(op.optString("name"), bundle(op.optJSONObject("params")));
                break;
            }
            case "prop": {
                FirebaseAnalytics analytics = analytics();
                if (analytics != null) analytics.setUserProperty(op.optString("name"), text(op, "value"));
                break;
            }
            case "key":
                FirebaseCrashlytics.getInstance().setCustomKey(op.optString("k"), op.optString("v"));
                break;
            case "log":
                FirebaseCrashlytics.getInstance().log(op.optString("m"));
                break;
            case "nonfatal":
                nonFatal(op);
                break;
            default:
                break;
        }
    }

    /** What this process last told Analytics; null before the first configure. */
    private static Boolean analyticsWas;

    /**
     * Analytics collection, Crashlytics collection and the user id. Both settings are
     * remembered by the SDKs, so the next launch starts as this one decided, before
     * Unity runs. Opting out also deletes what was not yet sent: Analytics' (when it
     * was on in this process: a player who just said they are under 13, or turned
     * sharing off) and Crashlytics' reports.
     */
    private static void configure(boolean analyticsOn, boolean crashesOn, String userId) {
        FirebaseAnalytics analytics = analytics();
        if (analytics != null) {
            // The SDK drops a user property (the user id is one) set while collection is off
            // ("User property not set since app measurement is disabled"), and it handles calls
            // in order: switch on before naming the user, clear the name before switching off.
            if (analyticsOn) {
                analytics.setAnalyticsCollectionEnabled(true);
                analytics.setUserId(userId);
            } else {
                analytics.setUserId(null);
                analytics.setAnalyticsCollectionEnabled(false);
                if (Boolean.TRUE.equals(analyticsWas)) analytics.resetAnalyticsData();
            }
            analyticsWas = analyticsOn;
        }
        FirebaseCrashlytics crashlytics = FirebaseCrashlytics.getInstance();
        crashlytics.setCrashlyticsCollectionEnabled(crashesOn);
        crashlytics.setUserId(crashesOn && userId != null ? userId : "");
        if (!crashesOn) crashlytics.deleteUnsentReports();
    }

    private static void nonFatal(JSONObject op) {
        String type = op.optString("type", "Exception");
        String message = op.optString("message", "");
        ManagedException e = new ManagedException(message.isEmpty() ? type : type + ": " + message);
        JSONArray frames = op.optJSONArray("frames");
        int count = frames == null ? 0 : frames.length();
        StackTraceElement[] stack = new StackTraceElement[count];
        for (int i = 0; i < count; i++) {
            JSONArray f = frames.optJSONArray(i);
            String cls = f == null ? "?" : f.optString(0, "?");
            String method = f == null ? "?" : f.optString(1, "?");
            String file = f == null || f.isNull(2) ? null : f.optString(2, null);
            int line = f == null ? 0 : f.optInt(3, 0);
            // Java reads a negative line as "native method"; Crashlytics shows 0 as unknown.
            stack[i] = new StackTraceElement(cls, method, file, Math.max(line, 0));
        }
        e.setStackTrace(stack);
        CustomKeysAndValues.Builder keys = new CustomKeysAndValues.Builder();
        JSONObject k = op.optJSONObject("keys");
        if (k != null) {
            for (Iterator<String> it = k.keys(); it.hasNext(); ) {
                String name = it.next();
                keys.putString(name, k.optString(name));
            }
        }
        FirebaseCrashlytics.getInstance().recordException(e, keys.build());
    }

    private static Bundle bundle(JSONObject params) {
        Bundle b = new Bundle();
        if (params == null) return b;
        for (Iterator<String> it = params.keys(); it.hasNext(); ) {
            String name = it.next();
            Object v = params.opt(name);
            if (v instanceof Integer || v instanceof Long) b.putLong(name, ((Number) v).longValue());
            else if (v instanceof Number) b.putDouble(name, ((Number) v).doubleValue());
            else if (v instanceof Boolean) b.putLong(name, ((Boolean) v) ? 1L : 0L);
            else if (v instanceof String) b.putString(name, (String) v);
        }
        return b;
    }

    private static String text(JSONObject op, String name) {
        return op.isNull(name) ? null : op.optString(name, null);
    }

    private static FirebaseAnalytics analytics() {
        Context context = context();
        return context == null ? null : FirebaseAnalytics.getInstance(context);
    }

    private static Context context() {
        try {
            return FirebaseApp.getInstance().getApplicationContext();
        } catch (IllegalStateException e) {
            // No FirebaseApp: the google_* resources are missing from this build.
            return null;
        }
    }

    /** Milliseconds since Android started this process: the time before Unity existed included. */
    public static long processUptimeMs() {
        return SystemClock.uptimeMillis() - Process.getStartUptimeMillis();
    }

    /** Whether Crashlytics recorded a crash in the previous run (a launch that never reached home). */
    public static boolean didCrashOnPreviousExecution() {
        try {
            return FirebaseCrashlytics.getInstance().didCrashOnPreviousExecution();
        } catch (Throwable t) {
            return false;
        }
    }
}
