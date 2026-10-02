// Training: the Journey map. Chapters run down the screen, each under a
// header with its venue and the board it is played on (and unlocks), and
// each a winding road of twelve stage nodes: the number, 0–3 stars, a lock,
// or a pulse and the player's face on the current stage. Checkpoint chests
// stand beside stages 4, 8 and 12, locked, ready to claim, or opened.
// Tapping a stage opens its intro (the brief, strikes, star thresholds and
// Play, which hands the stage id to App.StartStage).
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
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

        const float RowHeight = 210, NodeSize = 150;

        // An S-curve across the column: the road swings right, back through the middle, left, and home.
        static readonly float[] Lane = { 0.5f, 0.71f, 0.8f, 0.71f, 0.5f, 0.29f, 0.2f, 0.29f, 0.5f, 0.71f, 0.8f, 0.71f };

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
                app.Ui.Show(view.Screen);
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
            else app.Ui.Show(view.Screen);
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
            card.Add(Ui.Title("Drills are on their way", 54, Ui.Ink));
            card.Add(Ui.Body("Velu Anna is still chalking the board.", 30, Ui.Muted));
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
            text.Add(CareerWidgets.Caps("The Journey", 24, Ui.Gold));
            var line = Ui.Row().NoPick();
            line.Add(Kit.ImageWidth("star_on", 54));
            var n = Ui.Title($"{stars} / {total}", 60, Ui.Ink, TextAnchor.MiddleLeft);
            n.style.marginLeft = 10;
            line.Add(n);
            text.Add(line);
            var bar = Widgets.Bar(total > 0 ? stars / (float)total : 0, "gold", 30, out _);
            bar.style.marginTop = 6;
            text.Add(bar);
            var hint = Ui.Body("Three stars: inside the strike par, no fouls.", 24, Ui.Muted, align: TextAnchor.MiddleLeft);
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
            board.Add(Kit.ImageWidth("mini_board", 170));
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
            text.Add(CareerWidgets.Caps($"Chapter {chapter.Number}", 24, chapter.Unlocked ? new Color(1, 1, 1, 0.85f) : Ui.Dim));
            var name = Ui.Title(chapter.Name, 56, ink, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.3f));
            name.style.marginTop = -6;
            text.Add(name);
            var boardLine = Ui.Row().NoPick();
            boardLine.Add(Ui.Icon("palette", 30, ink));
            var bl = Ui.Body($"{Items.Name(chapter.Board)} board", 26, ink, semibold: true);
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
                var note = Ui.Body($"Clear chapter {chapter.Number - 1} to unlock", 26, Ui.Dim, semibold: true);
                note.style.marginTop = 14;
                head.Add(note);
            }
            return head;
        }

        static VisualElement Road(App app, ChapterInfo chapter, ref VisualElement current)
        {
            var road = new VisualElement();
            int count = chapter.Stages.Count;
            road.style.height = RowHeight * count + 60;
            road.style.marginTop = 20;
            var trail = new Trail { Width = 30 };
            road.Add(trail);
            var centres = new List<Vector2>();
            int cleared = 0;
            for (int i = 0; i < count; i++) if (chapter.Stages[i].Status == StageStatus.Cleared) cleared = i + 1;
            var progress = Progress.Service;
            for (int i = 0; i < count; i++)
            {
                var stage = chapter.Stages[i];
                float lane = Lane[i % Lane.Length];
                bool isCurrent = chapter.Unlocked && stage.Status == StageStatus.Open && current == null;
                var node = Node(app, stage, isCurrent);
                node.style.position = Position.Absolute;
                node.style.top = 30 + i * RowHeight;
                node.style.left = new Length(lane * 100f, LengthUnit.Percent);
                node.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                road.Add(node);
                if (isCurrent) current = node;
                if (stage.IsCheckpoint)
                {
                    var chest = Chest(app, stage);
                    chest.style.position = Position.Absolute;
                    chest.style.top = 30 + i * RowHeight - 10;
                    float side = lane >= 0.5f ? lane + 0.2f : lane - 0.2f;
                    chest.style.left = new Length(Mathf.Clamp(side, 0.1f, 0.9f) * 100f, LengthUnit.Percent);
                    chest.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
                    road.Add(chest);
                }
            }
            road.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                centres.Clear();
                float w = road.layout.width;
                for (int i = 0; i < count; i++) centres.Add(new Vector2(Lane[i % Lane.Length] * w, 30 + i * RowHeight + NodeSize / 2));
                trail.SetPoints(centres, Math.Max(0, cleared));
            });
            if (!chapter.Unlocked) road.style.opacity = 0.6f;
            return road;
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
                var marker = Widgets.Portrait(Portraits.Player, 88, "gold");
                marker.style.position = Position.Absolute;
                marker.style.top = -84;
                marker.style.left = (230 - 88) / 2f;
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
                var tag = Widgets.Tag(stage.Name ?? "Play", Ui.AccentDark, Color.white, 24);
                tag.style.marginTop = -6;
                node.Add(tag);
            }
            return node;
        }

        static void Bob(VisualElement e)
        {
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
                var tag = Widgets.Tag("CLAIM", Ui.Hex("#2f9c22"), Color.white, 26);
                tag.style.marginTop = -10;
                b.Add(tag);
            }
            else if (claimed)
            {
                var tag = Widgets.Tag("Opened", new Color(0, 0, 0, 0.45f), Ui.Muted, 22);
                tag.style.marginTop = -6;
                b.Add(tag);
            }
            else
            {
                var tag = Widgets.Tag($"Stage {stage.Number}", new Color(0, 0, 0, 0.45f), Ui.Gold, 22);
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
            var t = Ui.Body(line, 32, Ui.Muted, semibold: true);
            t.style.marginTop = 12;
            content.Add(t);
            var chips = CareerWidgets.RewardChips(stage.CheckpointReward, 30);
            chips.style.justifyContent = Justify.Center;
            chips.style.marginTop = 18;
            content.Add(chips);
            Action close = null;
            var ok = Ui.KitButton("OK", () => close?.Invoke(), Ui.Look.Primary, null, 130, 46);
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
                best.Add(CareerWidgets.Caps("Best", 22, Ui.Dim));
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
            gt.Add(CareerWidgets.Caps("Goal", 22, Ui.BrownMuted));
            var brief = Ui.Title(stage.Goal ?? "", 44, Ui.Brown, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.6f));
            gt.Add(brief);
            g.Add(gt);
            goal.Add(g);
            content.Add(goal);

            // Strikes and the star tiers.
            var thresholds = JourneyData.Thresholds(stage.Id) ?? new[] { stage.Par, -1, stage.Shots };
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
                int limit = thresholds.Length > i ? thresholds[i] : -1;
                if (limit <= 0) continue;
                int stars = 3 - i;
                var row = Ui.Row().NoPick();
                row.style.height = 76;
                var s = Widgets.Stars(stars, 3, 46, 2);
                s.style.width = 170;
                row.Add(s);
                string what = stars == 3 ? $"in {limit} {(limit == 1 ? "strike" : "strikes")} or fewer, no fouls" : $"in {limit} {(limit == 1 ? "strike" : "strikes")} or fewer";
                var l = Ui.Body(what, 30, Ui.Ink, semibold: stars == 3, align: TextAnchor.MiddleLeft);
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
                var cl = CareerWidgets.Caps("Checkpoint", 22, Ui.Gold);
                cl.style.marginLeft = 10;
                cl.style.marginRight = 10;
                cp.Add(cl);
                cp.Add(CareerWidgets.RewardChips(stage.CheckpointReward, 26));
                content.Add(cp);
            }

            Action close = null;
            var play = Ui.KitButton(stage.Status == StageStatus.Cleared ? "PLAY AGAIN" : "PLAY", () =>
            {
                close?.Invoke();
                if (App.StartStage != null) App.StartStage(app, stage.Id);
                else app.Ui.Toast("Drills are coming soon");
            }, Ui.Look.Primary, "play_arrow", 160, 58);
            play.style.marginTop = 36;
            content.Add(play);
            Tween.Pulse(play, 0.03f, 1300);
            close = PopupPanel.Open(box);
        }
    }

    /// <summary>Star thresholds [s3, s2, s1] from journey.json, when the Journey data ships.</summary>
    public static class JourneyData
    {
        static Dictionary<string, int[]> _stars;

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
            return stageId != null && _stars.TryGetValue(stageId, out var t) ? t : null;
        }
    }
}
