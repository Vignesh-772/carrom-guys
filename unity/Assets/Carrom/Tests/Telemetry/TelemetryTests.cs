// The telemetry rules that need no Unity: what Firebase accepts, what the
// player agreed to, Remote Config's switches, one report per failure, nothing secret leaving the phone,
// and the batch the Java bridge reads. Compiled by Unity's test runner and by
// dotnet/Carrom.Telemetry.Tests (tool/check.sh), so they run without a licence.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using Carrom.Game;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Telemetry.Tests
{
    /// <summary>A sink that remembers every call, and the thread it came on.</summary>
    public sealed class RecordingSink : ITelemetrySink
    {
        public readonly List<string> Calls = new List<string>();
        public readonly List<(string name, IReadOnlyList<KeyValuePair<string, object>> parameters)> Events =
            new List<(string, IReadOnlyList<KeyValuePair<string, object>>)>();
        public readonly List<NonFatalReport> NonFatals = new List<NonFatalReport>();
        public readonly Dictionary<string, string> Keys = new Dictionary<string, string>();
        public readonly List<string> Logs = new List<string>();
        public readonly List<(string name, string value)> Properties = new List<(string, string)>();
        public readonly HashSet<int> Threads = new HashSet<int>();
        public TelemetryConsent? Configured;

        void Saw(string call)
        {
            Calls.Add(call);
            Threads.Add(Thread.CurrentThread.ManagedThreadId);
        }

        public void Configure(bool analytics, bool crashes, string userId)
        {
            Saw("config");
            Configured = new TelemetryConsent(analytics, crashes, userId);
        }

        public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters)
        {
            Saw("event:" + name);
            Events.Add((name, parameters));
        }

        public void UserProperty(string name, string value)
        {
            Saw("prop:" + name);
            Properties.Add((name, value));
        }

        public void Key(string key, string value)
        {
            Saw("key:" + key);
            Keys[key] = value;
        }

        public void Log(string line)
        {
            Saw("log");
            Logs.Add(line);
        }

        public void NonFatal(NonFatalReport report)
        {
            Saw("nonfatal:" + report.Type);
            NonFatals.Add(report);
        }

        public void Flush() => Saw("flush");

        public object Param(string evt, string name) =>
            Events.Last(e => e.name == evt).parameters.FirstOrDefault(p => p.Key == name).Value;
    }

    public class TelemetryTests
    {
        RecordingSink _sink;

        static readonly TelemetryConsent Everything = new TelemetryConsent(true, true, "user-7");

        [SetUp]
        public void SetUp()
        {
            _sink = new RecordingSink();
            Carrom.Game.Telemetry.Install(_sink);
            Crash.Reset();
            Crash.SessionCap = 8;
            Analytics.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            Carrom.Game.Telemetry.Install(null);
            Crash.Reset();
            Crash.SessionCap = 8;
            Analytics.Reset();
        }

        /// <summary>The repository's unity/ folder, from wherever the tests run (Unity: the project; dotnet: its bin).</summary>
        internal static string UnityDir()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ProjectSettings", "ProjectVersion.txt"))) return dir.FullName;
                    if (File.Exists(Path.Combine(dir.FullName, "unity", "ProjectSettings", "ProjectVersion.txt"))) return Path.Combine(dir.FullName, "unity");
                }
            Assert.Fail("cannot find the Unity project from " + Directory.GetCurrentDirectory());
            return null;
        }

        // ---- what Firebase accepts ----

        [Test]
        public void EveryEventNameIsOneFirebaseAccepts()
        {
            var names = typeof(EventNames).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()).ToList();
            Assert.That(names, Is.Not.Empty);
            foreach (var name in names)
                Assert.That(Analytics.IsValidEventName(name), Is.True,
                    $"'{name}' must be snake_case, start with a letter, be at most 40 characters and not be Firebase's own, or the SDK drops it without a word");
            Assert.That(names.Distinct().Count(), Is.EqualTo(names.Count), "two constants naming one event would merge two things on a dashboard");
        }

        [TestCase("Match_Start")]
        [TestCase("match-start")]
        [TestCase("1st_match")]
        [TestCase("firebase_match")]
        [TestCase("google_match")]
        [TestCase("ga_match")]
        [TestCase("error")]
        [TestCase("first_open")]
        [TestCase("a_name_that_is_far_too_long_for_firebase_x")]
        public void ANameFirebaseWouldDropIsRefusedHereAndCounted(string name)
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.Event(name, ("n", 1));
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Events, Is.Empty, $"'{name}' would vanish in the SDK; refusing it here makes the mistake countable");
            Assert.That(Analytics.Refused, Is.EqualTo(1));
            Assert.That(Analytics.LastRefused, Is.EqualTo(name));
        }

        [Test]
        public void ParametersAreCutToGa4sLimitsAndBecomeTheTypesFirebaseStores()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            var many = Enumerable.Range(0, 30).Select(i => ("p" + i, (object)i)).ToArray();
            Analytics.Event("many_params", many);
            Analytics.Event("typed", ("text", new string('x', 150)), ("flag", true), ("count", 3), ("big", 5_000_000_000L),
                ("ratio", 1.5f), ("nan", double.NaN), ("none", null), ("Bad-Key", 1), ("mode", DayOfWeek.Monday));
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Events[0].parameters.Count, Is.EqualTo(25), "GA4 keeps 25 parameters an event; the rest are cut here, in order");
            Assert.That(((string)_sink.Param("typed", "text")).Length, Is.EqualTo(100), "GA4 keeps 100 characters of a string");
            Assert.That(_sink.Param("typed", "flag"), Is.EqualTo(1L), "a bool is 0 or 1: GA4 has no bool");
            Assert.That(_sink.Param("typed", "count"), Is.EqualTo(3L).And.TypeOf<long>());
            Assert.That(_sink.Param("typed", "big"), Is.EqualTo(5_000_000_000L));
            Assert.That(_sink.Param("typed", "ratio"), Is.EqualTo(1.5).And.TypeOf<double>());
            var keys = _sink.Events[1].parameters.Select(p => p.Key).ToList();
            Assert.That(keys, Has.No.Member("nan").And.No.Member("none"), "a value Firebase cannot store is dropped, not sent as garbage");
            Assert.That(keys, Has.No.Member("Bad-Key"));
            Assert.That(_sink.Param("typed", "mode"), Is.EqualTo("monday"), "an enum reads as the event names do");
        }

        [Test]
        public void UserPropertiesKeepToTheirShorterLimits()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.UserProperty("device_tier", new string('h', 50));
            Analytics.UserProperty("a_property_name_far_too_long", "x");
            Analytics.UserProperty("user_id", "x");
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Properties.Single().value.Length, Is.EqualTo(36), "GA4 keeps 36 characters of a user property");
            Assert.That(Analytics.Refused, Is.EqualTo(2), "names past 24 characters, and Firebase's own, are refused");
        }

        [Test]
        public void AScreenIsViewedOnceUntilAnotherIsShown()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.Screen("home");
            Analytics.Screen("home");
            Analytics.Screen("shop");
            Analytics.Screen("Shop Page");
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Events.Where(e => e.name == EventNames.ScreenView).Select(e => e.parameters.First(p => p.Key == "screen_name").Value),
                Is.EqualTo(new object[] { "home", "shop" }), "a redraw is not a visit, and a name GA4 would not group is refused");
            Assert.That(_sink.Keys["screen"], Is.EqualTo("shop"), "every crash report says which screen it happened on");
        }

        // ---- Remote Config's switches ----

        [Test]
        public void TelemetrysRemoteConfigSwitchesParseAndKeepToTheirRanges()
        {
            var refused = new List<string>();
            var c = ClientConfig.From(new Dictionary<string, string>
            {
                ["analytics_enabled"] = "false",
                ["perf_sample_percent"] = "150",
                ["nonfatal_session_cap"] = "4",
            }, refused);
            Assert.That(c.AnalyticsEnabled, Is.False, "the console's kill switch turns analytics off for everyone");
            Assert.That(c.PerfSamplePercent, Is.EqualTo(100), "a share past 100 is refused, not read as everyone");
            Assert.That(refused, Is.EqualTo(new[] { "perf_sample_percent" }));
            Assert.That(c.NonfatalSessionCap, Is.EqualTo(4));
            Assert.That(ClientConfig.From(new Dictionary<string, string> { ["nonfatal_session_cap"] = "500" }).NonfatalSessionCap, Is.EqualTo(8),
                "Crashlytics keeps eight a session; a cap far past that only costs the player's data");
        }

        [Test]
        public void TheTemplateCarriesTelemetrysSwitchesAtTheirCompiledDefaults()
        {
            var template = JObject.Parse(File.ReadAllText(Path.Combine(UnityDir(), "..", "remoteconfig", "remoteconfig.template.json")));
            var group = (JObject)template["parameterGroups"]["Telemetry"]["parameters"];
            var values = group.Properties().ToDictionary(p => p.Name, p => (string)p.Value["defaultValue"]["value"]);
            CollectionAssert.AreEquivalent(new[] { "analytics_enabled", "perf_sample_percent", "nonfatal_session_cap" }, values.Keys);
            var fromTemplate = ClientConfig.From(values);
            var d = ClientConfig.Defaults;
            Assert.That((fromTemplate.AnalyticsEnabled, fromTemplate.PerfSamplePercent, fromTemplate.NonfatalSessionCap),
                Is.EqualTo((d.AnalyticsEnabled, d.PerfSamplePercent, d.NonfatalSessionCap)),
                "publishing the template must change nothing: a phone that never fetched behaves as one that has");
        }

        [Test]
        public void PerformanceEventsComeFromTheSampledShareOfInstalls()
        {
            int percent = Carrom.Game.Telemetry.PerfPercent, bucket = Carrom.Game.Telemetry.PerfBucket;
            try
            {
                Carrom.Game.Telemetry.PerfPercent = 25;
                Carrom.Game.Telemetry.PerfBucket = 24;
                Assert.That(Carrom.Game.Telemetry.PerfSampled, Is.True);
                Carrom.Game.Telemetry.PerfBucket = 25;
                Assert.That(Carrom.Game.Telemetry.PerfSampled, Is.False, "an install's fixed bucket (0-99) below the share sends perf events");
                Carrom.Game.Telemetry.PerfPercent = 0;
                Carrom.Game.Telemetry.PerfBucket = 0;
                Assert.That(Carrom.Game.Telemetry.PerfSampled, Is.False, "0 turns them off everywhere");
            }
            finally
            {
                Carrom.Game.Telemetry.PerfPercent = percent;
                Carrom.Game.Telemetry.PerfBucket = bucket;
            }
        }

        // ---- what the player agreed to ----

        [Test]
        public void SharingOffSendsNothingAtAll()
        {
            var c = Carrom.Game.Telemetry.Decide(shareUsage: false, analyticsSwitch: true, ageBracket: "adult", developmentBuild: false, devAnalytics: true, userId: "u");
            Assert.That(c.Analytics || c.Crashes, Is.False, "the Settings toggle turns off analytics and crash reports alike");
            Assert.That(c.UserId, Is.Null);
        }

        [Test]
        public void UnderThirteensSendCrashReportsWithNoUserIdAndNoAnalytics()
        {
            var c = Carrom.Game.Telemetry.Decide(true, true, Carrom.Game.Telemetry.UnderThirteen, false, false, "u");
            Assert.That(c.Analytics, Is.False, "no analytics for the under-13 bracket (owner, 21 October 2026)");
            Assert.That(c.Crashes, Is.True, "crash reports stay on for them: they are how their crashes get fixed");
            Assert.That(c.UserId, Is.Null, "and carry no user id");
            var adult = Carrom.Game.Telemetry.Decide(true, true, "adult", false, false, "u");
            Assert.That((adult.Analytics, adult.Crashes, adult.UserId), Is.EqualTo((true, true, "u")), "everyone else is on, as the server's opaque id");
            var unknown = Carrom.Game.Telemetry.Decide(true, true, "", false, false, null);
            Assert.That(unknown.Analytics, Is.True, "a player who never went online has told us no age");
        }

        [Test]
        public void ADevelopmentBuildSendsAnalyticsOnlyWhenItsToggleAsks()
        {
            Assert.That(Carrom.Game.Telemetry.Decide(true, true, "adult", developmentBuild: true, devAnalytics: false, "u").Analytics, Is.False,
                "testers' taps stay out of the players' numbers");
            Assert.That(Carrom.Game.Telemetry.Decide(true, true, "adult", true, false, "u").Crashes, Is.True, "a development build's crashes are still reported");
            Assert.That(Carrom.Game.Telemetry.Decide(true, true, "adult", true, devAnalytics: true, "u").Analytics, Is.True);
            Assert.That(Carrom.Game.Telemetry.Decide(true, analyticsSwitch: false, "adult", false, false, "u").Analytics, Is.False,
                "Remote Config's analytics_enabled switches analytics off for everyone");
        }

        [Test]
        public void NothingReachesTheSinkBeforeConsentAndTheConsentComesFirst()
        {
            Analytics.Event("early_event");
            Crash.Log("early line");
            Assert.That(Carrom.Game.Telemetry.Drain(), Is.Zero, "before the consent is known, everything waits");
            Assert.That(_sink.Calls, Is.Empty);
            Carrom.Game.Telemetry.Consent(new TelemetryConsent(analytics: false, crashes: true, userId: null));
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Calls.First(), Is.EqualTo("config"), "the SDKs hear what is allowed before anything is sent");
            Assert.That(_sink.Events, Is.Empty, "an event queued before analytics were refused is not sent after");
            Assert.That(_sink.Logs, Is.EqualTo(new[] { "early line" }), "crash breadcrumbs were allowed");
        }

        [Test]
        public void ACallFromAnyThreadReachesTheSinkOnlyFromTheDrainingThread()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            var worker = new Thread(() =>
            {
                Analytics.Event("from_worker");
                Crash.Failure("WorkerFailure", "on another thread", "test.worker");
            });
            worker.Start();
            worker.Join();
            Assert.That(_sink.Calls, Is.Empty, "the worker only queued: JNI belongs to the main thread");
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.Threads, Is.EqualTo(new[] { Thread.CurrentThread.ManagedThreadId }));
            Assert.That(_sink.Calls, Does.Contain("event:from_worker").And.Contain("nonfatal:WorkerFailure"));
        }

        [Test]
        public void AQueueNobodyDrainsStopsGrowing()
        {
            for (int i = 0; i < Carrom.Game.Telemetry.MaxQueued + 50; i++) Crash.Log("line " + i);
            Assert.That(Carrom.Game.Telemetry.Dropped, Is.EqualTo(50), "past the cap calls are counted and dropped, not held");
        }

        [Test]
        public void TelemetryWithNoSinkInstalledDoesNothing()
        {
            Carrom.Game.Telemetry.Install(null);
            Assert.That(Carrom.Game.Telemetry.Active, Is.False);
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.Event("anything");
            Crash.Report(new InvalidOperationException("x"), "test");
            Assert.That(Crash.Reported, Is.Zero, "with no sink (the editor, the tests, iOS) nothing is even counted");
            Assert.That(Carrom.Game.Telemetry.Drain(), Is.Zero);
        }

        [Test]
        public void ASinkThatThrowsCostsOnlyItsCall()
        {
            var throwing = new ThrowingSink();
            Carrom.Game.Telemetry.Install(throwing);
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.Event("first_event");
            Analytics.Event("second_event");
            Assert.DoesNotThrow(() => Carrom.Game.Telemetry.Drain(), "telemetry is decoration: it never takes the frame with it");
            Assert.That(throwing.Events, Is.EqualTo(2), "the second event still went after the first threw");
        }

        sealed class ThrowingSink : ITelemetrySink
        {
            public int Events;
            public void Configure(bool analytics, bool crashes, string userId) { }
            public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters)
            {
                Events++;
                throw new InvalidOperationException("the SDK fell over");
            }
            public void UserProperty(string name, string value) { }
            public void Key(string key, string value) { }
            public void Log(string line) { }
            public void NonFatal(NonFatalReport report) { }
            public void Flush() => throw new InvalidOperationException("and again");
        }

        // ---- one report per failure ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Thrower(string message) => throw new InvalidOperationException(message);

        static Exception Caught(string message)
        {
            try
            {
                Thrower(message);
            }
            catch (Exception e)
            {
                return e;
            }
            return null;
        }

        [Test]
        public void NonFatalsAreDedupedBySignatureAndCappedPerSession()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            for (int i = 0; i < 5; i++) Crash.Report(Caught("turn " + i), "test.same");
            Assert.That(Crash.Reported, Is.EqualTo(1), "one failure repeated is one report: the numbers in its message differ, its stack does not");
            Assert.That(Crash.Repeats, Is.EqualTo(4));

            Crash.SessionCap = 3;
            for (int i = 0; i < 6; i++) Crash.Failure("Distinct", "failure", "test.place" + i);
            Assert.That(Crash.Reported, Is.EqualTo(3), "at most the session cap of different failures go per launch");
            Assert.That(Crash.Dropped, Is.EqualTo(4));
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.NonFatals.Count, Is.EqualTo(3));
            Assert.That(_sink.Keys["nonfatals_dropped"], Is.EqualTo("4"), "the dropped ones are still counted on the session");
        }

        [Test]
        public void AFailureSeenByItsCatchAndByUnitysLogIsOneReport()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Crash.Report(Caught("boom"), "log");
            // How Unity's log hook sees the same exception: the short type, Unity's frames.
            Crash.FromLog("InvalidOperationException: boom",
                "Carrom.Telemetry.Tests.TelemetryTests.Thrower (System.String message) (at Assets/Carrom/Tests/Telemetry/TelemetryTests.cs:1)\n" +
                "Carrom.Telemetry.Tests.TelemetryTests.Caught (System.String message) (at Assets/Carrom/Tests/Telemetry/TelemetryTests.cs:2)\n",
                exception: true);
            Assert.That(Crash.Reported, Is.EqualTo(1), "the log hook and the catch must not report one failure twice");
        }

        [Test]
        public void AReportCarriesItsPlaceItsKeysAndTheGamesFramesOnly()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Analytics.Screen("shop");
            Crash.Report(Caught("Bearer abc.def.ghi failed"), "shop.buy", ("item", "striker.gold"));
            Carrom.Game.Telemetry.Drain();
            var r = _sink.NonFatals.Single();
            Assert.That(r.Type, Is.EqualTo("System.InvalidOperationException"));
            Assert.That(r.Message, Does.Not.Contain("abc.def.ghi"), "a report's message is scrubbed before it leaves");
            Assert.That(r.Keys["where"], Is.EqualTo("shop.buy"));
            Assert.That(r.Keys["item"], Is.EqualTo("striker.gold"));
            Assert.That(r.Keys["screen_at_report"], Is.EqualTo("shop"));
            Assert.That(r.Frames.Select(f => f.Method), Does.Contain("Thrower").And.Contain("Caught"));
        }

        [Test]
        public void AFailureWithNoStackIsGroupedByWhereItWasNoticed()
        {
            Carrom.Game.Telemetry.Consent(Everything);
            Crash.Failure("Desync", "turn 12: replay disagrees", "online.replay", ("turn", 12));
            Carrom.Game.Telemetry.Drain();
            var r = _sink.NonFatals.Single();
            Assert.That(r.Frames.Single().Type, Is.EqualTo("Carrom.Noticed.online_replay"),
                "Crashlytics groups by the stack: a made-up frame naming the place keeps each kind of failure its own issue");
            Assert.That(r.Keys["turn"], Is.EqualTo("12"));
        }

        [Test]
        public void BreadcrumbsKeepTheNewestLines()
        {
            for (int i = 0; i < 40; i++) Crash.Log("step " + i);
            Assert.That(Crash.LastBreadcrumb, Is.EqualTo("step 39"));
            Assert.That(Crash.RecentBreadcrumbs(3), Is.EqualTo(new[] { "step 37", "step 38", "step 39" }));
        }

        // ---- stacks in every dialect ----

        [TestCase("Carrom.Game.UI.OnlineScreens+<Join>d__23.MoveNext () (at Assets/Carrom/Game/UI/OnlineScreens.cs:765)", "Assets/Carrom/Game/UI/OnlineScreens.cs", 765)]
        [TestCase("  at Carrom.Game.UI.OnlineScreens+<Join>d__23.MoveNext () [0x0001c] in <8b1a2c3d4e5f40718293a4b5c6d7e8f9>:0", null, 0)]
        [TestCase("  at Carrom.Game.UI.OnlineScreens/<Join>d__23.MoveNext () [0x00000] in <00000000000000000000000000000000>:0", null, 0)]
        [TestCase("   at Carrom.Game.UI.OnlineScreens.<Join>d__23.MoveNext() in /repo/unity/Assets/Carrom/Game/UI/OnlineScreens.cs:line 765", "/repo/unity/Assets/Carrom/Game/UI/OnlineScreens.cs", 765)]
        [TestCase("   at Carrom.Game.UI.OnlineScreens.Join(App app, String code) in /repo/OnlineScreens.cs:line 765", "/repo/OnlineScreens.cs", 765)]
        [TestCase("Carrom.Game.UI.OnlineScreens:Join (Carrom.Game.App,string) (at Assets/Carrom/Game/UI/OnlineScreens.cs:765)", "Assets/Carrom/Game/UI/OnlineScreens.cs", 765)]
        [TestCase("Carrom.Game.UI.OnlineScreens+<>c__DisplayClass12_0.<Join>b__3 () (at Assets/Carrom/Game/UI/OnlineScreens.cs:9)", "Assets/Carrom/Game/UI/OnlineScreens.cs", 9)]
        [TestCase("   at Carrom.Game.UI.OnlineScreens.<>c__DisplayClass12_0.<Join>b__3() in /repo/OnlineScreens.cs:line 9", "/repo/OnlineScreens.cs", 9)]
        public void StackFramesReadTheSameInUnityMonoIl2cppAndDotnet(string line, string file, int lineNo)
        {
            Assert.That(ManagedStack.TryParseLine(line, out var f), Is.True, line);
            Assert.That((f.Type, f.Method), Is.EqualTo(("Carrom.Game.UI.OnlineScreens", "Join")),
                "an async method, a lambda and a plain call read as the method a person wrote, whatever runtime wrote the trace");
            Assert.That(f.File, Is.EqualTo(file), "an IL2CPP hash is no file");
            Assert.That(f.Line, Is.EqualTo(lineNo));
        }

        [Test]
        public void StackParsingSkipsWhatIsNotAFrame()
        {
            var frames = ManagedStack.Parse(
                "UnityEngine.Debug:LogException (System.Exception)\n" +
                "--- End of stack trace from previous location ---\n" +
                "Rethrow as AggregateException: One or more errors occurred.\n" +
                "  at Carrom.Game.Foo..ctor () [0x00000] in <abc>:0\n" +
                "\n" +
                "garbage line\n");
            Assert.That(frames.Select(f => $"{f.Type}|{f.Method}"), Is.EqualTo(new[] { "UnityEngine.Debug|LogException", "Carrom.Game.Foo|.ctor" }));
            Assert.That(ManagedStack.ForReport(frames, 10).Select(f => f.Type), Is.EqualTo(new[] { "Carrom.Game.Foo" }),
                "the log's own machinery is no part of the failure");
        }

        [Test]
        public void AMessageShapeBlanksItsNumbersAndIds()
        {
            Assert.That(ManagedStack.Shape("turn 12 in match 3fa9c0e1", 80), Is.EqualTo(ManagedStack.Shape("turn 7 in match 99d0", 80)));
            Assert.That(ManagedStack.Shape("line one\nline two", 80), Is.EqualTo("line one"));
        }

        // ---- nothing secret leaves the phone ----

        [TestCase("wss://api.vickyapp.in/carrom/v1/ws?token=eyJhbGciOi.eyJzdWIiOiI.sig&platform=android", "eyJ")]
        [TestCase("Authorization: Bearer abcdef123456.xyz", "abcdef123456")]
        [TestCase("{\"access_token\":\"tok-123\",\"user\":1}", "tok-123")]
        [TestCase("{\"refresh_token\": \"r-456\"}", "r-456")]
        [TestCase("play games code 4/0AeanS0aBcDeFgHiJkLmN", "4/0Aean")]
        [TestCase("session eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c", "SflKxw")]
        [TestCase("a cut token eyJhbGciOiJIUzI1NiJ9.eyJz", "eyJhbG")]
        [TestCase("mail me at someone.name+tag@example.co.in please", "someone.name")]
        public void ScrubRemovesTokensCodesAndEmails(string text, string secret)
        {
            string scrubbed = TelemetryScrub.Text(text);
            Assert.That(scrubbed, Does.Not.Contain(secret), $"'{secret}' would leave the phone in a report or a log");
        }

        [Test]
        public void ScrubLeavesOrdinaryTextAloneAndCutsLongText()
        {
            const string plain = "[carrom] painted board:board.classic:2048 in 654 ms";
            Assert.That(TelemetryScrub.Text(plain), Is.EqualTo(plain));
            Assert.That(TelemetryScrub.Text(new string('a', 5000), 300).Length, Is.EqualTo(300));
            Assert.That(TelemetryScrub.Text(null), Is.EqualTo(""));
        }

        // ---- the batch the bridge reads ----

        [Test]
        public void TheBatchIsTheJsonTheBridgeReads()
        {
            var batch = new TelemetryBatch();
            Assert.That(batch.Take(), Is.Null, "an empty frame crosses no JNI");
            batch.Configure(true, false, null);
            batch.Event("match_end", new[]
            {
                new KeyValuePair<string, object>("shots", 12L),
                new KeyValuePair<string, object>("fps_avg", 60.0),
                new KeyValuePair<string, object>("kind", "room \"7\"\n"),
            });
            batch.UserProperty("account", null);
            batch.Key("screen", "shop");
            batch.Log("line\twith tab");
            batch.NonFatal(new NonFatalReport
            {
                Type = "Desync", Message = "turn 3",
                Frames = new[] { new ManagedFrame("Carrom.Game.Net.OnlineSession", "CheckReplay", null, 0) },
                Keys = new Dictionary<string, string> { ["turn"] = "3" },
            });
            string json = batch.Take();
            Assert.That(batch.Count, Is.Zero, "taking the batch starts the next one");
            Assert.That(json, Does.Contain("\"fps_avg\":60.0"), "a double keeps its point, or org.json reads it back as an int");
            Assert.That(json, Does.Contain("\"shots\":12,"), "a long is a plain integer");
            var ops = JArray.Parse(json);
            Assert.That(ops.Select(o => (string)o["op"]), Is.EqualTo(new[] { "config", "event", "prop", "key", "log", "nonfatal" }));
            Assert.That(ops[0]["user"].Type, Is.EqualTo(JTokenType.Null));
            Assert.That((string)ops[1]["params"]["kind"], Is.EqualTo("room \"7\"\n"), "quotes and newlines survive the trip");
            Assert.That((string)ops[4]["m"], Is.EqualTo("line\twith tab"));
            Assert.That(ops[5]["frames"][0][2].Type, Is.EqualTo(JTokenType.Null), "no file is null, which the bridge reads as unknown");
            Assert.That((string)ops[5]["keys"]["turn"], Is.EqualTo("3"));
            Assert.That(JArray.Parse(TelemetryBatch.Single(new NonFatalReport { Type = "MainThreadHang", Message = "" }))[0]["op"].ToString(),
                Is.EqualTo("nonfatal"), "the watchdog's direct send is the same shape");
        }

        // ---- frame times ----

        [Test]
        public void FrameTimesCountSlowJankAndFrozenFramesAgainstTheTarget()
        {
            var t = new FrameTimes();
            t.Target(60);
            foreach (var ms in new[] { 16f, 16f, 30f, 120f, 800f }) t.Add(ms);
            t.Add(float.NaN);
            Assert.That(t.Frames, Is.EqualTo(5), "a frame with no time is not a frame");
            Assert.That(t.Slow, Is.EqualTo(3), "slow is over one and a half frames of the target (25 ms at 60 fps)");
            Assert.That(t.Jank, Is.EqualTo(2), "jank is 100 ms or more: a stutter anyone sees");
            Assert.That(t.Frozen, Is.EqualTo(1));
            Assert.That(t.WorstMs, Is.EqualTo(800f));
            Assert.That(t.Buckets, Is.EqualTo(new[] { 2, 1, 0, 0, 1, 0, 1 }));
            Assert.That(t.SlowPercent, Is.EqualTo(60.0).Within(1e-9));
            foreach (var (name, _) in t.Summary().Concat(t.Histogram()))
                Assert.That(Analytics.IsValidParameterName(name), Is.True, $"perf parameter '{name}' must be one GA4 keeps");
            Assert.That(t.Summary().Length + t.Histogram().Length + 3, Is.LessThanOrEqualTo(Analytics.MaxParameters),
                "perf_frames (screen, kind, target_fps, the summary and the histogram) fits in one event");
        }

        // ---- the repository's own rules ----

        [Test]
        public void NoAwaitableIsStartedWithADiscard()
        {
            // "_ = Foo()" drops whatever an Awaitable throws: Unity keeps the exception until it is
            // awaited, and nobody does. MatchSocket's three loops are Tasks with catch-alls.
            var allowed = new[] { "SendLoop(", "PingLoop(", "Supervise(" };
            var discard = new Regex(@"(^|[^\w])_ = [\w.]+\(", RegexOptions.Multiline);
            var found = new List<string>();
            foreach (var path in Directory.GetFiles(Path.Combine(UnityDir(), "Assets", "Carrom", "Game"), "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                    if (discard.IsMatch(lines[i]) && !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) && !allowed.Any(lines[i].Contains))
                        found.Add($"{Path.GetFileName(path)}:{i + 1}: {lines[i].Trim()}");
            }
            Assert.That(found, Is.Empty, "start an Awaitable with .Forget(\"where\") so its exception is logged and reported");
        }

        [Test]
        public void TheCrashlyticsResourceAlwaysHasAMappingFileIdAndTheEditorsUnityVersion()
        {
            string unity = UnityDir();
            var xml = XDocument.Load(Path.Combine(unity, "Assets", "Plugins", "Android", "Telemetry.androidlib", "res", "values", "crashlytics.xml"));
            var strings = xml.Root.Elements("string").ToDictionary(e => (string)e.Attribute("name"), e => e.Value.Trim());
            Assert.That(strings.TryGetValue("com.google.firebase.crashlytics.mapping_file_id", out var id) && id.Length > 0, Is.True,
                "Crashlytics throws at every launch, before Unity starts, when mapping_file_id is missing or empty");
            string version = File.ReadAllLines(Path.Combine(unity, "ProjectSettings", "ProjectVersion.txt"))
                .First(l => l.StartsWith("m_EditorVersion:", StringComparison.Ordinal)).Substring("m_EditorVersion:".Length).Trim();
            Assert.That(strings["com.google.firebase.crashlytics.unity_version"], Is.EqualTo(version),
                "the reports name the Unity they were built with; bump this with the editor");
        }

        [Test]
        public void TheBridgeIsKeptFromR8AndScreensAreReportedByHand()
        {
            string lib = Path.Combine(UnityDir(), "Assets", "Plugins", "Android", "Telemetry.androidlib");
            Assert.That(File.ReadAllText(Path.Combine(lib, "proguard-rules.pro")), Does.Contain("-keep class in.vickyapp.carromguys.telemetry.**"),
                "only JNI reaches TelemetryBridge: R8 strips it from a release without the keep rule, and telemetry goes quiet in release only");
            Assert.That(File.ReadAllText(Path.Combine(lib, "build.gradle")), Does.Contain("consumerProguardFiles 'proguard-rules.pro'"));
            var manifest = XDocument.Load(Path.Combine(lib, "AndroidManifest.xml"));
            XNamespace android = "http://schemas.android.com/apk/res/android";
            var meta = manifest.Descendants("meta-data").ToDictionary(m => (string)m.Attribute(android + "name"), m => (string)m.Attribute(android + "value"));
            Assert.That(meta["google_analytics_automatic_screen_reporting_enabled"], Is.EqualTo("false"),
                "the game is one Activity: the SDK would call every screen that one");
            Assert.That(meta["firebase_analytics_collection_enabled"], Is.EqualTo("false"),
                "analytics wait for the player's consent; the bridge turns them on");
        }

        [Test]
        public void TheBridgeSwitchesAnalyticsOnBeforeNamingTheUser()
        {
            string java = File.ReadAllText(Path.Combine(UnityDir(), "Assets", "Plugins", "Android", "Telemetry.androidlib", "src",
                "in", "vickyapp", "carromguys", "telemetry", "TelemetryBridge.java"));
            int on = java.IndexOf("setAnalyticsCollectionEnabled(true)", StringComparison.Ordinal);
            int named = java.IndexOf("setUserId(userId)", StringComparison.Ordinal);
            Assert.That(on >= 0 && named >= 0, Is.True, "TelemetryBridge.configure switches Analytics on and then sets the user id");
            Assert.That(on, Is.LessThan(named),
                "the SDK drops a user id set while collection is still off, so the first session with analytics on would carry none");
        }

        [Test]
        public void TheWatchdogThreadNeverEndsOnceItMayBeAttachedToTheJvm()
        {
            string source = File.ReadAllText(Path.Combine(UnityDir(), "Assets", "Carrom", "Game", "Telemetry", "MainThreadWatchdog.cs"));
            int run = source.IndexOf("static void Run()", StringComparison.Ordinal);
            Assert.That(run, Is.GreaterThan(0), "MainThreadWatchdog.Run is the watchdog thread's body, and the file's last method");
            string body = source.Substring(run);
            Assert.That(body, Does.Contain("Thread.Sleep(Timeout.Infinite);"),
                "SendNow attaches the watchdog's thread to the JVM, and an attached thread that exits undetached can abort the app: it parks instead");
            Assert.That(Regex.IsMatch(body, @"\breturn\b"), Is.False, "a return would end the attached thread");
        }
    }
}
