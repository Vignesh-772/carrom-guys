// The few iPhone APIs the game calls itself, through [DllImport("__Internal")]
// in Game/Services/IosNative.cs. Unity compiles this into UnityFramework.
// Everything is called on Unity's main thread, which on iOS is UIKit's.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <AVFoundation/AVFoundation.h>
#import <AuthenticationServices/AuthenticationServices.h>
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

// Sign in with Apple (docs/api.md). One request at a time; its delegate and
// controller are held here until Apple answers, because the controller keeps
// its delegate weakly. The C# side (Game/Services/AppleSignIn.cs) polls the
// state once a frame, so no callback crosses into managed code. State:
// 0 idle, 1 running, 2 answered with a credential, 3 failed (an
// ASAuthorizationError code, 1001 when the player closed the sheet).
static int carromAppleState = 0;
static NSString* carromAppleToken = nil;
static NSString* carromAppleCode = nil;
static NSString* carromAppleMessage = nil;
static long carromAppleError = -1;

@interface CarromAppleSignIn : NSObject <ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding>
@end

static CarromAppleSignIn* carromAppleDelegate = nil;
static ASAuthorizationController* carromAppleController = nil;

static void CarromAppleFinish(int state, long error, NSString* message)
{
    carromAppleError = error;
    carromAppleMessage = message;
    carromAppleState = state;
    // The controller is still inside its call to the delegate: the block keeps both alive
    // until this turn of the run loop is over, so neither is freed under its own feet.
    ASAuthorizationController* controller = carromAppleController;
    CarromAppleSignIn* delegate = carromAppleDelegate;
    carromAppleController = nil;
    carromAppleDelegate = nil;
    dispatch_async(dispatch_get_main_queue(), ^{
        (void)controller;
        (void)delegate;
    });
}

// Apple's answer, applied on the main thread, which is where the C# side reads the state
// (Unity's main thread is UIKit's): the globals are never written while it reads them.
// AuthenticationServices answers on the main thread today; this does not rely on it. Only
// the request still running may answer: one abandoned (CarromAppleSignInReset) says nothing,
// so a late answer can never pass for a newer request's, whose nonce it would not carry.
static void CarromAppleAnswer(CarromAppleSignIn* from, int state, long error, NSString* message, NSString* token, NSString* code)
{
    if (![NSThread isMainThread])
    {
        dispatch_async(dispatch_get_main_queue(), ^{
            CarromAppleAnswer(from, state, error, message, token, code);
        });
        return;
    }
    if (from != carromAppleDelegate) return;
    carromAppleToken = token;
    carromAppleCode = code;
    CarromAppleFinish(state, error, message);
}

@implementation CarromAppleSignIn
- (void)authorizationController:(ASAuthorizationController*)controller didCompleteWithAuthorization:(ASAuthorization*)authorization
{
    id credential = authorization.credential;
    if (![credential isKindOfClass:[ASAuthorizationAppleIDCredential class]])
    {
        CarromAppleAnswer(self, 3, -1, @"not an Apple ID credential", nil, nil);
        return;
    }
    ASAuthorizationAppleIDCredential* apple = (ASAuthorizationAppleIDCredential*)credential;
    NSString* token = apple.identityToken != nil ? [[NSString alloc] initWithData:apple.identityToken encoding:NSUTF8StringEncoding] : nil;
    NSString* code = apple.authorizationCode != nil ? [[NSString alloc] initWithData:apple.authorizationCode encoding:NSUTF8StringEncoding] : nil;
    if (token == nil)
        CarromAppleAnswer(self, 3, -1, @"Apple sent no identity token", nil, nil);
    else
        CarromAppleAnswer(self, 2, -1, nil, token, code);
}

- (void)authorizationController:(ASAuthorizationController*)controller didCompleteWithError:(NSError*)error
{
    CarromAppleAnswer(self, 3, (long)error.code, error.localizedDescription, nil, nil);
}

- (ASPresentationAnchor)presentationAnchorForAuthorizationController:(ASAuthorizationController*)controller
{
    UIViewController* root = UnityGetGLViewController();
    if (root.view.window != nil) return root.view.window;
    for (UIScene* scene in [UIApplication sharedApplication].connectedScenes)
        if ([scene isKindOfClass:[UIWindowScene class]])
            for (UIWindow* window in ((UIWindowScene*)scene).windows)
                if (window.isKeyWindow) return window;
    return [[UIWindow alloc] init];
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

// Shows Apple's sheet for an Apple ID with no scopes: the game asks for
// neither the name nor the email. hashedNonce is the lowercase hex SHA-256 of
// the raw nonce the server will be sent.
void CarromAppleSignInStart(const char* hashedNonce)
{
    if (carromAppleState == 1) return;
    carromAppleToken = nil;
    carromAppleCode = nil;
    carromAppleMessage = nil;
    carromAppleError = -1;
    carromAppleState = 1;
    ASAuthorizationAppleIDRequest* request = [[[ASAuthorizationAppleIDProvider alloc] init] createRequest];
    request.requestedScopes = @[];
    request.nonce = hashedNonce != NULL ? [NSString stringWithUTF8String:hashedNonce] : nil;
    carromAppleDelegate = [[CarromAppleSignIn alloc] init];
    carromAppleController = [[ASAuthorizationController alloc] initWithAuthorizationRequests:@[ request ]];
    carromAppleController.delegate = carromAppleDelegate;
    carromAppleController.presentationContextProvider = carromAppleDelegate;
    [carromAppleController performRequests];
}

int CarromAppleSignInState(void)
{
    return carromAppleState;
}

// strdup: IL2CPP frees a returned string with free().
static const char* CarromCopy(NSString* text)
{
    return text != nil ? strdup([text UTF8String]) : NULL;
}

const char* CarromAppleSignInToken(void)
{
    return CarromCopy(carromAppleToken);
}

const char* CarromAppleSignInCode(void)
{
    return CarromCopy(carromAppleCode);
}

const char* CarromAppleSignInMessage(void)
{
    return CarromCopy(carromAppleMessage);
}

int CarromAppleSignInError(void)
{
    return (int)carromAppleError;
}

// The answer has been read (or abandoned): forget it, token included.
void CarromAppleSignInReset(void)
{
    carromAppleToken = nil;
    carromAppleCode = nil;
    carromAppleMessage = nil;
    carromAppleError = -1;
    if (carromAppleState != 1) carromAppleState = 0;
    else
    {
        // Abandoned while Apple's sheet is still up: a late answer is dropped.
        carromAppleController.delegate = nil;
        carromAppleController = nil;
        carromAppleDelegate = nil;
        carromAppleState = 0;
    }
}

// The game's own audio session after a voice call: LiveKit leaves it in
// PlayAndRecord/VoiceChat (the phone-call route and volume). Ambient is what
// Unity starts in when it does not mute other apps' audio.
void CarromRestoreGameAudio(void)
{
    AVAudioSession* session = [AVAudioSession sharedInstance];
    NSError* error = nil;
    // The mode too: a voice-chat mode left behind keeps the call's processing and volume.
    if (![session setCategory:AVAudioSessionCategoryAmbient mode:AVAudioSessionModeDefault options:0 error:&error])
        NSLog(@"Carrom: could not restore the audio session: %@", error.localizedDescription);
    [session setActive:YES error:nil];
}

}
