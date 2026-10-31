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

        public static void Show(App app) => Draw(app, null);

        /// <summary>
        /// The profile drawn again in place of the screen holding <paramref name="inside"/>. Not
        /// through Ui.Show, which clears the overlay: a Play Games sign-in says how it went in a
        /// toast just before the redraw, and the toast must outlive it.
        /// </summary>
        public static void Redraw(App app, VisualElement inside)
        {
            var screen = inside;
            while (screen != null && screen.parent != app.Ui.Overlay) screen = screen.parent;
            Draw(app, screen);
        }

        static void Draw(App app, VisualElement replacing)
        {
            DevServices.Ensure();
            var progress = Progress.Service;
            var career = CareerMode.Service;
            var view = Page.Build("PROFILE", app.GoHome, BottomNav.Tab.Profile);
            var body = view.Body;
            body.Add(Hero(app, progress));
            // Online ranked is not open; where teasers are off (iOS) its card would promise it.
            if (PlatformRules.Teasers && career?.Ranked != null) body.Add(RankedCard(career.Ranked));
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
            // The trophy count is the server's (/me): asked for once a launch when not known yet.
            if (Net.Session.Shared.IsSignedIn && Net.Session.Shared.TournamentTrophies == null) LoadTrophies(app, view.Screen).Forget("profile.trophies");
            if (replacing != null)
            {
                app.Ui.Replace(replacing, view.Screen, "profile");
                return;
            }
            app.Ui.Show(view.Screen, "profile");
            Page.Enter(view);
        }

        static async Awaitable LoadTrophies(App app, VisualElement screen)
        {
            try
            {
                await Net.Session.Shared.Me();
            }
            catch (Exception e)
            {
                Debug.Log("[carrom] profile: /me " + e.Message);
                return;
            }
            if (screen.panel != null && Net.Session.Shared.TournamentTrophies != null) Redraw(app, screen);
        }

        /// <summary>
        /// The tournament rooms won, from the server: shown once there is one, or while
        /// tournaments are open (a 0 then says what there is to win).
        /// </summary>
        public static VisualElement TrophyCount(int? trophies, bool tournamentsOpen)
        {
            if (!(trophies is int n) || (n <= 0 && !tournamentsOpen)) return null;
            var row = Ui.Row().NoPick();
            row.name = "profile-trophies";
            row.style.marginTop = 14;
            row.Add(Kit.ImageWidth("trophy_gold", 54));
            var text = Ui.Body(n == 1 ? "1 tournament trophy" : $"{n} tournament trophies", 32, n > 0 ? Ui.Gold : Ui.Dim, semibold: true, align: TextAnchor.MiddleLeft);
            text.style.marginLeft = 12;
            row.Add(text);
            return row;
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
                var lv = Ui.Body($"Level {level.Level}", 34, Ui.Muted, semibold: true);
                lv.style.marginLeft = 14;
                rank.Add(lv);
                text.Add(rank);
            }
            var cups = TrophyCount(Net.Session.Shared.TournamentTrophies, Net.AppConfig.Current.Tournaments);
            if (cups != null) text.Add(cups);
            row.Add(text);
            card.Add(row);
            var buttons = Ui.Row();
            buttons.style.marginTop = 26;
            var edit = Ui.KitButton("Edit profile", () => ProfileEdit.Show(() => Show(app)), Ui.Look.Cream, "edit", 120, 38);
            buttons.Add(edit);
            var friends = Ui.KitButton("Friends", () => FriendsScreen.Show(app, () => Show(app)), Ui.Look.Secondary, "group", 120, 38);
            friends.name = "profile-friends";
            friends.style.marginLeft = 20;
            buttons.Add(friends);
            card.Add(buttons);
            var account = Net.PlayGamesAccount.Shared;
            if (account.Offer)
            {
                // A guest's progress lives on this phone until Play Games carries it to the next one.
                Button playGames = null;
                playGames = Ui.KitButton("Sign in with Play Games", async () =>
                {
                    SigningIn(playGames);
                    try
                    {
                        await OnlineScreens.SignInWithPlayGames(app);
                    }
                    finally
                    {
                        if (playGames.panel != null) Redraw(app, playGames);
                    }
                }, Ui.Look.Secondary, "sports_esports", 120, 38);
                playGames.name = "profile-play-games";
                playGames.style.marginTop = 20;
                playGames.style.alignSelf = Align.FlexStart;
                if (account.Busy)
                {
                    // A sign-in started from the account popup is still on its way: redraw when it ends.
                    SigningIn(playGames);
                    playGames.schedule.Execute(() =>
                    {
                        if (!account.Busy) Redraw(app, playGames);
                    }).Every(500).Until(() => playGames.panel == null);
                }
                card.Add(playGames);
            }
            var apple = Net.AppleAccount.Shared;
            if (apple.Offer)
            {
                // An iPhone's guest lives in this install until Apple carries it past a reinstall or to a new iPhone.
                Button signIn = null;
                signIn = AppleButton.Build(async () =>
                {
                    if (apple.Busy) return;
                    signIn.SetEnabled(false);
                    try
                    {
                        await AccountScreens.SignInWithApple();
                    }
                    finally
                    {
                        if (signIn.panel != null) Redraw(app, signIn);
                    }
                }, 120);
                signIn.name = "profile-apple";
                signIn.style.marginTop = 20;
                signIn.style.alignSelf = Align.FlexStart;
                card.Add(signIn);
            }
            if (level != null)
            {
                var xpRow = Ui.Row().NoPick();
                xpRow.style.marginTop = 34;
                xpRow.Add(Kit.ImageWidth("icon_xp", 70));
                var bar = Widgets.Bar(level.Fraction, "blue", 44, out _);
                bar.style.flexGrow = 1;
                bar.style.marginLeft = 14;
                var xp = Ui.Body($"{level.XpIntoLevel:N0} / {level.XpForNext:N0} XP", 28, Color.white, semibold: true);
                xp.style.position = Position.Absolute;
                xp.style.left = xp.style.right = 0;
                xp.style.top = 4;
                xp.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
                bar.Add(xp);
                xpRow.Add(bar);
                card.Add(xpRow);
                var next = Ui.Body($"{Math.Max(0, level.XpForNext - level.XpIntoLevel):N0} XP to level {level.Level + 1}", 30, Ui.Dim, semibold: true);
                next.style.marginTop = 10;
                card.Add(next);
            }
            return card;
        }

        /// <summary>
        /// The Play Games button while its sign-in runs: locked, and saying so. Google's own
        /// screens can take seconds to appear, and a second press would only start another.
        /// </summary>
        static void SigningIn(Button button)
        {
            button.SetEnabled(false);
            button.style.opacity = 0.75f;
            // The icon is a Label too; the words are the last one.
            var words = button.Query<Label>().Last();
            if (words != null) words.text = "SIGNING IN…";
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
            head.Add(CareerWidgets.Caps("Online ranked", 28, Ui.Gold));
            if (ranked.Provisional)
            {
                var p = Widgets.Tag("Placement", Ui.Hex("#1f6fd6"), Color.white, 28);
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
            var pts = Ui.Body("points", 30, Ui.Muted, semibold: true);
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
                var to = Ui.Body($"{Math.Max(0, ranked.NextDivisionAt - ranked.Rating):N0} to {Divisions.NameAt(ranked.NextDivisionAt)}", 30, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
                to.style.marginTop = 8;
                text.Add(to);
            }
            else text.Add(Ui.Body("Top division", 30, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft));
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
            var cell = new Kit.Surface("card");
            cell.style.width = new Length(31.8f, LengthUnit.Percent);
            cell.style.height = 236;
            cell.style.marginBottom = 24;
            cell.Content.style.alignItems = Align.Center;
            cell.Content.style.justifyContent = Justify.Center;
            var disc = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(new Color(0, 0, 0, 0.3f)).Round(34);
            disc.Size(68, 68);
            disc.style.alignItems = Align.Center;
            disc.style.justifyContent = Justify.Center;
            disc.Add(Ui.Icon(icon, 44, Ui.Gold));
            cell.Add(disc);
            cell.Add(Ui.Title(value, 58, Ui.Ink));
            var l = CareerWidgets.Caps(label, 28, Ui.Muted, TextAnchor.MiddleCenter);
            l.style.marginTop = -8;
            cell.Add(l);
            return cell;
        }

        // ---- the trophy cabinet ------------------------------------------------------------------

        const int PerShelf = 3;
        public const string Engraving = "engraving";

        static VisualElement Cabinet(ICareer career)
        {
            var cabinet = new Kit.Surface("cabinet_back") { name = "profile-cabinet" };
            cabinet.style.paddingTop = 40;
            cabinet.style.paddingBottom = 44;
            cabinet.style.paddingLeft = cabinet.style.paddingRight = 40;
            var trophies = career.Trophies.OrderByDescending(t => t.Championship).ThenBy(t => t.WonAtUtc).ToList();
            // Two shelves at least, so the empty places say how much is still to win.
            int shelves = Math.Max(2, (trophies.Count + PerShelf - 1) / PerShelf);
            for (int s = 0; s < shelves; s++)
            {
                var row = Ui.Row().NoPick();
                row.style.alignItems = Align.FlexEnd;
                row.style.justifyContent = Justify.SpaceAround;
                row.style.height = 250;
                var names = Ui.Row().NoPick();
                names.style.alignItems = Align.FlexStart;
                names.style.justifyContent = Justify.SpaceAround;
                for (int k = 0; k < PerShelf; k++)
                {
                    int i = s * PerShelf + k;
                    var t = i < trophies.Count ? trophies[i] : null;
                    row.Add(t != null ? TrophySlot(t) : EmptySlot());
                    names.Add(Plaque(t?.Name));
                }
                cabinet.Add(row);
                var plank = new VisualElement { pickingMode = PickingMode.Ignore };
                plank.style.height = 54;
                plank.style.marginLeft = plank.style.marginRight = -22;
                plank.style.marginTop = -14;
                plank.Skin("shelf", 0.85f);
                cabinet.Add(plank);
                names.style.marginTop = -30;
                names.style.marginBottom = s < shelves - 1 ? 34 : 0;
                cabinet.Add(names);
            }
            if (trophies.Count == 0)
            {
                var hint = Ui.Body("Win a tournament to put your first trophy here.", 32, Ui.Muted);
                hint.style.marginTop = 22;
                cabinet.Add(hint);
            }
            return cabinet;
        }

        static VisualElement Spot()
        {
            var g = Widgets.Glow(300, Ui.Hex("#ffe9b0", 0.32f));
            g.style.position = Position.Absolute;
            g.style.left = new Length(50, LengthUnit.Percent);
            g.style.marginLeft = -150;
            g.style.top = -40;
            return g;
        }

        static VisualElement TrophySlot(Trophy t)
        {
            var slot = Ui.Column().NoPick();
            slot.style.width = 280;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexEnd;
            slot.Add(Spot());
            if (t.Championship)
            {
                var crown = Ui.Icon("crown", 50, Ui.Gold);
                crown.style.marginBottom = -6;
                slot.Add(crown);
            }
            slot.Add(Kit.ImageWidth(CareerMap.TrophySprite(t.TierId, t.Championship), t.Championship ? 170 : 150));
            return slot;
        }

        static VisualElement EmptySlot()
        {
            var slot = Ui.Column().NoPick();
            slot.style.width = 280;
            slot.style.alignItems = Align.Center;
            slot.style.justifyContent = Justify.FlexEnd;
            var t = Kit.ImageWidth("trophy_empty", 150);
            t.style.opacity = 0.45f;
            slot.Add(t);
            return slot;
        }

        /// <summary>A brass plate with the trophy's name engraved at the type floor, on two lines when it is long.</summary>
        static VisualElement Plaque(string name)
        {
            var cell = Ui.Column().NoPick();
            cell.style.width = 280;
            cell.style.alignItems = Align.Center;
            if (string.IsNullOrEmpty(name)) return cell;
            var plate = Ui.Row().NoPick();
            plate.style.width = 268;
            plate.style.minHeight = 64;
            plate.style.height = 96;
            plate.style.justifyContent = Justify.Center;
            plate.style.alignItems = Align.Center;
            plate.style.paddingLeft = plate.style.paddingRight = 18;
            plate.Skin("plaque", 0.8f);
            var text = Ui.Body(name, 28, Ui.Hex("#3a1d0a"), semibold: true);
            text.name = Engraving;
            text.style.whiteSpace = WhiteSpace.Normal;
            text.style.unityTextAlign = TextAnchor.MiddleCenter;
            text.style.marginBottom = 6;
            text.style.textShadow = new TextShadow { offset = new Vector2(0, 1.5f), color = Ui.Hex("#fff3c0", 0.8f) };
            plate.Add(text);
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

        /// <summary>
        /// How far along a badge is: its own count, or for a division badge the rating toward
        /// where that division starts (1,350 of 1,600 for Platinum).
        /// </summary>
        public static (int progress, int target) Goal(Badge b)
        {
            var division = BadgeArt.Division(b);
            var ranked = CareerMode.Service?.Ranked;
            if (division != null && !b.Earned && ranked != null)
            {
                int from = Divisions.From(division);
                if (from > 0) return (Math.Min(ranked.Rating, from), from);
            }
            return (b.Progress, b.Target);
        }

        static VisualElement BadgeCell(Badge b)
        {
            var cell = new Button(() =>
            {
                Feedback.Tap();
                BadgeDetail(b);
            }) { text = "" };
            CareerMap.ResetButton(cell);
            cell.name = "badge-cell";
            cell.style.width = new Length(25, LengthUnit.Percent);
            // Every cell has the same three rows (medal, name, status), so the grid lines up.
            cell.style.height = 386;
            cell.style.alignItems = Align.Center;
            cell.style.paddingTop = 8;
            Tween.Pressable(cell, 0.94f);
            var medalBox = new VisualElement { pickingMode = PickingMode.Ignore };
            medalBox.Size(170, 190);
            medalBox.style.alignItems = Align.Center;
            medalBox.style.justifyContent = Justify.FlexEnd;
            medalBox.Add(BadgeArt.Medal(b, 150, b.Earned));
            if (!b.Earned)
            {
                // The one locked look: struck in grey, with a padlock.
                var l = Kit.ImageWidth("lock_badge", 56);
                l.style.position = Position.Absolute;
                l.style.right = 4;
                l.style.bottom = -8;
                medalBox.Add(l);
            }
            cell.Add(medalBox);
            var name = Ui.Body(b.Name ?? "", 28, b.Earned ? Ui.Ink : Ui.Dim, semibold: true);
            name.style.marginTop = 20;
            name.style.height = 90;
            name.style.unityTextAlign = TextAnchor.UpperCenter;
            name.style.paddingLeft = name.style.paddingRight = 4;
            cell.Add(name);
            var status = Ui.Column().NoPick();
            status.name = "badge-status";
            status.style.height = 64;
            status.style.alignItems = Align.Center;
            status.style.justifyContent = Justify.FlexStart;
            if (b.Earned)
            {
                var row = Ui.Row().NoPick();
                row.Add(Ui.Icon("check_circle", 30, Ui.Good));
                var l = Ui.Body("Earned", 28, Ui.Good, semibold: true);
                l.style.marginLeft = 6;
                row.Add(l);
                status.Add(row);
            }
            else if (Goal(b).target > 1)
            {
                var (have, need) = Goal(b);
                var bar = Widgets.Bar(have / (float)need, "gold", 22, out _, "bar_track_soft");
                bar.style.width = 160;
                status.Add(bar);
                status.Add(Ui.Body($"{have:N0} / {need:N0}", 28, Ui.Dim, semibold: true));
            }
            else
            {
                var row = Ui.Row().NoPick();
                row.Add(Ui.Icon("lock", 28, Ui.Dim));
                var l = Ui.Body("To earn", 28, Ui.Dim, semibold: true);
                l.style.marginLeft = 6;
                row.Add(l);
                status.Add(row);
            }
            cell.Add(status);
            return cell;
        }

        /// <summary>What a badge pays when earned, where the table says (a division's reward); null otherwise.</summary>
        public static Reward BadgeReward(Badge b)
        {
            var division = BadgeArt.Division(b);
            if (division == null) return null;
            var asset = Resources.Load<TextAsset>("Carrom/Data/progression");
            try
            {
                var r = asset == null ? null : JObject.Parse(asset.text)["ranked"]?["division_reward"]?[division];
                if (r == null) return null;
                var reward = new Reward { Coins = (long?)r["coins"] ?? 0 };
                foreach (var i in (JArray)r["items"] ?? new JArray()) reward.Items.Add((string)i);
                return reward.IsEmpty ? null : reward;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Where a badge is earned: the career, online play, training or a game against the computer.</summary>
        static Action GoFor(Badge b)
        {
            var app = App.Instance;
            if (app == null) return null;
            return b.Group switch
            {
                "career" => () => app.Open(App.OpenCareer, "Career"),
                "online" => () => app.Open(App.OpenOnline, "Online play"),
                "training" => () => app.Open(App.OpenJourney, "Training"),
                _ => () => app.ShowSetup(vsComputer: true),
            };
        }

        public static void BadgeDetail(Badge b)
        {
            var box = PopupPanel.Build("BADGE", out var content, b.Earned ? "gold" : "blue", 860);
            // The goal in colour, locked: something to chase rather than a grey disc.
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.Size(260, 260);
            art.style.alignSelf = Align.Center;
            art.style.marginBottom = 84;
            var glow = Widgets.Glow(420, Ui.Hex(b.Earned ? "#ffd257" : "#9fd8ff", 0.45f));
            glow.style.position = Position.Absolute;
            glow.style.left = glow.style.top = -80;
            art.Add(glow);
            art.Add(BadgeArt.Medal(b, 260, b.Earned, colour: true));
            if (!b.Earned)
            {
                var l = Kit.ImageWidth("lock_badge", 96);
                l.style.position = Position.Absolute;
                l.style.right = -6;
                l.style.bottom = -4;
                art.Add(l);
            }
            content.Add(art);
            content.Add(Ui.Title(b.Name ?? "", 60, b.Earned ? Ui.Gold : Ui.Ink));
            var text = Ui.Body(b.Text ?? "", 34, Ui.Muted);
            text.style.marginTop = 4;
            content.Add(text);
            var status = Ui.Row().NoPick();
            status.style.justifyContent = Justify.Center;
            status.style.marginTop = 26;
            if (b.Earned)
            {
                status.Add(Ui.Icon("check_circle", 44, Ui.Good));
                var l = Ui.Body("Earned", 34, Ui.Good, semibold: true);
                l.style.marginLeft = 8;
                status.Add(l);
            }
            else if (Goal(b).target > 1)
            {
                // The count above the bar, never on its fill.
                var (have, need) = Goal(b);
                var col = Ui.Column().NoPick();
                col.style.alignItems = Align.Center;
                bool division = BadgeArt.Division(b) != null;
                col.Add(Ui.Body(division ? $"{have:N0} / {need:N0} rating points" : $"{have:N0} / {need:N0}", 30, Ui.Ink, semibold: true));
                var bar = Widgets.Bar(have / (float)need, "gold", 34, out _, "bar_track_soft");
                bar.style.width = 480;
                bar.style.marginTop = 8;
                col.Add(bar);
                status.Add(col);
            }
            else status.Add(CareerWidgets.Caps("Not yet earned", 28, Ui.Dim));
            content.Add(status);
            var reward = BadgeReward(b);
            if (reward != null)
            {
                var pays = Ui.Row().NoPick();
                pays.style.justifyContent = Justify.Center;
                pays.style.marginTop = 22;
                pays.Add(CareerWidgets.Caps(b.Earned ? "Paid" : "Pays", 28, Ui.Gold));
                var chips = CareerWidgets.RewardChips(reward, 30);
                chips.style.marginLeft = 12;
                pays.Add(chips);
                content.Add(pays);
            }
            Action close = null;
            if (b.Earned)
            {
                var ok = Ui.KitButton("NICE!", () => close?.Invoke(), Ui.Look.Claim, "check", 130, 46);
                ok.style.marginTop = 34;
                content.Add(ok);
            }
            else
            {
                var go = GoFor(b);
                var button = Ui.KitButton("GO FOR IT", () =>
                {
                    close?.Invoke();
                    go?.Invoke();
                }, Ui.Look.Primary, "arrow_forward", 140, 48);
                button.style.marginTop = 34;
                content.Add(button);
            }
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
            cell.style.height = 340;
            cell.style.marginBottom = 22;
            cell.style.paddingTop = 18;
            cell.style.paddingBottom = 26;
            cell.Content.style.alignItems = Align.Center;
            var art = Items.Art(id, 130);
            if (!owned) art.style.opacity = 0.45f;
            cell.Add(art);
            var name = Ui.Body(Items.Name(id), 28, owned ? Ui.Ink : Ui.Dim, semibold: true);
            name.style.height = 76;
            name.style.marginTop = 4;
            name.style.paddingLeft = name.style.paddingRight = 10;
            name.style.unityTextAlign = TextAnchor.UpperCenter;
            cell.Add(name);
            var how2 = Ui.Row().NoPick();
            how2.Add(Ui.Icon(owned ? "check_circle" : "lock", 30, owned ? Ui.Good : Ui.Dim));
            var h = Ui.Body(how, 28, owned ? Ui.Good : Ui.Dim, semibold: true);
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
