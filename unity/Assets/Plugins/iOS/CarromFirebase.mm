// Firebase Analytics, Crashlytics and Remote Config for the iPhone, with no
// Firebase Unity SDK: this file is the whole native side, as
// Telemetry.androidlib's TelemetryBridge.java and RemoteConfig.androidlib's
// RemoteConfigBridge.java are on Android. The C# sides are
// Game/Telemetry/IosTelemetrySink.cs and ClientConfigLoader's IosRemoteConfig,
// through [DllImport("__Internal")].
//
// Telemetry crosses as the same JSON batch TelemetryBridge.apply reads
// (TelemetryBatch.cs documents it), one call a frame. Remote Config answers
// twice, as on Android (what the last fetch activated, then a fetch), and the
// C# side polls for the answers once a frame, so no callback crosses into
// managed code. Nothing here throws back into Unity: telemetry is decoration,
// and a failure costs only the operation that failed. Unity's Xcode project
// compiles without Objective-C exceptions, so nothing here may @try either:
// what could raise (FIRApp configured twice, or without its plist) is checked
// first instead.
//
// Firebase starts from GoogleService-Info.plist, which Editor/IosBuild.cs
// copies into the app bundle from Assets/, as early as this file can see the
// app: when UIKit says it has finished launching, before Unity runs any C#.
// A crash in the engine's own start-up is then still reported. The C# side
// asks again (CarromFirebaseAvailable), which is a no-op once it is up.
//
// The SDKs arrive as Swift packages that IosBuild adds to the Xcode project; it
// defines CARROM_FIREBASE_SDK=1 for UnityFramework with them, so the headers
// are imported for certain (a header Xcode failed to provide is a build error,
// never a release that quietly reports nothing). Without it this file compiles
// to stubs that say Firebase is not there, and the game installs no sink, as in
// the editor. Analytics is FirebaseAnalyticsCore: no advertising identifier,
// no AdSupport, nothing for App Tracking Transparency.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#include <os/lock.h>
#include <string.h>
#include <sys/sysctl.h>
#include <sys/time.h>
#include <unistd.h>

#if defined(CARROM_FIREBASE_SDK) && CARROM_FIREBASE_SDK
#define CARROM_FIREBASE 1
#import <FirebaseCore/FirebaseCore.h>
#import <FirebaseAnalytics/FirebaseAnalytics.h>
#import <FirebaseCrashlytics/FirebaseCrashlytics.h>
#import <FirebaseRemoteConfig/FirebaseRemoteConfig.h>
#else
#define CARROM_FIREBASE 0
#endif

// strdup: IL2CPP frees a returned string with free().
static const char* CarromFirebaseCopy(NSString* text)
{
    return text != nil ? strdup([text UTF8String]) : NULL;
}

// Remote Config's answers not yet taken by the C# side, oldest first: "v\t" and a JSON object
// of the published values, or "e\t" and why there are none. Behind a lock, not @synchronized
// (which needs Objective-C exceptions): Firebase may answer on a queue of its own.
static NSMutableArray<NSString*>* carromRemoteConfigAnswers = nil;
static os_unfair_lock carromRemoteConfigLock = OS_UNFAIR_LOCK_INIT;

// Milliseconds since iOS started this process: the time before Unity existed included.
// sysctl's process start time, not boot time, so no required-reason API is reached.
static long long CarromProcessUptimeMs(void)
{
    struct kinfo_proc info;
    size_t size = sizeof(info);
    int mib[4] = { CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid() };
    if (sysctl(mib, 4, &info, &size, NULL, 0) != 0 || size == 0) return -1;
    struct timeval start = info.kp_proc.p_starttime;
    struct timeval now;
    gettimeofday(&now, NULL);
    long long ms = (long long)(now.tv_sec - start.tv_sec) * 1000LL + (now.tv_usec - start.tv_usec) / 1000;
    return ms >= 0 ? ms : -1;
}

#if CARROM_FIREBASE

static void CarromRemoteConfigAnswer(NSString* kind, NSString* text)
{
    NSString* answer = [NSString stringWithFormat:@"%@\t%@", kind, text ?: @""];
    os_unfair_lock_lock(&carromRemoteConfigLock);
    if (carromRemoteConfigAnswers == nil) carromRemoteConfigAnswers = [NSMutableArray array];
    [carromRemoteConfigAnswers addObject:answer];
    os_unfair_lock_unlock(&carromRemoteConfigLock);
}

// Firebase, started from the app bundle's GoogleService-Info.plist. Main thread: FIRApp is
// configured once, and a second configure raises. False when the plist is missing (an export
// that did not copy it), and then nothing of Firebase is ever called.
static BOOL CarromFirebaseEnsure(void)
{
    if ([FIRApp defaultApp] != nil) return YES;
    if (![NSThread isMainThread]) return NO;
    FIROptions* options = [FIROptions defaultOptions];
    if (options == nil)
    {
        static BOOL warned = NO;
        if (!warned) NSLog(@"[carrom] GoogleService-Info.plist is not in the app: no Analytics, Crashlytics or Remote Config");
        warned = YES;
        return NO;
    }
    [FIRApp configureWithOptions:options];
    return [FIRApp defaultApp] != nil;
}

// As soon as UIKit has finished launching: Crashlytics then sees the engine's own start-up.
// +load runs before main, when UIApplication is not there yet, so it only listens. No queue:
// the block runs at once on the thread that posts, which for this notification is the main one.
@interface CarromFirebaseStart : NSObject
@end

@implementation CarromFirebaseStart
+ (void)load
{
    [[NSNotificationCenter defaultCenter] addObserverForName:UIApplicationDidFinishLaunchingNotification
                                                      object:nil
                                                       queue:nil
                                                  usingBlock:^(NSNotification* note) {
                                                      (void)note;
                                                      CarromFirebaseEnsure();
                                                  }];
}
@end

static NSString* CarromFirebaseText(NSDictionary* op, NSString* name)
{
    id value = op[name];
    return [value isKindOfClass:[NSString class]] ? value : nil;
}

static BOOL CarromFirebaseFlag(NSDictionary* op, NSString* name)
{
    id value = op[name];
    return [value isKindOfClass:[NSNumber class]] && [value boolValue];
}

// What this process last told Analytics: -1 before the first configure.
static int carromAnalyticsWas = -1;

// Analytics collection, Crashlytics collection and the user id, as TelemetryBridge.configure
// does. Both settings are remembered by the SDKs, so the next launch starts as this one decided,
// before Unity runs. Opting out also deletes what was not yet sent: Analytics' (when it was on
// in this process) and Crashlytics' reports.
static void CarromTelemetryConfigure(BOOL analyticsOn, BOOL crashesOn, NSString* userId)
{
    // Analytics drops a user property (the user id is one) set while collection is off, and
    // handles calls in order: switch on before naming the user, clear the name before switching off.
    if (analyticsOn)
    {
        [FIRAnalytics setAnalyticsCollectionEnabled:YES];
        [FIRAnalytics setUserID:userId];
    }
    else
    {
        [FIRAnalytics setUserID:nil];
        [FIRAnalytics setAnalyticsCollectionEnabled:NO];
        if (carromAnalyticsWas == 1) [FIRAnalytics resetAnalyticsData];
    }
    carromAnalyticsWas = analyticsOn ? 1 : 0;
    FIRCrashlytics* crashlytics = [FIRCrashlytics crashlytics];
    [crashlytics setCrashlyticsCollectionEnabled:crashesOn];
    [crashlytics setUserID:(crashesOn && userId != nil) ? userId : @""];
    if (!crashesOn) [crashlytics deleteUnsentReports];
}

// An event's parameters as Analytics takes them: whole numbers as integers, others as doubles,
// booleans as 1 or 0 (as on Android), text as text. Anything else is left out.
static NSDictionary<NSString*, id>* CarromAnalyticsParameters(id params)
{
    NSMutableDictionary<NSString*, id>* out = [NSMutableDictionary dictionary];
    if (![params isKindOfClass:[NSDictionary class]]) return out;
    for (id key in (NSDictionary*)params)
    {
        if (![key isKindOfClass:[NSString class]]) continue;
        id value = ((NSDictionary*)params)[key];
        if ([value isKindOfClass:[NSString class]])
        {
            out[key] = value;
        }
        else if ([value isKindOfClass:[NSNumber class]])
        {
            NSNumber* number = value;
            if (CFGetTypeID((__bridge CFTypeRef)number) == CFBooleanGetTypeID()) out[key] = @([number boolValue] ? 1LL : 0LL);
            else if (CFNumberIsFloatType((__bridge CFNumberRef)number)) out[key] = @([number doubleValue]);
            else out[key] = @([number longLongValue]);
        }
    }
    return out;
}

// A C# exception as Crashlytics records it: the C# type and message, and the C# frames as its
// stack, so issues group by the game's own code. Crashlytics on iOS keeps keys per session, not
// per report, so the report's own keys (where, screen…) become the session's here: a later
// report of the session that names none shows the last one's.
static void CarromTelemetryNonFatal(NSDictionary* op)
{
    NSString* type = CarromFirebaseText(op, @"type");
    if (type.length == 0) type = @"Exception";
    NSString* message = CarromFirebaseText(op, @"message") ?: @"";
    FIRExceptionModel* model = [FIRExceptionModel exceptionModelWithName:type reason:message.length > 0 ? message : type];
    NSMutableArray<FIRStackFrame*>* stack = [NSMutableArray array];
    id frames = op[@"frames"];
    if ([frames isKindOfClass:[NSArray class]])
    {
        for (id frame in (NSArray*)frames)
        {
            if (![frame isKindOfClass:[NSArray class]]) continue;
            NSArray* f = frame;
            NSString* cls = f.count > 0 && [f[0] isKindOfClass:[NSString class]] ? f[0] : @"?";
            NSString* method = f.count > 1 && [f[1] isKindOfClass:[NSString class]] ? f[1] : @"?";
            NSString* file = f.count > 2 && [f[2] isKindOfClass:[NSString class]] ? f[2] : @"";
            NSInteger line = f.count > 3 && [f[3] isKindOfClass:[NSNumber class]] ? MAX([f[3] integerValue], (NSInteger)0) : 0;
            [stack addObject:[FIRStackFrame stackFrameWithSymbol:[NSString stringWithFormat:@"%@.%@", cls, method] file:file line:line]];
        }
    }
    model.stackTrace = stack;
    FIRCrashlytics* crashlytics = [FIRCrashlytics crashlytics];
    id keys = op[@"keys"];
    if ([keys isKindOfClass:[NSDictionary class]] && [(NSDictionary*)keys count] > 0) [crashlytics setCustomKeysAndValues:keys];
    [crashlytics recordExceptionModel:model];
}

static void CarromTelemetryRun(NSDictionary* op)
{
    NSString* kind = CarromFirebaseText(op, @"op");
    if ([kind isEqualToString:@"config"])
    {
        CarromTelemetryConfigure(CarromFirebaseFlag(op, @"analytics"), CarromFirebaseFlag(op, @"crashes"), CarromFirebaseText(op, @"user"));
    }
    else if ([kind isEqualToString:@"event"])
    {
        NSString* name = CarromFirebaseText(op, @"name");
        if (name.length > 0) [FIRAnalytics logEventWithName:name parameters:CarromAnalyticsParameters(op[@"params"])];
    }
    else if ([kind isEqualToString:@"prop"])
    {
        NSString* name = CarromFirebaseText(op, @"name");
        if (name.length > 0) [FIRAnalytics setUserPropertyString:CarromFirebaseText(op, @"value") forName:name];
    }
    else if ([kind isEqualToString:@"key"])
    {
        NSString* key = CarromFirebaseText(op, @"k");
        if (key.length > 0) [[FIRCrashlytics crashlytics] setCustomValue:CarromFirebaseText(op, @"v") ?: @"" forKey:key];
    }
    else if ([kind isEqualToString:@"log"])
    {
        NSString* line = CarromFirebaseText(op, @"m");
        if (line != nil) [[FIRCrashlytics crashlytics] log:line];
    }
    else if ([kind isEqualToString:@"nonfatal"])
    {
        CarromTelemetryNonFatal(op);
    }
}

// Remote Config's published values, as a JSON object of strings: only what the template set
// (the source is the service), since the defaults are the C# side's.
static NSString* CarromRemoteConfigPublished(FIRRemoteConfig* config)
{
    NSMutableDictionary<NSString*, NSString*>* values = [NSMutableDictionary dictionary];
    for (NSString* key in [config allKeysFromSource:FIRRemoteConfigSourceRemote])
    {
        NSString* value = [config configValueForKey:key source:FIRRemoteConfigSourceRemote].stringValue;
        if (value != nil) values[key] = value;
    }
    NSData* json = [NSJSONSerialization dataWithJSONObject:values options:0 error:nil];
    return json != nil ? [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding] : @"{}";
}

static NSString* CarromFirebaseDescribe(NSError* error)
{
    if (error == nil) return @"fetch failed";
    NSError* cause = error.userInfo[NSUnderlyingErrorKey];
    return cause == nil ? [NSString stringWithFormat:@"%@ %ld: %@", error.domain, (long)error.code, error.localizedDescription]
                        : [NSString stringWithFormat:@"%@ %ld: %@ (%@ %ld)", error.domain, (long)error.code, error.localizedDescription, cause.domain, (long)cause.code];
}

#endif

extern "C" {

// 1 when Firebase is in this build and started (the C# side installs its sink only then).
// Main thread: it starts Firebase if UIKit's notification has not yet.
int CarromFirebaseAvailable(void)
{
#if CARROM_FIREBASE
    return CarromFirebaseEnsure() ? 1 : 0;
#else
    return 0;
#endif
}

// One batch of telemetry from C# (TelemetryBatch's JSON array). Any thread: the main thread's
// drain, or the watchdog's and a dying thread's single report.
void CarromTelemetryApply(const char* batch)
{
#if CARROM_FIREBASE
    if (batch == NULL || [FIRApp defaultApp] == nil) return;
    NSData* data = [NSData dataWithBytes:batch length:strlen(batch)];
    id ops = [NSJSONSerialization JSONObjectWithData:data options:0 error:nil];
    if (![ops isKindOfClass:[NSArray class]])
    {
        NSLog(@"[carrom] telemetry: unreadable batch");
        return;
    }
    for (id op in (NSArray*)ops)
    {
        if ([op isKindOfClass:[NSDictionary class]]) CarromTelemetryRun(op);
    }
#else
    (void)batch;
#endif
}

long long CarromTelemetryProcessUptimeMs(void)
{
    return CarromProcessUptimeMs();
}

// Whether Crashlytics recorded a crash in the previous run (a launch that never reached home).
int CarromTelemetryCrashedLastRun(void)
{
#if CARROM_FIREBASE
    if ([FIRApp defaultApp] == nil) return 0;
    return [[FIRCrashlytics crashlytics] didCrashDuringPreviousExecution] ? 1 : 0;
#else
    return 0;
#endif
}

// Starts Remote Config: answers once with what the last fetch activated (kept on the phone by
// the SDK, so a launch has it at once), then once after a fetch. 0 when there is no Firebase,
// and then nothing will answer. Main thread.
int CarromRemoteConfigStart(double minimumFetchIntervalSeconds)
{
#if CARROM_FIREBASE
    if (!CarromFirebaseEnsure()) return 0;
    FIRRemoteConfig* config = [FIRRemoteConfig remoteConfig];
    FIRRemoteConfigSettings* settings = [[FIRRemoteConfigSettings alloc] init];
    settings.minimumFetchInterval = minimumFetchIntervalSeconds;
    config.configSettings = settings;
    [config ensureInitializedWithCompletionHandler:^(NSError* initializationError) {
        if (initializationError == nil) CarromRemoteConfigAnswer(@"v", CarromRemoteConfigPublished(config));
        [config fetchAndActivateWithCompletionHandler:^(FIRRemoteConfigFetchAndActivateStatus status, NSError* error) {
            if (status == FIRRemoteConfigFetchAndActivateStatusError) CarromRemoteConfigAnswer(@"e", CarromFirebaseDescribe(error));
            else CarromRemoteConfigAnswer(@"v", CarromRemoteConfigPublished(config));
        }];
    }];
    return 1;
#else
    (void)minimumFetchIntervalSeconds;
    return 0;
#endif
}

// The oldest answer not yet taken ("v\t{…}" or "e\t…"), or NULL when there is none.
const char* CarromRemoteConfigTake(void)
{
    NSString* answer = nil;
    os_unfair_lock_lock(&carromRemoteConfigLock);
    if (carromRemoteConfigAnswers.count > 0)
    {
        answer = carromRemoteConfigAnswers[0];
        [carromRemoteConfigAnswers removeObjectAtIndex:0];
    }
    os_unfair_lock_unlock(&carromRemoteConfigLock);
    return CarromFirebaseCopy(answer);
}

}
