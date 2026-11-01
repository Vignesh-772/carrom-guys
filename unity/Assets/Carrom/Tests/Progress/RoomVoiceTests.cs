// Room voice (RoomVoice), with LiveKit and the server faked. What they protect:
// joining a room means listening, never talking, until the player turns the mic
// on; that choice is remembered; the server's no is shown and nothing connects;
// leaving hangs up, even mid-join; a muted member is neither heard nor ringed;
// a refused microphone permission turns the choice back off; a dropped call can
// be retried; a build without voice shows none; a blocked player is never heard
// in any room; and a trip to the background (iOS) rejoins the same room. And
// where the room is heard: the speaker, never the earpiece, unless picked; a
// headset that turns up takes over and the room comes back when it goes; the
// player's pick holds; the system's own audio menu is not fought; the button
// shows only with a choice.
using System;
using System.Collections.Generic;
using Carrom.Game.Net;
using Carrom.Game.Services;
using NUnit.Framework;
using UnityEngine;

namespace Carrom.Progress.Tests
{
    public class RoomVoiceTests
    {
        sealed class FakeLink : IVoiceLink
        {
            public readonly List<(string Url, string Token)> Connects = new List<(string, string)>();
            public readonly List<bool> Mic = new List<bool>();
            public readonly List<(string Id, bool Heard)> Heard = new List<(string, bool)>();
            public readonly List<AudioOutput> Routes = new List<AudioOutput>();
            public int Disconnects;
            public string ConnectError;
            public string MicError;
            public List<AudioOutput> Has = new List<AudioOutput> { AudioOutput.Speaker, AudioOutput.Earpiece };
            public AudioOutput Playing = AudioOutput.Earpiece; // where a phone in call mode starts

            public event Action<IReadOnlyCollection<string>> SpeakersChanged;
            public event Action<string> Dropped;
            public event Action RouteChanged;

            public IReadOnlyCollection<AudioOutput> Outputs => Has;
            public AudioOutput Output => Playing;

            public void Route(AudioOutput output)
            {
                Routes.Add(output);
                Playing = output;
            }

            /// <summary>The phone reports a change: these outputs now, playing from the first unless said.</summary>
            public void Phone(params AudioOutput[] outputs)
            {
                Has = new List<AudioOutput>(outputs);
                if (!Has.Contains(Playing)) Playing = AudioOutput.Speaker;
                RouteChanged?.Invoke();
            }

            /// <summary>The system's own audio menu moved the room.</summary>
            public void SystemPicks(AudioOutput output)
            {
                Playing = output;
                RouteChanged?.Invoke();
            }

#pragma warning disable CS1998 // Answers are immediate on purpose.
            public async Awaitable<string> Connect(string url, string token)
            {
                Connects.Add((url, token));
                return ConnectError;
            }

            public async Awaitable<string> SetMicrophone(bool on)
            {
                Mic.Add(on);
                return on ? MicError : null;
            }
#pragma warning restore CS1998

            public void Disconnect() => Disconnects++;
            public void SetHeard(string identity, bool heard) => Heard.Add((identity, heard));
            public void Speak(params string[] ids) => SpeakersChanged?.Invoke(ids);
            public void Drop() => Dropped?.Invoke("server went away");
        }

        readonly List<FakeLink> _links = new List<FakeLink>();
        readonly List<string> _grants = new List<string>();
        readonly List<string> _notices = new List<string>();
        Func<string, Awaitable<RoomVoiceGrant>> _answer;
        bool _savedMic;
        bool _savedIos;
        string _blocked;
        Blocklist _blocks;

        FakeLink Link => _links[_links.Count - 1];

        [SetUp]
        public void SetUp()
        {
            _savedMic = Settings.MicOn;
            Settings.MicOn = false;
            _savedIos = PlatformRules.Ios;
            // The phone's real block list stays out of it: each test has its own.
            _blocked = "";
            _blocks = new Blocklist(() => _blocked, text => _blocked = text);
            _links.Clear();
            _grants.Clear();
            _notices.Clear();
            _answer = Granted;
        }

        [TearDown]
        public void TearDown()
        {
            Settings.MicOn = _savedMic;
            PlatformRules.Ios = _savedIos;
        }

#pragma warning disable CS1998
        static async Awaitable<RoomVoiceGrant> Granted(string roomId) =>
            new RoomVoiceGrant { Url = "wss://voice.example", Token = "token-" + roomId, Room = "carrom-room-" + roomId };

        static Func<string, Awaitable<RoomVoiceGrant>> Refused(string code) => async roomId =>
            throw new ApiException(403, code, "no");
#pragma warning restore CS1998

        RoomVoice Voice(bool supported = true)
        {
            var voice = new RoomVoice(roomId =>
            {
                _grants.Add(roomId);
                return _answer(roomId);
            }, () =>
            {
                var link = new FakeLink();
                _links.Add(link);
                return link;
            }, () => supported, _blocks);
            voice.Notice += _notices.Add;
            return voice;
        }

        static void Done(Awaitable work)
        {
            var awaiter = work.GetAwaiter();
            Assert.That(awaiter.IsCompleted, Is.True, "the fakes answer at once, so the flow has run to its end");
            awaiter.GetResult();
        }

        [Test]
        public void JoiningARoomListensAndTheMicStaysOffUntilThePlayerTurnsItOn()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Assert.That(voice.State, Is.EqualTo(VoiceState.Live));
            Assert.That(Link.Connects, Is.EqualTo(new[] { ("wss://voice.example", "token-r1") }), "joined with the server's token for this room");
            Assert.That(Link.Mic, Is.Empty, "nobody is heard who has not chosen to talk");
            Assert.That(voice.Talking, Is.False);

            Done(voice.SetMicrophone(true));
            Assert.That((voice.Talking, Settings.MicOn), Is.EqualTo((true, true)), "on, and remembered");
            Assert.That(Link.Mic, Is.EqualTo(new[] { true }));

            var next = Voice();
            Done(next.Enter("r2"));
            Assert.That(Link.Mic, Is.EqualTo(new[] { true }), "the next room starts with the mic as the player last left it");
            Assert.That(next.Talking, Is.True);
        }

        [Test]
        public void EveryScreenOfTheRoomMayEnterItAndOnlyOneCallIsMade()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Done(voice.Enter("r1"));
            Done(voice.Enter("r1"));
            Assert.That((_grants.Count, _links.Count, Link.Connects.Count), Is.EqualTo((1, 1, 1)),
                "the room screen is rebuilt on every room_update, and each rebuild enters again");
        }

        [Test]
        public void TheServersNoIsShownAndNothingConnects()
        {
            _answer = Refused(ErrorCodes.VoiceNotPermitted);
            var voice = Voice();
            Done(voice.Enter("r1"));
            Assert.That(voice.State, Is.EqualTo(VoiceState.Unavailable));
            Assert.That(voice.Reason, Does.Contain("under 13"), "an under-13 account is told why, not shown a broken mic");
            Assert.That(_links, Is.Empty, "no LiveKit connection without a token");
            Done(voice.Enter("r1"));
            Assert.That(_grants.Count, Is.EqualTo(1), "a refusal is not asked again on every room_update");

            _answer = Refused(ErrorCodes.VoiceNotConfigured);
            var off = Voice();
            Done(off.Enter("r2"));
            Assert.That(off.Reason, Does.Contain("switched off"));
        }

        [Test]
        public void LeavingHangsUpEvenWhileTheTokenIsOnItsWay()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            voice.ToggleHeard("B");
            voice.Leave();
            Assert.That(Link.Disconnects, Is.EqualTo(1));
            Assert.That((voice.State, voice.RoomId, voice.IsMuted("B")), Is.EqualTo((VoiceState.Off, (string)null, false)),
                "the room and its mutes are forgotten with it");

            var pending = new AwaitableCompletionSource<RoomVoiceGrant>();
            _answer = _ => pending.Awaitable;
            var join = voice.Enter("r2");
            Assert.That(voice.State, Is.EqualTo(VoiceState.Joining));
            voice.Leave();
            int links = _links.Count;
            pending.SetResult(new RoomVoiceGrant { Url = "wss://voice.example", Token = "late" });
            Done(join);
            Assert.That(_links.Count, Is.EqualTo(links), "a token that arrives after the player left opens nothing");
            Assert.That(voice.State, Is.EqualTo(VoiceState.Off));
        }

        [Test]
        public void AMutedMemberIsNeitherHeardNorRinged()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            voice.ToggleHeard("B");
            Assert.That(Link.Heard, Is.EqualTo(new[] { ("B", false) }));
            Link.Speak("A", "B");
            Assert.That((voice.IsSpeaking("A"), voice.IsSpeaking("B")), Is.EqualTo((true, false)),
                "a ring round someone you muted would be a ring round silence");
            voice.ToggleHeard("B");
            Assert.That(Link.Heard[Link.Heard.Count - 1], Is.EqualTo(("B", true)));
        }

        [Test]
        public void ARefusedMicrophoneTurnsTheChoiceBackOffAndSaysWhy()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.MicError = RoomVoice.MicrophoneDenied;
            Done(voice.SetMicrophone(true));
            Assert.That((voice.Talking, Settings.MicOn), Is.EqualTo((false, false)),
                "a mic the phone will not open must not stay switched on, or every room would ask again");
            Assert.That(_notices, Has.Count.EqualTo(1).And.Some.Contains("Allow the microphone"));
        }

        [Test]
        public void ADroppedCallCanBeRetried()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.Drop();
            Assert.That(voice.State, Is.EqualTo(VoiceState.Unavailable));
            Assert.That(voice.Reason, Does.Contain("reconnect"));
            Done(voice.Retry());
            Assert.That(voice.State, Is.EqualTo(VoiceState.Live));
            Assert.That((_grants.Count, _links.Count), Is.EqualTo((2, 2)), "a fresh token and a fresh connection: the old token is spent");
        }

        const AudioOutput Speaker = AudioOutput.Speaker, Earpiece = AudioOutput.Earpiece,
            Headset = AudioOutput.Headset, Bluetooth = AudioOutput.Bluetooth;

        [Test]
        public void TheRoomPlaysFromTheSpeakerNotTheEarpiece()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Assert.That(Link.Routes, Is.EqualTo(new[] { Speaker }),
                "call mode on a phone means the earpiece; a carrom table is on a desk, not at an ear");
            Assert.That(voice.Output, Is.EqualTo(Speaker));

            Link.Phone(Speaker, Earpiece);
            Assert.That(Link.Routes, Has.Count.EqualTo(1), "nothing changed, so nothing is sent again");
        }

        [Test]
        public void AHeadsetThatTurnsUpTakesTheRoomAndTheSpeakerHasItBackWhenItGoes()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.Phone(Speaker, Earpiece, Headset);
            Assert.That(voice.Output, Is.EqualTo(Headset), "plugged in mid-room, as a phone call would follow it");
            Link.Phone(Speaker, Earpiece, Headset, Bluetooth);
            Assert.That(voice.Output, Is.EqualTo(Bluetooth), "the newest arrival takes over");
            Link.Phone(Speaker, Earpiece, Headset);
            Assert.That(voice.Output, Is.EqualTo(Headset), "and when it goes, what is left");
            Link.Phone(Speaker, Earpiece);
            Assert.That(voice.Output, Is.EqualTo(Speaker), "unplugged: back to the speaker, never the earpiece");

            var both = Voice();
            Done(both.Enter("r2"));
            Link.Phone(Speaker, Earpiece, Headset, Bluetooth);
            Assert.That(both.Output, Is.EqualTo(Headset), "two arriving at once: the one plugged in");
        }

        [Test]
        public void ThePlayersPickHoldsWhileThatOutputIsThere()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.Phone(Speaker, Earpiece, Bluetooth);
            Assert.That(voice.Output, Is.EqualTo(Bluetooth));

            Assert.That(voice.SwitchOutput(), Is.EqualTo(Speaker), "the button steps on, round to the start");
            Assert.That(voice.SwitchOutput(), Is.EqualTo(Earpiece));
            Link.Phone(Speaker, Earpiece, Bluetooth);
            Assert.That(voice.Output, Is.EqualTo(Earpiece), "a poll that finds the same devices does not undo the pick");

            Assert.That(voice.SwitchOutput(), Is.EqualTo(Bluetooth), "an output the phone lacks (a headset) is skipped");
            Link.Phone(Speaker, Earpiece);
            Assert.That(voice.Output, Is.EqualTo(Speaker), "the picked device went: the speaker, not the earpiece");

            voice.Leave();
            Done(voice.Enter("r2"));
            Assert.That(Link.Routes, Is.EqualTo(new[] { Speaker }), "a new room starts from the speaker again");
        }

        [Test]
        public void TheSystemsOwnAudioMenuIsNotFought()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.Phone(Speaker, Earpiece, Bluetooth);
            int sent = Link.Routes.Count;
            Link.SystemPicks(Speaker);
            Assert.That(Link.Routes.Count, Is.EqualTo(sent), "a route the player chose outside the game stands until a device comes or goes");
            Assert.That(voice.Output, Is.EqualTo(Speaker), "and the button shows where the room really is");
        }

        [Test]
        public void TheOutputButtonShowsOnlyWithSomewhereElseToGo()
        {
            var voice = Voice();
            Assert.That(voice.CanSwitchOutput, Is.False, "not in a room");
            Done(voice.Enter("r1"));
            Assert.That(voice.CanSwitchOutput, Is.True, "a phone has its speaker and its earpiece");
            Link.Phone(Speaker);
            Assert.That(voice.CanSwitchOutput, Is.False, "an iPad with nothing plugged in has only its speaker");
            voice.Leave();
            Assert.That((voice.CanSwitchOutput, voice.Output), Is.EqualTo((false, Speaker)));
        }

        [Test]
        public void ABuildWithoutVoiceOffersNone()
        {
            var voice = Voice(supported: false);
            Done(voice.Enter("r1"));
            Assert.That(voice.State, Is.EqualTo(VoiceState.Off), "the mic button draws only outside Off");
            Assert.That(_grants, Is.Empty, "and the server is not asked for a token nobody can use");
        }

        [Test]
        public void ABlockedPlayerIsNeverHeardNorRingedAndCannotBeUnmuted()
        {
            _blocks.Block("B");
            var voice = Voice();
            Done(voice.Enter("r1"));
            Assert.That(Link.Heard, Does.Contain(("B", false)), "a blocked player is unheard from the moment the call is live, in every room");
            Link.Speak("A", "B");
            Assert.That((voice.IsSpeaking("A"), voice.IsSpeaking("B"), voice.IsMuted("B")), Is.EqualTo((true, false, true)),
                "no ring round a blocked player, and their portrait shows them muted");
            int told = Link.Heard.Count;
            voice.ToggleHeard("B");
            Assert.That((voice.IsMuted("B"), Link.Heard.Count), Is.EqualTo((true, told)), "the room's unmute does not undo a block");
        }

        [Test]
        public void BlockingMidCallSilencesThemAndUnblockingGivesBackWhatTheRoomChose()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            voice.ToggleHeard("C");
            Link.Speak("B", "C");
            _blocks.Block("B");
            Assert.That(Link.Heard[Link.Heard.Count - 1], Is.EqualTo(("B", false)), "blocking someone talking stops their voice at once");
            Assert.That(voice.IsSpeaking("B"), Is.False);
            _blocks.Block("C");
            _blocks.Unblock("B");
            Assert.That(Link.Heard[Link.Heard.Count - 1], Is.EqualTo(("B", true)), "unblocked, they are heard again");
            _blocks.Unblock("C");
            Assert.That(Link.Heard[Link.Heard.Count - 1], Is.EqualTo(("C", false)), "someone muted for this room stays muted after an unblock");
        }

        [Test]
        public void ComingBackFromTheBackgroundRejoinsTheSameRoomWithItsMutes()
        {
            var voice = Voice();
            Done(voice.Enter("r1"));
            voice.ToggleHeard("B");
            var before = Link;
            Done(voice.Rejoin());
            Assert.That(before.Disconnects, Is.EqualTo(1), "the call that iOS broke in the background is hung up");
            Assert.That((voice.State, voice.RoomId, _grants.Count), Is.EqualTo((VoiceState.Live, "r1", 2)), "and the same room joined again with a fresh token");
            Assert.That(Link.Heard, Does.Contain(("B", false)), "the room's mutes survive the trip");

            voice.Leave();
            Done(voice.Rejoin());
            Assert.That(_grants.Count, Is.EqualTo(2), "a player who left the room is not put back in it");
        }

        [Test]
        public void AnIosMicrophoneRefusalPointsToSettings()
        {
            PlatformRules.Ios = true;
            var voice = Voice();
            Done(voice.Enter("r1"));
            Link.MicError = RoomVoice.MicrophoneDenied;
            Done(voice.SetMicrophone(true));
            Assert.That(_notices, Has.Some.Contains("in Settings"), "iOS asks only once; after a no, only the Settings app can allow the mic");
        }
    }
}
