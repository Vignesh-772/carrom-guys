// The game's recurring pieces: portraits in rimmed frames, the turn-timer
// ring, the level star, progress bars, currency pills, ribbons, header
// plates, stars, division shields and trophy rows. All drawn from the kit.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    /// <summary>Character portraits from Resources/Carrom/UI/Portraits (tools/make_portraits.mjs).</summary>
    public static class Portraits
    {
        public const string Player = "player";
        static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        static readonly Dictionary<string, Texture2D> Busts = new Dictionary<string, Texture2D>();

        /// <summary>
        /// A story bust (the face on a drawn torso, no backdrop), or its dimmed, desaturated
        /// twin for a speaker who is listening. Null for anyone without one (circuit players):
        /// the story then shows their round portrait instead.
        /// </summary>
        public static Texture2D Bust(string id, bool listening = false)
        {
            id = string.IsNullOrEmpty(id) ? Player : id;
            string key = listening ? id + "_dim" : id;
            if (Busts.TryGetValue(key, out var t)) return t;
            t = Resources.Load<Texture2D>("Carrom/UI/Portraits/Busts/" + key);
            if (t == null && listening) t = Bust(id);
            Busts[key] = t;
            return t;
        }

        /// <summary>
        /// Let every story bust go (the story calls it as a beat closes): about half a megabyte
        /// each, sixty of them, and only a story beat shows them.
        /// </summary>
        public static void ReleaseBusts()
        {
            var seen = new HashSet<Texture2D>();
            foreach (var t in Busts.Values)
                if (t != null && seen.Add(t)) Resources.UnloadAsset(t);
            Busts.Clear();
        }

        /// <summary>The shipped player avatars, as the server accepts them (carrom/profile.rs).</summary>
        public const int AvatarCount = 24;

        public static string AvatarId(int n) => "avatar_" + n.ToString("00");

        /// <summary>A player avatar by id; null for an unknown one.</summary>
        public static Texture2D Avatar(string avatarId)
        {
            if (string.IsNullOrEmpty(avatarId)) return null;
            string key = "Avatars/" + avatarId;
            if (Cache.TryGetValue(key, out var t)) return t;
            t = Resources.Load<Texture2D>("Carrom/UI/Portraits/" + key);
            Cache[key] = t;
            return t;
        }

        public static Texture2D Get(string id)
        {
            id = string.IsNullOrEmpty(id) ? Player : id;
            // The phone's owner wears the avatar they picked on their profile.
            if (id == Player)
            {
                var chosen = Avatar(Services.Settings.Avatar);
                if (chosen != null) return chosen;
            }
            if (Cache.TryGetValue(id, out var t)) return t;
            t = Resources.Load<Texture2D>("Carrom/UI/Portraits/" + id);
            if (t == null && id != Player) t = Get(Player);
            Cache[id] = t;
            return t;
        }

        // Faces for computer opponents that are not career characters, so casual games
        // still show a person; picked by name so the same bot keeps the same face.
        static readonly string[] Casual = { "arul", "prakash", "nisha", "gopi", "divya", "imran", "lakshmi", "farhan" };

        public static string ForComputer(string name)
        {
            int h = 0;
            foreach (char c in name ?? "") h = h * 31 + c;
            return Casual[(h & 0x7fffffff) % Casual.Length];
        }

        /// <summary>
        /// Another player's face (a friend, a sender): the avatar they picked, as a portrait
        /// id Get understands, else a face chosen by their name.
        /// </summary>
        public static string ForPlayer(string name, string avatarId) =>
            Avatar(avatarId) != null ? "Avatars/" + avatarId : ForComputer(name);

        /// <summary>
        /// The face for a seat: a career character's own, the player's avatar for the
        /// phone's owner, and a face chosen by name for everyone else (bots, friends
        /// at a pass-and-play table, online opponents), so no two seats look alike.
        /// </summary>
        public static string ForSeat(Carrom.Game.Play.SeatInfo seat)
        {
            if (!string.IsNullOrEmpty(seat.CharacterId)) return seat.CharacterId;
            if (seat.Kind != Carrom.Game.Play.SeatKind.Computer && seat.Name == Carrom.Game.Services.Settings.PlayerName) return Player;
            return ForComputer(seat.Name);
        }
    }

    /// <summary>A circular progress arc drawn with the vector painter (the turn timer).</summary>
    public sealed class RingMeter : VisualElement
    {
        float _fraction = 1f;
        Color _colour = Color.white;
        float _thickness = 12f;

        public RingMeter()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public float Fraction
        {
            get => _fraction;
            set
            {
                value = Mathf.Clamp01(value);
                if (Mathf.Approximately(value, _fraction)) return;
                _fraction = value;
                MarkDirtyRepaint();
            }
        }

        public Color Colour
        {
            get => _colour;
            set
            {
                _colour = value;
                MarkDirtyRepaint();
            }
        }

        public float Thickness
        {
            get => _thickness;
            set
            {
                _thickness = value;
                MarkDirtyRepaint();
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            if (_fraction <= 0.001f) return;
            var r = contentRect;
            float radius = Mathf.Min(r.width, r.height) / 2 - _thickness / 2;
            if (radius <= 0) return;
            var p = ctx.painter2D;
            p.lineWidth = _thickness;
            p.lineCap = LineCap.Round;
            p.strokeColor = _colour;
            p.BeginPath();
            p.Arc(r.center, radius, Angle.Degrees(-90), Angle.Degrees(-90 + 360 * _fraction));
            p.Stroke();
        }
    }

    public static class Widgets
    {
        /// <summary>A round portrait in a rimmed frame (gold, silver, wood or blue).</summary>
        /// <summary>The tint a locked face wears: darkened and drained of colour, never see-through.</summary>
        public static readonly Color LockedTint = new Color(0.42f, 0.4f, 0.39f);

        public static VisualElement Portrait(string portraitId, float size, string frame = "gold", bool locked = false)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.Size(size, size);
            float inner = size * 0.86f;
            // An opaque disc under the face, so a road or a card behind never shows through it.
            var back = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#2a1a12")).Round(inner / 2);
            back.style.position = Position.Absolute;
            back.style.left = back.style.top = (size - inner) / 2;
            back.Size(inner, inner);
            box.Add(back);
            var img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.style.position = Position.Absolute;
            img.style.left = img.style.top = (size - inner) / 2;
            img.Size(inner, inner);
            img.Picture(Portraits.Get(portraitId), locked ? LockedTint : (Color?)null);
            img.name = "portrait-image";
            box.Add(img);
            var rim = Kit.ImageWidth("frame_" + frame, size);
            rim.style.position = Position.Absolute;
            rim.style.left = rim.style.top = 0;
            box.Add(rim);
            return box;
        }

        /// <summary>Swap the face in a Portrait element.</summary>
        public static void SetPortrait(VisualElement portrait, string portraitId)
        {
            var img = portrait.Q("portrait-image");
            img?.Picture(Portraits.Get(portraitId));
        }

        /// <summary>The level star with its number.</summary>
        public static VisualElement LevelBadge(int level, float size = 110)
        {
            var star = Kit.ImageWidth("level_star", size);
            star.style.alignItems = Align.Center;
            star.style.justifyContent = Justify.Center;
            var n = Ui.Title(level.ToString(), size * (level >= 100 ? 0.3f : 0.38f), Color.white, shadow: Ui.Hex("#7a3a06"));
            n.style.unityTextOutlineWidth = 2.5f;
            n.style.unityTextOutlineColor = Ui.Hex("#7a3a06");
            n.style.marginTop = size * 0.1f;
            n.name = "level-number";
            star.Add(n);
            return star;
        }

        /// <summary>A sunk track with a glossy fill; returns the fill so callers can tween it.</summary>
        public static VisualElement Bar(float fraction, string fill, float height, out VisualElement fillElement, string trackSprite = "bar_track")
        {
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.style.height = height;
            track.style.flexShrink = 0;
            track.Skin(trackSprite, height / 40f);
            var f = new VisualElement { pickingMode = PickingMode.Ignore };
            f.style.position = Position.Absolute;
            f.style.left = 0;
            f.style.top = 0;
            f.style.bottom = 0;
            f.style.minWidth = height;
            f.Skin("fill_" + fill, height / 40f);
            SetBar(f, fraction);
            track.Add(f);
            fillElement = f;
            return track;
        }

        public static void SetBar(VisualElement fill, float fraction)
        {
            fill.style.width = new Length(Mathf.Clamp01(fraction) * 100f, LengthUnit.Percent);
            fill.style.display = fraction <= 0.001f ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>A coin or room-card counter with a green plus. Returns the amount label for count-ups.</summary>
        public static VisualElement CurrencyPill(string kind, long amount, Action onPlus, out Label amountLabel, float width = 250)
        {
            const float h = 84;
            var pill = Ui.Row();
            pill.Size(width, h);
            pill.Skin("pill");
            var icon = Kit.ImageWidth(kind == "card" ? "icon_card" : "icon_coin", 86);
            icon.style.position = Position.Absolute;
            icon.style.left = -24;
            icon.style.top = (h - 86) / 2 - 2;
            pill.Add(icon);
            amountLabel = Ui.Title(amount < 0 ? "–" : amount.ToString("N0"), 38, Ui.Ink);
            amountLabel.style.flexGrow = 1;
            amountLabel.style.marginLeft = 58;
            amountLabel.style.marginRight = 6;
            amountLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            amountLabel.style.whiteSpace = WhiteSpace.NoWrap;
            pill.Add(amountLabel);
            if (onPlus != null)
            {
                var plus = Ui.IconButton("add", onPlus, "claim", 64);
                plus.style.marginRight = -12;
                pill.Add(plus);
                pill.RegisterCallback<ClickEvent>(_ => onPlus());
            }
            return pill;
        }

        /// <summary>A ribbon banner with a title on its band.</summary>
        public static VisualElement Ribbon(string text, string colour = "red", float width = 860, float fontSize = 0)
        {
            float s = width / 900f;
            var r = new VisualElement { pickingMode = PickingMode.Ignore };
            r.Size(width, 170 * s);
            r.Skin("ribbon_" + colour, s);
            // Every ribbon title is set in capitals, whatever the caller passes ("Day 3 reward").
            string caps = (text ?? "").ToUpperInvariant();
            // The title fits the band: a long one is set smaller rather than run onto the tails.
            float room = width - 380 * s;
            float size = fontSize > 0 ? fontSize : 70 * s;
            if (caps.Length > 0) size = Mathf.Min(size, room / (caps.Length * 0.66f + 0.1f));
            var label = Ui.Title(caps, size, Color.white, shadow: Ui.Hex("#000000", 0.45f));
            // White on any ribbon, ringed in the ribbon's own dark edge so it reads on gold too.
            label.style.unityTextOutlineWidth = 4f;
            label.style.unityTextOutlineColor = colour switch
            {
                "gold" => Ui.Hex("#5a2a04"),
                "blue" => Ui.Hex("#0a2a5e"),
                "grey" => Ui.Hex("#2a2420"),
                _ => Ui.Hex("#5a0a06"),
            };
            label.style.position = Position.Absolute;
            label.style.left = 190 * s;
            label.style.right = 190 * s;
            label.style.top = 8 * s;
            label.style.height = 118 * s;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.letterSpacing = 2;
            r.Add(label);
            return r;
        }

        /// <summary>The wood-grain header plate with a gold rim.</summary>
        public static VisualElement Plate(string text, float height = 120, float fontSize = 0)
        {
            float s = height / 140f;
            var p = Ui.Row().NoPick();
            p.style.height = height;
            p.style.flexShrink = 0;
            p.style.justifyContent = Justify.Center;
            p.Pad(0, 70 * s);
            p.Skin("plate", s);
            var t = Ui.Title(text, fontSize > 0 ? fontSize : height * 0.42f, Ui.Gold);
            t.style.whiteSpace = WhiteSpace.NoWrap;
            t.style.marginBottom = 4 * s;
            p.Add(t);
            return p;
        }

        /// <summary>A row of stars, earned ones gold. Pop them in with Tween.Burst for a reveal.</summary>
        public static VisualElement Stars(int earned, int of = 3, float size = 60, float gap = 4)
        {
            var row = Ui.Row().NoPick();
            for (int i = 0; i < of; i++)
            {
                var st = Kit.ImageWidth(i < earned ? "star_on" : "star_empty", size);
                st.style.marginLeft = st.style.marginRight = gap;
                row.Add(st);
            }
            return row;
        }

        /// <summary>A ranked division shield (bronze … champion).</summary>
        public static VisualElement DivisionBadge(string division, float width = 160)
        {
            return Kit.ImageWidth("div_" + (string.IsNullOrEmpty(division) ? "bronze" : division), width);
        }

        /// <summary>Trophy slots toward a championship: won ones gold, the rest dark.</summary>
        public static VisualElement TrophyRow(int won, int needed, float size = 64)
        {
            var row = Ui.Row().NoPick();
            for (int i = 0; i < needed; i++)
            {
                var t = Kit.ImageWidth(i < won ? "trophy_gold" : "trophy_empty", size);
                t.style.marginRight = size * 0.12f;
                row.Add(t);
            }
            return row;
        }

        /// <summary>A soft radial light behind something precious.</summary>
        public static VisualElement Glow(float size, Color colour)
        {
            var g = new VisualElement { pickingMode = PickingMode.Ignore };
            g.Size(size, size);
            g.Picture(Kit.Sprite("glow"), colour);
            return g;
        }

        /// <summary>A small rounded tag (e.g. "NEW", "3 / 5").</summary>
        public static VisualElement Tag(string text, Color bg, Color fg, float size = 28)
        {
            var t = Ui.Body(text, size, fg, semibold: true).Bg(bg).Round(size);
            t.Pad(size * 0.15f, size * 0.6f);
            t.style.whiteSpace = WhiteSpace.NoWrap;
            return t;
        }
    }
}
