// The lobby. Top bar, then the career hero card (tier, the next match, titles
// toward the championship, Continue), four mode tiles (computer, online with
// the ranked shield, pass and play, training), a daily-reward or free-chest
// banner when one is waiting, and the bottom navigation.
using System;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.Services;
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

        /// <summary>
        /// The lobby wall: the generated backdrop, stretched over the whole panel. Opaque
        /// (an opaque picture on an opaque colour), so the table is not drawn behind it.
        /// </summary>
        public static VisualElement Backdrop()
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("backdrop"));
            b.style.position = Position.Absolute;
            b.style.left = b.style.right = b.style.top = b.style.bottom = 0;
            b.style.backgroundColor = Ui.Hex("#2a1508");
            return UiRoot.MarkOpaque(b);
        }

        public static VisualElement Build(Actions act)
        {
            DevServices.Ensure();
            Popups.Watch();
            var screen = new VisualElement().Grow();
            screen.AddToClassList(UiRoot.NoEntrance);
            screen.Add(Backdrop());

            var top = TopBar.Build(act.Settings);
            screen.Add(top);

            // The lobby is designed for a 20:9 phone. On a shorter one it keeps its width and
            // its gutters and gives up height instead: a smaller logo, shorter tiles, tighter
            // gaps. Only if that is still too tall does it scale down as a last resort. It
            // always keeps clear of the bottom bar's raised tab.
            var frame = Ui.Column();
            frame.style.flexGrow = 1;
            frame.style.flexShrink = 1;
            frame.style.justifyContent = Justify.Center;
            frame.style.paddingLeft = frame.style.paddingRight = 24;
            frame.pickingMode = PickingMode.Ignore;
            var body = Ui.Column();
            body.name = "home-body";
            body.style.flexShrink = 0;
            body.pickingMode = PickingMode.Ignore;
            frame.Add(body);
            // 0: as designed; 1: tighter; 2: tighter still, the logo left to the top bar's room.
            int level = 0;
            bool compact = false;
            void Fill()
            {
                body.Clear();
                compact = level > 0;
                if (level < 2) body.Add(Logo(compact));
                else body.Add(Ui.Space(24));
                var career = CareerMode.Service;
                if (career != null) body.Add(CareerCard(career, compact));
                body.Add(ModeGrid(act, compact));
                var banner = RewardBanner(compact);
                if (banner != null) body.Add(banner);
            }
            // Either changing size re-fits: the frame on a new screen, the body once it is compact.
            void Fit()
            {
                float need = body.layout.height, room = frame.layout.height - NavClearance;
                if (level < 2 && need > room && need > 0)
                {
                    level++;
                    Fill();
                    Tween.Stagger(body, 70, 0);
                    return;
                }
                float k = need > room && need > 0 ? room / need : 1f;
                body.style.scale = new Scale(new Vector3(k, k, 1));
                body.style.translate = new Translate(0, -NavClearance / 2f + 8);
            }
            frame.RegisterCallback<GeometryChangedEvent>(_ => Fit());
            body.RegisterCallback<GeometryChangedEvent>(_ => Fit());
            screen.Add(frame);
            Fill();

            var nav = BottomNav.Build(BottomNav.Tab.Home);
            screen.Add(nav);

            // Entrance: the bar drops in, cards rise one after another, the nav slides up.
            Tween.Move(top, new Vector2(0, -60), Vector2.zero, 320, Ease.OutCubic);
            Tween.Stagger(body, 70, 60);
            Tween.Move(nav, new Vector2(0, 120), Vector2.zero, 360, Ease.OutCubic, 120);
            return screen;
        }

        /// <summary>Room kept free above the bottom bar: its raised tab and a 24 px gap.</summary>
        const float NavClearance = 72;

        /// <summary>The brand: the striker, CARROM and the GUYS ribbon (also the loading view's).</summary>
        public static VisualElement Logo(bool compact)
        {
            float k = compact ? 0.76f : 1f;
            var box = Ui.Column().NoPick();
            box.style.alignItems = Align.Center;
            box.style.marginTop = 6 * k;
            box.style.marginBottom = compact ? 18 : 42;
            var word = Ui.Row().NoPick();
            var striker = Kit.ImageWidth("striker", 96 * k);
            striker.style.marginRight = 18;
            striker.style.rotate = new Rotate(new Angle(-14));
            word.Add(striker);
            var carrom = Ui.Title("CARROM", 118 * k, Ui.Hex("#fff1d2"), shadow: Ui.Hex("#5e2503"));
            carrom.style.unityTextOutlineWidth = 4;
            carrom.style.unityTextOutlineColor = Ui.Hex("#5e2503");
            carrom.style.letterSpacing = 4;
            // One word, never two lines. The loading view shrinks to its content, and the width it
            // measured came up a fraction short of the word as drawn (outline, letter spacing, an
            // iPhone's 1179/1080 scale), so the M wrapped onto a line of its own.
            carrom.style.whiteSpace = WhiteSpace.NoWrap;
            carrom.style.flexShrink = 0;
            word.Add(carrom);
            box.Add(word);
            var guys = Widgets.Ribbon("GUYS", "red", 430 * k, 54 * k);
            guys.style.marginTop = -40 * k;
            box.Add(guys);
            return box;
        }

        // ---- career hero ------------------------------------------------------------------

        static VisualElement CareerCard(ICareer career, bool compact)
        {
            var tier = career.Current;
            var card = new Kit.Surface("panel");
            card.style.marginTop = compact ? 30 : 34;
            card.style.marginBottom = compact ? 22 : 34;
            card.style.paddingTop = compact ? 66 : 74;
            card.style.paddingBottom = compact ? 32 : 44;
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
            var portrait = Widgets.Portrait(opponent?.Id ?? "mentor", compact ? 176 : 214, "gold");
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
                    tags.Add(Widgets.Tag(Cap(opponent.Style), StyleColour(opponent.Style), Color.white, 28));
                    var strength = Widgets.Tag($"Strength {round.Strength}", Ui.Hex("#000000", 0.35f), Ui.Muted, 28);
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
                var hint = Ui.Body(tier.TitlesWon >= tier.TitlesNeeded ? $"{champ} unlocked!" : $"titles to unlock the {ShortName(champ)}", 30, Ui.Muted, align: TextAnchor.MiddleLeft);
                hint.style.marginTop = -6;
                count.Add(hint);
                titles.Add(count);
                card.Add(titles);
            }

            var go = Ui.KitButton("CONTINUE", () => App.Instance?.Open(App.OpenCareer, "Career"), Ui.Look.Primary, "play_arrow", 150, 56);
            // The lobby's one big call to action steps aside under a popup or sheet.
            go.AddToClassList(UiRoot.ChromeClass);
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

        static VisualElement ModeGrid(Actions act, bool compact)
        {
            float tileH = compact ? 250 : 320;
            var grid = Ui.Column();
            var progress = Progress.Service;
            var career = CareerMode.Service;
            // The career always has a standing (a starting rating), but ranked play is not open:
            // where teasers are off (iOS) the tile says what can be played instead.
            var ranked = PlatformRules.Teasers ? career?.Ranked : null;

            var row1 = Ui.Row();
            row1.style.alignItems = Align.Stretch;
            row1.Add(Tile("teal", "art_break", "VS COMPUTER", ComputerLadder(), act.VsComputer, tileH));
            var online = Tile("blue", null, "ONLINE", ranked != null ? $"{ranked.DivisionName} · {ranked.Rating:N0}" : PlatformRules.Teasers ? "Quick match & rooms" : "Rooms with friends", act.Online, tileH);
            if (ranked != null)
            {
                var shield = Widgets.DivisionBadge(ranked.Division, compact ? 104 : 128);
                shield.style.position = Position.Absolute;
                shield.style.right = 22;
                shield.style.top = 22;
                online.Add(shield);
            }
            else online.Add(TileArt(Icons.Icon("public", 150, Color.white)));
            row1.Add(online);
            grid.Add(row1);

            var row2 = Ui.Row();
            row2.style.alignItems = Align.Stretch;
            row2.style.marginTop = compact ? 20 : 26;
            row2.Add(Tile("green", "art_duo", "PASS & PLAY", "2–4 players, one phone", act.PassAndPlay, tileH));
            int stars = progress?.Stats.JourneyStars ?? 0;
            int total = progress?.Chapters.Sum(c => c.StarsTotal) ?? 0;
            row2.Add(Tile("purple", "art_target", "TRAINING", total > 0 ? $"Journey · {stars} / {total} ★" : "Trick-shot drills",
                () => App.Instance?.Open(App.OpenJourney, "Training"), tileH));
            grid.Add(row2);
            return grid;
        }

        /// <summary>"Offline · 5 levels", counting the ladder the setup sheet will offer.</summary>
        static string ComputerLadder()
        {
            int n = ClientConfig.Current.ComputerLevels.Count;
            return n == 1 ? "Offline" : $"Offline · {n} levels";
        }

        static VisualElement Tile(string colour, string art, string title, string sub, Action onClick, float height = 320)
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
            tile.style.height = height;
            tile.style.paddingLeft = 34;
            tile.style.paddingRight = 24;
            tile.style.paddingBottom = height < 300 ? 30 : 40;
            tile.style.justifyContent = Justify.FlexEnd;
            tile.style.alignItems = Align.FlexStart;
            tile.style.overflow = Overflow.Visible;
            tile.Skin("tile_" + colour);

            if (art != null) tile.Add(TileArt(Kit.ImageWidth(art, height < 300 ? 190 : 236)));
            var t = Ui.Title(title, 50, Color.white, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.35f));
            t.style.whiteSpace = WhiteSpace.NoWrap;
            tile.Add(t);
            var s = Ui.Body(sub, 30, new Color(1, 1, 1, 0.95f), semibold: true, align: TextAnchor.MiddleLeft);
            s.style.marginTop = -4;
            tile.Add(s);
            Tween.Pressable(tile);
            return tile;
        }

        /// <summary>A tile's illustration, top-right and lifted a little past the edge, where Online wears its shield.</summary>
        static VisualElement TileArt(VisualElement art)
        {
            art.pickingMode = PickingMode.Ignore;
            art.style.position = Position.Absolute;
            art.style.right = 14;
            art.style.top = -14;
            return art;
        }

        // ---- the daily banner --------------------------------------------------------------------

        static VisualElement RewardBanner(bool compact = false)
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
            banner.style.marginTop = compact ? 22 : 30;
            banner.style.height = compact ? 168 : 196;
            banner.Content.style.flexDirection = FlexDirection.Row;
            banner.Content.style.alignItems = Align.Center;
            banner.style.paddingLeft = 214;
            banner.style.paddingRight = 28;
            banner.style.paddingBottom = 10;
            var chestArt = Kit.ImageWidth("chest", 196);
            chestArt.style.position = Position.Absolute;
            chestArt.style.left = -4;
            chestArt.style.top = -18;
            banner.hierarchy.Add(chestArt);
            if (ready) Tween.Pulse(chestArt, 0.04f, 1400);
            var words = Ui.Column();
            words.style.flexGrow = 1;
            words.style.flexShrink = 1;
            words.Add(Ui.Title(title, 48, Ui.Brown, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.7f)));
            var subLabel = Ui.Body(sub, 30, Ui.BrownMuted, semibold: true, align: TextAnchor.MiddleLeft);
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
            // The lobby redraws once the popup is collected, so the banner and wallet catch up.
            Popups.Celebrate(g, () => app.GoHome());
        }
    }
}
