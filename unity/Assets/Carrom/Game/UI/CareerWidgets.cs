// Pieces the career, Journey, profile and rewards screens share: an
// opponent's style chip and strength pips, medals with an icon struck on
// them, reward chips, item names from progression.json, a winding road
// drawn between map nodes, and the countdown text the timers use.
using System;
using System.Collections.Generic;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class PlayStyles
    {
        public static string Icon(string style) => style switch
        {
            "aggressive" => "local_fire_department",
            "defensive" => "shield",
            "trickster" => "auto_awesome",
            _ => "target",
        };

        public static string Name(string style) => style switch
        {
            "aggressive" => "Aggressive",
            "defensive" => "Defensive",
            "trickster" => "Trickster",
            _ => "Steady",
        };

        /// <summary>One line on how the computer plays in this style (it never changes the rules).</summary>
        public static string Explain(string style) => style switch
        {
            "aggressive" => "Breaks hard and goes for two at once.",
            "defensive" => "Plays it safe and leaves you nothing easy.",
            "trickster" => "Loves cushion shots and thin cuts.",
            _ => "Balanced and patient. Few mistakes.",
        };

        /// <summary>A one-line read on an opponent who has no story of their own, from how they play.</summary>
        public static string Bio(string style) => style switch
        {
            "aggressive" => "Goes for two coins at once from the first strike. Leave nothing loose.",
            "defensive" => "Parks coins on the cushions and waits for you to miss.",
            "trickster" => "Plays the angles nobody else sees: cushions, kisses and thin cuts.",
            _ => "Takes the easy pot, every time. You will have to earn every coin.",
        };

        public static Color Colour(string style) => HomeScreen.StyleColour(style);

        /// <summary>A coloured chip with the style's icon and name.</summary>
        public static VisualElement Chip(string style, float size = 30)
        {
            var chip = Ui.Row().NoPick().Bg(Colour(style)).Round(size);
            chip.Pad(size * 0.2f, size * 0.55f);
            chip.style.flexShrink = 0;
            chip.style.alignSelf = Align.FlexStart;
            chip.style.borderBottomWidth = 4;
            chip.style.borderBottomColor = Color.Lerp(Colour(style), Color.black, 0.45f);
            var i = Ui.Icon(Icon(style), size * 1.15f, Color.white);
            i.style.marginRight = size * 0.25f;
            chip.Add(i);
            var t = Ui.Body(Name(style), size, Color.white, semibold: true);
            t.style.whiteSpace = WhiteSpace.NoWrap;
            chip.Add(t);
            return chip;
        }
    }

    public static class CareerWidgets
    {
        /// <summary>Strength 1–10 as pips that warm from green to red.</summary>
        public static VisualElement StrengthPips(int strength, float pip = 22, float gap = 6)
        {
            var row = Ui.Row().NoPick();
            for (int i = 1; i <= 10; i++)
            {
                bool on = i <= strength;
                var c = on ? Heat(i) : new Color(0, 0, 0, 0.4f);
                var p = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(c).Round(pip * 0.3f);
                p.Size(pip, pip * 1.25f);
                p.style.marginRight = gap;
                if (on)
                {
                    p.style.borderTopWidth = 3;
                    p.style.borderTopColor = Color.Lerp(c, Color.white, 0.5f);
                }
                row.Add(p);
            }
            return row;
        }

        static Color Heat(int i)
        {
            float t = (i - 1) / 9f;
            return t < 0.5f ? Color.Lerp(Ui.Hex("#6cd23a"), Ui.Hex("#ffc93a"), t * 2) : Color.Lerp(Ui.Hex("#ffc93a"), Ui.Hex("#ff4a3a"), (t - 0.5f) * 2);
        }

        /// <summary>"Strength 3–6": the one way a range of opponents is written.</summary>
        public static string StrengthText(int lo, int hi) => lo == hi ? $"Strength {lo}" : $"Strength {lo}–{hi}";

        /// <summary>A medal with a drawn emblem (a map, a skyline) struck on it instead of an icon glyph.</summary>
        public static VisualElement MedalEmblem(string kind, string emblem, float size)
        {
            var m = Kit.ImageWidth("medal_" + kind, size);
            m.style.alignItems = Align.Center;
            m.style.justifyContent = Justify.Center;
            var e = Kit.ImageWidth(emblem, size * 0.5f);
            if (kind == "off" || kind.EndsWith("_muted")) e.style.opacity = 0.75f;
            m.Add(e);
            return m;
        }

        /// <summary>A medal (gold, blue, red, purple, green, teal, orange or off) with an icon struck on its face.</summary>
        public static VisualElement Medal(string kind, string icon, float size)
        {
            var m = Kit.ImageWidth("medal_" + kind, size);
            m.style.alignItems = Align.Center;
            m.style.justifyContent = Justify.Center;
            if (icon != null)
            {
                bool off = kind == "off";
                var g = Ui.Icon(icon, size * 0.46f, off ? Ui.Hex("#2a2420", 0.9f) : Color.white);
                g.style.textShadow = new TextShadow { offset = new Vector2(0, size * 0.02f), color = new Color(0, 0, 0, off ? 0.2f : 0.45f) };
                m.Add(g);
            }
            return m;
        }

        /// <summary>
        /// What opens something locked, on a dark chip with a padlock ("Win the District
        /// Championship"). The one way the interface says "locked" in words.
        /// </summary>
        public static VisualElement LockChip(string text, float size = 28)
        {
            var chip = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.42f)).Round(size);
            chip.name = "lock-chip";
            chip.style.alignSelf = Align.FlexStart;
            chip.style.marginTop = 12;
            chip.style.flexShrink = 1;
            chip.Pad(size * 0.22f, size * 0.6f);
            chip.Add(Ui.Icon("lock", size * 1.15f, Ui.Gold));
            var l = Ui.Body(text ?? "", size, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
            l.style.marginLeft = size * 0.3f;
            l.style.flexShrink = 1;
            l.style.whiteSpace = WhiteSpace.Normal;
            chip.Add(l);
            return chip;
        }

        /// <summary>Small chips for what a reward holds: coins, room cards, XP and named items.</summary>
        public static VisualElement RewardChips(Reward r, float size = 30, bool light = false)
        {
            var row = Ui.Row().NoPick();
            row.style.flexWrap = Wrap.Wrap;
            if (r == null) return row;
            void Chip(string sprite, string icon, string text)
            {
                var chip = Ui.Row().NoPick().Bg(light ? Ui.Hex("#5a3816", 0.12f) : new Color(0, 0, 0, 0.32f)).Round(size);
                chip.style.paddingRight = size * 0.55f;
                chip.style.paddingLeft = size * 0.1f;
                chip.style.height = size * 1.7f;
                chip.style.marginRight = 10;
                chip.style.marginTop = 6;
                if (sprite != null)
                {
                    var s = Kit.ImageWidth(sprite, size * 1.45f);
                    s.style.marginRight = size * 0.2f;
                    chip.Add(s);
                }
                else
                {
                    var i = Ui.Icon(icon, size * 1.2f, light ? Ui.Brown : Ui.Gold);
                    i.style.marginLeft = size * 0.2f;
                    i.style.marginRight = size * 0.2f;
                    chip.Add(i);
                }
                var t = Ui.Title(text, size * 1.05f, light ? Ui.Brown : Ui.Ink, shadow: new Color(0, 0, 0, 0));
                t.style.whiteSpace = WhiteSpace.NoWrap;
                chip.Add(t);
                row.Add(chip);
            }
            if (r.Coins > 0) Chip("icon_coin", null, r.Coins.ToString("N0"));
            if (r.RoomCards > 0) Chip("icon_card", null, r.RoomCards.ToString());
            if (r.Xp > 0) Chip("icon_xp", null, r.Xp.ToString("N0"));
            foreach (var item in r.Items) Chip(null, Items.Icon(item), Items.Name(item));
            return row;
        }

        /// <summary>"3h 12m", "12m 05s" or "45s".</summary>
        public static string Countdown(TimeSpan t)
        {
            if (t.TotalSeconds <= 0) return "now";
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:D2}m";
            if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:D2}s";
            return $"{t.Seconds}s";
        }

        /// <summary>A label that rewrites itself every second while it is on screen.</summary>
        public static Label Ticking(Func<string> text, float size, Color colour, bool title = false)
        {
            var l = title ? Ui.Title(text(), size, colour) : Ui.Body(text(), size, colour, semibold: true);
            l.schedule.Execute(() => l.text = text()).Every(1000);
            return l;
        }

        /// <summary>Round progress pips for a knockout run: done green, current orange, the rest dark.</summary>
        public static VisualElement RoundPips(int rounds, int next, bool won, float size = 22)
        {
            var row = Ui.Row().NoPick();
            for (int i = 0; i < rounds; i++)
            {
                bool done = won || i < next;
                bool current = !won && i == next;
                var c = done ? Ui.Good : current ? Ui.Accent : new Color(0, 0, 0, 0.45f);
                var p = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(c).Round(size / 2);
                p.Size(current ? size * 2.2f : size, size);
                p.style.marginRight = 8;
                if (!done && !current)
                {
                    p.style.borderTopWidth = p.style.borderBottomWidth = p.style.borderLeftWidth = p.style.borderRightWidth = 2;
                    p.style.borderTopColor = p.style.borderBottomColor = p.style.borderLeftColor = p.style.borderRightColor = Ui.Hex("#ffffff", 0.15f);
                }
                row.Add(p);
            }
            return row;
        }

        /// <summary>A horizontal divider for inside cards.</summary>
        public static VisualElement Divider(float marginV = 24, bool light = false)
        {
            var d = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(light ? Ui.Hex("#5a3816", 0.18f) : Ui.Hex("#000000", 0.3f));
            d.style.height = 3;
            d.style.marginTop = d.style.marginBottom = marginV;
            d.style.borderBottomWidth = 2;
            d.style.borderBottomColor = light ? Ui.Hex("#ffffff", 0.6f) : Ui.Hex("#ffffff", 0.07f);
            return d;
        }

        /// <summary>A small all-caps label (letter-spaced), e.g. above a number.</summary>
        public static Label Caps(string text, float size, Color colour, TextAnchor align = TextAnchor.MiddleLeft)
        {
            // All-caps reads small for its size: never below 28 px (about 10 sp on a phone).
            size = Mathf.Max(size, Ui.CapsFloor);
            var l = Ui.Body(text.ToUpperInvariant(), size, colour, semibold: true, align: align);
            l.style.letterSpacing = size * 0.04f;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            return l;
        }
    }

    /// <summary>Cosmetic item names and kinds from progression.json → items.</summary>
    public static class Items
    {
        static JObject _items;

        static JObject Table
        {
            get
            {
                if (_items != null) return _items;
                var asset = Resources.Load<TextAsset>("Carrom/Data/progression");
                try
                {
                    _items = asset == null ? new JObject() : (JObject)JObject.Parse(asset.text)["items"] ?? new JObject();
                }
                catch (Exception)
                {
                    _items = new JObject();
                }
                return _items;
            }
        }

        static List<(int level, string id)> _levelUnlocks;

        /// <summary>The cosmetics levelling up unlocks (progression.json → level_rewards.items), lowest level first.</summary>
        public static IReadOnlyList<(int level, string id)> LevelUnlocks()
        {
            if (_levelUnlocks != null) return _levelUnlocks;
            _levelUnlocks = new List<(int, string)>();
            var asset = Resources.Load<TextAsset>("Carrom/Data/progression");
            try
            {
                var items = asset == null ? null : JObject.Parse(asset.text)["level_rewards"]?["items"] as JObject;
                if (items != null)
                    foreach (var p in items.Properties())
                        if (int.TryParse(p.Name, out int level)) _levelUnlocks.Add((level, (string)p.Value));
            }
            catch (Exception)
            {
                // no unlock list is better than a broken profile
            }
            _levelUnlocks.Sort((a, b) => a.level.CompareTo(b.level));
            return _levelUnlocks;
        }

        public static string Name(string id)
        {
            var name = (string)Table[id]?["name"];
            if (!string.IsNullOrEmpty(name)) return name;
            int dot = id?.IndexOf('.') ?? -1;
            string tail = dot >= 0 ? id.Substring(dot + 1) : id ?? "";
            return tail.Length == 0 ? "" : char.ToUpperInvariant(tail[0]) + tail.Substring(1);
        }

        /// <summary>"striker", "board" or "coin_set".</summary>
        public static string Kind(string id)
        {
            var kind = (string)Table[id]?["kind"];
            if (!string.IsNullOrEmpty(kind)) return kind;
            return id != null && id.StartsWith("board") ? "board" : id != null && id.StartsWith("coins") ? "coin_set" : "striker";
        }

        public static string Icon(string id) => Kind(id) switch
        {
            "board" => "grid_view",
            "coin_set" => "toll",
            _ => "adjust",
        };

        /// <summary>The kit thumbnail painted from the item's own theme or skin ("board_teak"), or null.</summary>
        public static string Thumbnail(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int dot = id.IndexOf('.');
            string tail = dot >= 0 ? id.Substring(dot + 1) : id;
            string sprite = Kind(id) switch
            {
                "board" => "board_" + tail,
                "coin_set" => "coins_" + tail,
                _ => "striker_" + tail,
            };
            return Kit.Has(sprite) ? sprite : null;
        }

        /// <summary>A picture of the item: its own board, striker or coin pair, painted from its theme.</summary>
        public static VisualElement Art(string id, float size)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.Size(size, size);
            box.style.alignItems = Align.Center;
            box.style.justifyContent = Justify.Center;
            var thumb = Thumbnail(id);
            if (thumb != null)
            {
                float w = Kind(id) == "striker" ? size * 0.88f : size * 0.96f;
                box.Add(Kit.ImageWidth(thumb, w));
                return box;
            }
            switch (Kind(id))
            {
                case "board":
                    box.Add(Kit.ImageWidth("board_classic", size * 0.96f));
                    break;
                case "coin_set":
                    box.Add(Kit.ImageWidth("coins_classic", size * 0.96f));
                    break;
                default:
                    var s = Kit.ImageWidth("striker", size * 0.86f);
                    s.Skin("striker", size * 0.86f / Kit.About("striker").ShapeWidth, Tint(id));
                    box.Add(s);
                    break;
            }
            return box;
        }

        /// <summary>A tint that hints at the item's finish (the real look is the Visuals theme).</summary>
        public static Color Tint(string id)
        {
            string s = id ?? "";
            if (s.Contains("ruby")) return Ui.Hex("#ff8a8a");
            if (s.Contains("sapphire")) return Ui.Hex("#8ab8ff");
            if (s.Contains("gold") || s.Contains("champion")) return Ui.Hex("#ffd877");
            if (s.Contains("copper")) return Ui.Hex("#f0a878");
            if (s.Contains("diamond")) return Ui.Hex("#c8f4ff");
            if (s.Contains("sandalwood")) return Ui.Hex("#f2c896");
            if (s.Contains("marble")) return Ui.Hex("#e8eef4");
            if (s.Contains("district")) return Ui.Hex("#ffc07a");
            if (s.Contains("state")) return Ui.Hex("#9fe39a");
            if (s.Contains("national")) return Ui.Hex("#c9a6ff");
            return Color.white;
        }
    }

    /// <summary>
    /// A road drawn through points (in this element's own space): a sunk dark band with
    /// a dotted centre line, gold up to <see cref="Done"/> points and cream after.
    /// </summary>
    public sealed class Trail : VisualElement
    {
        readonly List<Vector2> _points = new List<Vector2>();
        public int Done;
        public float Width = 30;
        /// <summary>A paved road (edge shading, slabs, the walked part golden) instead of a dotted path.</summary>
        public bool Paved;

        public Trail()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.top = style.right = style.bottom = 0;
            generateVisualContent += Draw;
        }

        public void SetPoints(IEnumerable<Vector2> points, int done)
        {
            _points.Clear();
            _points.AddRange(points);
            Done = done;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            if (_points.Count < 2) return;
            var p = ctx.painter2D;
            p.lineJoin = LineJoin.Round;
            p.lineCap = LineCap.Round;
            if (Paved)
            {
                DrawPaved(p);
                return;
            }
            Stroke(p, 0, _points.Count - 1, Width + 10, new Color(0, 0, 0, 0.35f));
            Stroke(p, 0, _points.Count - 1, Width, Ui.Hex("#3a1d0c", 0.95f));
            if (Done > 0) Stroke(p, 0, Mathf.Min(Done, _points.Count - 1), Width, Ui.Hex("#8a5a1c", 0.95f));
            // dots along the centre
            float step = 34, carry = 0;
            for (int i = 0; i + 1 < _points.Count; i++)
            {
                var a = _points[i];
                var b = _points[i + 1];
                float len = Vector2.Distance(a, b);
                bool gold = i < Done;
                var col = gold ? Ui.Hex("#ffd257") : Ui.Hex("#f3e1c0", 0.55f);
                for (float d = carry; d < len; d += step)
                {
                    var c = Vector2.Lerp(a, b, d / len);
                    p.fillColor = col;
                    p.BeginPath();
                    p.Arc(c, Width * 0.17f, 0, 360);
                    p.Fill();
                }
                carry = (carry - len) % step;
                if (carry < 0) carry += step;
            }
        }

        /// <summary>
        /// A stone road: a soft shadow, a dark kerb, the paving (grey ahead, warm gold where the
        /// player has already walked), a rounded crown of light, and the joints between slabs.
        /// </summary>
        void DrawPaved(Painter2D p)
        {
            int last = _points.Count - 1;
            int done = Mathf.Clamp(Done, 0, last);
            Stroke(p, 0, last, Width + 22, new Color(0, 0, 0, 0.28f), new Vector2(0, 10));
            Stroke(p, 0, last, Width + 12, Ui.Hex("#2a1608"));
            Stroke(p, 0, last, Width, Ui.Hex("#a8977c"));
            if (done > 0) Stroke(p, 0, done, Width, Ui.Hex("#e0b45c"));
            Stroke(p, 0, last, Width * 0.42f, new Color(1, 1, 1, 0.13f));
            // slab joints across the road, every 30 px along it
            var line = Sample(0, last);
            float step = 30, carry = step / 2;
            p.lineCap = LineCap.Butt;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                var a = line[i];
                var b = line[i + 1];
                float len = Vector2.Distance(a, b);
                if (len < 0.001f) continue;
                var dir = (b - a) / len;
                var n = new Vector2(-dir.y, dir.x) * (Width * 0.48f);
                for (float d = carry; d < len; d += step)
                {
                    var c = a + dir * d;
                    p.strokeColor = new Color(0.16f, 0.09f, 0.03f, 0.38f);
                    p.lineWidth = 3;
                    p.BeginPath();
                    p.MoveTo(c - n);
                    p.LineTo(c + n);
                    p.Stroke();
                }
                carry = (carry - len) % step;
                if (carry < 0) carry += step;
            }
            p.lineCap = LineCap.Round;
        }

        /// <summary>The same curve Stroke draws, as a dense polyline.</summary>
        List<Vector2> Sample(int from, int to)
        {
            var outPts = new List<Vector2> { _points[from] };
            var start = _points[from];
            for (int i = from + 1; i <= to; i++)
            {
                if (i < to)
                {
                    var ctrl = _points[i];
                    var end = (_points[i] + _points[i + 1]) / 2;
                    for (int k = 1; k <= 16; k++)
                    {
                        float u = k / 16f;
                        outPts.Add((1 - u) * (1 - u) * start + 2 * u * (1 - u) * ctrl + u * u * end);
                    }
                    start = end;
                }
                else
                {
                    outPts.Add(_points[i]);
                }
            }
            return outPts;
        }

        void Stroke(Painter2D p, int from, int to, float width, Color colour, Vector2 offset = default)
        {
            p.lineWidth = width;
            p.strokeColor = colour;
            p.BeginPath();
            p.MoveTo(_points[from] + offset);
            for (int i = from + 1; i <= to; i++)
            {
                // round the corners with a quadratic through each midpoint
                if (i < to)
                {
                    var mid = (_points[i] + _points[i + 1]) / 2;
                    p.QuadraticCurveTo(_points[i] + offset, mid + offset);
                }
                else p.LineTo(_points[i] + offset);
            }
            p.Stroke();
        }
    }
}

namespace Carrom.Game.UI
{
    /// <summary>How a badge looks: a medal colour by group and an icon by badge.</summary>
    public static class BadgeArt
    {
        public static string MedalKind(Badge b) => b == null ? "gold" : b.Group switch
        {
            "career" => "gold",
            "online" => "blue",
            "skill" => "red",
            "training" => "purple",
            "level" => "green",
            _ => "teal",
        };

        /// <summary>A division badge's division ("division_gold" → "gold"), or null.</summary>
        public static string Division(Badge b) => b?.Id != null && b.Id.StartsWith("division_") ? b.Id.Substring(9) : null;

        /// <summary>The drawn emblem for a championship badge (the tier's own), or null.</summary>
        public static string Emblem(Badge b) => b?.Id switch
        {
            "district_champion" => "emblem_city",
            "state_champion" => "emblem_gopuram",
            "national_champion" => "emblem_india",
            _ => null,
        };

        public static string Icon(Badge b)
        {
            string id = b?.Id ?? "";
            if (id.StartsWith("division_")) return "shield";
            if (id.StartsWith("level_")) return "keyboard_double_arrow_up";
            switch (id)
            {
                case "street_king": return "anchor";
                case "first_title": return "emoji_events";
                case "collector": return "trophy";
                case "online_debut": return "public";
                case "online_wins_10": return "sports_esports";
                case "online_wins_100": return "military_tech";
                case "win_streak_5": return "local_fire_department";
                case "queen_hunter": return "crown";
                case "sharpshooter": return "target";
                case "cushion_master": return "adjust";
                case "clean_sweep": return "auto_awesome";
                case "perfect_chapter": return "school";
            }
            return b?.Group switch
            {
                "career" => "workspace_premium",
                "online" => "public",
                "skill" => "target",
                "training" => "school",
                "level" => "star",
                _ => "award_star",
            };
        }

        /// <summary>
        /// The badge's art: a division badge is that division's own shield, a championship its
        /// tier's emblem, the rest a medal with an icon. In colour when earned (or when
        /// <paramref name="colour"/> asks for it, as the detail does for a goal), struck in grey when not.
        /// </summary>
        public static VisualElement Medal(Badge b, float size, bool earned, bool colour = false)
        {
            bool lit = earned || colour;
            var division = Division(b);
            if (division != null)
            {
                var box = new VisualElement { pickingMode = PickingMode.Ignore };
                box.Size(size, size);
                box.style.alignItems = Align.Center;
                box.style.justifyContent = Justify.Center;
                // The whole art (a champion's crown, a diamond's wings) fits the box, not just the shield.
                string sprite = "div_" + division + (lit ? "" : "_off");
                if (!Kit.Has(sprite)) sprite = "div_" + division;
                var info = Kit.About(sprite);
                float crown = Mathf.Max(0, info.PadTop - 24), wings = Mathf.Max(0, info.PadLeft - 24);
                float scale = Mathf.Min(size * 0.86f / info.ShapeWidth, size * 0.98f / (info.ShapeHeight + crown), size * 1.12f / (info.ShapeWidth + 2 * wings));
                var shield = Kit.ImageWidth(sprite, info.ShapeWidth * scale);
                shield.style.marginTop = crown * scale;
                box.Add(shield);
                return box;
            }
            var emblem = Emblem(b);
            if (emblem != null) return CareerWidgets.MedalEmblem(lit ? MedalKind(b) : "off", emblem, size);
            return CareerWidgets.Medal(lit ? MedalKind(b) : "off", Icon(b), size);
        }

        /// <summary>The badge a grant celebrates: "badge.{id}" among its items, else a badge of the same name.</summary>
        public static Badge ForGrant(Grant g)
        {
            var career = CareerMode.Service;
            if (career == null || g == null) return null;
            foreach (var item in g.Reward?.Items ?? new List<string>())
                if (item.StartsWith("badge."))
                    foreach (var b in career.Badges)
                        if (b.Id == item.Substring(6)) return b;
            foreach (var b in career.Badges)
                if (!string.IsNullOrEmpty(g.Title) && (g.Title == b.Name || g.Title.Contains(b.Name))) return b;
            return null;
        }
    }
}
