package in.vickyapp.carromguys.voice;

import android.content.Context;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import android.os.Build;

/**
 * The phone's audio set up for room voice, called from C# through JNI.
 *
 * <p>Communication mode is what turns on the device's own echo canceller, and in
 * it Android sends calls to the earpiece unless told otherwise. A carrom table is
 * on the desk or in both hands, never at an ear, so the call goes to the
 * loudspeaker, or to a headset when one is connected (wired, USB or Bluetooth).
 */
public final class CallAudio {
    private CallAudio() {}

    private static int savedMode = AudioManager.MODE_NORMAL;
    private static boolean entered;

    public static synchronized void enter(Context context) {
        AudioManager audio = (AudioManager) context.getSystemService(Context.AUDIO_SERVICE);
        if (audio == null || entered) return;
        savedMode = audio.getMode();
        audio.setMode(AudioManager.MODE_IN_COMMUNICATION);
        if (Build.VERSION.SDK_INT >= 31) {
            AudioDeviceInfo headset = null;
            AudioDeviceInfo speaker = null;
            for (AudioDeviceInfo device : audio.getAvailableCommunicationDevices()) {
                switch (device.getType()) {
                    case AudioDeviceInfo.TYPE_WIRED_HEADSET:
                    case AudioDeviceInfo.TYPE_WIRED_HEADPHONES:
                    case AudioDeviceInfo.TYPE_USB_HEADSET:
                    case AudioDeviceInfo.TYPE_BLUETOOTH_SCO:
                    case AudioDeviceInfo.TYPE_BLE_HEADSET:
                        if (headset == null) headset = device;
                        break;
                    case AudioDeviceInfo.TYPE_BUILTIN_SPEAKER:
                        speaker = device;
                        break;
                    default:
                        break;
                }
            }
            AudioDeviceInfo chosen = headset != null ? headset : speaker;
            if (chosen != null) audio.setCommunicationDevice(chosen);
        } else {
            audio.setSpeakerphoneOn(!audio.isWiredHeadsetOn() && !audio.isBluetoothScoOn());
        }
        entered = true;
    }

    public static synchronized void leave(Context context) {
        AudioManager audio = (AudioManager) context.getSystemService(Context.AUDIO_SERVICE);
        if (audio == null || !entered) return;
        if (Build.VERSION.SDK_INT >= 31) {
            audio.clearCommunicationDevice();
        } else {
            audio.setSpeakerphoneOn(false);
        }
        audio.setMode(savedMode);
        entered = false;
    }
}
