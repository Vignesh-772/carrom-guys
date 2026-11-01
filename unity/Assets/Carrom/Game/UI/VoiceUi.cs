// What room voice looks like: the mic button, where the room is heard (speaker,
// earpiece, headset, Bluetooth), a ring round whoever is talking, and a mute
// button on each other member. Every piece follows RoomVoice.Shared
// for as long as it is on screen, so the room screen (rebuilt on every
// room_update) and the match HUD both stay current without being rebuilt.
// When this build has no voice, none of it is drawn.
using System;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class VoiceUi
    {
        static readonly Color SpeakingColour = Ui.Hex("#4fe08a");

        /// <summary>
        /// The mic toggle. Green while this player's voice is going out; tapping it when voice
        /// is unavailable says why, and retries when retrying can help.
        /// </summary>
        public static VisualElement MicButton(float size = 100)
        {
            var holder = new VisualElement { name = "voice-mic", pickingMode = PickingMode.Ignore };
            holder.Size(size, size);
            Follow(holder, () =>
            {
                var voice = RoomVoice.Shared;
                holder.Clear();
                bool shown = voice.Supported && voice.State != VoiceState.Off;
                holder.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                // No button at all while hidden: a hidden one is still a (zero-sized) touch target.
                if (!shown) return;
                bool live = voice.State == VoiceState.Live;
                bool on = live ? voice.Talking : voice.MicWanted && voice.State == VoiceState.Joining;
                var button = Ui.IconButton(on ? "mic" : "mic_off", () => Tap(voice), on ? "claim" : "wood", size);
                if (!live) button.style.opacity = 0.6f;
                holder.Add(button);
            });
            return holder;
        }

        static void Tap(RoomVoice voice)
        {
            switch (voice.State)
            {
                case VoiceState.Live:
                    voice.SetMicrophone(!voice.Talking).Forget("voice.mic");
                    break;
                case VoiceState.Unavailable:
                    App.Instance?.Ui.Toast(voice.Reason);
                    voice.Retry().Forget("voice.retry");
                    break;
                case VoiceState.Joining:
                    App.Instance?.Ui.Toast("Connecting voice chat…");
                    break;
            }
        }

        /// <summary>
        /// Where the room is heard. Tapping moves it to the next output this phone has. Drawn only
        /// while voice is live and there is a choice (an iPad with nothing plugged in has none).
        /// </summary>
        public static VisualElement OutputButton(float size = 100)
        {
            var holder = new VisualElement { name = "voice-output", pickingMode = PickingMode.Ignore };
            holder.Size(size, size);
            FollowOutput(holder, output => Ui.IconButton(IconOf(output), () =>
            {
                var now = RoomVoice.Shared.SwitchOutput();
                App.Instance?.Ui.Toast("Voice chat: " + NameOf(now));
            }, "wood", size));
            return holder;
        }

        /// <summary>The same choice with its name on it, for the pause menu of a room's match.</summary>
        public static VisualElement OutputMenuButton()
        {
            var holder = new VisualElement { name = "voice-output-menu", pickingMode = PickingMode.Ignore };
            FollowOutput(holder, output => Ui.KitButton("Voice: " + NameOf(output), () => RoomVoice.Shared.SwitchOutput(),
                Ui.Look.Cream, IconOf(output), 140, 44));
            return holder;
        }

        public static string IconOf(AudioOutput output) => output switch
        {
            AudioOutput.Earpiece => "phone_in_talk",
            AudioOutput.Headset => "headphones",
            AudioOutput.Bluetooth => "bluetooth",
            _ => "volume_up",
        };

        public static string NameOf(AudioOutput output) => output switch
        {
            AudioOutput.Earpiece => "Earpiece",
            AudioOutput.Headset => "Headphones",
            AudioOutput.Bluetooth => "Bluetooth",
            _ => "Speaker",
        };

        /// <summary>
        /// Draws <paramref name="build"/>'s button for the current output while there is a choice.
        /// Rebuilt only when that changes, not on every word someone says, so a press survives.
        /// </summary>
        static void FollowOutput(VisualElement holder, Func<AudioOutput, VisualElement> build)
        {
            AudioOutput? drawn = null;
            Follow(holder, () =>
            {
                var voice = RoomVoice.Shared;
                bool shown = voice.Supported && voice.State == VoiceState.Live && voice.CanSwitchOutput;
                AudioOutput? now = shown ? voice.Output : (AudioOutput?)null;
                holder.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (now == drawn) return;
                drawn = now;
                holder.Clear();
                if (now is AudioOutput output) holder.Add(build(output));
            });
        }

        /// <summary>A green ring round <paramref name="face"/> while that member is talking.</summary>
        public static void SpeakingRing(VisualElement face, string publicId, float size)
        {
            if (string.IsNullOrEmpty(publicId)) return;
            var ring = new VisualElement { name = "voice-ring", pickingMode = PickingMode.Ignore };
            float pad = size * 0.06f;
            ring.style.position = Position.Absolute;
            ring.style.left = ring.style.top = -pad;
            ring.style.width = ring.style.height = size + 2 * pad;
            float width = Mathf.Max(4, size * 0.05f);
            ring.style.borderTopWidth = ring.style.borderBottomWidth = ring.style.borderLeftWidth = ring.style.borderRightWidth = width;
            ring.style.borderTopColor = ring.style.borderBottomColor = ring.style.borderLeftColor = ring.style.borderRightColor = SpeakingColour;
            var radius = new Length(50, LengthUnit.Percent);
            ring.style.borderTopLeftRadius = ring.style.borderTopRightRadius = ring.style.borderBottomLeftRadius = ring.style.borderBottomRightRadius = radius;
            face.Add(ring);
            Follow(ring, () => ring.style.display = RoomVoice.Shared.IsSpeaking(publicId) ? DisplayStyle.Flex : DisplayStyle.None);
        }

        /// <summary>A small speaker on another member's portrait: tap to stop (or start) hearing them.</summary>
        public static VisualElement MuteButton(string publicId, float size = 64)
        {
            var holder = new VisualElement { name = "voice-mute", pickingMode = PickingMode.Ignore };
            holder.Size(size, size);
            Follow(holder, () =>
            {
                var voice = RoomVoice.Shared;
                holder.Clear();
                bool shown = voice.State == VoiceState.Live && !string.IsNullOrEmpty(publicId);
                holder.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (!shown) return;
                bool muted = voice.IsMuted(publicId);
                holder.Add(Ui.IconButton(muted ? "volume_off" : "volume_up", () =>
                {
                    voice.ToggleHeard(publicId);
                    App.Instance?.Ui.Toast(voice.IsMuted(publicId) ? "Muted for this room" : "Unmuted");
                }, muted ? "danger" : "cream", size));
            });
            return holder;
        }

        /// <summary>Runs <paramref name="refresh"/> now and on every RoomVoice change while <paramref name="e"/> is on a panel.</summary>
        static void Follow(VisualElement e, Action refresh)
        {
            Action onChange = () => refresh();
            e.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                RoomVoice.Shared.Changed -= onChange;
                RoomVoice.Shared.Changed += onChange;
                refresh();
            });
            e.RegisterCallback<DetachFromPanelEvent>(_ => RoomVoice.Shared.Changed -= onChange);
            refresh();
        }

        /// <summary>Toasts what room voice has to say once (microphone refused, and the like). Call once.</summary>
        public static void ShowNotices(UiRoot ui)
        {
            RoomVoice.Shared.Notice -= _notice;
            _notice = text => ui.Toast(text);
            RoomVoice.Shared.Notice += _notice;
        }

        static Action<string> _notice;
    }
}
