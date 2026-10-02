// The player's profile: face, level, rank and XP; the ranked division and
// rating; a grid of stats; the trophy cabinet (career titles and
// championships on wooden shelves); every badge, earned in colour and the
// rest greyed with their progress (tap one for its details); and the items
// unlocked by levelling up and by the career.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI.Dev;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ProfileScreen
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenProfile = Show;
        }

        public static void Show(App app)
        {
            DevServices.Ensure();
            var progress = Progress.Service;
            var career = CareerMode.Service;
            var view = Page.Build("PROFILE", app.GoHome, BottomNav.Tab.Profile);
            var body = view.Body;
            body.Add(Hero(app, progress));
            if (career?.Ranked != null) body.Add(RankedCard(career.Ranked));
            if (progress != null)
            {
                body.Add(Page.Section("STATS", "bar_chart"));
                body.Add(Stats(progress.Stats));
            }
            if (career != null)
            {
                int titles = career.Trophies.Count;
                body.Add(Page.Section($"TROPHY CABINET · {titles}", "emoji_events"));
                body.Add(Cabinet(career));
                int earned = career.Badges.Count(b => b.Earned);
                body.Add(Page.Section($"BADGES · {earned} / {career.Badges.Count}", "military_tech"));
                body.Add(BadgeGrid(career));
            }
            body.Add(Page.Section("UNLOCKS", "palette"));
            body.Add(Unlocks(progress, career));
            app.Ui.Show(view.Screen);
            Page.Enter(view);
        }

        // ---- who you are ------------------------------------------------------------------------

        static VisualElement Hero(App app, IProgression progress)
        {
            var level = progress?.Level;
            var card = new Kit.Surface("panel");
            card.style.paddingTop = 40;
            card.style.paddingBottom = 46;
            card.style.paddingLeft = card.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.Size(230, 230);
            face.Add(Widgets.Portrait(Portraits.Player, 230, "gold"));
            var star = Widgets.LevelBadge(level?.Level ?? 1, 112);
            star.style.position = Position.Absolute;
            star.style.right = -26;
            star.style.bottom = -18;
            face.Add(star);
            row.Add(face);
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 44;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            var name = Ui.Title(Settings.PlayerName, 72, Ui.Ink, TextAnchor.MiddleLeft);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            text.Add(name);
            if (level != null)
            {
                var rank = Ui.Row().NoPick();
                rank.style.marginTop = -4;
                rank.Add(Widgets.Tag(level.Rank, Ui.AccentDark, Color.white, 28));
                var lv = Ui.Body($"Level {level.Level}", 30, Ui.Muted, semibold: true);
                lv.style.marginLeft = 14;
                rank.Add(lv);
                text.Add(rank);
            }
            row.Add(text);
            card.Add(row);
            if (level != null)
            {
                var xpRow = Ui.Row().NoPick();
                xpRow.style.marginTop = 34;
                xpRow.Add(Kit.ImageWidth("icon_xp", 70));
                var bar = Widgets.Bar(level.Fraction, "blue", 44, out _);
                bar.style.flexGrow = 1;
                bar.style.marginLeft = 14;
                var xp = Ui.Body($"{level.XpIntoLevel:N0} / {level.XpForNext:N0} XP", 26, Color.white, semibold: true);
                xp.style.position = Position.Absolute;
                xp.style.left = xp.style.right = 0;
                xp.style.top = 4;
                xp.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
                bar.Add(xp);
                xpRow.Add(bar);
                card.Add(xpRow);
                var next = Ui.Body($"{Math.Max(0, level.XpForNext - level.XpIntoLevel):N0} XP to level {level.Level + 1}", 26, Ui.Dim, semibold: true);
                next.style.marginTop = 10;
                card.Add(next);
            }
            return card;
        }

        static VisualElement RankedCard(RankedInfo ranked)
        {
            var card = new Kit.Surface("card");
            card.style.marginTop = 30;
            card.style.paddingTop = 32;
            card.style.paddingBottom = 40;
            card.style.paddingLeft = 32;
            card.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            row.Add(Widgets.DivisionBadge(ranked.Division, 190));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 36;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            var head = Ui.Row().NoPick();
            head.Add(CareerWidgets.Caps("Online ranked", 24, Ui.Gold));
            if (ranked.Provisional)
            {
                var p = Widgets.Tag("Placement", Ui.Hex("#1f6fd6"), Color.white, 22);
                p.style.marginLeft = 12;
                head.Add(p);
            }
            text.Add(head);
            var name = Ui.Title(ranked.DivisionName ?? Divisions.Name(ranked.Division), 70, DivisionColour(ranked.Division), TextAnchor.MiddleLeft);
            name.style.marginTop = -8;
            text.Add(name);
            var rating = Ui.Row().NoPick();
            rating.style.alignItems = Align.FlexEnd;
            rating.Add(Ui.Title(ranked.Rating.ToString("N0"), 48, Ui.Ink, TextAnchor.LowerLeft));
            var pts = Ui.Body("points", 26, Ui.Muted, semibold: true);
            pts.style.marginLeft = 10;
            pts.style.marginBottom = 10;
            rating.Add(pts);
            text.Add(rating);
            if (ranked.NextDivisionAt > 0)
            {
                int from = Divisions.From(ranked.Division);
                float f = ranked.NextDivisionAt > from ? (ranked.Rating - from) / (float)(ranked.NextDivisionAt - from) : 1;
                var bar = Widgets.Bar(f, "gold", 30, out _);
                bar.style.marginTop = 8;
                text.Add(bar);
                var to = Ui.Body($"{Math.Max(0, ranked.NextDivisionAt - ranked.Rating):N0} to {Divisions.NameAt(ranked.NextDivisionAt)}", 24, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
                to.style.marginTop = 8;
                text.Add(to);
            }
            else text.Add(Ui.Body("Top division", 26, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft));
            row.Add(text);
            card.Add(row);
            return card;
        }

        public static Color DivisionColour(string id) => id switch
        {
            "bronze" => Ui.Hex("#f0a46a"),
            "silver" => Ui.Hex("#d6dee8"),
            "gold" => Ui.Hex("#ffd257"),
            "platinum" => Ui.Hex("#8ee6d8"),
            "diamond" => Ui.Hex("#8ccdff"),
            "champion" => Ui.Hex("#f08cf0"),
            _ => Ui.Ink,
        };

        // ---- stats ----------------------------------------------------------------------------------

        static VisualElement Stats(PlayerStats s)
        {
            var grid = Ui.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            string rate = s.Games > 0 ? $"{Mathf.RoundToInt(100f * s.Wins / s.Games)}%" : "–";
            grid.Add(Stat("sports_esports", s.Games.ToString("N0"), "Games"));
            grid.Add(Stat("emoji_events", s.Wins.ToString("N0"), "Wins"));
            grid.Add(Stat("percent", rate, "Win rate"));
            grid.Add(Stat("adjust", s.PiecesPocketed.ToString("N0"), "Coins pocketed"));
            grid.Add(Stat("crown", s.QueensCovered.ToString("N0"), "Queens covered"));
            grid.Add(Stat("local_fire_department", s.BestStreak.ToString("N0"), "Best streak"));
            return grid;
        }

        static VisualElement Stat(string icon, string value, string label)
        {
            var cell = Ui.Column().NoPick();
            cell.style.width = new Length(31.8f, LengthUnit.Percent);
            cell.style.height = 210;
            cell.style.marginBottom = 22;
            cell.style.alignItems = Align.Center;
            cell.style.justifyContent = Justify.Center;
            cell.Skin("well");
            cell.Add(Ui.Icon(icon, 46, Ui.Gold));
            cell.Add(Ui.Title(value, 56, Ui.Ink));
            var l = CareerWidgets.Caps(label, 20, Ui.Muted, TextAnchor.MiddleCenter);
            l.style.marginTop = -4;
            cell.Add(l);
            return cell;
        }

        // ---- the trophy cabinet ------------------------------------------------------------------

        static VisualElement Cabinet(ICareer career)
        {
            var cabinet = new Kit.Surface("panel") { name = "profile-cabinet" };
            cabinet.style.paddingTop = 30;
            cabinet.style.paddingBottom = 34;
            cabinet.style.paddingLeft = cabinet.style.paddingRight = 30;
            var trophies = career.Trophies.OrderByDescending(t => t.Championship).ThenBy(t => t.WonAtUtc).ToList();
            const int perShelf = 4;
            int shelves = Math.Max(1, (trophies.Count + perShelf - 1) / perShelf);
            for (int s = 0; s < shelves; s++)
            {
                // Trophies stand on the plank; each name is on a plaque along its front edge.
                var row = Ui.Row().NoPick();
                row.style.alignItems = Align.FlexEnd;
                row.style.justifyContent = Justify.SpaceAround;
                row.style.height = 230;
                var names = Ui.Row().NoPick();
                names.style.alignItems = Align.FlexStart;
                names.style.justifyContent = Justify.SpaceAround;
                for (int k = 0; k < perShelf; k++)
                {
                    int i = s * perShelf + k;
                    var t = i < trophies.Count ? trophies[i] : null;
                    row.Add(t != null ? TrophySlot(t) : EmptySlot());
                    names.Add(Plaque(t?.Name));
                }
                cabinet.Add(row);
                var plank = new VisualElement { pickingMode = PickingMode.Ignore };
                plank.style.height = 54;
                plank.style.marginLeft = plank.style.marginRight = -14;
                plank.style.marginTop = -12;
                plank.Skin("shelf", 0.85f);
                cabinet.Add(plank);
                names.style.marginTop = -26;
                names.style.marginBottom = s < shelves - 1 ? 26 : 0;
                cabinet.Add(names);
            }
            if (trophies.Count == 0)
            {
                var hint = Ui.Body("Win a tournament to put your first trophy here.", 28, Ui.Muted);
                hint.style.marginTop = 22;
                cabinet.Add(hint);
            }
            return cabinet;
        }

        static VisualElement TrophySlot(Trophy t)
        {
            var slot = Ui.Column().NoPick();
            slot.style.width = 210;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexEnd;
            if (t.Championship)
            {
                var g = Widgets.Glow(300, Ui.Hex("#ffd257", 0.55f));
                g.style.position = Position.Absolute;
                g.style.bottom = -60;
                g.style.left = -45;
                slot.Add(g);
                var crown = Ui.Icon("crown", 46, Ui.Gold);
                crown.style.marginBottom = -6;
                slot.Add(crown);
            }
            slot.Add(Kit.ImageWidth("trophy_gold", t.Championship ? 150 : 124));
            return slot;
        }

        static VisualElement EmptySlot()
        {
            var slot = Ui.Column().NoPick();
            slot.style.width = 210;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexEnd;
            var t = Kit.ImageWidth("trophy_empty", 124);
            t.style.opacity = 0.4f;
            slot.Add(t);
            return slot;
        }

        /// <summary>A small brass plate with a trophy's name, fixed to the shelf's front.</summary>
        static VisualElement Plaque(string name)
        {
            var cell = Ui.Column().NoPick();
            cell.style.width = 210;
            cell.style.alignItems = Align.Center;
            if (string.IsNullOrEmpty(name)) return cell;
            var plate = Ui.Body(name, 19, Ui.Hex("#3a1d0a"), semibold: true).Bg(Ui.Hex("#e9b85a")).Round(8);
            plate.style.paddingLeft = plate.style.paddingRight = 10;
            plate.style.paddingTop = 2;
            plate.style.paddingBottom = 3;
            plate.style.maxWidth = 200;
            plate.style.borderBottomWidth = 3;
            plate.style.borderBottomColor = Ui.Hex("#8a5a1c");
            plate.style.borderTopWidth = 2;
            plate.style.borderTopColor = Ui.Hex("#fff2c0");
            cell.Add(plate);
            return cell;
        }

        // ---- badges ---------------------------------------------------------------------------------

        static VisualElement BadgeGrid(ICareer career)
        {
            var grid = Ui.Row();
            grid.name = "profile-badges";
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.FlexStart;
            // Earned first, then the closest to being earned.
            var badges = career.Badges.OrderByDescending(b => b.Earned)
                .ThenByDescending(b => b.Target > 0 ? b.Progress / (float)b.Target : 0).ToList();
            foreach (var b in badges) grid.Add(BadgeCell(b));
            return grid;
        }

        static VisualElement BadgeCell(Badge b)
        {
            var cell = new Button(() =>
            {
                Feedback.Tap();
                BadgeDetail(b);
            }) { text = "" };
            CareerMap.ResetButton(cell);
            cell.style.width = new Length(25, LengthUnit.Percent);
            cell.style.height = 330;
            cell.style.alignItems = Align.Center;
            cell.style.paddingTop = 8;
            Tween.Pressable(cell, 0.94f);
            var medal = BadgeArt.Medal(b, 150, b.Earned);
            if (!b.Earned) medal.style.opacity = 0.75f;
            cell.Add(medal);
            var name = Ui.Body(b.Name ?? "", 23, b.Earned ? Ui.Ink : Ui.Dim, semibold: true);
            name.style.marginTop = 64;
            name.style.height = 64;
            name.style.unityTextAlign = TextAnchor.UpperCenter;
            name.style.paddingLeft = name.style.paddingRight = 4;
            cell.Add(name);
            if (!b.Earned && b.Target > 1)
            {
                var bar = Widgets.Bar(b.Progress / (float)b.Target, "gold", 22, out _);
                bar.style.width = 150;
                bar.style.marginTop = 2;
                cell.Add(bar);
                var n = Ui.Body($"{b.Progress} / {b.Target}", 20, Ui.Dim, semibold: true);
                n.style.marginTop = 2;
                cell.Add(n);
            }
            return cell;
        }

        public static void BadgeDetail(Badge b)
        {
            var box = PopupPanel.Build("BADGE", out var content, b.Earned ? "gold" : "grey", 860);
            var medal = BadgeArt.Medal(b, 260, b.Earned);
            medal.style.alignSelf = Align.Center;
            medal.style.marginBottom = 84;
            content.Add(medal);
            content.Add(Ui.Title(b.Name ?? "", 60, b.Earned ? Ui.Gold : Ui.Ink));
            var text = Ui.Body(b.Text ?? "", 32, Ui.Muted);
            text.style.marginTop = 4;
            content.Add(text);
            var status = Ui.Row().NoPick();
            status.style.justifyContent = Justify.Center;
            status.style.marginTop = 26;
            if (b.Earned)
            {
                status.Add(Ui.Icon("check_circle", 40, Ui.Good));
                var l = Ui.Body("Earned", 30, Ui.Good, semibold: true);
                l.style.marginLeft = 8;
                status.Add(l);
            }
            else if (b.Target > 1)
            {
                var bar = Widgets.Bar(b.Progress / (float)b.Target, "gold", 34, out _);
                bar.style.width = 460;
                var n = Ui.Body($"{b.Progress} / {b.Target}", 22, Color.white, semibold: true);
                n.style.position = Position.Absolute;
                n.style.left = n.style.right = 0;
                n.style.top = 2;
                bar.Add(n);
                status.Add(bar);
            }
            else status.Add(CareerWidgets.Caps("Not yet earned", 24, Ui.Dim));
            content.Add(status);
            Action close = null;
            var ok = Ui.KitButton("OK", () => close?.Invoke(), Ui.Look.Primary, null, 130, 46);
            ok.style.marginTop = 34;
            content.Add(ok);
            close = PopupPanel.Open(box);
        }

        // ---- unlocks ---------------------------------------------------------------------------------

        static VisualElement Unlocks(IProgression progress, ICareer career)
        {
            int level = progress?.Level?.Level ?? 1;
            var owned = new List<(string id, string how)>();
            var next = new List<(string id, string how)>();
            foreach (var (lvl, id) in Items.LevelUnlocks())
            {
                if (lvl <= level) owned.Add((id, $"Level {lvl}"));
                else if (next.Count < 3) next.Add((id, $"Level {lvl}"));
            }
            if (career != null)
                foreach (var t in career.Tiers)
                {
                    var ch = t.Championship;
                    if (ch == null) continue;
                    foreach (var id in ch.Reward.Items)
                    {
                        if (ch.Won) owned.Add((id, ch.Name));
                        else if (next.Count < 4 && t.Unlocked) next.Add((id, t.Name + " champion"));
                    }
                }
            var grid = Ui.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            foreach (var (id, how) in owned) grid.Add(ItemCell(id, how, true));
            foreach (var (id, how) in next) grid.Add(ItemCell(id, how, false));
            return grid;
        }

        static VisualElement ItemCell(string id, string how, bool owned)
        {
            var cell = new Kit.Surface(owned ? "card" : "card");
            cell.style.width = new Length(31.8f, LengthUnit.Percent);
            cell.style.height = 300;
            cell.style.marginBottom = 22;
            cell.style.paddingTop = 18;
            cell.style.paddingBottom = 26;
            cell.Content.style.alignItems = Align.Center;
            var art = Items.Art(id, 130);
            if (!owned) art.style.opacity = 0.45f;
            cell.Add(art);
            var name = Ui.Body(Items.Name(id), 23, owned ? Ui.Ink : Ui.Dim, semibold: true);
            name.style.height = 62;
            name.style.marginTop = 4;
            name.style.paddingLeft = name.style.paddingRight = 10;
            name.style.unityTextAlign = TextAnchor.UpperCenter;
            cell.Add(name);
            var how2 = Ui.Row().NoPick();
            how2.Add(Ui.Icon(owned ? "check_circle" : "lock", 26, owned ? Ui.Good : Ui.Dim));
            var h = Ui.Body(how, 19, owned ? Ui.Good : Ui.Dim, semibold: true);
            h.style.marginLeft = 4;
            how2.Add(h);
            cell.Add(how2);
            return cell;
        }
    }

    /// <summary>Ranked divisions from progression.json → ranked.divisions.</summary>
    public static class Divisions
    {
        static List<(string id, string name, int from)> _list;

        static List<(string id, string name, int from)> List
        {
            get
            {
                if (_list != null) return _list;
                _list = new List<(string, string, int)>();
                var asset = Resources.Load<TextAsset>("Carrom/Data/progression");
                try
                {
                    var arr = asset == null ? null : (JArray)JObject.Parse(asset.text)["ranked"]?["divisions"];
                    foreach (var d in arr ?? new JArray()) _list.Add(((string)d["id"], (string)d["name"], (int?)d["from"] ?? 0));
                }
                catch (Exception)
                {
                    // shown without a progress bar, never broken
                }
                return _list;
            }
        }

        public static int From(string id) => List.FirstOrDefault(d => d.id == id).from;

        public static string Name(string id) => List.FirstOrDefault(d => d.id == id).name ?? id;

        /// <summary>The division that starts at this rating (the next one up).</summary>
        public static string NameAt(int rating) => List.FirstOrDefault(d => d.from == rating).name ?? "the next division";
    }
}
