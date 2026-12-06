// Room voice's audio on the iPhone (Plugins/iOS/CallAudio.mm). What they protect:
// the plugin defines every function LiveKitVoiceLink imports, so the build links;
// a room plays from the speaker unless the player picked the earpiece, even after
// something sets the session up again behind the plugin's back; and WebRTC's own
// session settings are found whatever prefix LiveKit's WebRTC gives its classes.
//
// dotnet/Carrom.IosAds.Tests runs these without Unity (tool/check.sh); Unity runs
// them on any target. They read the plugin's text: nothing else on this side can
// run Objective-C.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class IosCallAudioTests
    {
        const string PluginPath = "unity/Assets/Plugins/iOS/CallAudio.mm";
        const string LinkPath = "unity/Assets/Carrom/Game/Voice/LiveKitVoiceLink.cs";

        static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relative));

        static string Read(string relative) => File.ReadAllText(RepoPath(relative));

        /// <summary>A C function's text, from its signature to the closing brace indented as the signature is.</summary>
        static string Body(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), $"CallAudio.mm has no {signature}");
            int line = source.LastIndexOf('\n', start) + 1;
            string indent = source.Substring(line, start - line);
            var end = Regex.Match(source.Substring(start), "^" + Regex.Escape(indent) + @"\}", RegexOptions.Multiline);
            Assert.That(end.Success, Is.True, $"{signature} has no end");
            return source.Substring(start, end.Index + end.Length);
        }

        [Test]
        public void TheCallAudioPluginHasEveryFunctionTheVoiceLinkCalls()
        {
            string mm = Read(PluginPath);
            int externC = mm.IndexOf("extern \"C\" {", StringComparison.Ordinal);
            Assert.That(externC, Is.GreaterThan(0));
            var defined = new HashSet<string>(Regex.Matches(mm.Substring(externC), @"^(?:int|void) (Carrom\w+)\(", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value));
            var imported = Regex.Matches(Read(LinkPath), @"static extern \w+ (Carrom\w+)\(").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.That(imported, Has.Count.EqualTo(4), "LiveKitVoiceLink imports Enter, Leave, Route and State");
            foreach (var name in imported)
                Assert.That(defined, Does.Contain(name),
                    $"LiveKitVoiceLink imports {name}; the iPhone build fails to link unless CallAudio.mm defines it inside extern \"C\"");
        }

        [Test]
        public void OnTheIphoneARoomPlaysFromTheEarpieceOnlyWhenThatIsThePick()
        {
            string mm = Read(PluginPath);
            Assert.That(Body(mm, "void Apply(int output)"), Does.Contain("picked = output;"),
                "Apply remembers the output it chose, so the poll knows what to put back");
            Assert.That(Body(mm, "void CarromCallAudio_Enter()"), Does.Contain("picked = Speaker;"),
                "every room starts on the speaker");
            string state = Body(mm, "int CarromCallAudio_State()");
            Assert.That(Regex.IsMatch(state, @"if \(playing == Earpiece && picked != Earpiece[^)]*\) Apply\(picked\);"), Is.True,
                "when anything (WebRTC setting the session up again as the mic starts, an interruption) moves a room onto the " +
                "earpiece the player did not pick, the twice-a-second poll puts the pick back: RoomVoice sends a route only " +
                "when outputs come or go, so nothing else would");
        }

        [Test]
        public void WebRtcsSessionSettingsAreFoundWhateverPrefixItsClassesCarry()
        {
            string mm = Read(PluginPath);
            Assert.That(Body(mm, "void TellWebRtc("), Does.Contain("WebRtcConfiguration()"),
                "the settings class comes from the lookup, never from one hard-coded name");
            string lookup = Body(mm, "Class WebRtcConfiguration()");
            Assert.That(lookup, Does.Contain("objc_copyClassList").And.Contain("\"RTCAudioSessionConfiguration\""),
                "a WebRTC built with RTC_OBJC_PREFIX (LiveKit's Swift SDK has LKRTCAudioSessionConfiguration) is found by the name's end");
            Assert.That(lookup, Does.Contain("class_getName"),
                "the search reads names without messaging the classes, which would initialise every one of them");
        }
    }
}
