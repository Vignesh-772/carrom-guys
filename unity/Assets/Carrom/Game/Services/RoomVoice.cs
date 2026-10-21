// Voice chat in a friendly room (owner's items 3–4 of 3 October 2026): while
// the player is in a room, from its lobby through its matches, they hear the
// others; the microphone is theirs to turn on, starts off, and is remembered.
// Each other member can be muted, for this room.
//
// The server decides who may talk: POST /rooms/{id}/voice hands a LiveKit
// token only to a member of that open room, never to an under-13 account, and
// not while the `voice` flag is off. This class just follows that answer.
//
// The audio itself is LiveKit's, behind IVoiceLink, which Carrom.Voice (the
// assembly with the LiveKit package) installs at start-up. Without it (the
// compile harness, the tests, a platform LiveKit does not build for) voice is
// simply not offered, and nothing on screen mentions it. On iOS ClientConfig's
// voice_ios can withdraw it too (PlatformRules.Voice).
//
// A player this phone has blocked (Blocklist) is never heard, in any room,
// and cannot be unmuted until unblocked.
using System;
using System.Collections.Generic;
using Carrom.Game.Net;
using UnityEngine;

namespace Carrom.Game.Services
{
    /// <summary>The audio side of room voice: one LiveKit room at a time.</summary>
    public interface IVoiceLink
    {
        /// <summary>Joins the room the token is for, listening only. Null once connected, else why not.</summary>
        Awaitable<string> Connect(string url, string token);

        /// <summary>Leaves, and stops the microphone. Safe to call at any point, twice.</summary>
        void Disconnect();

        /// <summary>
        /// Starts or stops sending this player's voice. Null when it is now as asked;
        /// <see cref="RoomVoice.MicrophoneDenied"/> when the player refused the permission.
        /// </summary>
        Awaitable<string> SetMicrophone(bool on);

        /// <summary>Whether this player hears the member with that identity (their public id).</summary>
        void SetHeard(string identity, bool heard);

        /// <summary>The identities talking right now, this player's own included. Raised on Unity's main thread.</summary>
        event Action<IReadOnlyCollection<string>> SpeakersChanged;

        /// <summary>The connection is gone for good (LiveKit already retried). Raised on Unity's main thread.</summary>
        event Action<string> Dropped;
    }

    /// <summary>Where room voice gets its link. Null means this build has no voice.</summary>
    public static class VoiceLinks
    {
        public static Func<IVoiceLink> Create;
    }

    public enum VoiceState
    {
        /// <summary>Not in a room's voice.</summary>
        Off,
        Joining,
        Live,
        /// <summary>The server said no, or LiveKit could not be reached: <see cref="RoomVoice.Reason"/> says which.</summary>
        Unavailable,
    }

    public sealed class RoomVoice
    {
        public const string MicrophoneDenied = "microphone_denied";

        public static RoomVoice Shared { get; set; } =
            new RoomVoice(roomId => Economy.Shared.RoomVoice(roomId), () => VoiceLinks.Create?.Invoke(), () => VoiceLinks.Create != null && PlatformRules.Voice);

        readonly Func<string, Awaitable<RoomVoiceGrant>> _grant;
        readonly Func<IVoiceLink> _createLink;
        readonly Func<bool> _supported;
        readonly Blocklist _blocks;
        readonly HashSet<string> _muted = new HashSet<string>();
        /// <summary>The blocked ids the live link has been told not to play.</summary>
        HashSet<string> _blockedOnLink = new HashSet<string>();
        HashSet<string> _speaking = new HashSet<string>();
        IVoiceLink _link;
        int _attempt;

        public RoomVoice(Func<string, Awaitable<RoomVoiceGrant>> grant, Func<IVoiceLink> createLink, Func<bool> supported, Blocklist blocks = null)
        {
            _grant = grant;
            _createLink = createLink;
            _supported = supported;
            _blocks = blocks ?? Blocklist.Shared;
            _blocks.Changed += ApplyBlocks;
        }

        /// <summary>False when this build has no voice: the screens then show none of it.</summary>
        public bool Supported => _supported();

        public VoiceState State { get; private set; }
        /// <summary>Why voice is <see cref="VoiceState.Unavailable"/>, ready to show.</summary>
        public string Reason { get; private set; }
        /// <summary>The room whose voice this is (or is joining).</summary>
        public string RoomId { get; private set; }
        /// <summary>Whether this player's voice is going out right now.</summary>
        public bool Talking { get; private set; }
        /// <summary>What the player chose for the microphone; it goes live with the room.</summary>
        public bool MicWanted => Settings.MicOn;
        public IReadOnlyCollection<string> Speaking => _speaking;

        /// <summary>Anything above changed.</summary>
        public event Action Changed;
        /// <summary>Something the player should be told once (a toast).</summary>
        public event Action<string> Notice;

        public bool IsSpeaking(string publicId) => publicId != null && _speaking.Contains(publicId);
        public bool IsMuted(string publicId) => publicId != null && (_muted.Contains(publicId) || _blocks.IsBlocked(publicId));

        /// <summary>
        /// Joins the voice of that room, listening; the microphone follows the saved choice.
        /// Calling it again for the same room changes nothing, so every screen of the room can
        /// call it. A room that refused stays refused until the player leaves it or retries.
        /// </summary>
        public async Awaitable Enter(string roomId)
        {
            if (string.IsNullOrEmpty(roomId) || !Supported) return;
            if (roomId == RoomId && State != VoiceState.Off) return;
            if (RoomId != null) Leave();
            RoomId = roomId;
            await Join();
        }

        /// <summary>
        /// Hangs up and joins the same room again, keeping its mutes: iOS breaks LiveKit's
        /// platform audio across a trip to the background (IosLifecycle calls this).
        /// </summary>
        public async Awaitable Rejoin()
        {
            if (RoomId == null || (State != VoiceState.Live && State != VoiceState.Joining)) return;
            Drop();
            await Join();
        }

        /// <summary>Tries again after <see cref="VoiceState.Unavailable"/>.</summary>
        public async Awaitable Retry()
        {
            if (RoomId == null || State != VoiceState.Unavailable) return;
            await Join();
        }

        async Awaitable Join()
        {
            int attempt = ++_attempt;
            State = VoiceState.Joining;
            Reason = null;
            Raise();

            RoomVoiceGrant grant;
            try
            {
                grant = await _grant(RoomId);
            }
            catch (ApiException e)
            {
                if (attempt == _attempt) Refuse(Why(e.Code));
                return;
            }
            catch (Exception e)
            {
                Debug.Log("[carrom] voice grant: " + e.Message);
                if (attempt == _attempt) Refuse(Why(ErrorCodes.Unknown));
                return;
            }
            if (attempt != _attempt) return;
            if (grant == null || !grant.Usable)
            {
                Refuse(Why(ErrorCodes.Unknown));
                return;
            }

            var link = _createLink();
            if (link == null)
            {
                Refuse("Voice chat isn't available on this phone.");
                return;
            }
            link.SpeakersChanged += OnSpeakers;
            link.Dropped += OnDropped;
            _link = link;
            string error = await link.Connect(grant.Url, grant.Token);
            if (attempt != _attempt)
            {
                // Left while connecting: a leave during a pending connect does nothing in
                // LiveKit, so this one has to be hung up now that it has finished.
                link.Disconnect();
                return;
            }
            if (error != null)
            {
                Debug.Log("[carrom] voice connect: " + error);
                Drop();
                Refuse("Couldn't connect voice chat. Tap the mic to try again.");
                return;
            }
            State = VoiceState.Live;
            foreach (var id in _muted) link.SetHeard(id, false);
            _blockedOnLink = new HashSet<string>(_blocks.All);
            foreach (var id in _blockedOnLink) link.SetHeard(id, false);
            Raise();
            if (Settings.MicOn) await ApplyMicrophone(true, attempt);
        }

        /// <summary>Leaves the room's voice: the room was left or closed, or the player went home.</summary>
        public void Leave()
        {
            _attempt++;
            Drop();
            bool changed = State != VoiceState.Off || RoomId != null;
            RoomId = null;
            State = VoiceState.Off;
            Reason = null;
            _muted.Clear();
            if (changed) Raise();
        }

        /// <summary>The mic button: remembered, and applied at once when live.</summary>
        public async Awaitable SetMicrophone(bool on)
        {
            Settings.MicOn = on;
            Raise();
            if (State == VoiceState.Live) await ApplyMicrophone(on, _attempt);
        }

        /// <summary>Mutes or unmutes one member for the rest of this room. A blocked one stays muted.</summary>
        public void ToggleHeard(string publicId)
        {
            if (string.IsNullOrEmpty(publicId) || _blocks.IsBlocked(publicId)) return;
            bool heard = _muted.Contains(publicId);
            if (heard) _muted.Remove(publicId);
            else _muted.Add(publicId);
            if (State == VoiceState.Live) _link?.SetHeard(publicId, heard);
            if (!heard) _speaking.Remove(publicId);
            Raise();
        }

        async Awaitable ApplyMicrophone(bool on, int attempt)
        {
            var link = _link;
            if (link == null) return;
            string error = await link.SetMicrophone(on);
            if (attempt != _attempt || link != _link) return;
            if (error == null)
            {
                Talking = on;
            }
            else
            {
                Talking = false;
                if (on) Settings.MicOn = false;
                Notice?.Invoke(error == MicrophoneDenied ? MicrophoneDeniedNotice : "Couldn't turn the microphone on.");
            }
            Raise();
        }

        /// <summary>
        /// What a refused microphone tells the player. iOS asks only once; after a no, only
        /// the Settings app can turn it on.
        /// </summary>
        public static string MicrophoneDeniedNotice => PlatformRules.Ios
            ? "Allow the microphone for Carrom Guys in Settings to talk in rooms."
            : "Allow the microphone for Carrom Guys to talk in rooms.";

        /// <summary>A block or unblock while live: the link stops (or starts again) playing that member.</summary>
        void ApplyBlocks()
        {
            var now = new HashSet<string>(_blocks.All);
            var link = State == VoiceState.Live ? _link : null;
            foreach (var id in now)
            {
                _speaking.Remove(id);
                if (link != null && !_blockedOnLink.Contains(id)) link.SetHeard(id, false);
            }
            foreach (var id in _blockedOnLink)
                if (link != null && !now.Contains(id)) link.SetHeard(id, !_muted.Contains(id));
            if (link != null) _blockedOnLink = now;
            Raise();
        }

        void OnSpeakers(IReadOnlyCollection<string> ids)
        {
            var now = new HashSet<string>();
            foreach (var id in ids)
                if (!_muted.Contains(id) && !_blocks.IsBlocked(id)) now.Add(id);
            if (now.SetEquals(_speaking)) return;
            _speaking = now;
            Raise();
        }

        void OnDropped(string why)
        {
            Debug.Log("[carrom] voice dropped: " + why);
            Drop();
            if (RoomId == null) return;
            Refuse("Voice chat disconnected. Tap the mic to reconnect.");
        }

        void Drop()
        {
            var link = _link;
            _link = null;
            Talking = false;
            _speaking = new HashSet<string>();
            if (link == null) return;
            link.SpeakersChanged -= OnSpeakers;
            link.Dropped -= OnDropped;
            link.Disconnect();
        }

        void Refuse(string why)
        {
            State = VoiceState.Unavailable;
            Reason = why;
            Raise();
        }

        void Raise() => Changed?.Invoke();

        /// <summary>The server's no, in words.</summary>
        public static string Why(string code) => code switch
        {
            ErrorCodes.VoiceNotPermitted => "Voice chat isn't available for players under 13.",
            ErrorCodes.VoiceNotConfigured or ErrorCodes.FeatureDisabled => "Voice chat is switched off right now.",
            ErrorCodes.NoSuchRoom => "You're not in this room any more.",
            ErrorCodes.Network => "No connection for voice chat. Tap the mic to try again.",
            _ => "Couldn't start voice chat. Tap the mic to try again.",
        };
    }
}
