// The career, "From the Harbour" (docs/design/career.md): the ladder of
// tiers (Street at the bottom, National at the top, the current one lit and
// the locked ones shown as goals), each tier's screen (Street's six matches
// as a road up to the boss; elsewhere eight tournament cards and the
// championship, locked until enough titles), and the hand-off to a match:
// the round's story beat, the opponent's card, then ICareer.Play.
//
// Each tier wears a colour (Street teal, District orange, State red, National
// purple) and an emblem; each venue a tint and a landmark. Everything shown
// comes from ICareer. A beat the career has been holding (TakePendingBeat)
// plays before anything else whenever the map opens.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class CareerMap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenCareer = Open;
        }

        /// <summary>Open the ladder, after any story beat the career has been holding.</summary>
        public static void Open(App app)
        {
            DevServices.Ensure();
            var career = CareerMode.Service;
            if (career == null)
            {
                app.Ui.Toast("The career is coming soon");
                return;
            }
            career.Refresh();
            ShowLadder(app);
            Story.ShowPending();
        }

        // ---- tier and venue looks ---------------------------------------------------------------

        public static string Medal(CareerTier t, IReadOnlyList<CareerTier> all)
        {
            switch (t.Id)
            {
                case "street": return "teal";
                case "district": return "orange";
                case "state": return "red";
                case "national": return "purple";
            }
            string[] cycle = { "teal", "orange", "red", "purple", "blue", "green" };
            int i = 0;
            for (; i < all.Count; i++) if (all[i] == t) break;
            return cycle[i % cycle.Length];
        }

        /// <summary>The tier's colour, for its header band (greyed while it is locked).</summary>
        public static Color TierColour(CareerTier t, IReadOnlyList<CareerTier> all, bool locked = false)
        {
            var c = Medal(t, all) switch
            {
                "teal" => Ui.Hex("#14a596"),
                "orange" => Ui.Hex("#ef6a1c"),
                "red" => Ui.Hex("#cb2a40"),
                "purple" => Ui.Hex("#7440d8"),
                "blue" => Ui.Hex("#1f6fd6"),
                _ => Ui.Hex("#2c9a2a"),
            };
            return locked ? Muted(c) : c;
        }

        static Color Muted(Color c)
        {
            float g = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            return Color.Lerp(Color.Lerp(c, new Color(g, g, g), 0.55f), Color.black, 0.2f);
        }

        /// <summary>The tier's medal: a drawn emblem (skyline, gopuram, map) or the harbour's anchor.</summary>
        static VisualElement TierMedal(CareerTier t, IReadOnlyList<CareerTier> all, bool locked, float size)
        {
            string kind = Medal(t, all) + (locked ? "_muted" : "");
            if (!Kit.Has("medal_" + kind)) kind = locked ? "off" : Medal(t, all);
            string emblem = t.Id switch
            {
                "district" => "emblem_city",
                "state" => "emblem_gopuram",
                "national" => "emblem_india",
                _ => null,
            };
            return emblem != null && Kit.Has(emblem) ? CareerWidgets.MedalEmblem(kind, emblem, size) : CareerWidgets.Medal(kind, Icon(t), size);
        }

        public static string Icon(CareerTier t) => t.Id switch
        {
            "street" => "anchor",
            "district" => "location_city",
            "state" => "temple_hindu",
            "national" => "flag",
            _ => "emoji_events",
        };

        /// <summary>A landmark for a venue: the harbour's boats, Perambur's railway works, Madurai's temple, Jaipur's palaces.</summary>
        public static string VenueIcon(string venue)
        {
            string v = (venue ?? "").ToLowerInvariant();
            (string key, string icon)[] marks =
            {
                ("tea", "local_cafe"), ("harbour", "sailing"), ("kasimedu", "sailing"), ("royapuram", "sailing"), ("club", "groups"),
                ("perambur", "train"), ("tondiarpet", "factory"), ("washermanpet", "storefront"), ("vyasarpadi", "temple_hindu"),
                ("kodungaiyur", "park"), ("madhavaram", "agriculture"), ("tiruvottiyur", "waves"),
                ("madurai", "temple_hindu"), ("thanjavur", "temple_hindu"), ("coimbatore", "factory"), ("erode", "agriculture"),
                ("tiruchi", "landscape"), ("salem", "landscape"), ("tirunelveli", "water"), ("vellore", "fort"),
                ("mumbai", "apartment"), ("delhi", "account_balance"), ("kolkata", "tram"), ("bengaluru", "park"),
                ("hyderabad", "mosque"), ("pune", "fort"), ("goa", "beach_access"), ("jaipur", "castle"), ("chennai", "location_city"),
            };
            foreach (var (key, icon) in marks)
                if (v.Contains(key)) return icon;
            return "location_on";
        }

        static readonly Color[] VenueTints =
        {
            Ui.Hex("#1f8fd6"), Ui.Hex("#e0572b"), Ui.Hex("#2c9a5a"), Ui.Hex("#8a4fe0"),
            Ui.Hex("#d6347a"), Ui.Hex("#d99a1a"), Ui.Hex("#14a596"), Ui.Hex("#4a5ae0"),
        };

        /// <summary>Each tournament's own colour, so the eight cards of a tier never look the same.</summary>
        public static Color VenueTint(CareerTier tier, CareerEvent e)
        {
            int i = tier == null ? 0 : Math.Max(0, tier.Events.IndexOf(e));
            return VenueTints[i % VenueTints.Length];
        }

        static (int lo, int hi) StrengthRange(CareerTier t)
        {
            int lo = int.MaxValue, hi = 0;
            foreach (var e in t.Events.Concat(t.Championship != null ? new[] { t.Championship } : Array.Empty<CareerEvent>()))
            foreach (var r in e.Rounds)
            {
                lo = Math.Min(lo, r.Strength);
                hi = Math.Max(hi, r.Strength);
            }
            return lo == int.MaxValue ? (0, 0) : (lo, hi);
        }

        static string Previous(CareerTier t, IReadOnlyList<CareerTier> all)
        {
            for (int i = 1; i < all.Count; i++)
                if (all[i] == t)
                {
                    var prev = all[i - 1];
                    return prev.Championship != null ? $"Win the {prev.Championship.Name}" : $"Beat the {prev.Name} boss";
                }
            return "";
        }

        /// <summary>A coloured header strip across the top of a card, inside its rim.</summary>
        static VisualElement Band(Color tint, float height, float inset)
        {
            var band = Ui.Row().NoPick();
            band.style.position = Position.Absolute;
            band.style.left = band.style.right = inset;
            band.style.top = inset;
            band.style.height = height;
            band.style.paddingLeft = band.style.paddingRight = 30;
            band.Skin("band_light", 1f, tint);
            return band;
        }

        // ---- the ladder ------------------------------------------------------------------------

        public static void ShowLadder(App app)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            var view = Page.Build("CAREER", app.GoHome, BottomNav.Tab.Career);
            var body = view.Body;

            var intro = Ui.Column().NoPick();
            intro.style.alignItems = Align.Center;
            intro.style.marginBottom = 24;
            intro.Add(Ui.Title("From the Harbour", 70, Ui.Ink));
            int titles = career.Trophies.Count(t => !t.Championship), champs = career.Trophies.Count(t => t.Championship);
            var sub = Ui.Row().NoPick();
            sub.style.marginTop = 2;
            sub.Add(Kit.ImageWidth("trophy_gold", 44));
            var subText = Ui.Body($"{titles} {(titles == 1 ? "title" : "titles")}  ·  {champs} {(champs == 1 ? "championship" : "championships")}", 32, Ui.Muted, semibold: true);
            subText.style.marginLeft = 10;
            sub.Add(subText);
            intro.Add(sub);
            body.Add(intro);

            // National at the top: the player climbs.
            var ladder = Ui.Column();
            VisualElement current = null;
            var tiers = career.Tiers;
            for (int i = tiers.Count - 1; i >= 0; i--)
            {
                var t = tiers[i];
                ladder.Add(TierCard(app, t, tiers, t == career.Current));
                if (t == career.Current) current = ladder[ladder.childCount - 1];
                if (i > 0) ladder.Add(Rung(t.Unlocked));
            }
            body.Add(ladder);

            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (current != null) view.Scroll.RevealWhenReady(current, 60);
        }

        /// <summary>The step between two tiers: an arrow up, gold once the tier above is reached.</summary>
        static VisualElement Rung(bool reached)
        {
            var rung = Ui.Row().NoPick();
            rung.style.height = 74;
            rung.style.justifyContent = Justify.Center;
            var bar = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(reached ? Ui.Hex("#c98a2a") : Ui.Hex("#000000", 0.45f));
            bar.style.position = Position.Absolute;
            bar.style.top = -10;
            bar.style.bottom = -10;
            bar.style.width = 14;
            bar.style.left = new Length(50, LengthUnit.Percent);
            bar.style.marginLeft = -7;
            rung.Add(bar);
            var disc = Ui.Row().NoPick().Bg(reached ? Ui.Hex("#2a1206") : Ui.Hex("#1e1410")).Round(34);
            disc.Size(68, 68);
            disc.style.justifyContent = Justify.Center;
            disc.style.borderTopWidth = disc.style.borderBottomWidth = disc.style.borderLeftWidth = disc.style.borderRightWidth = 4;
            var edge = reached ? Ui.Hex("#ffd257") : Ui.Hex("#8a7c70");
            disc.style.borderTopColor = disc.style.borderBottomColor = disc.style.borderLeftColor = disc.style.borderRightColor = edge;
            disc.Add(Ui.Icon("keyboard_double_arrow_up", 44, reached ? Ui.Gold : Ui.Hex("#c0b0a0")));
            rung.Add(disc);
            return rung;
        }

        /// <summary>The centre of an element in an ancestor's own space (layout only, so tweens do not move it).</summary>
        public static Vector2 Centre(VisualElement e, VisualElement ancestor)
        {
            var p = new Vector2(e.layout.width / 2, e.layout.height / 2);
            for (var x = e; x != null && x != ancestor; x = x.hierarchy.parent) p += new Vector2(x.layout.x, x.layout.y);
            return p;
        }

        /// <summary>A point of an element (0..1 across and down) in an ancestor's space.</summary>
        static Vector2 At(VisualElement e, VisualElement ancestor, float fx, float fy)
        {
            var p = new Vector2(e.layout.width * fx, e.layout.height * fy);
            for (var x = e; x != null && x != ancestor; x = x.hierarchy.parent) p += new Vector2(x.layout.x, x.layout.y);
            return p;
        }

        static VisualElement TierCard(App app, CareerTier t, IReadOnlyList<CareerTier> all, bool current)
        {
            bool locked = !t.Unlocked;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast(Previous(t, all) + " to unlock " + t.Name);
                else ShowTier(app, t);
            }) { text = "" };
            ResetButton(card);
            float inset = current ? 17 : 4;
            const float bandH = 78;
            card.style.paddingTop = bandH + inset + 26;
            card.style.paddingBottom = 44;
            card.style.paddingLeft = 36;
            card.style.paddingRight = 40;
            card.style.flexDirection = FlexDirection.Row;
            card.style.alignItems = Align.FlexStart;
            card.Skin(current ? "panel" : "card");
            if (current)
            {
                var glow = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("glow"), Ui.Hex("#ffb02e", 0.45f));
                glow.style.position = Position.Absolute;
                glow.style.left = -140;
                glow.style.top = -60;
                glow.Size(520, 520);
                card.hierarchy.Insert(0, glow);
            }
            Tween.Pressable(card, 0.98f);

            // The tier's colour across the top: where it is played and how much there is.
            var band = Band(TierColour(t, all, locked), bandH, inset);
            string count = t.Championship == null ? $"{t.Events.Count} matches" : $"{t.Events.Count} tournaments";
            var where = CareerWidgets.Caps($"{t.Place}  ·  {count}", 30, Color.white);
            where.style.flexGrow = 1;
            where.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
            band.Add(where);
            if (locked) band.Add(Ui.Icon("lock", 40, new Color(1, 1, 1, 0.9f)));
            else if (t.Completed) band.Add(Ui.Icon("check_circle", 44, Color.white));
            card.Add(band);

            var medalBox = new VisualElement { pickingMode = PickingMode.Ignore };
            medalBox.Size(170, 170);
            medalBox.Add(TierMedal(t, all, locked, 170));
            card.Add(medalBox);

            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 34;
            var name = Ui.Title(t.Name, 70, locked ? Ui.Muted : Ui.Ink, TextAnchor.MiddleLeft);
            name.style.marginTop = -12;
            text.Add(name);

            if (t.Completed)
            {
                var row = Ui.Row().NoPick();
                row.Add(Status("Completed", Ui.Good, "check_circle"));
                if (t.Championship != null && t.Championship.Won)
                {
                    var crown = Status("Champion", Ui.Gold, "crown");
                    crown.style.marginLeft = 16;
                    row.Add(crown);
                }
                text.Add(row);
            }
            else if (locked)
            {
                var (lo, hi) = StrengthRange(t);
                var goal = Ui.Body(Ui.NoOrphan(Previous(t, all) + " to move up."), 32, Ui.Muted, align: TextAnchor.MiddleLeft);
                goal.style.marginTop = -2;
                text.Add(goal);
                var facts = Ui.Row().NoPick();
                facts.style.marginTop = 14;
                facts.style.flexWrap = Wrap.Wrap;
                if (hi > 0) facts.Add(Widgets.Tag(CareerWidgets.StrengthText(lo, hi), new Color(0, 0, 0, 0.35f), Ui.Ink, 28));
                if (t.Championship != null && t.Championship.Reward.Coins > 0)
                {
                    var prize = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.35f)).Round(28);
                    prize.style.marginLeft = 10;
                    prize.Pad(4, 16);
                    prize.Add(Kit.ImageWidth("trophy_gold", 34));
                    var pl = Ui.Body($"{t.Championship.Reward.Coins:N0}", 28, Ui.Gold, semibold: true);
                    pl.style.marginLeft = 6;
                    pl.style.marginRight = 6;
                    prize.Add(pl);
                    prize.Add(Kit.ImageWidth("icon_coin", 36));
                    facts.Add(prize);
                }
                text.Add(facts);
            }
            else
            {
                if (t.TitlesNeeded > 0)
                {
                    var row = Ui.Row().NoPick();
                    row.style.marginTop = 4;
                    row.Add(Widgets.TrophyRow(t.TitlesWon, t.TitlesNeeded, 52));
                    var n = Ui.Title($"{Math.Min(t.TitlesWon, t.TitlesNeeded)} / {t.TitlesNeeded}", 46, Ui.Gold);
                    n.style.marginLeft = 8;
                    row.Add(n);
                    text.Add(row);
                }
                else
                {
                    int won = t.Events.Count(e => e.Won);
                    text.Add(Ui.Body($"{won} of {t.Events.Count} matches won", 32, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft));
                }
                if (current)
                {
                    var enter = Ui.KitButton("ENTER", () => ShowTier(app, t), Ui.Look.Primary, "play_arrow", 130, 46);
                    enter.style.alignSelf = Align.FlexStart;
                    enter.style.marginTop = 20;
                    enter.style.minWidth = 320;
                    text.Add(enter);
                    Tween.Pulse(enter, 0.03f, 1300);
                }
            }
            card.Add(text);
            return card;
        }

        static VisualElement Status(string text, Color colour, string icon)
        {
            var row = Ui.Row().NoPick();
            row.style.marginTop = 6;
            row.Add(Ui.Icon(icon, 40, colour));
            var l = Ui.Body(text, 34, colour, semibold: true);
            l.style.marginLeft = 8;
            row.Add(l);
            return row;
        }

        internal static void ResetButton(VisualElement b)
        {
            b.style.backgroundColor = Color.clear;
            b.style.borderLeftWidth = b.style.borderRightWidth = b.style.borderTopWidth = b.style.borderBottomWidth = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.overflow = Overflow.Visible;
        }

        // ---- a tier ------------------------------------------------------------------------------

        public static void ShowTier(App app, CareerTier tier)
        {
            var career = CareerMode.Service;
            if (career == null) return;
            if (tier.Championship == null && tier.Events.All(e => e.Kind == CareerEventKind.Match))
            {
                ShowStreet(app, tier);
                return;
            }
            var view = Page.Build(tier.Name.ToUpperInvariant(), () => ShowLadder(app), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(TierHero(tier, career.Tiers));

            body.Add(Page.Section("TOURNAMENTS", "emoji_events"));
            var grid = Ui.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            grid.style.alignItems = Align.Stretch;
            VisualElement focus = null;
            var cards = new Dictionary<CareerEvent, VisualElement>();
            foreach (var e in tier.Events)
            {
                var card = TournamentCard(app, career, tier, e);
                grid.Add(card);
                cards[e] = card;
                if (focus == null && e.Unlocked && e.NextRound > 0) focus = card;
            }
            body.Add(grid);

            if (tier.Championship != null)
            {
                body.Add(Page.Section("CHAMPIONSHIP", "workspace_premium"));
                // "Win 2 more titles" takes the player to the next title still to win.
                var nextTitle = tier.Events.FirstOrDefault(e => e.Unlocked && !e.Won && e.NextRound > 0) ?? tier.Events.FirstOrDefault(e => e.Unlocked && !e.Won);
                Action toNext = nextTitle == null ? null : () =>
                {
                    var target = cards[nextTitle];
                    view.Scroll.ScrollTo(target, 0.35f);
                    Tween.Scale(target, 1.06f, 1f, 520, Ease.OutBack, 120);
                };
                body.Add(ChampionshipCard(app, tier, career.Tiers, toNext));
            }

            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (focus != null) view.Scroll.RevealWhenReady(focus, 60);
        }

        static VisualElement TierHero(CareerTier tier, IReadOnlyList<CareerTier> all)
        {
            var hero = new Kit.Surface("panel");
            hero.style.paddingTop = 40;
            hero.style.paddingBottom = 44;
            hero.style.paddingLeft = hero.style.paddingRight = 40;
            var row = Ui.Row().NoPick();
            row.Add(TierMedal(tier, all, false, 190));
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 36;
            text.style.flexShrink = 1;
            text.style.flexGrow = 1;
            text.Add(CareerWidgets.Caps($"{tier.Name} circuit", 30, Ui.Gold));
            var place = Ui.Title(tier.Place, tier.Place != null && tier.Place.Length > 12 ? 72 : 84, Ui.Ink, TextAnchor.MiddleLeft);
            place.style.marginTop = -10;
            text.Add(place);
            var (lo, hi) = StrengthRange(tier);
            if (hi > 0)
            {
                var tag = Widgets.Tag(CareerWidgets.StrengthText(lo, hi), new Color(0, 0, 0, 0.35f), Ui.Ink, 28);
                tag.style.alignSelf = Align.FlexStart;
                tag.style.marginTop = 4;
                text.Add(tag);
            }
            row.Add(text);
            hero.Add(row);

            if (tier.TitlesNeeded > 0)
            {
                hero.Add(CareerWidgets.Divider(30));
                var progress = Ui.Row().NoPick();
                progress.Add(Widgets.TrophyRow(tier.TitlesWon, tier.TitlesNeeded, 70));
                var count = Ui.Column().NoPick();
                count.style.marginLeft = 16;
                count.style.flexShrink = 1;
                count.Add(Ui.Title($"{Math.Min(tier.TitlesWon, tier.TitlesNeeded)} / {tier.TitlesNeeded} titles", 48, Ui.Gold, TextAnchor.MiddleLeft));
                bool qualified = tier.TitlesWon >= tier.TitlesNeeded;
                var hint = Ui.Body(qualified ? "The championship is open!" : $"{tier.TitlesNeeded - tier.TitlesWon} more to reach the championship", 32, Ui.Muted, align: TextAnchor.MiddleLeft);
                hint.style.marginTop = -6;
                count.Add(hint);
                progress.Add(count);
                hero.Add(progress);
            }
            return hero;
        }

        static VisualElement TournamentCard(App app, ICareer career, CareerTier tier, CareerEvent e)
        {
            bool locked = !e.Unlocked;
            bool running = !locked && e.NextRound > 0;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast("Win the tournaments before it first");
                else Bracket.Show(app, tier, e);
            }) { text = "" };
            ResetButton(card);
            float inset = running ? 17 : 4;
            const float bandH = 84;
            card.style.width = new Length(48.6f, LengthUnit.Percent);
            card.style.height = 352;
            card.style.marginBottom = 30;
            card.style.paddingTop = bandH + inset + 16;
            card.style.paddingBottom = 26;
            card.style.paddingLeft = card.style.paddingRight = 28;
            card.style.alignItems = Align.Stretch;
            card.Skin(running ? "panel" : "card");
            Tween.Pressable(card, 0.97f);

            // The venue's colour and landmark across the top; the final's opponent waits on the right.
            var band = Band(locked ? Muted(VenueTint(tier, e)) : VenueTint(tier, e), bandH, inset);
            band.style.paddingLeft = 22;
            var mark = Ui.Icon(VenueIcon(e.Venue), 58, new Color(1, 1, 1, 0.92f));
            mark.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = new Color(0, 0, 0, 0.35f) };
            band.Add(mark);
            card.Add(band);
            var final = e.Rounds.LastOrDefault();
            if (final != null && !e.Won)
            {
                // The final's opponent waits on the band: "FINAL" and their face.
                band.Add(Ui.Space(0).Grow());
                var tag = CareerWidgets.Caps("Final", 28, Color.white, TextAnchor.MiddleRight);
                tag.style.marginRight = 108;
                tag.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
                band.Add(tag);
                var who = career.Character(final.OpponentId);
                bool named = who != null && who.Title != null && !who.Title.Contains("Circuit");
                var face = Widgets.Portrait(final.OpponentId, 100, named ? "gold" : "silver");
                face.style.position = Position.Absolute;
                face.style.right = 20;
                face.style.top = inset + 14;
                if (locked) face.style.opacity = 0.75f;
                card.Add(face);
            }

            var name = Ui.TitleLines(e.Name, 44, locked ? Ui.Muted : Ui.Ink, 13);
            name.style.marginTop = 4;
            name.style.paddingRight = final != null && !e.Won ? 70 : 0;
            card.Add(name);
            card.Add(Ui.Space(0).Grow());

            var bottom = Ui.Row().NoPick();
            bottom.style.alignItems = Align.Center;
            var trophyBox = new VisualElement { pickingMode = PickingMode.Ignore };
            trophyBox.Size(86, 100);
            trophyBox.style.justifyContent = Justify.FlexEnd;
            trophyBox.style.alignItems = Align.Center;
            if (e.Won)
            {
                var g = Widgets.Glow(200, Ui.Hex("#ffcf5a", 0.55f));
                g.style.position = Position.Absolute;
                g.style.left = -57;
                g.style.top = -50;
                trophyBox.Add(g);
            }
            var trophy = Kit.ImageWidth(e.Won ? TrophySprite(tier.Id, false) : "trophy_empty", 82);
            if (!e.Won) trophy.style.opacity = locked ? 0.55f : 0.9f;
            trophyBox.Add(trophy);
            if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 52);
                l.style.position = Position.Absolute;
                l.style.right = -10;
                l.style.bottom = -6;
                trophyBox.Add(l);
            }
            bottom.Add(trophyBox);

            var status = Ui.Column().NoPick();
            status.style.marginLeft = 14;
            status.style.flexShrink = 1;
            if (running)
            {
                status.Add(CareerWidgets.RoundPips(e.Rounds.Count, e.NextRound, false, 24));
                var next = CareerWidgets.Caps(e.Rounds[Mathf.Clamp(e.NextRound, 0, e.Rounds.Count - 1)].Name + " next", 28, Ui.Accent);
                next.style.marginTop = 8;
                status.Add(next);
            }
            else if (e.Won)
            {
                status.Add(CareerWidgets.Caps("Title won", 28, Ui.Good));
                var when = career.Trophies.FirstOrDefault(t => t.EventId == e.Id);
                if (when != null && when.WonAtUtc > DateTime.MinValue)
                {
                    var d = Ui.Body(when.WonAtUtc.ToLocalTime().ToString("d MMM yyyy"), 30, Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft);
                    d.style.marginTop = -2;
                    status.Add(d);
                }
            }
            else if (locked)
            {
                status.Add(CareerWidgets.Caps("Locked", 28, Ui.Dim));
                status.Add(Ui.Body("Win the one before", 30, Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft));
            }
            else
            {
                status.Add(CareerWidgets.Caps("First title", 28, Ui.Gold));
                status.Add(CareerWidgets.RewardChips(new Reward { Coins = e.Reward.Coins, Xp = e.Reward.Xp }, 28));
            }
            bottom.Add(status);
            card.Add(bottom);

            if (e.Won) card.Add(Sash("WON", "green"));
            if (locked) card.style.opacity = 0.62f;
            return card;
        }

        /// <summary>A ribbon across a card's top-right corner ("WON", "BEST VALUE").</summary>
        public static VisualElement Sash(string text, string colour, float size = 210)
        {
            float k = size / 240f;
            var sash = new VisualElement { pickingMode = PickingMode.Ignore };
            sash.style.position = Position.Absolute;
            sash.style.right = 0;
            sash.style.top = 0;
            sash.Size(size, size);
            sash.Picture(Kit.Sprite("sash_" + colour));
            var l = Ui.Title(text, 34 * k * 1.15f, Color.white, shadow: Ui.Hex("#000000", 0.4f));
            l.style.position = Position.Absolute;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.width = 220 * k;
            l.style.height = 60 * k;
            // The band's centre line runs from (60 + 45, 0) to (240, 180 - 45) in the sprite.
            l.style.left = (173 - 110) * k;
            l.style.top = (67 - 30) * k;
            l.style.rotate = new Rotate(new Angle(45));
            l.style.letterSpacing = 2;
            sash.Add(l);
            return sash;
        }

        /// <summary>The trophy a title in this tier is: a cup in the district, a shield in the state, a salver nationally.</summary>
        public static string TrophySprite(string tierId, bool championship)
        {
            if (championship) return "trophy_gold";
            return tierId switch
            {
                "state" => "trophy_shield",
                "national" => "trophy_plate",
                _ => "trophy_gold",
            };
        }

        /// <summary>The tier's goal, drawn as one: a gold frame, a spotlit trophy, the prizes as pictures.</summary>
        static VisualElement ChampionshipCard(App app, CareerTier tier, IReadOnlyList<CareerTier> all, Action toNextTitle)
        {
            var ch = tier.Championship;
            bool locked = !ch.Unlocked;
            var card = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast($"Win {tier.TitlesNeeded} titles to qualify");
                else Bracket.Show(app, tier, ch);
            }) { text = "" };
            ResetButton(card);
            const float inset = 23, bandH = 84;
            card.style.paddingTop = bandH + inset + 10;
            card.style.paddingBottom = 50;
            card.style.paddingLeft = card.style.paddingRight = 46;
            card.style.alignItems = Align.Stretch;
            card.Skin("panel_gold");
            Tween.Pressable(card, 0.98f);

            var band = Band(TierColour(tier, all), bandH, inset);
            band.style.justifyContent = Justify.Center;
            band.Add(Ui.Icon("workspace_premium", 44, Color.white));
            var bl = CareerWidgets.Caps($"{tier.Name} championship · {ch.Venue ?? tier.Place}", 30, Color.white);
            bl.style.marginLeft = 10;
            bl.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.45f) };
            band.Add(bl);
            card.Add(band);

            // The trophy under a spotlight, rays turning behind it; a lock until qualified.
            var stageLight = new VisualElement { pickingMode = PickingMode.Ignore };
            stageLight.style.height = 330;
            stageLight.style.alignItems = Align.Center;
            stageLight.style.justifyContent = Justify.FlexEnd;
            var rays = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("rays"), Ui.Hex("#ffcf5a", locked ? 0.28f : 0.5f));
            rays.Size(760, 760);
            rays.style.position = Position.Absolute;
            rays.style.left = new Length(50, LengthUnit.Percent);
            rays.style.marginLeft = -380;
            rays.style.top = -230;
            stageLight.Add(rays);
            Tween.Spin(rays, 7);
            var spot = Widgets.Glow(460, Ui.Hex("#ffe9a0", locked ? 0.35f : 0.6f));
            spot.style.position = Position.Absolute;
            spot.style.left = new Length(50, LengthUnit.Percent);
            spot.style.marginLeft = -230;
            spot.style.top = -60;
            stageLight.Add(spot);
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.Size(250, 300);
            art.style.alignItems = Align.Center;
            art.style.justifyContent = Justify.FlexEnd;
            var crown = Ui.Icon("crown", 66, locked ? Ui.Hex("#b89a6a") : Ui.Gold);
            crown.style.textShadow = new TextShadow { offset = new Vector2(0, 4), color = Ui.Hex("#3a1a02") };
            crown.style.marginBottom = -8;
            art.Add(crown);
            var trophy = Kit.ImageWidth(ch.Won || !locked ? "trophy_gold" : "trophy_empty", 220);
            art.Add(trophy);
            if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 104);
                l.style.position = Position.Absolute;
                l.style.right = -6;
                l.style.bottom = 20;
                art.Add(l);
            }
            stageLight.Add(art);
            card.Add(stageLight);

            var name = Ui.TitleLines(ch.Name, 64, Ui.Ink, 20, TextAnchor.MiddleCenter);
            name.style.marginTop = 10;
            card.Add(name);
            var final = ch.Rounds.LastOrDefault();
            if (final != null && final.Boards > 1)
            {
                var b = Ui.Body($"The final is played over the best of {final.Boards} boards", 32, Ui.Muted, align: TextAnchor.MiddleCenter);
                b.style.marginTop = 2;
                card.Add(b);
            }

            var progress = Widgets.Bar(tier.TitlesNeeded > 0 ? tier.TitlesWon / (float)tier.TitlesNeeded : 1, "gold", 44, out _);
            progress.style.marginTop = 26;
            var label = Ui.Body(ch.Won ? "Champion!" : locked ? $"{Math.Min(tier.TitlesWon, tier.TitlesNeeded)} / {tier.TitlesNeeded} titles to qualify" : "Qualified!", 28, Color.white, semibold: true);
            label.style.position = Position.Absolute;
            label.style.left = label.style.right = 0;
            label.style.top = 3;
            label.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.7f) };
            progress.Add(label);
            card.Add(progress);

            // What the champion takes home, as pictures with captions.
            card.Add(CareerWidgets.Divider(30));
            card.Add(CareerWidgets.Caps("The champion takes home", 28, Ui.Gold, TextAnchor.MiddleCenter));
            var prizes = Ui.Row().NoPick();
            prizes.style.marginTop = 16;
            prizes.style.justifyContent = Justify.SpaceAround;
            prizes.style.alignItems = Align.FlexStart;
            if (ch.Reward.Coins > 0) prizes.Add(Prize(Kit.ImageWidth("pack_pile", 170), $"{ch.Reward.Coins:N0} coins"));
            foreach (var item in ch.Reward.Items) prizes.Add(Prize(Items.Art(item, 150), Items.Name(item)));
            card.Add(prizes);

            if (locked && toNextTitle != null && tier.TitlesWon < tier.TitlesNeeded)
            {
                int more = tier.TitlesNeeded - tier.TitlesWon;
                var go = Ui.KitButton(more == 1 ? "WIN 1 MORE TITLE" : $"WIN {more} MORE TITLES", toNextTitle, Ui.Look.Primary, "arrow_upward", 140, 48);
                go.style.marginTop = 30;
                card.Add(go);
            }
            else if (!locked && !ch.Won)
            {
                var play = Ui.KitButton(ch.NextRound > 0 ? "CONTINUE" : "PLAY", () => Bracket.Show(app, tier, ch), Ui.Look.Primary, "play_arrow", 150, 54);
                play.style.marginTop = 30;
                card.Add(play);
                Tween.Pulse(play, 0.03f, 1300);
            }
            return card;
        }

        static VisualElement Prize(VisualElement art, string caption)
        {
            var col = Ui.Column().NoPick();
            col.style.alignItems = Align.Center;
            col.style.width = 270;
            var holder = new VisualElement { pickingMode = PickingMode.Ignore };
            holder.Size(190, 160);
            holder.style.alignItems = Align.Center;
            holder.style.justifyContent = Justify.Center;
            holder.Add(art);
            col.Add(holder);
            var l = Ui.Body(caption, 30, Ui.Ink, semibold: true);
            l.style.marginTop = 6;
            l.style.unityTextAlign = TextAnchor.UpperCenter;
            col.Add(l);
            return col;
        }

        // ---- Street: six matches up to the boss ----------------------------------------------------

        public static void ShowStreet(App app, CareerTier tier)
        {
            var career = CareerMode.Service;
            var view = Page.Build(tier.Name.ToUpperInvariant(), () => ShowLadder(app), BottomNav.Tab.Career);
            var body = view.Body;
            body.Add(TierHero(tier, career.Tiers));
            var boss = tier.Events.FirstOrDefault(e => e.Boss);
            var bossName = boss != null && boss.Rounds.Count > 0 ? career.Character(boss.Rounds[0].OpponentId)?.Name : null;
            body.Add(Page.Section(bossName != null ? $"THE ROAD TO {bossName.ToUpperInvariant()}" : "THE ROAD", "route"));

            const float rowH = 360, bossRowH = 470;
            var events = tier.Events;
            var path = new VisualElement();
            float height = 30;
            foreach (var e in events) height += e.Boss ? bossRowH : rowH;
            path.style.height = height;
            var trail = new Trail { Width = 30 };
            path.Add(trail);
            var faces = new List<VisualElement>();
            VisualElement current = null;
            int done = 0;
            for (int i = 0; i < events.Count; i++) if (events[i].Won) done = i + 1;
            float y = 30;
            // The first match sits at the bottom; the boss waits at the top.
            for (int i = events.Count - 1; i >= 0; i--)
            {
                var e = events[i];
                bool left = i % 2 == 0;
                bool isCurrent = e.Unlocked && !e.Won && current == null && events.Take(i).All(x => x.Won);
                var node = StreetNode(app, career, e, i, events, isCurrent);
                node.style.position = Position.Absolute;
                node.style.top = y;
                node.style.left = left ? new Length(0, LengthUnit.Percent) : new Length(e.Boss ? 0 : 10, LengthUnit.Percent);
                node.style.right = left ? new Length(e.Boss ? 0 : 10, LengthUnit.Percent) : new Length(0, LengthUnit.Percent);
                node.style.flexDirection = left ? FlexDirection.Row : FlexDirection.RowReverse;
                path.Add(node);
                if (isCurrent) current = node;
                y += e.Boss ? bossRowH : rowH;
            }
            // Bottom to top, so the road reads from the first match.
            for (int i = 0; i < events.Count; i++) faces.Add(path.Query<VisualElement>("street-face").AtIndex(events.Count - 1 - i));
            path.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                // The road runs through the gaps between the cards: up out of one face, across, and
                // down into the next, so nothing pokes out beside a portrait.
                var points = new List<Vector2>();
                int doneAt = 0;
                for (int i = 0; i + 1 < faces.Count; i++)
                {
                    var from = faces[i];
                    var to = faces[i + 1];
                    var a = At(from, path, 0.5f, 0.02f);
                    var b = At(to, path, 0.5f, 0.98f);
                    float gap = (NodeOf(to).layout.yMax + NodeOf(from).layout.y) / 2;
                    if (points.Count == 0) points.Add(a);
                    else points.Add(a);
                    points.Add(new Vector2(a.x, gap));
                    points.Add(new Vector2(b.x, gap));
                    points.Add(b);
                    if (i < done - 1) doneAt = points.Count - 1;
                }
                trail.SetPoints(points, done > 1 ? doneAt : 0);
            });
            body.Add(path);
            app.Ui.Show(view.Screen);
            Page.Enter(view);
            if (current != null) view.Scroll.ScrollToWhenReady(current, 0.5f);
        }

        static VisualElement NodeOf(VisualElement face)
        {
            var e = face;
            while (e.hierarchy.parent != null && !(e is Button)) e = e.hierarchy.parent;
            return e;
        }

        static VisualElement StreetNode(App app, ICareer career, CareerEvent e, int index, IReadOnlyList<CareerEvent> events, bool current)
        {
            bool locked = !e.Unlocked;
            var round = e.Rounds.Count > 0 ? e.Rounds[0] : null;
            var opponent = round != null ? career.Character(round.OpponentId) : null;
            var node = new Button(() =>
            {
                Feedback.Tap();
                if (locked) app.Ui.Toast($"Beat match {index} first");
                else PlayNext(app, e, () => ShowStreet(app, FindTier(e)));
            }) { text = "" };
            ResetButton(node);
            node.style.alignItems = Align.Center;
            node.style.height = e.Boss ? 410 : 300;
            node.style.paddingLeft = node.style.paddingRight = 10;

            var faceBox = new VisualElement { name = "street-face", pickingMode = PickingMode.Ignore };
            float size = e.Boss ? 250 : 196;
            faceBox.Size(size, size);
            if (current)
            {
                var ring = Widgets.Glow(size * 1.9f, Ui.Hex("#ffb02e", 0.85f));
                ring.style.position = Position.Absolute;
                ring.style.left = ring.style.top = -size * 0.45f;
                faceBox.Add(ring);
                Tween.Pulse(ring, 0.12f, 1100);
            }
            var face = Widgets.Portrait(round?.OpponentId, size, e.Won || current ? "gold" : e.Boss ? "gold" : "wood");
            if (locked) face.style.opacity = 0.6f;
            faceBox.Add(face);
            if (e.Won)
            {
                var check = Ui.IconButton("check", null, "claim", 76);
                check.pickingMode = PickingMode.Ignore;
                check.style.position = Position.Absolute;
                check.style.right = -10;
                check.style.bottom = -6;
                faceBox.Add(check);
            }
            else if (locked)
            {
                var l = Kit.ImageWidth("lock_badge", 78);
                l.style.position = Position.Absolute;
                l.style.right = -10;
                l.style.bottom = -6;
                faceBox.Add(l);
            }
            if (e.Boss)
            {
                var crown = Ui.Icon("crown", 96, Ui.Gold);
                crown.style.position = Position.Absolute;
                crown.style.top = -74;
                crown.style.left = (size - 96) / 2;
                crown.style.textShadow = new TextShadow { offset = new Vector2(0, 4), color = Ui.Hex("#5e2503") };
                faceBox.Add(crown);
            }
            node.Add(faceBox);

            var label = new Kit.Surface(e.Boss ? "panel_boss" : current ? "panel" : "card");
            label.style.flexGrow = 1;
            label.style.flexShrink = 1;
            label.style.marginLeft = label.style.marginRight = 26;
            label.style.paddingTop = e.Boss ? 34 : 26;
            label.style.paddingBottom = e.Boss ? 40 : 30;
            label.style.paddingLeft = label.style.paddingRight = e.Boss ? 38 : 30;
            var head = Ui.Row().NoPick();
            if (e.Boss) head.Add(Widgets.Tag("BOSS", Ui.Hex("#ffd257"), Ui.Hex("#5a1006"), 28));
            else head.Add(CareerWidgets.Caps($"Match {index + 1}", 28, Ui.Gold));
            var venue = Ui.Body(e.Venue ?? "", 28, e.Boss ? Ui.Hex("#ffd9c8") : Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
            venue.style.marginLeft = 12;
            venue.style.flexShrink = 1;
            venue.style.whiteSpace = WhiteSpace.NoWrap;
            venue.style.overflow = Overflow.Hidden;
            venue.style.textOverflow = TextOverflow.Ellipsis;
            head.Add(venue);
            label.Add(head);
            var name = Ui.Title(e.Name, e.Boss ? 52 : 44, locked ? Ui.Muted : Ui.Ink, TextAnchor.MiddleLeft);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.marginTop = 2;
            label.Add(name);
            if (opponent != null)
            {
                var vs = Ui.Row().NoPick();
                vs.style.marginTop = 8;
                vs.style.flexWrap = Wrap.Wrap;
                var who = Ui.Body("vs " + opponent.Name, 30, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
                who.style.marginRight = 12;
                vs.Add(who);
                vs.Add(PlayStyles.Chip(opponent.Style, 28));
                label.Add(vs);
            }
            if (e.Boss && !e.Won)
            {
                var prize = Ui.Row().NoPick();
                prize.style.marginTop = 12;
                prize.Add(CareerWidgets.Caps("Prize", 28, Ui.Gold));
                var chips = CareerWidgets.RewardChips(new Reward { Coins = e.Reward.Coins, Xp = e.Reward.Xp }, 28);
                chips.style.marginLeft = 10;
                prize.Add(chips);
                label.Add(prize);
            }
            if (locked)
            {
                var chip = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.4f)).Round(28);
                chip.style.alignSelf = Align.FlexStart;
                chip.style.marginTop = 12;
                chip.Pad(6, 18);
                chip.Add(Ui.Icon("lock", 32, Ui.Ink));
                var cl = CareerWidgets.Caps($"Beat match {index}", 28, Ui.Ink);
                cl.style.marginLeft = 8;
                chip.Add(cl);
                label.Add(chip);
                label.style.opacity = 0.62f;
            }
            node.Add(label);
            if (current)
            {
                // The whole card plays; the disc says so, on the card's free side.
                label.style.paddingRight = 150;
                var play = Ui.IconButton("play_arrow", () => PlayNext(app, e, () => ShowStreet(app, FindTier(e))), "primary", 120);
                play.style.position = Position.Absolute;
                play.style.right = 18;
                play.style.top = new Length(50, LengthUnit.Percent);
                play.style.marginTop = -64;
                label.hierarchy.Add(play);
                Tween.Pulse(play, 0.06f, 1100);
            }
            return node;
        }

        static CareerTier FindTier(CareerEvent e)
        {
            var career = CareerMode.Service;
            if (career == null) return null;
            foreach (var t in career.Tiers)
                if (t.Events.Contains(e) || t.Championship == e) return t;
            return career.Current;
        }

        // ---- into a match ----------------------------------------------------------------------------

        /// <summary>The next round of an event: its story beat, the opponent's card, then the match.</summary>
        public static void PlayNext(App app, CareerEvent e, Action back)
        {
            var career = CareerMode.Service;
            if (career == null || e.Rounds.Count == 0) return;
            var round = e.Rounds[Mathf.Clamp(e.NextRound, 0, e.Rounds.Count - 1)];
            // The beat belongs to the first run; a replay of a title already held goes straight to the card.
            string beat = e.Won ? null : round.BeatBefore;
            Story.Show(beat, () => OpponentIntro.Show(career, e, round, () => career.Play(e.Id), null));
        }
    }
}
