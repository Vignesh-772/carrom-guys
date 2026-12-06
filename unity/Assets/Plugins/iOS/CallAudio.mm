// The iPhone's audio session for room voice, called from C# (LiveKitVoiceLink's
// CallAudio). The iOS twin of Voice.androidlib's CallAudio.java.
//
// LiveKit sets the session up for a call with "default to speaker", but WebRTC's
// audio module configures it again from its own settings once audio starts
// (RTCAudioSessionConfiguration's webRTCConfiguration), and those leave the option
// out: every call went to the earpiece. So those settings are rewritten here,
// before LiveKit starts, and again on every change of output. Should that miss
// (a LiveKit whose WebRTC has no such settings), the twice-a-second poll still
// moves a room that lands on the earpiece back to the player's pick.
//
// Putting the game's own session back after a room is IosNative.AfterCall's
// (CarromNative.mm): leaving here only lets go of the output this file chose.
//
// Outputs are numbered as C#'s AudioOutput: 0 speaker, 1 earpiece, 2 wired or USB
// headset, 3 Bluetooth.
#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>
#import <objc/message.h>
#import <objc/runtime.h>
#include <string.h>

namespace
{
    const int Speaker = 0;
    const int Earpiece = 1;
    const int Headset = 2;
    const int Bluetooth = 3;

    bool entered;
    /// The output Apply last chose: the speaker until the player picks another.
    int picked = Speaker;
    /// The output State last saw playing, so a move onto the earpiece is answered once.
    int lastPlaying = -1;

    AVAudioSessionCategoryOptions OptionsFor(int output)
    {
        // AllowBluetooth is AllowBluetoothHFP from the iOS 26 SDK on; the old name builds with both.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
        AVAudioSessionCategoryOptions options = AVAudioSessionCategoryOptionAllowBluetooth | AVAudioSessionCategoryOptionAllowBluetoothA2DP;
#pragma clang diagnostic pop
        // Without it a play-and-record session plays from the earpiece: right for a phone
        // at an ear, wrong for a board on the table.
        if (output != Earpiece) options |= AVAudioSessionCategoryOptionDefaultToSpeaker;
        return options;
    }

    /// WebRTC's session configuration class, inside LiveKit's static library. A WebRTC build
    /// may prefix its Objective-C classes (RTC_OBJC_PREFIX: LiveKit's Swift SDK has
    /// LKRTCAudioSessionConfiguration), so any class whose name ends the same way will do.
    /// Looked for once: the class list is long. Names are compared with class_getName, which
    /// sends the classes no message, so none of them is initialised by the search.
    Class WebRtcConfiguration()
    {
        static Class found = nil;
        static bool looked = false;
        if (looked) return found;
        looked = true;
        found = NSClassFromString(@"RTCAudioSessionConfiguration");
        if (found == nil)
        {
            const char* suffix = "RTCAudioSessionConfiguration";
            size_t length = strlen(suffix);
            unsigned int count = 0;
            Class* classes = objc_copyClassList(&count);
            for (unsigned int i = 0; i < count && found == nil; i++)
            {
                const char* name = class_getName(classes[i]);
                size_t n = strlen(name);
                if (n >= length && strcmp(name + n - length, suffix) == 0) found = classes[i];
            }
            free(classes);
        }
        if (found == nil)
            NSLog(@"[carrom] call audio: WebRTC's session configuration was not found; the speaker rests on the override");
        return found;
    }

    /// WebRTC's own idea of the session. Reached by name, so a LiveKit without it only loses
    /// this part of the fix, not the build. Every selector is checked first: Unity's Xcode
    /// project builds without Objective-C exceptions, so an unknown one could not be caught.
    void TellWebRtc(AVAudioSessionCategoryOptions options)
    {
        Class type = WebRtcConfiguration();
        SEL get = NSSelectorFromString(@"webRTCConfiguration");
        SEL set = NSSelectorFromString(@"setWebRTCConfiguration:");
        SEL setCategory = NSSelectorFromString(@"setCategory:");
        SEL setMode = NSSelectorFromString(@"setMode:");
        SEL setOptions = NSSelectorFromString(@"setCategoryOptions:");
        if (type == nil || ![type respondsToSelector:get] || ![type respondsToSelector:set]) return;
        id config = ((id (*)(id, SEL))objc_msgSend)(type, get);
        if (config == nil || ![config respondsToSelector:setCategory] || ![config respondsToSelector:setMode] ||
            ![config respondsToSelector:setOptions])
        {
            NSLog(@"[carrom] call audio: WebRTC's session configuration is not the one this was written for");
            return;
        }
        ((void (*)(id, SEL, NSString*))objc_msgSend)(config, setCategory, AVAudioSessionCategoryPlayAndRecord);
        ((void (*)(id, SEL, NSString*))objc_msgSend)(config, setMode, AVAudioSessionModeVoiceChat);
        ((void (*)(id, SEL, AVAudioSessionCategoryOptions))objc_msgSend)(config, setOptions, options);
        ((void (*)(id, SEL, id))objc_msgSend)(type, set, config);
    }

    int OutputOf(NSString* port)
    {
        if ([port isEqualToString:AVAudioSessionPortBuiltInSpeaker]) return Speaker;
        if ([port isEqualToString:AVAudioSessionPortBuiltInReceiver]) return Earpiece;
        if ([port isEqualToString:AVAudioSessionPortHeadphones] || [port isEqualToString:AVAudioSessionPortHeadsetMic] ||
            [port isEqualToString:AVAudioSessionPortUSBAudio])
            return Headset;
        if ([port isEqualToString:AVAudioSessionPortBluetoothHFP] || [port isEqualToString:AVAudioSessionPortBluetoothA2DP] ||
            [port isEqualToString:AVAudioSessionPortBluetoothLE])
            return Bluetooth;
        // AirPlay, CarPlay, HDMI: the system's own pick, not one of ours.
        return -1;
    }

    /// The microphone that goes with an output; for headsets the output follows the input.
    AVAudioSessionPortDescription* InputFor(AVAudioSession* session, int output)
    {
        for (AVAudioSessionPortDescription* port in session.availableInputs)
        {
            bool builtIn = [port.portType isEqualToString:AVAudioSessionPortBuiltInMic];
            if ((output == Speaker || output == Earpiece) ? builtIn : OutputOf(port.portType) == output) return port;
        }
        return nil;
    }

    void Apply(int output)
    {
        picked = output;
        AVAudioSession* session = [AVAudioSession sharedInstance];
        AVAudioSessionCategoryOptions options = OptionsFor(output);
        TellWebRtc(options);
        NSError* error = nil;
        if (![session.category isEqualToString:AVAudioSessionCategoryPlayAndRecord] || ![session.mode isEqualToString:AVAudioSessionModeVoiceChat] ||
            session.categoryOptions != options)
        {
            if (![session setCategory:AVAudioSessionCategoryPlayAndRecord mode:AVAudioSessionModeVoiceChat options:options error:&error])
                NSLog(@"[carrom] call audio: category: %@", error.localizedDescription);
        }
        error = nil;
        if (![session setPreferredInput:InputFor(session, output) error:&error])
            NSLog(@"[carrom] call audio: input: %@", error.localizedDescription);
        // The speaker even with headphones in, when that is the player's pick. iOS drops the
        // override by itself at the next change of route (a headset plugged in, say).
        error = nil;
        AVAudioSessionPortOverride port = output == Speaker ? AVAudioSessionPortOverrideSpeaker : AVAudioSessionPortOverrideNone;
        if (![session overrideOutputAudioPort:port error:&error])
            NSLog(@"[carrom] call audio: override: %@", error.localizedDescription);
    }
}

extern "C" {

/// Before LiveKit's PlatformAudio: from here on WebRTC configures the session our way.
void CarromCallAudio_Enter()
{
    entered = true;
    picked = Speaker;
    lastPlaying = -1;
    TellWebRtc(OptionsFor(Speaker));
}

/// After LiveKit's PlatformAudio has gone: the speaker override and the chosen microphone
/// are this file's, and would outlive the room in the session the game gets back.
void CarromCallAudio_Leave()
{
    if (!entered) return;
    entered = false;
    AVAudioSession* session = [AVAudioSession sharedInstance];
    NSError* error = nil;
    [session overrideOutputAudioPort:AVAudioSessionPortOverrideNone error:&error];
    error = nil;
    [session setPreferredInput:nil error:&error];
}

void CarromCallAudio_Route(int output)
{
    if (entered) Apply(output);
}

/// Bits 0–3 the outputs this phone has, bits 8–11 the one playing plus one (0 when none of
/// ours). Bit 16, a phone call holding the audio, is Android's; iOS interrupts instead.
int CarromCallAudio_State()
{
    if (!entered) return 0;
    AVAudioSession* session = [AVAudioSession sharedInstance];
    int bits = 1 << Speaker;
    if (UIDevice.currentDevice.userInterfaceIdiom == UIUserInterfaceIdiomPhone) bits |= 1 << Earpiece;
    for (AVAudioSessionPortDescription* port in session.availableInputs)
    {
        int o = OutputOf(port.portType);
        if (o == Headset || o == Bluetooth) bits |= 1 << o;
    }
    int playing = -1;
    for (AVAudioSessionPortDescription* port in session.currentRoute.outputs)
    {
        int o = OutputOf(port.portType);
        if (o < 0) continue;
        bits |= 1 << o;
        if (playing < 0) playing = o;
    }
    // The earpiece only when it is the pick. Anything that sets the session up again (WebRTC
    // as the mic starts, an interruption ending) can drop the speaker option or its override,
    // and iOS then plays a call from the earpiece. RoomVoice sends a route only when outputs
    // come or go, so the pick is put back here, once per move onto the earpiece: a failure
    // is not retried twice a second.
    if (playing == Earpiece && picked != Earpiece && lastPlaying != Earpiece) Apply(picked);
    lastPlaying = playing;
    return bits | ((playing + 1) << 8);
}

}
