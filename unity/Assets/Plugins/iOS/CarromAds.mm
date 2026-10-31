// AdMob rewarded ads, Google's consent (UMP) and Apple's App Tracking
// Transparency prompt for the iPhone, with no Unity plugin: this file is the
// whole native side, as Ads.androidlib's AdsBridge.java is on Android. The C#
// side is Game/Services/Online/IosAdNetwork.cs, through [DllImport("__Internal")].
//
// Every call that waits for Google or Apple returns a call number at once and
// answers later; the C# side polls CarromAdsTake once a frame, as it does for
// Sign in with Apple, so no callback crosses into managed code. Answers are
// written on the main thread only (UIKit's, which on iOS is Unity's too), and
// each call answers exactly once, with one of the status words below. Nothing
// here throws back into Unity: an ad that fails costs a reward, never the game.
//
// The reward is not this file's business. The ad carries the server's ticket as
// server-side-verification custom data, AdMob tells the server when it was
// watched, and the server credits the wallet. "earned" only means the player
// sat through it.
//
// The SDKs arrive as Swift packages that Editor/IosBuild.cs adds to the Xcode
// project, and only when the build carries an AdMob app id; it defines
// CARROM_ADS_SDK=1 for UnityFramework then, so the SDK's headers are imported
// for certain (a header Xcode failed to provide is a build error, never a
// release that quietly shows no ads). Without it this file compiles to stubs:
// every call says "unavailable", and nothing of App Tracking Transparency is
// referenced, so a build with no ads has no tracking prompt and no purpose
// string for one. This is Objective-C++, so its #imports are not module
// imports and link nothing by themselves: IosBuild links
// AppTrackingTransparency (and JavaScriptCore, which the ads SDK's archive
// needs and does not autolink) into UnityFramework with the packages.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#include <string.h>

#if defined(CARROM_ADS_SDK) && CARROM_ADS_SDK
#define CARROM_ADS 1
#import <AppTrackingTransparency/AppTrackingTransparency.h>
#import <GoogleMobileAds/GoogleMobileAds.h>
#import <UserMessagingPlatform/UserMessagingPlatform.h>
#else
#define CARROM_ADS 0
#endif

extern "C" UIViewController* UnityGetGLViewController(void);

static NSString* const CarromAdsOk = @"ok";
static NSString* const CarromAdsEarned = @"earned";
static NSString* const CarromAdsDismissed = @"dismissed";
static NSString* const CarromAdsNoFill = @"no_fill";
static NSString* const CarromAdsNotReady = @"not_ready";
static NSString* const CarromAdsUnavailable = @"unavailable";
static NSString* const CarromAdsFailed = @"failed";

// Calls not yet answered, and answers not yet taken, by call number. Main thread only.
static NSMutableSet<NSNumber*>* carromAdsPending = nil;
static NSMutableDictionary<NSNumber*, NSString*>* carromAdsAnswers = nil;
static int carromAdsNextCall = 0;

static int CarromAdsBegin(void)
{
    if (carromAdsPending == nil)
    {
        carromAdsPending = [NSMutableSet set];
        carromAdsAnswers = [NSMutableDictionary dictionary];
    }
    // Never 0 or negative: the C# side reads those as "no call was made".
    carromAdsNextCall = carromAdsNextCall >= INT32_MAX - 1 ? 1 : carromAdsNextCall + 1;
    [carromAdsPending addObject:@(carromAdsNextCall)];
    return carromAdsNextCall;
}

// One field of an answer: tabs and line breaks would split it.
static NSString* CarromAdsField(NSString* text)
{
    if (text == nil) return @"";
    return [[text componentsSeparatedByCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@"\t\r\n"]] componentsJoinedByString:@" "];
}

// The call's answer, kept for CarromAdsTake. A second answer to the same call is dropped.
static void CarromAdsAnswer(int call, NSString* status, NSString* value, NSString* message)
{
    if (![NSThread isMainThread])
    {
        dispatch_async(dispatch_get_main_queue(), ^{
            CarromAdsAnswer(call, status, value, message);
        });
        return;
    }
    NSNumber* key = @(call);
    if (![carromAdsPending containsObject:key]) return;
    [carromAdsPending removeObject:key];
    carromAdsAnswers[key] = [NSString stringWithFormat:@"%@\t%@\t%@", status, CarromAdsField(value), CarromAdsField(message)];
}

// strdup: IL2CPP frees a returned string with free().
static const char* CarromAdsCopy(NSString* text)
{
    return text != nil ? strdup([text UTF8String]) : NULL;
}

static NSString* CarromAdsAppIdInPlist(void)
{
    id value = [[NSBundle mainBundle] objectForInfoDictionaryKey:@"GADApplicationIdentifier"];
    return [value isKindOfClass:[NSString class]] && [(NSString*)value length] > 0 ? (NSString*)value : nil;
}

#if CARROM_ADS

static NSString* CarromAdsString(const char* text)
{
    return text != NULL ? [NSString stringWithUTF8String:text] : nil;
}

static NSString* CarromAdsDescribe(NSError* error)
{
    return error == nil ? nil : [NSString stringWithFormat:@"%ld: %@", (long)error.code, error.localizedDescription];
}

// A loaded rewarded ad lives an hour at AdMob; one older than this is not shown.
static const NSTimeInterval CarromAdsLoadedLifetime = 55 * 60;
// The reward handler normally runs before the dismissal; a little grace keeps a late one
// from turning a watched ad into "closed early".
static const int64_t CarromAdsEarnedGraceNs = 400 * NSEC_PER_MSEC;

static BOOL carromAdsStarted = NO;
static NSMutableArray<dispatch_block_t>* carromAdsWaitingForStart = nil;
static GADRewardedAd* carromAdsLoaded = nil;
static NSString* carromAdsLoadedKey = nil;
static NSTimeInterval carromAdsLoadedAt = 0;
// The calls waiting on each load in flight, by unit, audience and personalisation.
static NSMutableDictionary<NSString*, NSMutableArray<NSNumber*>*>* carromAdsWaitingForLoad = nil;

static NSString* CarromAdsKey(NSString* unit, NSString* audience, BOOL personalised)
{
    return [NSString stringWithFormat:@"%@|%@|%@", unit, audience, personalised ? @"p" : @"npa"];
}

static BOOL CarromAdsFresh(void)
{
    return carromAdsLoaded != nil && [NSDate timeIntervalSinceReferenceDate] - carromAdsLoadedAt < CarromAdsLoadedLifetime;
}

static UIViewController* CarromAdsPresenter(void)
{
    UIViewController* top = UnityGetGLViewController();
    while (top.presentedViewController != nil && !top.presentedViewController.isBeingDismissed) top = top.presentedViewController;
    return top;
}

// Who the ads are for. Under 13 is child-directed (COPPA); 13 to 17 is under the age of
// consent. Neither is ever personalised: India's DPDP Act (s. 9(3)) bars targeted advertising
// at anyone under 18. An adult's ads are personalised only when the player allowed tracking
// (and Google's consent allows it in the EEA and UK); otherwise they are not, by both the
// publisher privacy state and the "npa" extra on the request. The age tags and
// ageRestrictedTreatment, which 13.x adds in their place, are both set, as on Android, so an
// SDK reading either way sees the same answer. The configuration is global: it is set before
// the SDK starts (start reads the child-directed and under-age tags) and again before each request.
static void CarromAdsConfigure(NSString* audience, BOOL personalised)
{
    GADRequestConfiguration* c = GADMobileAds.sharedInstance.requestConfiguration;
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    if ([audience isEqualToString:@"child"])
    {
        c.ageRestrictedTreatment = GADAgeRestrictedTreatmentChild;
        c.tagForChildDirectedTreatment = @YES;
        c.tagForUnderAgeOfConsent = @YES;
        c.publisherPrivacyPersonalizationState = GADPublisherPrivacyPersonalizationStateDisabled;
        c.maxAdContentRating = GADMaxAdContentRatingGeneral;
    }
    else if ([audience isEqualToString:@"teen"])
    {
        c.ageRestrictedTreatment = GADAgeRestrictedTreatmentTeen;
        c.tagForChildDirectedTreatment = @NO;
        c.tagForUnderAgeOfConsent = @YES;
        c.publisherPrivacyPersonalizationState = GADPublisherPrivacyPersonalizationStateDisabled;
        c.maxAdContentRating = GADMaxAdContentRatingTeen;
    }
    else
    {
        c.ageRestrictedTreatment = GADAgeRestrictedTreatmentUnspecified;
        c.tagForChildDirectedTreatment = nil;
        c.tagForUnderAgeOfConsent = nil;
        c.publisherPrivacyPersonalizationState =
            personalised ? GADPublisherPrivacyPersonalizationStateDefault : GADPublisherPrivacyPersonalizationStateDisabled;
        c.maxAdContentRating = nil;
    }
#pragma clang diagnostic pop
}

// The SDK starts here, not at launch: only the first ad request pays for its WebView, and
// the consent asked for just before has been given (GADDelayAppMeasurementInit in Info.plist).
static void CarromAdsStart(dispatch_block_t then)
{
    if (carromAdsStarted)
    {
        then();
        return;
    }
    if (carromAdsWaitingForStart != nil)
    {
        [carromAdsWaitingForStart addObject:[then copy]];
        return;
    }
    carromAdsWaitingForStart = [NSMutableArray arrayWithObject:[then copy]];
    [GADMobileAds.sharedInstance startWithCompletionHandler:^(__unused GADInitializationStatus* status) {
        dispatch_async(dispatch_get_main_queue(), ^{
            carromAdsStarted = YES;
            NSArray<dispatch_block_t>* waiting = carromAdsWaitingForStart;
            carromAdsWaitingForStart = nil;
            for (dispatch_block_t block in waiting) block();
        });
    }];
}

static void CarromAdsLoadFinished(NSString* key, NSString* status, NSString* value, NSString* message)
{
    NSArray<NSNumber*>* waiting = carromAdsWaitingForLoad[key];
    [carromAdsWaitingForLoad removeObjectForKey:key];
    for (NSNumber* call in waiting) CarromAdsAnswer(call.intValue, status, value, message);
}

// Answers a show once the ad is gone: "earned" when the reward handler ran, else "dismissed".
// Held strongly here, because the ad keeps its delegate weakly.
@interface CarromAdsShowing : NSObject <GADFullScreenContentDelegate>
@property(nonatomic) int call;
@property(nonatomic) BOOL earned;
@property(nonatomic, strong) GADRewardedAd* ad;
@end

static CarromAdsShowing* carromAdsShowing = nil;

@implementation CarromAdsShowing
- (void)finish:(NSString*)status value:(NSString*)value message:(NSString*)message
{
    CarromAdsAnswer(self.call, status, value, message);
    if (carromAdsShowing == self) carromAdsShowing = nil;
}

- (void)adDidDismissFullScreenContent:(__unused id<GADFullScreenPresentingAd>)ad
{
    if (self.earned)
    {
        [self finish:CarromAdsEarned value:nil message:nil];
        return;
    }
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, CarromAdsEarnedGraceNs), dispatch_get_main_queue(), ^{
        [self finish:self.earned ? CarromAdsEarned : CarromAdsDismissed value:nil message:nil];
    });
}

- (void)ad:(__unused id<GADFullScreenPresentingAd>)ad didFailToPresentFullScreenContentWithError:(NSError*)error
{
    [self finish:CarromAdsFailed value:[NSString stringWithFormat:@"%ld", (long)error.code] message:error.localizedDescription];
}
@end

// The App Tracking Transparency prompt asked for while the app was not active (behind
// Google's form as it closed, say) shows nothing and leaves the answer undetermined, so the
// request waits until the app is active.
static void CarromAdsWhenActive(dispatch_block_t then)
{
    if ([UIApplication sharedApplication].applicationState == UIApplicationStateActive)
    {
        then();
        return;
    }
    __block id observer = nil;
    observer = [[NSNotificationCenter defaultCenter] addObserverForName:UIApplicationDidBecomeActiveNotification
                                                                 object:nil
                                                                  queue:[NSOperationQueue mainQueue]
                                                             usingBlock:^(__unused NSNotification* note) {
                                                                 [[NSNotificationCenter defaultCenter] removeObserver:observer];
                                                                 observer = nil;
                                                                 then();
                                                             }];
}

#endif

extern "C" {

// 1 when the ads SDK is in this build and Info.plist names an AdMob app id.
int CarromAdsAvailable(void)
{
    return CARROM_ADS && CarromAdsAppIdInPlist() != nil ? 1 : 0;
}

// The AdMob app id Info.plist carries (GADApplicationIdentifier), or NULL without the SDK.
const char* CarromAdsAppId(void)
{
    return CarromAdsAvailable() ? CarromAdsCopy(CarromAdsAppIdInPlist()) : NULL;
}

// The answer to a call: "status\tvalue\tmessage" once it has one (the answer is then
// forgotten), NULL while it is still running.
const char* CarromAdsTake(int call)
{
    NSNumber* key = @(call);
    NSString* answer = carromAdsAnswers[key];
    if (answer != nil)
    {
        [carromAdsAnswers removeObjectForKey:key];
        return CarromAdsCopy(answer);
    }
    if ([carromAdsPending containsObject:key]) return NULL;
    return CarromAdsCopy([NSString stringWithFormat:@"%@\t\tno such call", CarromAdsFailed]);
}

// The C# side gave up waiting (a load past its time limit): a late answer is dropped.
void CarromAdsForget(int call)
{
    [carromAdsPending removeObject:@(call)];
    [carromAdsAnswers removeObjectForKey:@(call)];
}

// Brings Google's view of the player's consent up to date. With mayShowForm, Google's form
// shows when this player must answer it (the EEA and UK, the first time). Answers "ok" with
// "true" when ads may be requested. A failed update still answers from what the player chose
// before, as Google's own samples do.
int CarromAdsGatherConsent(int underAgeOfConsent, int mayShowForm)
{
    int call = CarromAdsBegin();
#if CARROM_ADS
    if (CarromAdsAvailable())
    {
        @try
        {
            UMPRequestParameters* parameters = [[UMPRequestParameters alloc] init];
            parameters.tagForUnderAgeOfConsent = underAgeOfConsent != 0;
            UMPConsentInformation* info = UMPConsentInformation.sharedInstance;
            [info requestConsentInfoUpdateWithParameters:parameters
                                       completionHandler:^(NSError* error) {
                                           NSString* may = info.canRequestAds ? @"true" : @"false";
                                           if (error != nil || mayShowForm == 0)
                                           {
                                               CarromAdsAnswer(call, CarromAdsOk, may, CarromAdsDescribe(error));
                                               return;
                                           }
                                           [UMPConsentForm loadAndPresentIfRequiredFromViewController:CarromAdsPresenter()
                                                                                   completionHandler:^(NSError* formError) {
                                                                                       CarromAdsAnswer(call, CarromAdsOk, info.canRequestAds ? @"true" : @"false",
                                                                                                       CarromAdsDescribe(formError));
                                                                                   }];
                                       }];
        }
        @catch (NSException* e)
        {
            CarromAdsAnswer(call, CarromAdsFailed, nil, e.reason);
        }
        return call;
    }
#else
    (void)underAgeOfConsent;
    (void)mayShowForm;
#endif
    CarromAdsAnswer(call, CarromAdsUnavailable, nil, @"no ads SDK in this build");
    return call;
}

// Whether Settings must offer "Privacy choices" (Google says so where the law asks for it).
int CarromAdsPrivacyOptionsRequired(void)
{
#if CARROM_ADS
    if (!CarromAdsAvailable()) return 0;
    return UMPConsentInformation.sharedInstance.privacyOptionsRequirementStatus == UMPPrivacyOptionsRequirementStatusRequired ? 1 : 0;
#else
    return 0;
#endif
}

// Google's privacy options form, where the player can change what they chose.
int CarromAdsShowPrivacyOptions(void)
{
    int call = CarromAdsBegin();
#if CARROM_ADS
    if (CarromAdsAvailable())
    {
        [UMPConsentForm presentPrivacyOptionsFormFromViewController:CarromAdsPresenter()
                                                  completionHandler:^(NSError* error) {
                                                      CarromAdsAnswer(call, error == nil ? CarromAdsOk : CarromAdsFailed, nil, CarromAdsDescribe(error));
                                                  }];
        return call;
    }
#endif
    CarromAdsAnswer(call, CarromAdsUnavailable, nil, @"no ads SDK in this build");
    return call;
}

// ATTrackingManagerAuthorizationStatus: 0 not determined, 1 restricted, 2 denied, 3 authorized;
// -1 in a build without ads, which never asks.
int CarromAdsTrackingStatus(void)
{
#if CARROM_ADS
    return (int)[ATTrackingManager trackingAuthorizationStatus];
#else
    return -1;
#endif
}

// Apple's tracking prompt; iOS shows it once per install, whatever is asked after. Answers
// "ok" with the status (as CarromAdsTrackingStatus) once the player has answered.
int CarromAdsRequestTracking(void)
{
    int call = CarromAdsBegin();
#if CARROM_ADS
    if (CarromAdsAvailable())
    {
        CarromAdsWhenActive(^{
            [ATTrackingManager requestTrackingAuthorizationWithCompletionHandler:^(ATTrackingManagerAuthorizationStatus status) {
                // Apple calls this on a queue of its own; the answer goes back on the main thread.
                CarromAdsAnswer(call, CarromAdsOk, [NSString stringWithFormat:@"%ld", (long)status], nil);
            }];
        });
        return call;
    }
#endif
    CarromAdsAnswer(call, CarromAdsUnavailable, nil, @"no ads SDK in this build");
    return call;
}

// True when an ad for this unit, audience and personalisation is loaded and fresh.
int CarromAdsIsLoaded(const char* unit, const char* audience, int personalised)
{
#if CARROM_ADS
    if (unit == NULL || audience == NULL) return 0;
    NSString* key = CarromAdsKey(CarromAdsString(unit), CarromAdsString(audience), personalised != 0);
    return CarromAdsFresh() && [key isEqualToString:carromAdsLoadedKey] ? 1 : 0;
#else
    (void)unit;
    (void)audience;
    (void)personalised;
    return 0;
#endif
}

// Loads one rewarded ad for the audience ("child", "teen" or "adult", from the account's age
// bracket), personalised or not. Asking again while a load runs waits for that load.
int CarromAdsLoad(const char* unit, const char* audience, int personalised)
{
    int call = CarromAdsBegin();
#if CARROM_ADS
    if (CarromAdsAvailable() && unit != NULL && audience != NULL)
    {
        NSString* unitId = CarromAdsString(unit);
        NSString* who = CarromAdsString(audience);
        BOOL personal = personalised != 0;
        NSString* key = CarromAdsKey(unitId, who, personal);
        if (CarromAdsFresh() && [key isEqualToString:carromAdsLoadedKey])
        {
            CarromAdsAnswer(call, CarromAdsOk, nil, nil);
            return call;
        }
        if (carromAdsWaitingForLoad == nil) carromAdsWaitingForLoad = [NSMutableDictionary dictionary];
        NSMutableArray<NSNumber*>* waiting = carromAdsWaitingForLoad[key];
        if (waiting != nil)
        {
            [waiting addObject:@(call)];
            return call;
        }
        carromAdsWaitingForLoad[key] = [NSMutableArray arrayWithObject:@(call)];
        @try
        {
            // Before the SDK starts too: a child's first ad must not start it without the tags.
            CarromAdsConfigure(who, personal);
            CarromAdsStart(^{
                @try
                {
                    // Again just before this request: another audience's load may have set its own since.
                    CarromAdsConfigure(who, personal);
                    GADRequest* request = [GADRequest request];
                    if (!personal)
                    {
                        GADExtras* extras = [[GADExtras alloc] init];
                        extras.additionalParameters = @{ @"npa" : @"1" };
                        [request registerAdNetworkExtras:extras];
                    }
                    [GADRewardedAd loadWithAdUnitID:unitId
                                            request:request
                                  completionHandler:^(GADRewardedAd* ad, NSError* error) {
                                      dispatch_block_t done = ^{
                                          if (ad != nil)
                                          {
                                              carromAdsLoaded = ad;
                                              carromAdsLoadedKey = key;
                                              carromAdsLoadedAt = [NSDate timeIntervalSinceReferenceDate];
                                              CarromAdsLoadFinished(key, CarromAdsOk, nil, nil);
                                              return;
                                          }
                                          BOOL noFill = error != nil && [error.domain isEqualToString:GADErrorDomain] && error.code == GADErrorNoFill;
                                          CarromAdsLoadFinished(key, noFill ? CarromAdsNoFill : CarromAdsFailed,
                                                                [NSString stringWithFormat:@"%ld", (long)error.code], error.localizedDescription);
                                      };
                                      if ([NSThread isMainThread]) done();
                                      else dispatch_async(dispatch_get_main_queue(), done);
                                  }];
                }
                @catch (NSException* e)
                {
                    CarromAdsLoadFinished(key, CarromAdsFailed, nil, e.reason);
                }
            });
        }
        @catch (NSException* e)
        {
            // Answers every call waiting on this load, not just this one, or they wait for ever.
            CarromAdsLoadFinished(key, CarromAdsFailed, nil, e.reason);
        }
        return call;
    }
#else
    (void)unit;
    (void)audience;
    (void)personalised;
#endif
    CarromAdsAnswer(call, CarromAdsUnavailable, nil, @"no ads SDK in this build");
    return call;
}

// Shows the loaded ad with AdMob's server-side verification: userId and customData (the
// server's ticket) come back to the server in AdMob's callback. Answers "earned" when the
// player watched to the reward and closed the ad, "dismissed" when they closed it early,
// "not_ready" when no fresh ad is loaded. An ad shows once.
int CarromAdsShow(const char* userId, const char* customData)
{
    int call = CarromAdsBegin();
#if CARROM_ADS
    if (CarromAdsAvailable())
    {
        GADRewardedAd* ad = CarromAdsFresh() ? carromAdsLoaded : nil;
        carromAdsLoaded = nil;
        carromAdsLoadedKey = nil;
        if (ad == nil)
        {
            CarromAdsAnswer(call, CarromAdsNotReady, nil, @"no ad loaded");
            return call;
        }
        @try
        {
            GADServerSideVerificationOptions* ssv = [[GADServerSideVerificationOptions alloc] init];
            ssv.userIdentifier = CarromAdsString(userId);
            ssv.customRewardString = CarromAdsString(customData);
            ad.serverSideVerificationOptions = ssv;
            UIViewController* presenter = CarromAdsPresenter();
            NSError* cannot = nil;
            if (![ad canPresentFromRootViewController:presenter error:&cannot])
            {
                CarromAdsAnswer(call, CarromAdsFailed, [NSString stringWithFormat:@"%ld", (long)cannot.code], cannot.localizedDescription);
                return call;
            }
            CarromAdsShowing* showing = [[CarromAdsShowing alloc] init];
            showing.call = call;
            showing.ad = ad;
            carromAdsShowing = showing;
            ad.fullScreenContentDelegate = showing;
            [ad presentFromRootViewController:presenter
                     userDidEarnRewardHandler:^{
                         showing.earned = YES;
                     }];
        }
        @catch (NSException* e)
        {
            CarromAdsAnswer(call, CarromAdsFailed, nil, e.reason);
        }
        return call;
    }
#else
    (void)userId;
    (void)customData;
#endif
    CarromAdsAnswer(call, CarromAdsUnavailable, nil, @"no ads SDK in this build");
    return call;
}

}
