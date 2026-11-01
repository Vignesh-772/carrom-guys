package in.vickyapp.carromguys.voice;

import android.content.Context;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import android.os.Build;

/**
 * The phone's audio set up for room voice, called from C# through JNI.
 *
 * <p>Communication mode is what turns on the device's own echo canceller, and in
 * it Android sends calls to the earpiece unless told otherwise. Which output voice
 * uses is C#'s call (RoomVoice's AudioRouting: the loudspeaker, a headset when one
 * turns up, or what the player picked); this class applies it and reports what the
 * phone has, which C# polls through {@link #state}.
 *
 * <p>Outputs are numbered as C#'s AudioOutput: 0 speaker, 1 earpiece, 2 wired or
 * USB headset, 3 Bluetooth.
 *
 * <p>A room opened during a phone call leaves the call alone and takes
 * communication mode when it hangs up ({@link #state} sees that). Leaving always
 * returns the phone to MODE_NORMAL. It must never put back the mode it found on
 * entry: that mode belonged to whoever had the audio then, and during a phone
 * call it is MODE_IN_CALL, which an app may not set. Android refused the restore
 * and this app held communication mode, with the earpiece and the call
 * microphone for every sound, until it was killed.
 */
public final class CallAudio {
    private CallAudio() {}

    private static final int SPEAKER = 0;
    private static final int EARPIECE = 1;
    private static final int HEADSET = 2;
    private static final int BLUETOOTH = 3;

    /** In a room. */
    private static boolean entered;
    /** This app has set communication mode, and must set it back. */
    private static boolean holding;
    private static int wanted = SPEAKER;
    private static boolean callWasOn;

    public static synchronized void enter(Context context) {
        AudioManager audio = manager(context);
        if (audio == null || entered) return;
        entered = true;
        wanted = SPEAKER;
        callWasOn = phoneHasIt(audio.getMode());
        if (!callWasOn) take(audio);
    }

    public static synchronized void leave(Context context) {
        AudioManager audio = manager(context);
        if (audio == null || !entered) return;
        entered = false;
        if (!holding) return;
        holding = false;
        if (Build.VERSION.SDK_INT >= 31) {
            audio.clearCommunicationDevice();
        } else {
            stopSco(audio);
            audio.setSpeakerphoneOn(false);
        }
        audio.setMode(AudioManager.MODE_NORMAL);
    }

    /** Sends voice to that output, and keeps it there after a phone call. */
    public static synchronized void route(Context context, int output) {
        wanted = output;
        AudioManager audio = manager(context);
        if (audio == null || !holding || phoneHasIt(audio.getMode())) return;
        apply(audio, output);
    }

    /**
     * What C# polls while in a room: bits 0–3 the outputs the phone has, bits 8–11 the
     * one voice plays on plus one (0 when it is none of them), bit 16 while a phone call
     * has the audio. Zero when not in a room.
     */
    public static synchronized int state(Context context) {
        AudioManager audio = manager(context);
        if (audio == null || !entered) return 0;
        boolean call = phoneHasIt(audio.getMode());
        // A call had the audio and has hung up. Android may hand communication mode back
        // with the earpiece, or not at all: take it and put voice where it was going.
        if (callWasOn && !call) take(audio);
        callWasOn = call;
        int state = available(audio) | ((current(audio) + 1) << 8);
        if (call) state |= 1 << 16;
        return state;
    }

    private static void take(AudioManager audio) {
        audio.setMode(AudioManager.MODE_IN_COMMUNICATION);
        holding = true;
        apply(audio, wanted);
    }

    private static AudioManager manager(Context context) {
        return context == null ? null : (AudioManager) context.getSystemService(Context.AUDIO_SERVICE);
    }

    /** Ringing, or a call the phone (not another voice app) is in. */
    private static boolean phoneHasIt(int mode) {
        return mode == AudioManager.MODE_RINGTONE
                || mode == AudioManager.MODE_IN_CALL
                || mode == AudioManager.MODE_CALL_SCREENING
                || mode == AudioManager.MODE_CALL_REDIRECT
                || mode == AudioManager.MODE_COMMUNICATION_REDIRECT;
    }

    private static int output(int type) {
        switch (type) {
            case AudioDeviceInfo.TYPE_BUILTIN_SPEAKER:
                return SPEAKER;
            case AudioDeviceInfo.TYPE_BUILTIN_EARPIECE:
                return EARPIECE;
            case AudioDeviceInfo.TYPE_WIRED_HEADSET:
            case AudioDeviceInfo.TYPE_WIRED_HEADPHONES:
            case AudioDeviceInfo.TYPE_USB_HEADSET:
                return HEADSET;
            case AudioDeviceInfo.TYPE_BLUETOOTH_SCO:
            case AudioDeviceInfo.TYPE_BLE_HEADSET:
            case AudioDeviceInfo.TYPE_HEARING_AID:
                return BLUETOOTH;
            default:
                return -1;
        }
    }

    private static AudioDeviceInfo[] devices(AudioManager audio) {
        if (Build.VERSION.SDK_INT >= 31) {
            return audio.getAvailableCommunicationDevices().toArray(new AudioDeviceInfo[0]);
        }
        // Before 31 a Bluetooth headset that can take a call is listed as its SCO output.
        return audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS);
    }

    private static int available(AudioManager audio) {
        int bits = 1 << SPEAKER;
        for (AudioDeviceInfo device : devices(audio)) {
            int o = output(device.getType());
            if (o >= 0) bits |= 1 << o;
        }
        return bits;
    }

    private static int current(AudioManager audio) {
        if (Build.VERSION.SDK_INT >= 31) {
            AudioDeviceInfo device = audio.getCommunicationDevice();
            return device == null ? -1 : output(device.getType());
        }
        if (audio.isBluetoothScoOn()) return BLUETOOTH;
        if (audio.isSpeakerphoneOn()) return SPEAKER;
        int bits = available(audio);
        if ((bits & (1 << HEADSET)) != 0) return HEADSET;
        return (bits & (1 << EARPIECE)) != 0 ? EARPIECE : SPEAKER;
    }

    private static void apply(AudioManager audio, int output) {
        if (Build.VERSION.SDK_INT >= 31) {
            AudioDeviceInfo chosen = null;
            AudioDeviceInfo speaker = null;
            for (AudioDeviceInfo device : audio.getAvailableCommunicationDevices()) {
                int o = output(device.getType());
                if (o == output && chosen == null) chosen = device;
                if (o == SPEAKER) speaker = device;
            }
            // An output that went between C#'s polls: the loudspeaker, never the earpiece.
            if (chosen == null) chosen = speaker;
            if (chosen != null) audio.setCommunicationDevice(chosen);
            return;
        }
        if (output == BLUETOOTH) {
            audio.setSpeakerphoneOn(false);
            audio.startBluetoothSco();
            audio.setBluetoothScoOn(true);
        } else {
            stopSco(audio);
            // Off means the earpiece, or the headset while one is plugged in.
            audio.setSpeakerphoneOn(output == SPEAKER);
        }
    }

    private static void stopSco(AudioManager audio) {
        if (!audio.isBluetoothScoOn()) return;
        audio.setBluetoothScoOn(false);
        audio.stopBluetoothSco();
    }
}
