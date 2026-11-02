// The iPhone's audio session for room voice, called from C# (LiveKitVoiceLink's
// CallAudio). The iOS twin of Voice.androidlib's CallAudio.java.
//
// LiveKit sets the session up for a call with "default to speaker", but WebRTC's
// audio module configures it again from its own settings once audio starts
// (RTCAudioSessionConfiguration's webRTCConfiguration), and those leave the option
// out: every call went to the earpiece. So those settings are rewritten here,
// before LiveKit starts, and again on every change of output.
//
// Putting the game's own session back after a room is IosNative.AfterCall's
// (CarromNative.mm): leaving here only lets go of the output this file chose.
//
// Outputs are numbered as C#'s AudioOutput: 0 speaker, 1 earpiece, 2 wired or USB
// headset, 3 Bluetooth.
#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>
#import <objc/message.h>

namespace
{
    const int Speaker = 0;
    const int Earpiece = 1;
    const int Headset = 2;
    const int Bluetooth = 3;

    bool entered;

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

    /// WebRTC's own idea of the session, inside LiveKit's static library. Reached by name, so
    /// a LiveKit without it (or with the class renamed) only loses this fix, not the build.
    /// Every selector is checked first: Unity's Xcode project builds without Objective-C
    /// exceptions, so an unknown one could not be caught.
    void TellWebRtc(AVAudioSessionCategoryOptions options)
    {
        Class type = NSClassFromString(@"RTCAudioSessionConfiguration");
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
    return bits | ((playing + 1) << 8);
}

}
