// The few iPhone APIs the game calls itself, through [DllImport("__Internal")]
// in Game/Services/IosNative.cs. Unity compiles this into UnityFramework.
// Everything is called on Unity's main thread, which on iOS is UIKit's.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#include <string.h>

extern "C" UIViewController* UnityGetGLViewController(void);

// Set when the app goes to the background, cleared when read. Unity reports
// OnApplicationPause for a pulled-down notification centre or a permission
// alert too; only a real trip to the background breaks LiveKit's audio on
// iOS, so room voice reconnects only after one of those.
static volatile int carromBackgrounded = 0;

@interface CarromNativeHooks : NSObject
@end

@implementation CarromNativeHooks
+ (void)load
{
    // Unity's app runs in a UIScene, whose own notification is the dependable one;
    // the application-wide one is watched too, for whichever UIKit posts.
    for (NSNotificationName name in @[ UISceneDidEnterBackgroundNotification, UIApplicationDidEnterBackgroundNotification ])
        [[NSNotificationCenter defaultCenter] addObserverForName:name
                                                          object:nil
                                                           queue:nil
                                                      usingBlock:^(__unused NSNotification* note) { carromBackgrounded = 1; }];
}
@end

extern "C" {

// CFBundleVersion: the build number the server's version gate compares
// (tool/unity.sh ios BUILD writes it). strdup because IL2CPP frees a returned
// string with free().
const char* CarromBundleVersion(void)
{
    NSString* version = [[NSBundle mainBundle] objectForInfoDictionaryKey:@"CFBundleVersion"];
    return version != nil ? strdup([version UTF8String]) : NULL;
}

// A tap of the Taptic Engine scaled to an impact's strength (0–1), as
// Android's amplitude-scaled vibration is.
void CarromImpact(float strength)
{
    static UIImpactFeedbackGenerator* light;
    static UIImpactFeedbackGenerator* medium;
    static UIImpactFeedbackGenerator* heavy;
    if (light == nil)
    {
        light = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleLight];
        medium = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
        heavy = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleHeavy];
    }
    UIImpactFeedbackGenerator* generator = strength > 0.66f ? heavy : strength > 0.33f ? medium : light;
    [generator impactOccurredWithIntensity:MAX(0.2, MIN(1.0, strength))];
}

// The system share sheet with the room invite.
void CarromShare(const char* text)
{
    if (text == NULL) return;
    UIViewController* root = UnityGetGLViewController();
    if (root == nil) return;
    NSString* invite = [NSString stringWithUTF8String:text];
    UIActivityViewController* sheet = [[UIActivityViewController alloc] initWithActivityItems:@[ invite ] applicationActivities:nil];
    // On an iPad (where an iPhone app can also run) the sheet is a popover and needs an anchor.
    sheet.popoverPresentationController.sourceView = root.view;
    sheet.popoverPresentationController.sourceRect = CGRectMake(CGRectGetMidX(root.view.bounds), CGRectGetMaxY(root.view.bounds) - 1, 1, 1);
    [root presentViewController:sheet animated:YES completion:nil];
}

// The microphone permission: 1 allowed, 0 refused, -1 not asked yet. Asked
// here rather than through Application.RequestUserAuthorization, which Unity
// compiles to "denied" unless a script uses its Microphone class
// (UNITY_USES_MICROPHONE), and room voice records through LiveKit instead.
int CarromMicrophonePermission(void)
{
    if (@available(iOS 17.0, *))
    {
        switch ([AVAudioApplication sharedInstance].recordPermission)
        {
            case AVAudioApplicationRecordPermissionGranted: return 1;
            case AVAudioApplicationRecordPermissionDenied: return 0;
            default: return -1;
        }
    }
    switch ([AVAudioSession sharedInstance].recordPermission)
    {
        case AVAudioSessionRecordPermissionGranted: return 1;
        case AVAudioSessionRecordPermissionDenied: return 0;
        default: return -1;
    }
}

// Shows iOS's microphone alert (once per install); CarromMicrophonePermission
// reads the answer once the player gives it.
void CarromRequestMicrophonePermission(void)
{
    if (@available(iOS 17.0, *))
        [AVAudioApplication requestRecordPermissionWithCompletionHandler:^(__unused BOOL granted) {}];
    else
        [[AVAudioSession sharedInstance] requestRecordPermission:^(__unused BOOL granted) {}];
}

// 1 once if the app has been in the background since the last call.
int CarromTakeBackgrounded(void)
{
    int was = carromBackgrounded;
    carromBackgrounded = 0;
    return was;
}

// The game's own audio session after a voice call: LiveKit leaves it in
// PlayAndRecord/VoiceChat (the phone-call route and volume). Ambient is what
// Unity starts in when it does not mute other apps' audio.
void CarromRestoreGameAudio(void)
{
    AVAudioSession* session = [AVAudioSession sharedInstance];
    NSError* error = nil;
    if (![session setCategory:AVAudioSessionCategoryAmbient error:&error])
        NSLog(@"Carrom: could not restore the audio session: %@", error.localizedDescription);
    [session setActive:YES error:nil];
}

}
