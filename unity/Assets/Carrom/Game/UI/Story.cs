// Story beats as scenes: the place behind (an illustration of where the beat
// happens, at the hour the title card names, pushed in a little as speakers
// change), a title card naming where and when, the speakers as large busts
// sitting at a table in front of the box (whoever is listening dimmed and
// greyed), a name plate in the speaker's colour, and the line typed out at 40
// characters a second. A tap finishes the line, the next tap moves on; Skip
// ends the beat. The narrator speaks from a dark panel, in italics, while the
// busts step back.
//
// Beats queue: Show() while another beat is up waits its turn, so callers
// (the career map, the bracket, a result) never have to coordinate. The
// text is data (story.json through ICareer.Story), never code; the place
// and tier come from the career's own tiers and events.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Story
    {
        public const float CharsPerSecond = 40f;

        struct Pending
        {
            public string Beat;
            public Action Done;
        }

        static readonly Queue<Pending> Waiting = new Queue<Pending>();
        static bool _showing;
        static Action _finishLine, _tap;
        static VisualElement _root;

        /// <summary>A beat is on screen (popups wait for it).</summary>
        public static bool Showing
        {
            get
            {
                // A beat that went with its panel (a scene load) is over.
                if (_showing && (_root == null || _root.panel == null)) _showing = false;
                return _showing;
            }
        }

        /// <summary>
        /// Show a story beat, then call <paramref name="onDone"/>. A beat with no cards (or no
        /// career service) calls it straight away; one asked for while another is up queues.
        /// </summary>
        public static void Show(string beatId, Action onDone = null)
        {
            if (Showing)
            {
                Waiting.Enqueue(new Pending { Beat = beatId, Done = onDone });
                return;
            }
            var career = CareerMode.Service;
            var cards = string.IsNullOrEmpty(beatId) || career == null ? null : career.Story(beatId);
            var app = App.Instance;
            if (cards == null || cards.Count == 0 || app == null || app.Ui == null)
            {
                onDone?.Invoke();
                Next();
                return;
            }
            Play(app.Ui, beatId, cards, onDone);
        }

        /// <summary>Show every beat the career has been holding (ICareer.TakePendingBeat), then continue.</summary>
        public static void ShowPending(Action then = null)
        {
            var beat = CareerMode.Service?.TakePendingBeat();
            if (string.IsNullOrEmpty(beat))
            {
                then?.Invoke();
                return;
            }
            Show(beat, () => ShowPending(then));
        }

        /// <summary>Type out the current line at once (captures and tests use it).</summary>
        public static void FinishLine() => _finishLine?.Invoke();

        /// <summary>What a tap does: finish the line, or move to the next card (captures use it).</summary>
        public static void Tap() => _tap?.Invoke();

        static void Next()
        {
            if (_showing || Waiting.Count == 0) return;
            var p = Waiting.Dequeue();
            Show(p.Beat, p.Done);
        }

        static double Now => Time.realtimeSinceStartupAsDouble;

        // ---- where a beat happens ---------------------------------------------------------------

        /// <summary>The tier a beat belongs to: "street.boss.after" and "rival.street" are Street's; the intro opens it.</summary>
        public static string TierOf(string beatId)
        {
            string b = beatId ?? "";
            if (b == "intro") return "street";
            if (b == "epilogue") return "national";
            if (b.StartsWith("rival.")) return b.Substring(6);
            int dot = b.IndexOf('.');
            return dot > 0 ? b.Substring(0, dot) : b;
        }

        /// <summary>
        /// The place a beat plays in, matching its title card: the tea shop before sunrise, a
        /// lane at dusk for the old rival, the harbour shed on match night, a community hall for
        /// the district, a temple town for the state, the stage for a championship final and an
        /// arena for the nationals; the epilogue goes home at sunrise.
        /// </summary>
        public static string Scene(string beatId)
        {
            string b = beatId ?? "";
            string tier = TierOf(b);
            string s = b == "intro" ? "scene_teashop"
                : b == "epilogue" ? "scene_sunrise"
                : b == "rival.street" ? "scene_lane"
                : b.StartsWith("street.boss") ? "scene_harbour"
                : tier == "street" ? "scene_teashop"
                : tier == "national" ? "scene_arena"
                : b.Contains(".final.") ? "scene_final"
                : tier == "district" ? "scene_hall"
                : tier == "state" ? "scene_temple"
                : "scene_teashop";
            return Kit.Has(s) ? s : "scene_teashop";
        }

        /// <summary>The title card: where (from the career's own venues) and the moment in the story.</summary>
        public static (string place, string moment) Caption(string beatId, ICareer career)
        {
            string b = beatId ?? "";
            var tier = career?.Tiers.FirstOrDefault(t => t.Id == TierOf(b));
            string place = tier?.Place ?? "";
            if (tier != null)
            {
                var before = tier.Events.FirstOrDefault(e => e.Rounds.Any(r => r.BeatBefore == b));
                if (b == "intro" && tier.Events.Count > 0) place = tier.Events[0].Venue ?? place;
                else if (before != null && !b.Contains(".final.")) place = before.Venue ?? place;
                else if (b.Contains(".boss.")) place = tier.Events.FirstOrDefault(e => e.Boss)?.Venue ?? place;
                else if ((b.Contains(".final.") || b.EndsWith(".qualified")) && tier.Championship != null) place = tier.Championship.Venue ?? place;
            }
            string moment = b switch
            {
                "intro" => "Before sunrise",
                "epilogue" => "Years later",
                _ when b.StartsWith("rival.") => "An old rival",
                _ when b.EndsWith(".start") => "A new chapter",
                _ when b.EndsWith(".boss.before") => "Match night",
                _ when b.EndsWith(".boss.after") => "After the match",
                _ when b.EndsWith(".qualified") => "Five titles",
                _ when b.EndsWith(".final.before") => "Championship final",
                _ when b.EndsWith(".final.win") => "Champions",
                _ when b.EndsWith(".final.loss") => "After the final",
                _ => "",
            };
            return (TitleCase(place), moment);
        }

        /// <summary>"Kasimedu tea shop" → "Kasimedu Tea Shop", for the title card.</summary>
        static string TitleCase(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var words = s.Split(' ');
            for (int i = 0; i < words.Length; i++)
                if (words[i].Length > 0) words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
            return string.Join(" ", words);
        }

        // ---- who speaks ---------------------------------------------------------------------------

        sealed class Speaker
        {
            public string Name, Role;
            public Color Accent;
            public bool Narrator;
        }

        static Speaker Who(string id)
        {
            var career = CareerMode.Service;
            if (id == "you")
                return new Speaker { Name = Settings.PlayerName, Role = "You", Accent = Ui.Hex("#3a9cf2") };
            if (string.IsNullOrEmpty(id) || id == "narrator")
                return new Speaker { Narrator = true };
            var c = career?.Character(id);
            var accent = id == "mentor" ? Ui.Hex("#f2a91a") : id == "rival" ? Ui.Hex("#d8322a") : c != null ? PlayStyles.Colour(c.Style) : Ui.Hex("#8a5230");
            return new Speaker { Name = c?.Name ?? id, Role = c?.Title ?? "", Accent = accent };
        }

        /// <summary>
        /// Who stands where for a whole beat: the first character on the left; on the right the
        /// player if they speak, else a second character, else the player listening. A third
        /// character steps into the left slot when they speak.
        /// </summary>
        static (string left, string right) Cast(IReadOnlyList<StoryCard> cards)
        {
            var others = new List<string>();
            bool you = false;
            foreach (var c in cards)
            {
                if (c.Speaker == "you") you = true;
                else if (!string.IsNullOrEmpty(c.Speaker) && c.Speaker != "narrator" && !others.Contains(c.Speaker)) others.Add(c.Speaker);
            }
            string left = others.Count > 0 ? others[0] : null;
            string right = you || others.Count < 2 ? "you" : others[1];
            if (left == null && !you) right = null;
            return (left, right);
        }

        /// <summary>One side of the stage: a bust (or a round portrait for someone without one).</summary>
        sealed class Slot
        {
            public VisualElement Box, Picture;
            public string Who;
            public bool Right, Shown;
            public float Width;

            string Face => Who == "you" ? Portraits.Player : Who;

            public void Set(string who)
            {
                Who = who;
                Picture?.RemoveFromHierarchy();
                var bust = Portraits.Bust(Face);
                if (bust != null)
                {
                    Picture = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(bust);
                    Picture.style.position = Position.Absolute;
                    Picture.style.left = Picture.style.right = Picture.style.top = Picture.style.bottom = 0;
                }
                else
                {
                    // A circuit player has no bust: their round portrait stands in, above the box.
                    float size = Width * 0.8f;
                    Picture = Widgets.Portrait(Face, size, "gold");
                    Picture.style.position = Position.Absolute;
                    Picture.style.left = (Width - size) / 2;
                    Picture.style.bottom = 170;
                }
                Box.Add(Picture);
            }

            /// <summary>Speaking: in colour and in front. Listening: the greyed twin, a step back.</summary>
            public void Speaking(bool on)
            {
                if (Picture == null) return;
                var tex = Portraits.Bust(Face, listening: !on);
                if (tex != null) Picture.style.backgroundImage = new StyleBackground(tex);
                else Picture.style.opacity = on ? 1f : 0.6f;
                float from = Box.resolvedStyle.scale.value.x;
                if (float.IsNaN(from) || from <= 0) from = 1;
                Tween.Scale(Box, from, on ? 1f : 0.93f, 260, Ease.OutCubic);
                if (on) Box.BringToFront();
            }
        }

        static void Play(UiRoot ui, string beatId, IReadOnlyList<StoryCard> cards, Action onDone)
        {
            _showing = true;
            var overlay = ui.Overlay;
            var career = CareerMode.Service;
            // Everything already on screen steps aside: the beat is a scene of its own.
            var hidden = new List<VisualElement>();
            foreach (var child in overlay.Children())
            {
                if (child.style.visibility == Visibility.Hidden) continue;
                child.style.visibility = Visibility.Hidden;
                hidden.Add(child);
            }

            float screenH = ui.Root != null && ui.Root.layout.height > 0 ? ui.Root.layout.height : 2400;
            float safeTop = overlay.resolvedStyle.paddingTop, safeBottom = overlay.resolvedStyle.paddingBottom;
            if (float.IsNaN(safeTop)) safeTop = 0;
            if (float.IsNaN(safeBottom)) safeBottom = 0;

            var root = new VisualElement().Fill();
            root.pickingMode = PickingMode.Position;
            root.name = "story";
            root.style.overflow = Overflow.Hidden;
            root.style.backgroundColor = Ui.Hex("#0c0502");
            // A scene of its own over an opaque ground: the table is not drawn behind it.
            UiRoot.MarkOpaque(root);
            _root = root;

            // The place, pushed in a little whenever the speaker changes.
            var tierId = TierOf(beatId);
            var scene = new VisualElement { pickingMode = PickingMode.Ignore };
            scene.name = "story-scene";
            scene.style.position = Position.Absolute;
            scene.style.left = scene.style.right = -60;
            scene.style.top = scene.style.bottom = -60;
            scene.style.backgroundImage = new StyleBackground(Kit.Sprite(Scene(beatId)));
            scene.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            root.Add(scene);
            // Only the bottom darkens, so the busts and the box stand out; the place stays sharp.
            var shade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_up"));
            shade.style.position = Position.Absolute;
            shade.style.left = shade.style.right = shade.style.bottom = 0;
            shade.style.height = new Length(40, LengthUnit.Percent);
            shade.style.opacity = 0.8f;
            root.Add(shade);

            // The title card: where and when, in the sky above the speakers.
            var (place, moment) = Caption(beatId, career);
            var tier = career?.Tiers.FirstOrDefault(t => t.Id == tierId);
            var card = Ui.Column().NoPick();
            card.style.position = Position.Absolute;
            card.style.left = card.style.right = 40;
            card.style.top = safeTop + Mathf.Clamp(screenH * 0.06f, 110, 180);
            card.style.alignItems = Align.Center;
            var kicker = Ui.Row().NoPick();
            kicker.Add(Rule());
            var k = CareerWidgets.Caps(tier != null ? $"From the Harbour · {tier.Name}" : "From the Harbour", 30, Ui.Gold, TextAnchor.MiddleCenter);
            k.style.marginLeft = k.style.marginRight = 18;
            k.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = Ui.Hex("#000000", 0.6f) };
            kicker.Add(k);
            kicker.Add(Rule());
            card.Add(kicker);
            if (!string.IsNullOrEmpty(place))
            {
                var p = Ui.Title(place, place.Length > 18 ? 84 : 104, Ui.Ink, shadow: Ui.Hex("#000000", 0.55f));
                p.style.marginTop = 4;
                card.Add(p);
            }
            if (!string.IsNullOrEmpty(moment))
            {
                var m = CareerWidgets.Caps(moment, 34, Ui.Hex("#ffe9c4"), TextAnchor.MiddleCenter);
                m.style.marginTop = -10;
                m.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = Ui.Hex("#000000", 0.6f) };
                card.Add(m);
            }
            root.Add(card);

            // The stage: busts stand on the dialogue box, their torsos tucked behind it.
            var stage = Ui.Column().NoPick();
            stage.style.position = Position.Absolute;
            stage.style.left = stage.style.right = 0;
            stage.style.bottom = safeBottom + 40;
            root.Add(stage);

            float bustH = Mathf.Clamp(screenH * 0.34f, 620, 800), bustW = bustH * 0.8f;
            const float overlap = 150, tuck = 30;
            var bustLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            bustLayer.style.height = 0;
            bustLayer.style.overflow = Overflow.Visible;
            stage.Add(bustLayer);
            // The busts are cut off just inside the box's top edge, so no torso shows beside it.
            var clip = new VisualElement { pickingMode = PickingMode.Ignore };
            clip.style.position = Position.Absolute;
            clip.style.left = clip.style.right = 0;
            clip.style.bottom = -tuck;
            clip.style.height = bustH + 200;
            clip.style.overflow = Overflow.Hidden;
            bustLayer.Add(clip);
            Slot MakeSlot(bool right)
            {
                var b = new VisualElement { pickingMode = PickingMode.Ignore };
                b.style.position = Position.Absolute;
                b.Size(bustW, bustH);
                b.style.bottom = -(overlap - tuck);
                if (right) b.style.right = -40;
                else b.style.left = -40;
                b.style.transformOrigin = new TransformOrigin(new Length(50, LengthUnit.Percent), new Length(100, LengthUnit.Percent));
                b.style.opacity = 0;
                clip.Add(b);
                return new Slot { Box = b, Right = right, Width = bustW };
            }
            var left = MakeSlot(false);
            var right = MakeSlot(true);
            // The speakers sit at a table: tea glasses, coins and the powder tin in front of them.
            var table = Kit.Image("scene_front", 1f);
            table.name = "story-table";
            table.style.position = Position.Absolute;
            table.style.left = -60;
            table.style.bottom = -58;
            bustLayer.Add(table);
            var (castLeft, castRight) = Cast(cards);
            if (castLeft != null) left.Set(castLeft);
            if (castRight != null) right.Set(castRight);

            var box = new Kit.Surface("card_cream");
            box.style.marginLeft = box.style.marginRight = 28;
            box.style.paddingTop = 104;
            box.style.paddingBottom = 34;
            box.style.paddingLeft = box.style.paddingRight = 60;
            stage.Add(box);

            var plate = Ui.Column().NoPick().Round(44);
            plate.style.position = Position.Absolute;
            plate.style.top = -58;
            plate.style.paddingTop = 10;
            plate.style.paddingBottom = 14;
            plate.style.paddingLeft = plate.style.paddingRight = 44;
            plate.style.borderBottomWidth = 8;
            plate.style.borderTopWidth = plate.style.borderLeftWidth = plate.style.borderRightWidth = 5;
            plate.style.borderTopColor = plate.style.borderLeftColor = plate.style.borderRightColor = Ui.Hex("#fff6e6", 0.9f);
            var nameLabel = Ui.Title("", 54, Color.white, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.35f));
            nameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            plate.Add(nameLabel);
            var roleLabel = CareerWidgets.Caps("", 28, new Color(1, 1, 1, 0.92f));
            roleLabel.style.marginTop = -10;
            plate.Add(roleLabel);
            box.hierarchy.Add(plate);

            // At least three lines tall, so a short line does not make the box jump.
            var text = Ui.Body("", 44, Ui.Brown, align: TextAnchor.UpperLeft);
            text.enableRichText = true;
            text.style.whiteSpace = WhiteSpace.Normal;
            text.style.minHeight = 66 * 3;
            box.Add(text);

            // Progress and the tap hint live on the box's own bottom row.
            var footer = Ui.Row().NoPick();
            footer.style.marginTop = 18;
            footer.style.height = 56;
            var dots = Ui.Row().NoPick();
            var dotList = new List<VisualElement>();
            for (int i = 0; i < cards.Count; i++)
            {
                var d = new VisualElement { pickingMode = PickingMode.Ignore }.Round(10);
                d.Size(20, 20);
                d.style.marginRight = 12;
                dots.Add(d);
                dotList.Add(d);
            }
            if (cards.Count < 2) dots.style.display = DisplayStyle.None;
            footer.Add(dots);
            footer.Add(Ui.Space(0).Grow());
            var hint = Ui.Body("Tap to continue", 30, Ui.BrownMuted, semibold: true);
            footer.Add(hint);
            var more = Ui.Icon("keyboard_double_arrow_up", 56, Ui.AccentDark);
            more.style.rotate = new Rotate(new Angle(180));
            more.style.marginLeft = 6;
            footer.Add(more);
            box.Add(footer);
            long bobStart = (long)(Now * 1000);
            Tween.Loops(more);
            more.schedule.Execute(() =>
            {
                float t = ((long)(Now * 1000) - bobStart) / 1000f;
                more.style.translate = new Translate(0, Mathf.Abs(Mathf.Sin(t * 4f)) * 8f);
            }).Every(16);

            Action skipped = null;
            var skip = Ui.KitButton("SKIP", () => skipped?.Invoke(), Ui.Look.Cream, "skip_next", 120, 40);
            skip.style.position = Position.Absolute;
            skip.style.top = safeTop + 30;
            skip.style.right = 32;
            root.Add(skip);

            overlay.Add(root);
            root.style.opacity = 0;
            Tween.Fade(root, 0, 1, 260, Ease.OutQuad);
            card.style.opacity = 0;
            Tween.Fade(card, 0, 1, 420, Ease.OutQuad, 120);
            Tween.Move(card, new Vector2(0, -40), Vector2.zero, 520, Ease.OutCubic, 120);
            Tween.Move(box, new Vector2(0, 200), Vector2.zero, 380, Ease.OutCubic);

            int index = -1;
            string lastSpeaker = null;
            string full = "";
            double startedAt = 0;
            bool typing = false;
            bool closed = false;
            IVisualElementScheduledItem typer = null;
            float push = 1.08f;
            Vector2 lean = Vector2.zero;
            Tween.Scale(scene, 1.12f, push, 1400, Ease.OutCubic);

            void Render(int shown)
            {
                if (shown >= full.Length || full.IndexOf('<') >= 0) text.text = full.Substring(0, Math.Min(shown, full.Length));
                // The rest of the line is laid out but transparent, so words never jump between lines.
                else text.text = full.Substring(0, shown) + "<alpha=#00>" + full.Substring(shown);
            }

            void Finish()
            {
                if (!typing) return;
                typing = false;
                Render(full.Length);
                hint.style.visibility = Visibility.Visible;
                more.style.visibility = Visibility.Visible;
            }

            void Close()
            {
                if (closed) return;
                closed = true;
                typer?.Pause();
                _finishLine = null;
                _tap = null;
                root.pickingMode = PickingMode.Ignore;
                Tween.Fade(root, 1, 0, 200, Ease.OutQuad, done: () =>
                {
                    root.RemoveFromHierarchy();
                    foreach (var h in hidden) h.style.visibility = StyleKeyword.Null;
                    _showing = false;
                    // Only a beat shows the cast and the places: between beats they are memory
                    // an old phone needs back. Kept while another beat is waiting to play.
                    if (Waiting.Count == 0)
                    {
                        Portraits.ReleaseBusts();
                        Kit.Release(Scene(beatId));
                        Kit.Release("scene_front");
                    }
                    onDone?.Invoke();
                    Next();
                });
            }

            void Enter(Slot s)
            {
                if (s.Picture == null || s.Shown) return;
                s.Shown = true;
                Tween.Fade(s.Box, 0, 1, 260, Ease.OutQuad);
                Tween.Move(s.Box, new Vector2(s.Right ? 380 : -380, 0), Vector2.zero, 420, Ease.OutCubic);
            }

            // A slow push toward whoever speaks: the place leans the other way, like a camera.
            void Camera(int side)
            {
                float to = side == 0 ? 1.04f : 1.1f;
                var target = new Vector2(side * -30, 0);
                Tween.Scale(scene, push, to, 900, Ease.InOutCubic);
                Tween.Move(scene, lean, target, 900, Ease.InOutCubic);
                push = to;
                lean = target;
            }

            void Advance()
            {
                index++;
                if (index >= cards.Count)
                {
                    Close();
                    return;
                }
                var c = cards[index];
                var who = Who(c.Speaker);
                for (int i = 0; i < dotList.Count; i++)
                    dotList[i].Bg(i == index ? (who.Narrator ? Ui.Gold : Ui.AccentDark) : who.Narrator ? Ui.Hex("#ffffff", i < index ? 0.5f : 0.2f) : Ui.Hex("#5a3816", i < index ? 0.55f : 0.2f));

                bool newSpeaker = c.Speaker != lastSpeaker;
                lastSpeaker = c.Speaker;
                box.Skin(who.Narrator ? "panel" : "card_cream");
                more.style.color = who.Narrator ? Ui.Gold : Ui.AccentDark;
                hint.style.color = who.Narrator ? Ui.Dim : Ui.BrownMuted;
                plate.style.display = who.Narrator ? DisplayStyle.None : DisplayStyle.Flex;
                text.style.unityTextAlign = who.Narrator ? TextAnchor.UpperCenter : TextAnchor.UpperLeft;
                text.style.color = who.Narrator ? Ui.Ink : Ui.Brown;
                text.style.unityFontDefinition = who.Narrator ? Fonts.Bold : Fonts.Body;
                text.style.unityFontStyleAndWeight = who.Narrator ? FontStyle.Italic : FontStyle.Normal;

                if (who.Narrator)
                {
                    // The busts step back while the narrator sets the scene.
                    foreach (var s in new[] { left, right })
                        if (s.Shown) Tween.Fade(s.Box, s.Box.resolvedStyle.opacity, 0.35f, 240, Ease.OutQuad);
                    if (newSpeaker) Camera(0);
                }
                else
                {
                    // A speaker outside the cast steps into the left slot (the player always stands right).
                    Slot speaking = c.Speaker == right.Who ? right : c.Speaker == left.Who ? left : null;
                    if (speaking == null)
                    {
                        speaking = c.Speaker == "you" ? right : left;
                        speaking.Set(c.Speaker);
                        speaking.Shown = false;
                    }
                    var other = speaking == left ? right : left;
                    Enter(speaking);
                    if (other.Picture != null) Enter(other);
                    foreach (var s in new[] { left, right })
                        if (s.Shown && s.Box.resolvedStyle.opacity < 0.99f && s.Box.resolvedStyle.opacity > 0.01f)
                            Tween.Fade(s.Box, s.Box.resolvedStyle.opacity, 1, 220, Ease.OutQuad);
                    speaking.Speaking(true);
                    other.Speaking(false);

                    nameLabel.text = who.Name;
                    roleLabel.text = (who.Role ?? "").ToUpperInvariant();
                    roleLabel.style.display = string.IsNullOrEmpty(who.Role) ? DisplayStyle.None : DisplayStyle.Flex;
                    plate.Bg(who.Accent);
                    plate.style.borderBottomColor = Color.Lerp(who.Accent, Color.black, 0.45f);
                    plate.style.left = speaking.Right ? new StyleLength(StyleKeyword.Auto) : new StyleLength(48);
                    plate.style.right = speaking.Right ? new StyleLength(48) : new StyleLength(StyleKeyword.Auto);
                    if (newSpeaker)
                    {
                        Tween.Scale(plate, 0.6f, 1f, 260, Ease.OutBack, 80);
                        Camera(speaking.Right ? 1 : -1);
                    }
                }

                full = c.Text ?? "";
                startedAt = Now;
                typing = true;
                hint.style.visibility = Visibility.Hidden;
                more.style.visibility = Visibility.Hidden;
                Render(0);
                typer?.Pause();
                typer = text.schedule.Execute(() =>
                {
                    if (!typing) return;
                    int n = Mathf.Min(full.Length, (int)((Now - startedAt) * CharsPerSecond));
                    Render(n);
                    if (n >= full.Length) Finish();
                }).Every(16);
            }

            _finishLine = Finish;
            skipped = Close;
            void OnTap()
            {
                if (closed) return;
                if (typing) Finish();
                else Advance();
            }
            _tap = OnTap;
            root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.target is VisualElement t && (t == skip || skip.Contains(t))) return;
                OnTap();
            });
            // A screen change that clears the overlay takes the beat with it: let the next one play.
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (closed) return;
                closed = true;
                typer?.Pause();
                _finishLine = null;
                _tap = null;
                _showing = false;
                Next();
            });
            Page.OnBackKey(root, Close);
            Advance();
        }

        static VisualElement Rule()
        {
            var r = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#ffd257", 0.7f));
            r.Size(70, 3);
            return r;
        }
    }
}
