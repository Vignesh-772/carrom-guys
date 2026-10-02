// The lobby. Top bar, then the career hero card (tier, the next match, titles
// toward the championship, Continue), four mode tiles (computer, online with
// the ranked shield, pass and play, training), a daily-reward or free-chest
// banner when one is waiting, and the bottom navigation.
using System;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class HomeScreen
    {
        public sealed class Actions
        {
            public Action VsComputer, PassAndPlay, Online, Shop, Settings;
        }

        /// <summary>The lobby wall: the generated backdrop, stretched over the whole panel.</summary>
        public static VisualElement Backdrop()
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("backdrop"));
            b.style.position = Position.Absolute;
            b.style.left = b.style.right = b.style.top = b.style.bottom = 0;
            b.style.backgroundColor = Ui.Hex("#2a1508");
            return b;
        }

        public static VisualElement Build(Actions act)
        {
            DevServices.Ensure();
            var screen = new VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            screen.Add(Backdrop());

            var top = TopBar.Build(act.Settings);
            screen.Add(top);

            // The lobby is designed to fit a 20:9 phone; on shorter screens the content
            // scales down as a whole rather than scrolling (UI Toolkit's ScrollView has no
            // look of its own without a theme).
            var frame = Ui.Column();
            frame.style.flexGrow = 1;
            frame.style.flexShrink = 1;
            frame.style.justifyContent = Justify.Center;
            frame.style.paddingLeft = frame.style.paddingRight = 24;
            frame.pickingMode = PickingMode.Ignore;
            var body = Ui.Column();
            body.style.flexShrink = 0;
            body.pickingMode = PickingMode.Ignore;
            frame.Add(body);
            frame.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float need = body.layout.height, room = frame.layout.height - 16;
                float k = need > room && need > 0 ? room / need : 1f;
                body.style.scale = new Scale(new Vector3(k, k, 1));
            });
            screen.Add(frame);

            body.Add(Logo());
            var career = CareerMode.Service;
            if (career != null) body.Add(CareerCard(career));
            body.Add(ModeGrid(act));
            var banner = RewardBanner();
            if (banner != null) body.Add(banner);

            var nav = BottomNav.Build(BottomNav.Tab.Home);
            screen.Add(nav);

            // Entrance: the bar drops in, cards rise one after another, the nav slides up.
            Tween.Move(top, new Vector2(0, -60), Vector2.zero, 320, Ease.OutCubic);
            Tween.Stagger(body, 70, 60);
            Tween.Move(nav, new Vector2(0, 120), Vector2.zero, 360, Ease.OutCubic, 120);
            return screen;
        }

        static VisualElement Logo()
        {
            var box = Ui.Column().NoPick();
            box.style.alignItems = Align.Center;
            box.style.marginTop = 6;
            box.style.marginBottom = 42;
            var word = Ui.Row().NoPick();
            var striker = Kit.ImageWidth("striker", 96);
            striker.style.marginRight = 18;
            striker.style.rotate = new Rotate(new Angle(-14));
            word.Add(striker);
            var carrom = Ui.Title("CARROM", 118, Ui.Hex("#fff1d2"), shadow: Ui.Hex("#5e2503"));
            carrom.style.unityTextOutlineWidth = 4;
            carrom.style.unityTextOutlineColor = Ui.Hex("#5e2503");
            carrom.style.letterSpacing = 4;
            word.Add(carrom);
            box.Add(word);
            var guys = Widgets.Ribbon("GUYS", "red", 430, 54);
            guys.style.marginTop = -40;
            box.Add(guys);
            return box;
        }

        // ---- career hero ------------------------------------------------------------------

        static VisualElement CareerCard(ICareer career)
        {
            var tier = career.Current;
            var card = new Kit.Surface("panel");
            card.style.marginTop = 34;
            card.style.marginBottom = 34;
            card.style.paddingTop = 74;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = card.style.paddingRight = 44;

            var plate = Widgets.Plate("CAREER", 104, 48);
            plate.style.position = Position.Absolute;
            plate.style.top = -52;
            plate.style.alignSelf = Align.Center;
            plate.style.width = 420;
            plate.style.left = new Length(50, LengthUnit.Percent);
            plate.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            card.hierarchy.Add(plate);

            var (ev, round) = NextMatch(tier);
            var opponent = round != null ? career.Character(round.OpponentId) : career.Character("mentor");

            var row = Ui.Row();
            var portrait = Widgets.Portrait(opponent?.Id ?? "mentor", 214, "gold");
            row.Add(portrait);
            var text = Ui.Column();
            text.style.marginLeft = 34;
            text.style.flexShrink = 1;
            text.style.flexGrow = 1;
            string where = tier == null ? "" : string.IsNullOrEmpty(tier.Place) ? tier.Name : $"{tier.Name} · {tier.Place}";
            var tierLine = Ui.Body(where.ToUpperInvariant(), 28, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft);
            tierLine.style.letterSpacing = 3;
            text.Add(tierLine);
            var title = Ui.Title(ev?.Name ?? "From the Harbour", 62, Ui.Ink, TextAnchor.MiddleLeft);
            title.style.marginTop = -4;
            text.Add(title);
            if (round != null)
            {
                string vs = opponent != null ? $"{round.Name} vs {opponent.Name}" : round.Name;
                text.Add(Ui.Body(vs, 32, Ui.Muted, align: TextAnchor.MiddleLeft));
                if (opponent != null && !string.IsNullOrEmpty(opponent.Style))
                {
                    var tags = Ui.Row();
                    tags.style.marginTop = 12;
                    tags.Add(Widgets.Tag(Cap(opponent.Style), StyleColour(opponent.Style), Color.white, 24));
                    var strength = Widgets.Tag($"Strength {round.Strength}", Ui.Hex("#000000", 0.35f), Ui.Muted, 24);
                    strength.style.marginLeft = 10;
                    tags.Add(strength);
                    text.Add(tags);
                }
            }
            row.Add(text);
            card.Add(row);

            var divider = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#000000", 0.28f));
            divider.style.height = 3;
            divider.style.marginTop = 34;
            divider.style.marginBottom = 26;
            divider.style.borderBottomWidth = 2;
            divider.style.borderBottomColor = Ui.Hex("#ffffff", 0.08f);
            card.Add(divider);

            if (tier != null && tier.TitlesNeeded > 0)
            {
                var titles = Ui.Row();
                titles.Add(Widgets.TrophyRow(tier.TitlesWon, tier.TitlesNeeded, 66));
                var count = Ui.Column();
                count.style.marginLeft = 14;
                count.style.flexShrink = 1;
                count.Add(Ui.Title($"{Math.Min(tier.TitlesWon, tier.TitlesNeeded)} / {tier.TitlesNeeded}", 50, Ui.Gold, TextAnchor.MiddleLeft));
                string champ = tier.Championship?.Name ?? "the championship";
                var hint = Ui.Body(tier.TitlesWon >= tier.TitlesNeeded ? $"{champ} unlocked!" : $"titles to unlock the {ShortName(champ)}", 24, Ui.Muted, align: TextAnchor.MiddleLeft);
                hint.style.marginTop = -6;
                count.Add(hint);
                titles.Add(count);
                card.Add(titles);
            }

            var go = Ui.KitButton("CONTINUE", () => App.Instance?.Open(App.OpenCareer, "Career"), Ui.Look.Primary, "play_arrow", 150, 56);
            go.style.marginTop = 32;
            card.Add(go);
            return card;
        }

        static string ShortName(string championship)
        {
            int i = championship.IndexOf("Championship", StringComparison.Ordinal);
            return i > 0 ? "championship" : championship;
        }

        static (CareerEvent, CareerRound) NextMatch(CareerTier tier)
        {
            if (tier == null) return (null, null);
            var running = tier.Events.FirstOrDefault(e => e.Unlocked && e.NextRound > 0);
            var ev = running
                     ?? (tier.Championship != null && tier.Championship.Unlocked && !tier.Championship.Won ? tier.Championship : null)
                     ?? tier.Events.FirstOrDefault(e => e.Unlocked && !e.Won)
                     ?? tier.Events.LastOrDefault();
            if (ev == null || ev.Rounds.Count == 0) return (ev, null);
            return (ev, ev.Rounds[Mathf.Clamp(ev.NextRound, 0, ev.Rounds.Count - 1)]);
        }

        public static Color StyleColour(string style) => style switch
        {
            "aggressive" => Ui.Hex("#e0452b"),
            "defensive" => Ui.Hex("#2b78d6"),
            "trickster" => Ui.Hex("#8a4fe0"),
            _ => Ui.Hex("#3a9a4a"),
        };

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // ---- mode tiles -----------------------------------------------------------------------

        static VisualElement ModeGrid(Actions act)
        {
            var grid = Ui.Column();
            var progress = Progress.Service;
            var career = CareerMode.Service;
            var ranked = career?.Ranked;

            var row1 = Ui.Row();
            row1.style.alignItems = Align.Stretch;
            row1.Add(Tile("teal", "smart_toy", "VS COMPUTER", "Offline · 5 levels", act.VsComputer));
            var online = Tile("blue", null, "ONLINE", ranked != null ? $"{ranked.DivisionName} · {ranked.Rating:N0}" : "Quick match & rooms", act.Online);
            if (ranked != null)
            {
                var shield = Widgets.DivisionBadge(ranked.Division, 128);
                shield.style.position = Position.Absolute;
                shield.style.right = 22;
                shield.style.top = 22;
                online.Add(shield);
            }
            else online.Add(TileIcon("public"));
            row1.Add(online);
            grid.Add(row1);

            var row2 = Ui.Row();
            row2.style.alignItems = Align.Stretch;
            row2.style.marginTop = 26;
            row2.Add(Tile("green", "groups", "PASS & PLAY", "2–4 players, one phone", act.PassAndPlay));
            int stars = progress?.Stats.JourneyStars ?? 0;
            int total = progress?.Chapters.Sum(c => c.StarsTotal) ?? 0;
            row2.Add(Tile("purple", "school", "TRAINING", total > 0 ? $"Journey · {stars} / {total} ★" : "Trick-shot drills",
                () => App.Instance?.Open(App.OpenJourney, "Training")));
            grid.Add(row2);
            return grid;
        }

        static VisualElement Tile(string colour, string icon, string title, string sub, Action onClick)
        {
            var tile = new Button(() =>
            {
                Feedback.Tap();
                onClick?.Invoke();
            }) { text = "" };
            tile.style.backgroundColor = Color.clear;
            tile.style.borderLeftWidth = tile.style.borderRightWidth = tile.style.borderTopWidth = tile.style.borderBottomWidth = 0;
            tile.style.marginLeft = tile.style.marginRight = 10;
            tile.style.marginTop = tile.style.marginBottom = 0;
            tile.style.flexGrow = 1;
            tile.style.flexBasis = 0;
            tile.style.height = 320;
            tile.style.paddingLeft = 34;
            tile.style.paddingRight = 24;
            tile.style.paddingBottom = 40;
            tile.style.justifyContent = Justify.FlexEnd;
            tile.style.alignItems = Align.FlexStart;
            tile.style.overflow = Overflow.Visible;
            tile.Skin("tile_" + colour);

            // A big faded glyph behind the words, like a printed card.
            if (icon != null)
            {
                var ghost = Icons.Icon(icon, 230, new Color(1, 1, 1, 0.13f));
                ghost.style.position = Position.Absolute;
                ghost.style.right = -14;
                ghost.style.bottom = 30;
                tile.Add(ghost);
                tile.Add(TileIcon(icon));
            }
            var t = Ui.Title(title, 50, Color.white, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.35f));
            t.style.whiteSpace = WhiteSpace.NoWrap;
            tile.Add(t);
            var s = Ui.Body(sub, 26, new Color(1, 1, 1, 0.9f), semibold: true, align: TextAnchor.MiddleLeft);
            s.style.marginTop = -4;
            tile.Add(s);
            Tween.Pressable(tile);
            return tile;
        }

        static VisualElement TileIcon(string icon)
        {
            var disc = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(new Color(0, 0, 0, 0.18f)).Round(60);
            disc.Size(120, 120);
            disc.style.position = Position.Absolute;
            disc.style.left = 30;
            disc.style.top = 30;
            disc.style.alignItems = Align.Center;
            disc.style.justifyContent = Justify.Center;
            var g = Icons.Icon(icon, 76, Color.white);
            g.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = new Color(0, 0, 0, 0.3f) };
            disc.Add(g);
            return disc;
        }

        // ---- the daily banner --------------------------------------------------------------------

        static VisualElement RewardBanner()
        {
            var progress = Progress.Service;
            if (progress == null) return null;
            var daily = progress.Daily;
            var chest = progress.Chest;
            string title, sub, button;
            Action claim;
            bool ready = true;
            if (daily.ClaimableNow && daily.Days.Count > 0)
            {
                var r = daily.Days[Mathf.Clamp(daily.NextDay, 0, daily.Days.Count - 1)];
                title = "Daily reward";
                sub = $"Day {daily.NextDay + 1} · {Describe(r)}";
                button = "CLAIM";
                claim = () => progress.ClaimDaily(g => Celebrate(g), e => App.Instance?.Ui.Toast(e));
            }
            else if (chest.Banked > 0)
            {
                title = "Free chest";
                sub = Describe(chest.Contents);
                button = "OPEN";
                claim = () => progress.OpenFreeChest(g => Celebrate(g), e => App.Instance?.Ui.Toast(e));
            }
            else
            {
                var wait = chest.NextAtUtc - DateTime.UtcNow;
                title = "Free chest";
                sub = wait.TotalSeconds > 0 ? $"Next in {(int)wait.TotalHours}h {wait.Minutes:D2}m" : "Arriving soon";
                button = "VIEW";
                claim = () => App.Instance?.Open(App.OpenRewards, "Rewards");
                ready = false;
            }

            var banner = new Kit.Surface("card_cream");
            banner.style.marginTop = 30;
            banner.style.height = 196;
            banner.Content.style.flexDirection = FlexDirection.Row;
            banner.Content.style.alignItems = Align.Center;
            banner.style.paddingLeft = 190;
            banner.style.paddingRight = 28;
            banner.style.paddingBottom = 10;
            var chestArt = Kit.ImageWidth("chest", 190);
            chestArt.style.position = Position.Absolute;
            chestArt.style.left = 2;
            chestArt.style.top = 6;
            banner.hierarchy.Add(chestArt);
            if (ready)
            {
                var glow = Widgets.Glow(300, Ui.Hex("#ffd257", 0.55f));
                glow.style.position = Position.Absolute;
                glow.style.left = -52;
                glow.style.top = -60;
                banner.hierarchy.Insert(1, glow);
                Tween.Pulse(chestArt, 0.04f, 1400);
            }
            var words = Ui.Column();
            words.style.flexGrow = 1;
            words.style.flexShrink = 1;
            words.Add(Ui.Title(title, 48, Ui.Brown, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.7f)));
            var subLabel = Ui.Body(sub, 26, Ui.BrownMuted, semibold: true, align: TextAnchor.MiddleLeft);
            subLabel.style.marginTop = -4;
            words.Add(subLabel);
            banner.Add(words);
            var b = Ui.KitButton(button, claim, ready ? Ui.Look.Claim : Ui.Look.Cream, null, 112, 40);
            b.style.minWidth = 200;
            if (ready) Tween.Pulse(b, 0.04f, 1200);
            banner.Add(b);
            banner.RegisterCallback<ClickEvent>(e =>
            {
                if (e.target == banner) App.Instance?.Open(App.OpenRewards, "Rewards");
            });
            return banner;
        }

        public static string Describe(Reward r)
        {
            if (r == null) return "";
            var parts = new System.Collections.Generic.List<string>();
            if (r.Coins > 0) parts.Add($"{r.Coins:N0} coins");
            if (r.RoomCards > 0) parts.Add(r.RoomCards == 1 ? "1 room card" : $"{r.RoomCards} room cards");
            if (r.Xp > 0) parts.Add($"{r.Xp:N0} XP");
            if (r.Items.Count > 0) parts.Add(r.Items.Count == 1 ? "an item" : $"{r.Items.Count} items");
            return string.Join(" + ", parts);
        }

        static void Celebrate(Grant g)
        {
            var app = App.Instance;
            if (app == null) return;
            RewardPopup.Show(app.Ui, g, () => app.GoHome());
        }
    }
}
