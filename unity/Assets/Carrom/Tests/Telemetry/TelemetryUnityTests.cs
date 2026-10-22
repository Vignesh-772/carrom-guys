// The telemetry rules that need the engine: .Forget on a real Awaitable, and
// nothing starting outside an Android player. Unity's test runner only (the
// dotnet harness has no Awaitable).
using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Carrom.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Carrom.Telemetry.Tests
{
    public class TelemetryUnityTests
    {
        RecordingSink _sink;

        [SetUp]
        public void SetUp()
        {
            _sink = new RecordingSink();
            Carrom.Game.Telemetry.Install(_sink);
            Carrom.Game.Telemetry.Consent(new TelemetryConsent(true, true, null));
            Crash.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            Carrom.Game.Telemetry.Install(null);
            Crash.Reset();
        }

#pragma warning disable CS1998 // They fail before any await on purpose: the discard lost exactly these.
        static async Awaitable Fails()
        {
            throw new InvalidOperationException("the button's work failed");
        }

        static async Awaitable<int> FailsWithAResult()
        {
            throw new FormatException("an answer that did not parse");
        }

        static async Awaitable Cancelled()
        {
            throw new OperationCanceledException();
        }
#pragma warning restore CS1998

        [Test]
        public void ForgetReportsWhatAnUnawaitedAwaitableThrows()
        {
            LogAssert.Expect(LogType.Exception, new Regex("the button's work failed"));
            Fails().Forget("test.button");
            Carrom.Game.Telemetry.Drain();
            var report = _sink.NonFatals.SingleOrDefault();
            Assert.That(report, Is.Not.Null, "\"_ = Fails()\" would have lost this: Unity keeps an Awaitable's exception until it is awaited");
            Assert.That(report.Type, Is.EqualTo(typeof(InvalidOperationException).FullName));
            Assert.That(report.Keys["where"], Is.EqualTo("test.button"), "the report names the button whose work failed");
        }

        [Test]
        public void ForgetReportsAFailedAwaitableWithAResultToo()
        {
            LogAssert.Expect(LogType.Exception, new Regex("did not parse"));
            FailsWithAResult().Forget("test.result");
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.NonFatals.Single().Keys["where"], Is.EqualTo("test.result"));
        }

        [Test]
        public void ACancelledAwaitableIsNoFailure()
        {
            Cancelled().Forget("test.cancel");
            Carrom.Game.Telemetry.Drain();
            Assert.That(_sink.NonFatals, Is.Empty, "cancelling on purpose is the game working");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void NothingStartsOutsideAnAndroidPlayer()
        {
            Carrom.Game.Telemetry.Install(null);
            var install = typeof(TelemetryHooks).GetMethod("Install", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(install, Is.Not.Null, "TelemetryHooks starts telemetry from a SubsystemRegistration hook named Install");
            install.Invoke(null, null);
            Assert.That(Carrom.Game.Telemetry.Active, Is.False,
                "the editor, the tests and iOS (this release) have no sink: every call stops at once, nothing is queued");
        }
    }
}
