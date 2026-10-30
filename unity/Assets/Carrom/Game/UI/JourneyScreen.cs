// Training: the Journey map. Chapters run down the screen, each under a
// header with its venue and the board it is played on (and unlocks), and
// each a place of its own: the chapter's ground seen from above (a Chennai
// terrace, a Mumbai chawl's corridor, a Kolkata lane...), a gateway where it
// begins, a paved road winding through twelve stage nodes, and the place's
// things standing beside the road with their shadows. A node shows its
// number, 0–3 stars, a lock, or a pulse and the player's face on the current
// stage. Checkpoint chests stand beside stages 4, 8 and 12, locked, ready to
// claim, or opened.
// Tapping a stage opens its intro (the brief, strikes, star thresholds and
// Play, which hands the stage id to App.StartStage).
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
    public static class JourneyScreen
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            App.OpenJourney = Show;
        }

        static readonly string[] ChapterTiles = { "teal", "blue", "orange", "purple", "red", "green" };

        const float RowHeight = 260, NodeSize = 150;

        // An S-curve across the whole column: the road swings right, back through the middle, left, and home.
        static readonly float[] Lane = { 0.5f, 0.74f, 0.85f, 0.74f, 0.5f, 0.26f, 0.15f, 0.26f, 0.5f, 0.74f, 0.85f, 0.74f };

        /// <summary>
        /// A chapter's place: its ground (tiled down the road) and the things that stand beside the
        /// road there. Chosen by the board the chapter plays on, so the data names the place.
        /// </summary>
        public sealed class Place
        {
            public string Ground;
            public string[] Props;
        }

        static readonly Dictionary<string, Place> Places = new Dictionary<string, Place>
        {
            ["board.chennai"] = new Place { Ground = "ground_terrace", Props = new[] { "prop_tank", "prop_clothesline", "prop_pot", "prop_kite", "prop_dish", "prop_bucket" } },
            ["board.mumbai"] = new Place { Ground = "ground_chawl", Props = new[] { "prop_clothesline", "prop_scooter", "prop_bucket", "prop_lamp", "prop_pot", "prop_kite" } },
            ["board.kolkata"] = new Place { Ground = "ground_para", Props = new[] { "prop_taxi", "prop_football", "prop_chai", "prop_lamp", "prop_scooter", "prop_pot" } },
            ["board.goa"] = new Place { Ground = "ground_sand", Props = new[] { "prop_palm", "prop_umbrella", "prop_boat", "prop_football", "prop_bucket", "prop_palm" } },
            ["board.jaipur"] = new Place { Ground = "ground_courtyard", Props = new[] { "prop_elephant", "prop_pot", "prop_kite", "prop_lamp", "prop_bunting", "prop_pot" } },
            ["board.kerala"] = new Place { Ground = "ground_paddy", Props = new[] { "prop_houseboat", "prop_palm", "prop_boat", "prop_pot", "prop_palm", "prop_houseboat" } },
        };

        static readonly string[] PlaceOrder = { "board.chennai", "board.mumbai", "board.kolkata", "board.goa", "board.jaipur", "board.kerala" };

        /// <summary>The place a chapter is set in (its board's, or by its number for a board without one).</summary>
        public static Place PlaceOf(ChapterInfo chapter)
        {
            if (chapter?.Board != null && Places.TryGetValue(chapter.Board, out var p)) return p;
            int n = Math.Max(0, (chapter?.Number ?? 1) - 1) % PlaceOrder.Length;
            return Places[PlaceOrder[n]];
        }

        // Where the road leaves room: each stage's prop stands on the far side from its node.
        const float GateHeight = 230;

        public static void Show(App app)
        {
            DevServices.Ensure();
            Progress.Service?.Refresh();
            Build(app, -1);
        }

        static bool _building;
        static VisualElement _shown;

        static void Build(App app, float keepOffset)
        {
            if (_building) return;
            _building = true;
            try
            {
                BuildMap(app, keepOffset);
            }
            finally
            {
                _building = false;
            }
        }

        static void BuildMap(App app, float keepOffset)
        {
            var progress = Progress.Service;
            var view = Page.Build("TRAINING", app.GoHome, BottomNav.Tab.Training);
            var body = view.Body;
            if (progress == null || progress.Chapters.Count == 0)
            {
                body.Add(Empty());
                app.Ui.Show(view.Screen, "journey");
                Page.Enter(view);
                return;
            }
            body.Add(Summary(progress));
            VisualElement current = null;
            foreach (var chapter in progress.Chapters)
            {
                body.Add(ChapterHeader(chapter));
                body.Add(Road(app, chapter, ref current));
            }

            // Claims and verified stages change the map: redraw it where it was.
            Action changed = () =>
            {
                if (view.Screen.panel != null) Build(app, view.Scroll.Offset);
            };
            view.Screen.RegisterCallback<AttachToPanelEvent>(_ => progress.Changed += changed);
            view.Screen.RegisterCallback<DetachFromPanelEvent>(_ => progress.Changed -= changed);

            if (keepOffset >= 0 && _shown != null) app.Ui.Replace(_shown, view.Screen);
            else app.Ui.Show(view.Screen, "journey");
            _shown = view.Screen;
            if (keepOffset >= 0) view.Scroll.JumpWhenReady(keepOffset);
            else
            {
                Page.Enter(view);
                if (current != null) view.Scroll.ScrollToWhenReady(current, 0.55f);
            }
        }

        static VisualElement Empty()
        {
            var card = new Kit.Surface("panel");
            card.style.marginTop = 120;
            card.style.paddingTop = card.style.paddingBottom = 60;
            card.style.alignItems = Align.Center;
            card.Add(Kit.ImageWidth("art_target", 260));
            card.Add(Ui.Title(PlatformRules.Teasers ? "Drills are on their way" : "Training isn't ready", 54, Ui.Ink));
            // The mentor's name is story data the owner edits, so it is read, never written here.
            var coach = CareerMode.Service?.Character("mentor")?.Name ?? "Your coach";
            card.Add(Ui.Body($"{coach} is still chalking the board.", 30, Ui.Muted));
            return card;
        }

        static VisualElement Summary(IProgression progress)
        {
            int stars = progress.Chapters.Sum(c => c.StarsEarned), total = progress.Chapters.Sum(c => c.StarsTotal);
            var card = new Kit.Surface("card");
            card.style.paddingTop = 30;
            card.style.paddingBottom = 34;
            card.style.paddingLeft = card.style.paddingRight = 36;
            var row = Ui.Row().NoPick();
            row.Add(Kit.ImageWidth("art_target", 150));
            var text = Ui.Column().NoPick();
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            text.style.marginLeft = 24;
            text.Add(CareerWidgets.Caps("The Journey", 28, Ui.Gold));
            var line = Ui.Row().NoPick();
            line.Add(Kit.ImageWidth("star_on", 54));
            var n = Ui.Title($"{stars} / {total}", 60, Ui.Ink, TextAnchor.MiddleLeft);
            n.style.marginLeft = 10;
            line.Add(n);
            text.Add(line);
            var bar = Widgets.Bar(total > 0 ? stars / (float)total : 0, "gold", 30, out _);
            bar.style.marginTop = 6;
            text.Add(bar);
            var hint = Ui.Body("Three stars: inside the strike par, no fouls.", 30, Ui.Muted, align: TextAnchor.MiddleLeft);
            hint.style.marginTop = 10;
            text.Add(hint);
            row.Add(text);
            card.Add(row);
            return card;
        }

        static VisualElement ChapterHeader(ChapterInfo chapter)
        {
            string tile = ChapterTiles[(chapter.Number - 1 + ChapterTiles.Length) % ChapterTiles.Length];
            var head = new Kit.Surface(chapter.Unlocked ? "tile_" + tile : "card");
            head.style.marginTop = 50;
            head.style.paddingTop = 30;
            head.style.paddingBottom = 38;
            head.style.paddingLeft = 32;
            head.style.paddingRight = 36;
            var row = Ui.Row().NoPick();
            var board = new VisualElement { pickingMode = PickingMode.Ignore };
            board.Size(170, 170);
            // The chapter's own board, painted from its theme.
            board.Add(Kit.ImageWidth(Items.Thumbnail(chapter.Board) ?? "board_classic", 170));
            if (!chapter.Unlocked)
            {
                board.style.opacity = 0.6f;
                var l = Kit.ImageWidth("lock_badge", 76);
                l.style.position = Position.Absolute;
                l.style.right = -14;
                l.style.bottom = -10;
                board.Add(l);
            }
            row.Add(board);
            var text = Ui.Column().NoPick();
            text.style.marginLeft = 28;
            text.style.flexGrow = 1;
            text.style.flexShrink = 1;
            var ink = chapter.Unlocked ? Color.white : Ui.Muted;
            text.Add(CareerWidgets.Caps($"Chapter {chapter.Number}", 28, chapter.Unlocked ? new Color(1, 1, 1, 0.9f) : Ui.Dim));
            var name = Ui.Title(chapter.Name, 56, ink, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.3f));
            name.style.marginTop = -6;
            text.Add(name);
            var boardLine = Ui.Row().NoPick();
            boardLine.Add(Ui.Icon("palette", 30, ink));
            var bl = Ui.Body($"{Items.Name(chapter.Board)} board", 30, ink, semibold: true);
            bl.style.marginLeft = 8;
            boardLine.Add(bl);
            text.Add(boardLine);
            row.Add(text);
            var stars = Ui.Column().NoPick();
            stars.style.alignItems = Align.Center;
            stars.Add(Kit.ImageWidth(chapter.Unlocked ? "star_on" : "star_off", 64));
            stars.Add(Ui.Title($"{chapter.StarsEarned}/{chapter.StarsTotal}", 34, ink));
            row.Add(stars);
            head.Add(row);
            if (!chapter.Unlocked)
            {
                var note = Ui.Body($"Clear chapter {chapter.Number - 1} to unlock", 30, Ui.Dim, semibold: true);
                note.style.marginTop = 14;
                head.Add(note);
            }
            return head;
        }

        static VisualElement Road(App app, ChapterInfo chapter, ref VisualElement current)
        {
            var place = PlaceOf(chapter);
            var road = new VisualElement { name = "journey-road" };
            int count = chapter.Stages.Count;
            road.style.height = GateHeight + RowHeight * count + 40;
            road.style.marginTop = 20;
            // The ground runs the full width of the screen, under the page's gutters.
            road.style.marginLeft = road.style.marginRight = -32;
            road.style.backgroundImage = new StyleBackground(Kit.Sprite(place.Ground));
            road.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.Repeat);
            road.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Auto());
            road.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top);
            road.style.overflow = Overflow.Hidden;
            // Its ends melt into the page, so the place has no hard edge.
            foreach (bool top in new[] { true, false })
            {
                var fade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite(top ? "fade_down" : "fade_up"));
                fade.style.position = Position.Absolute;
                fade.style.left = fade.style.right = 0;
                if (top) fade.style.top = 0;
                else fade.style.bottom = 0;
                fade.style.height = 160;
                fade.style.opacity = 0.85f;
                road.Add(fade);
            }
            // The gateway the chapter begins under.
            var gate = Kit.ImageWidth("map_gate", 1080);
            gate.style.position = Position.Absolute;
            gate.style.left = 0;
            gate.style.top = 0;
            road.Add(gate);

            var trail = new Trail { Width = 60, Paved = true };
            road.Add(trail);
            var centres = new List<Vector2>();
            int cleared = 0;
            for (int i = 0; i < count; i++) if (chapter.Stages[i].Status == StageStatus.Cleared) cleared = i + 1;
            float Row(int i) => GateHeight + i * RowHeight;
            for (int i = 0; i < count; i++)
            {
                var stage = chapter.Stages[i];
                float lane = Lane[i % Lane.Length];
                bool isCurrent = chapter.Unlocked && stage.Status == StageStatus.Open && current == null;
                var node = Node(app, stage, isCurrent);
                node.style.position = Position.Absolute;
                node.style.top = Row(i);
                node.style.left = new Length(lane * 100f, LengthUnit.Percent);
                node.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                road.Add(node);
                if (isCurrent) current = node;
                if (stage.IsCheckpoint)
                {
                    // On the road's inner side, well clear of the node and its name.
                    var chest = Chest(app, stage);
                    chest.style.position = Position.Absolute;
                    chest.style.top = Row(i) - 20;
                    float side = lane >= 0.5f ? lane - 0.34f : lane + 0.34f;
                    chest.style.left = new Length(Mathf.Clamp(side, 0.12f, 0.88f) * 100f, LengthUnit.Percent);
                    chest.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                    road.Add(chest);
                }
                // Every stage has something standing on the far side of the road from it.
                road.Insert(2, Prop(place, chapter, i, lane, Row(i)));
            }
            road.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                centres.Clear();
                float w = road.layout.width;
                for (int i = 0; i < count; i++) centres.Add(new Vector2(Lane[i % Lane.Length] * w, Row(i) + NodeSize / 2));
                trail.SetPoints(centres, Math.Max(0, cleared));
            });
            if (!chapter.Unlocked) road.style.opacity = 0.6f;
            return road;
        }

        /// <summary>One of the place's things beside stage i, on the side the road leaves empty, with its shadow.</summary>
        static VisualElement Prop(Place place, ChapterInfo chapter, int i, float lane, float rowTop)
        {
            string name = place.Props[(i + chapter.Number) % place.Props.Length];
            if (!Kit.Has(name)) name = "prop_palm";
            var info = Kit.About(name);
            // Wide things (a taxi, a houseboat, washing) at their size; tall ones a little smaller.
            float width = Mathf.Clamp(info.ShapeWidth * 0.82f, 120, 250);
            var prop = Kit.ImageWidth(name, width);
            prop.name = "journey-prop";
            prop.pickingMode = PickingMode.Ignore;
            prop.style.position = Position.Absolute;
            float x = lane > 0.55f ? 0.15f : lane < 0.45f ? 0.85f : (i % 2 == 0 ? 0.13f : 0.87f);
            prop.style.left = new Length(x * 100f, LengthUnit.Percent);
            prop.style.top = rowTop + 30;
            // Mirrored now and then, so a set of six never reads as a pattern.
            prop.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            if ((i / 2) % 2 == 1) prop.style.scale = new Scale(new Vector3(-1, 1, 1));
            return prop;
        }

        static VisualElement Node(App app, StageInfo stage, bool current)
        {
            var node = new Button(() =>
            {
                Feedback.Tap();
                if (stage.Status == StageStatus.Locked) app.Ui.Toast("Clear the stage before it first");
                else StageIntro.Show(app, stage);
            }) { text = "" };
            CareerMap.ResetButton(node);
            node.style.width = 230;
            node.style.alignItems = Align.Center;
            Tween.Pressable(node, 0.94f);

            var disc = new VisualElement { pickingMode = PickingMode.Ignore };
            disc.Size(NodeSize, NodeSize);
            disc.style.alignItems = Align.Center;
            disc.style.justifyContent = Justify.Center;
            string sprite = current ? "node_current" : stage.Status == StageStatus.Cleared ? "node_done" : stage.Status == StageStatus.Open ? "node_open" : "node_locked";
            if (current)
            {
                var glow = Widgets.Glow(NodeSize * 2.2f, Ui.Hex("#ffb02e", 0.9f));
                glow.style.position = Position.Absolute;
                glow.style.left = glow.style.top = -NodeSize * 0.6f;
                disc.Add(glow);
                Tween.Pulse(glow, 0.14f, 1000);
            }
            var face = Kit.ImageWidth(sprite, NodeSize);
            face.style.position = Position.Absolute;
            face.style.left = face.style.top = 0;
            disc.Add(face);
            var number = Ui.Title(stage.Number.ToString(), 62, Color.white, shadow: Ui.Hex("#000000", 0.4f));
            number.style.unityTextOutlineWidth = 2.5f;
            number.style.unityTextOutlineColor = Ui.Hex("#000000", 0.35f);
            number.style.marginBottom = 8;
            if (stage.Status == StageStatus.Locked) number.style.color = Ui.Hex("#e0d8d0");
            disc.Add(number);
            if (stage.Status == StageStatus.Locked)
            {
                var l = Kit.ImageWidth("lock_badge", 58);
                l.style.position = Position.Absolute;
                l.style.right = -12;
                l.style.bottom = -8;
                disc.Add(l);
            }
            node.Add(disc);
            if (current)
            {
                Tween.Pulse(disc, 0.05f, 1000);
                // The player's face stands right above the node, a row clear of the stage before.
                var marker = Widgets.Portrait(Portraits.Player, 96, "gold");
                marker.style.position = Position.Absolute;
                marker.style.top = -88;
                marker.style.left = (230 - 96) / 2f;
                node.Add(marker);
                Bob(marker);
            }

            if (stage.Status == StageStatus.Cleared)
            {
                var stars = Widgets.Stars(stage.Stars, 3, 46, 0);
                stars.style.marginTop = -18;
                node.Add(stars);
            }
            else if (current)
            {
                var tag = Widgets.Tag(stage.Name ?? "Play", Ui.AccentDark, Color.white, 28);
                tag.style.marginTop = -6;
                node.Add(tag);
            }
            return node;
        }

        static void Bob(VisualElement e)
        {
            Tween.Loops(e);
            long start = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            e.schedule.Execute(() =>
            {
                float t = ((long)(Time.realtimeSinceStartupAsDouble * 1000) - start) / 1000f;
                e.style.translate = new Translate(0, -Mathf.Abs(Mathf.Sin(t * 3.2f)) * 12f);
            }).Every(16);
        }

        static VisualElement Chest(App app, StageInfo stage)
        {
            bool claimable = stage.Status == StageStatus.Cleared && !stage.CheckpointClaimed;
            bool claimed = stage.CheckpointClaimed;
            var b = new Button(() =>
            {
                Feedback.Tap();
                if (claimable)
                {
                    Progress.Service?.ClaimCheckpoint(stage.Id, g => Popups.Celebrate(g), e => app.Ui.Toast(e));
                }
                else ChestInfo(stage);
            }) { text = "" };
            CareerMap.ResetButton(b);
            b.style.width = 190;
            b.style.alignItems = Align.Center;
            Tween.Pressable(b, 0.94f);
            if (claimable)
            {
                var glow = Widgets.Glow(300, Ui.Hex("#ffd257", 0.8f));
                glow.style.position = Position.Absolute;
                glow.style.left = -55;
                glow.style.top = -80;
                b.Add(glow);
            }
            var art = Kit.ImageWidth(claimed ? "chest_open" : "chest", claimed ? 150 : 160);
            if (claimed) art.style.opacity = 0.75f;
            b.Add(art);
            if (claimable)
            {
                Tween.Pulse(art, 0.06f, 900);
                var tag = Widgets.Tag("CLAIM", Ui.Hex("#2f9c22"), Color.white, 28);
                tag.style.marginTop = -10;
                b.Add(tag);
            }
            else if (claimed)
            {
                var tag = Widgets.Tag("Opened", new Color(0, 0, 0, 0.55f), Ui.Muted, 28);
                tag.style.marginTop = -6;
                b.Add(tag);
            }
            else
            {
                var tag = Widgets.Tag($"Stage {stage.Number}", new Color(0, 0, 0, 0.55f), Ui.Gold, 28);
                tag.style.marginTop = -6;
                b.Add(tag);
            }
            return b;
        }

        static void ChestInfo(StageInfo stage)
        {
            var box = PopupPanel.Build("CHECKPOINT", out var content, "gold", 860);
            var art = Kit.ImageWidth(stage.CheckpointClaimed ? "chest_open" : "chest", 240);
            art.style.alignSelf = Align.Center;
            content.Add(art);
            var line = stage.CheckpointClaimed ? "Already opened. Well played." : $"Clear stage {stage.Id} to open it.";
            var t = Ui.Body(line, 34, Ui.Muted, semibold: true);
            t.style.marginTop = 12;
            content.Add(t);
            var chips = CareerWidgets.RewardChips(stage.CheckpointReward, 30);
            chips.style.justifyContent = Justify.Center;
            chips.style.marginTop = 18;
            content.Add(chips);
            Action close = null;
            var ok = Ui.KitButton("OK", () => close?.Invoke(), Ui.Look.Claim, "check", 130, 46);
            ok.style.marginTop = 30;
            content.Add(ok);
            close = PopupPanel.Open(box);
        }

        /// <summary>The next stage after this one (for "Next" on a cleared stage), or null.</summary>
        public static StageInfo After(string stageId)
        {
            var progress = Progress.Service;
            if (progress == null) return null;
            bool found = false;
            foreach (var c in progress.Chapters)
            foreach (var s in c.Stages)
            {
                if (found) return s;
                if (s.Id == stageId) found = true;
            }
            return null;
        }

        public static StageInfo Find(string stageId)
        {
            var progress = Progress.Service;
            if (progress == null) return null;
            foreach (var c in progress.Chapters)
            foreach (var s in c.Stages)
                if (s.Id == stageId) return s;
            return null;
        }
    }

    /// <summary>The popup before a stage: its brief, the strikes allowed, what each star needs, and Play.</summary>
    public static class StageIntro
    {
        public static void Show(App app, StageInfo stage)
        {
            var box = PopupPanel.Build($"STAGE {stage.Id}", out var content, stage.IsCheckpoint ? "gold" : "blue", 940);
            var name = Ui.Title(stage.Name ?? "", 66, Ui.Ink);
            name.style.marginTop = -10;
            content.Add(name);
            if (stage.Status == StageStatus.Cleared)
            {
                var best = Ui.Row().NoPick();
                best.style.justifyContent = Justify.Center;
                best.Add(CareerWidgets.Caps("Best", 28, Ui.Dim));
                var s = Widgets.Stars(stage.Stars, 3, 40, 2);
                s.style.marginLeft = 8;
                best.Add(s);
                content.Add(best);
            }

            // The goal on a paper card.
            var goal = new Kit.Surface("card_cream");
            goal.style.marginTop = 26;
            goal.style.paddingTop = 30;
            goal.style.paddingBottom = 40;
            goal.style.paddingLeft = goal.style.paddingRight = 36;
            var g = Ui.Row().NoPick();
            g.Add(Kit.ImageWidth("art_target", 120));
            var gt = Ui.Column().NoPick();
            gt.style.marginLeft = 24;
            gt.style.flexShrink = 1;
            gt.Add(CareerWidgets.Caps("Goal", 28, Ui.BrownMuted));
            var brief = Ui.Title(stage.Goal ?? "", 44, Ui.Brown, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.6f));
            gt.Add(brief);
            g.Add(gt);
            goal.Add(g);
            content.Add(goal);

            // Strikes and the star tiers: the same thresholds the stage's HUD shows.
            var thresholds = StageStars.For(stage);
            var strikes = Ui.Row().NoPick();
            strikes.style.marginTop = 30;
            strikes.style.justifyContent = Justify.Center;
            strikes.Add(Kit.ImageWidth("striker", 64));
            var st = Ui.Title($"{stage.Shots} strikes", 48, Ui.Gold);
            st.style.marginLeft = 14;
            strikes.Add(st);
            content.Add(strikes);

            var tiers = Ui.Column();
            tiers.style.marginTop = 16;
            tiers.Skin("well");
            tiers.Pad(18, 30);
            for (int i = 0; i < 3; i++)
            {
                int limit = thresholds[i];
                int stars = 3 - i;
                var row = Ui.Row().NoPick();
                row.style.height = 80;
                var s = Widgets.Stars(stars, 3, 46, 2);
                s.style.width = 170;
                row.Add(s);
                string what = limit <= 0 ? "between the two"
                    : stars == 3 ? $"in {limit} {(limit == 1 ? "strike" : "strikes")} or fewer, no fouls"
                    : $"in {limit} {(limit == 1 ? "strike" : "strikes")} or fewer";
                var l = Ui.Body(what, 32, Ui.Ink, semibold: stars == 3, align: TextAnchor.MiddleLeft);
                l.style.marginLeft = 20;
                l.style.flexShrink = 1;
                row.Add(l);
                tiers.Add(row);
            }
            content.Add(tiers);

            if (stage.IsCheckpoint && !stage.CheckpointClaimed)
            {
                var cp = Ui.Row().NoPick();
                cp.style.marginTop = 20;
                cp.style.justifyContent = Justify.Center;
                cp.Add(Kit.ImageWidth("chest", 70));
                var cl = CareerWidgets.Caps("Checkpoint", 28, Ui.Gold);
                cl.style.marginLeft = 10;
                cl.style.marginRight = 10;
                cp.Add(cl);
                cp.Add(CareerWidgets.RewardChips(stage.CheckpointReward, 28));
                content.Add(cp);
            }

            Action close = null;
            var play = Ui.KitButton(stage.Status == StageStatus.Cleared ? "PLAY AGAIN" : "PLAY", () =>
            {
                close?.Invoke();
                if (App.StartStage != null) App.StartStage(app, stage.Id);
                else app.Ui.Toast(PlatformRules.Teasers ? "Drills are coming soon" : "Training isn't available right now");
            }, Ui.Look.Primary, "play_arrow", 160, 58);
            play.style.marginTop = 36;
            content.Add(play);
            Tween.Pulse(play, 0.03f, 1300);
            close = PopupPanel.Open(box, screen: "stage_intro");
        }
    }

    /// <summary>
    /// Star thresholds [s3, s2, s1] (most strikes for 3, 2 and 1 stars) from journey.json, the
    /// file the stage's own session reads too, so the intro and the HUD always agree.
    /// </summary>
    public static class StageStars
    {
        static Dictionary<string, int[]> _stars;
        static readonly Dictionary<string, int[]> Stand = new Dictionary<string, int[]>();

        public static int[] Thresholds(string stageId)
        {
            if (_stars == null)
            {
                _stars = new Dictionary<string, int[]>();
                var asset = Resources.Load<TextAsset>("Carrom/Data/journey");
                if (asset != null)
                {
                    try
                    {
                        foreach (var c in (JArray)JObject.Parse(asset.text)["chapters"] ?? new JArray())
                        foreach (var s in (JArray)c["stages"] ?? new JArray())
                            if (s["stars"] is JArray a && a.Count == 3)
                                _stars[(string)s["id"]] = new[] { (int)a[0], (int)a[1], (int)a[2] };
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[carrom] journey.json unreadable for star thresholds: {e.Message}");
                    }
                }
            }
            if (stageId == null) return null;
            if (_stars.TryGetValue(stageId, out var t)) return t;
            return Stand.TryGetValue(stageId, out t) ? t : null;
        }

        /// <summary>Thresholds a stand-in service declares for a stage the data does not have (the dev services).</summary>
        public static void StandIn(string stageId, int[] stars)
        {
            if (stageId != null && stars != null && stars.Length == 3) Stand[stageId] = stars;
        }

        /// <summary>All three tiers for a stage: the data's, else par and the strike limit with 2★ unknown (0).</summary>
        public static int[] For(StageInfo stage) => Thresholds(stage?.Id) ?? new[] { stage?.Par ?? 0, 0, stage?.Shots ?? 0 };
    }
}
