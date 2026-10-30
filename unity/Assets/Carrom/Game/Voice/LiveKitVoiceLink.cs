// The LiveKit side of room voice (RoomVoice is the rest). Its own assembly,
// beside the LiveKit package, so Carrom.Game and the compile harness never
// need the package: this file installs itself into VoiceLinks at start-up.
//
// Audio runs on WebRTC's platform audio module, not Unity's Microphone: that is
// what gives a phone its echo canceller and noise suppressor, so a speakerphone
// does not feed the other players their own voices and the clack of the board
// back. Remote voices play straight to the device with no AudioSource.
//
// The microphone is only open while the player has it on: off unpublishes the
// track and stops recording, so the phone's mic indicator goes out too.
//
// iOS, where LiveKit documents known problems with platform audio: the
// microphone permission is asked here before platform audio starts recording
// (LiveKit asks only on Android, and a refused iOS mic records silence without
// an error); after a call the game's own audio is put back
// (IosNative.AfterCall), since disposing platform audio stops Unity's output
// there; and a trip to the background rejoins the call (IosLifecycle). Info.plist's microphone purpose string and
// the -ObjC link flag LiveKit's library needs come from Editor/IosBuild.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using Carrom.Game.Services;
using LiveKit;
using LiveKit.Proto;
using UnityEngine;

namespace Carrom.Voice
{
    public sealed class LiveKitVoiceLink : IVoiceLink
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install() => VoiceLinks.Create = () => new LiveKitVoiceLink();

        Room _room;
        PlatformAudio _audio;
        PlatformAudioSource _source;
        LocalAudioTrack _track;
        bool _closed;
        bool _inCall;
        readonly HashSet<string> _unheard = new HashSet<string>();

        public event Action<IReadOnlyCollection<string>> SpeakersChanged;
        public event Action<string> Dropped;

        public async Awaitable<string> Connect(string url, string token)
        {
            if (PlatformRules.RunningOnIos)
            {
                // Platform audio starts recording as it is created. Asked first, the player
                // answers iOS's microphone alert before WebRTC opens the mic, not while it does;
                // a no still joins, listening (SetMicrophone then points to Settings).
                await IosNative.MayRecord();
                if (_closed) return "closed";
            }
            IosNative.BeforeCall();
            try
            {
                _audio = new PlatformAudio();
            }
            catch (Exception e)
            {
                IosNative.AfterCall();
                return "platform audio: " + e.Message;
            }
            // Listening only until the player turns the mic on, so joining a room does not
            // keep iOS's microphone indicator lit.
            if (PlatformRules.RunningOnIos)
            {
                try { _audio.StopRecording(); }
                catch (Exception) { /* not recording */ }
            }
            _inCall = CallAudio.Enter();
            var room = new Room();
            room.ActiveSpeakersChanged += OnSpeakers;
            room.TrackSubscribed += OnSubscribed;
            room.DisconnectedWithReason += OnDisconnected;
            _room = room;
            var connect = room.Connect(url, token, new LiveKit.RoomOptions { AutoSubscribe = true });
            await connect;
            if (_closed)
            {
                // Disconnect while the connect was pending did nothing; it has finished now.
                room.Disconnect();
                Release();
                return "closed";
            }
            if (connect.IsError)
            {
                Release();
                return "LiveKit refused the connection";
            }
            return null;
        }

        public void Disconnect()
        {
            if (_closed) return;
            _closed = true;
            StopMicrophone();
            var room = _room;
            if (room == null) return;
            room.Disconnect();
            if (!room.IsConnected) Release();
        }

        public async Awaitable<string> SetMicrophone(bool on)
        {
            if (_closed || _room == null || !_room.IsConnected) return "not connected";
            if (!on)
            {
                StopMicrophone();
                return null;
            }
            if (_track != null) return null;

            // iOS: ask here (LiveKit does not). Android: StartRecording asks for RECORD_AUDIO.
            if (!await IosNative.MayRecord()) return RoomVoice.MicrophoneDenied;
            if (_closed || _audio == null) return "not connected";
            string refused = await Drive(_audio.StartRecording());
            if (refused != null) return refused;
            if (_closed) return "not connected";

            _source = new PlatformAudioSource(_audio, new AudioProcessingOptions
            {
                EchoCancellation = true,
                NoiseSuppression = true,
                AutoGainControl = true,
                PreferHardware = true,
            });
            _track = LocalAudioTrack.CreateAudioTrack("microphone", _source, _room);
            var publish = _room.LocalParticipant.PublishTrack(_track, new TrackPublishOptions
            {
                // Speech only: 32 kbps Opus with silence left out (DTX) is plenty for a table of four.
                AudioEncoding = new AudioEncoding { MaxBitrate = 32000 },
                Dtx = true,
                Source = TrackSource.SourceMicrophone,
            });
            await publish;
            if (publish.IsError)
            {
                StopMicrophone();
                return "could not publish the microphone";
            }
            return null;
        }

        public void SetHeard(string identity, bool heard)
        {
            if (string.IsNullOrEmpty(identity)) return;
            if (heard) _unheard.Remove(identity);
            else _unheard.Add(identity);
            if (_room != null && _room.RemoteParticipants.TryGetValue(identity, out var participant))
                foreach (var publication in participant.Tracks.Values)
                    if (publication.Kind == TrackKind.KindAudio) publication.SetSubscribed(heard);
        }

        void OnSubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            // Someone muted here who starts talking later is never subscribed to.
            if (participant != null && _unheard.Contains(participant.Identity)) publication.SetSubscribed(false);
        }

        void OnSpeakers(List<Participant> speakers)
        {
            var ids = new List<string>();
            foreach (var p in speakers)
                if (p != null && !string.IsNullOrEmpty(p.Identity)) ids.Add(p.Identity);
            SpeakersChanged?.Invoke(ids);
        }

        void OnDisconnected(Room room, DisconnectReason reason)
        {
            if (room != _room) return;
            bool ours = _closed || reason == DisconnectReason.ClientInitiated;
            StopMicrophone();
            Release();
            if (!ours) Dropped?.Invoke(reason.ToString());
        }

        void StopMicrophone()
        {
            var track = _track;
            _track = null;
            if (track != null && _room != null && _room.IsConnected)
            {
                try { _room.LocalParticipant.UnpublishTrack(track, true); }
                catch (Exception e) { Debug.Log("[carrom] voice unpublish: " + e.Message); }
            }
            _source?.Dispose();
            _source = null;
            try { _audio?.StopRecording(); }
            catch (Exception) { /* not recording */ }
        }

        void Release()
        {
            var room = _room;
            _room = null;
            if (room != null)
            {
                room.ActiveSpeakersChanged -= OnSpeakers;
                room.TrackSubscribed -= OnSubscribed;
                room.DisconnectedWithReason -= OnDisconnected;
            }
            if (_audio != null)
            {
                _audio.Dispose();
                _audio = null;
                IosNative.AfterCall();
            }
            if (_inCall) CallAudio.Leave();
            _inCall = false;
        }

        /// <summary>
        /// Runs one of the SDK's coroutines to its end without a MonoBehaviour. Null when it
        /// finished; <see cref="RoomVoice.MicrophoneDenied"/> when the player refused the mic.
        /// </summary>
        static async Awaitable<string> Drive(IEnumerator routine)
        {
            try
            {
                while (routine.MoveNext()) await Awaitable.NextFrameAsync();
                return null;
            }
            catch (InvalidOperationException e)
            {
                return e.Message.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0 ? RoomVoice.MicrophoneDenied : e.Message;
            }
        }
    }

    /// <summary>
    /// The phone's audio mode for a call, through Voice.androidlib: communication mode (so the
    /// hardware echo canceller runs) and the loudspeaker, or a headset when one is connected.
    /// Everywhere else the OS's own routing stands.
    /// </summary>
    static class CallAudio
    {
        const string Bridge = "in.vickyapp.carromguys.voice.CallAudio";

        public static bool Enter() => Call("enter");

        public static void Leave() => Call("leave");

        static bool Call(string method)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var bridge = new AndroidJavaClass(Bridge);
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                bridge.CallStatic(method, activity);
                return true;
            }
            catch (Exception e)
            {
                Debug.Log("[carrom] call audio " + method + ": " + e.Message);
                return false;
            }
#else
            return false;
#endif
        }
    }
}
