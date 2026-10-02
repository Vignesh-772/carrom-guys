// Story beats as dialogue: the board dimmed behind, the speaker's portrait
// sliding in on the left (the player's own on the right when they speak),
// a name plate in the speaker's colour, and the line typed out at 40
// characters a second. A tap finishes the line, the next tap moves on; Skip
// ends the beat. The narrator speaks without a face.
//
// Beats queue: Show() while another beat is up waits its turn, so callers
// (the career map, the bracket, a result) never have to coordinate. The
// text is data (story.json through ICareer.Story), never code.
using System;
using System.Collections.Generic;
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
            Play(app.Ui, cards, onDone);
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

        sealed class Speaker
        {
            public string Name, Role, Portrait;
            public Color Accent;
            public bool Right, Narrator;
        }

        static Speaker Who(string id)
        {
            var career = CareerMode.Service;
            if (id == "you")
                return new Speaker { Name = Settings.PlayerName, Role = "You", Portrait = Portraits.Player, Accent = Ui.Hex("#3a9cf2"), Right = true };
            if (string.IsNullOrEmpty(id) || id == "narrator")
                return new Speaker { Narrator = true };
            var c = career?.Character(id);
            var accent = id == "mentor" ? Ui.Hex("#f2a91a") : id == "rival" ? Ui.Hex("#d8322a") : c != null ? PlayStyles.Colour(c.Style) : Ui.Hex("#8a5230");
            return new Speaker { Name = c?.Name ?? id, Role = c?.Title ?? "", Portrait = id, Accent = accent };
        }

        static void Play(UiRoot ui, IReadOnlyList<StoryCard> cards, Action onDone)
        {
            _showing = true;
            var overlay = ui.Overlay;
            // Everything already on screen steps aside so the board shows through, dimmed.
            var hidden = new List<VisualElement>();
            foreach (var child in overlay.Children())
            {
                if (child.style.visibility == Visibility.Hidden) continue;
                child.style.visibility = Visibility.Hidden;
                hidden.Add(child);
            }

            var root = new VisualElement().Fill();
            root.pickingMode = PickingMode.Position;
            root.name = "story";
            _root = root;
            var dim = new VisualElement { pickingMode = PickingMode.Ignore }.Fill().Bg(new Color(0.05f, 0.025f, 0.01f, 0.78f));
            root.Add(dim);
            var shade = new VisualElement { pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_up"));
            shade.style.position = Position.Absolute;
            shade.style.left = shade.style.right = shade.style.bottom = 0;
            shade.style.height = new Length(70, LengthUnit.Percent);
            root.Add(shade);
            float safeTop = overlay.resolvedStyle.paddingTop, safeBottom = overlay.resolvedStyle.paddingBottom;

            // The speaker stands on the dialogue box.
            var stage = new VisualElement { pickingMode = PickingMode.Ignore };
            stage.style.position = Position.Absolute;
            stage.style.left = stage.style.right = 0;
            stage.style.bottom = safeBottom + 64;
            root.Add(stage);

            var portraitHolder = new VisualElement { pickingMode = PickingMode.Ignore };
            portraitHolder.style.height = 640;
            portraitHolder.style.flexShrink = 0;
            stage.Add(portraitHolder);
            var glow = Widgets.Glow(1000, Color.white);
            glow.style.position = Position.Absolute;
            glow.style.bottom = -300;
            portraitHolder.Add(glow);
            var face = Widgets.Portrait(Portraits.Player, 580, "gold");
            face.style.position = Position.Absolute;
            face.style.bottom = -40;
            portraitHolder.Add(face);

            var box = new Kit.Surface("card_cream");
            box.style.marginLeft = box.style.marginRight = 28;
            box.style.minHeight = 360;
            box.style.paddingTop = 92;
            box.style.paddingBottom = 84;
            box.style.paddingLeft = box.style.paddingRight = 60;
            stage.Add(box);

            var plate = Ui.Column().NoPick().Round(44);
            plate.style.position = Position.Absolute;
            plate.style.top = -54;
            plate.style.paddingTop = 10;
            plate.style.paddingBottom = 14;
            plate.style.paddingLeft = plate.style.paddingRight = 44;
            plate.style.borderBottomWidth = 8;
            plate.style.borderTopWidth = plate.style.borderLeftWidth = plate.style.borderRightWidth = 5;
            plate.style.borderTopColor = plate.style.borderLeftColor = plate.style.borderRightColor = Ui.Hex("#fff6e6", 0.9f);
            var nameLabel = Ui.Title("", 52, Color.white, TextAnchor.MiddleLeft, Ui.Hex("#000000", 0.35f));
            nameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            plate.Add(nameLabel);
            var roleLabel = CareerWidgets.Caps("", 22, new Color(1, 1, 1, 0.85f));
            roleLabel.style.marginTop = -8;
            plate.Add(roleLabel);
            box.hierarchy.Add(plate);

            var narratorIcon = Ui.Icon("history_edu", 64, Ui.Gold);
            narratorIcon.style.alignSelf = Align.Center;
            narratorIcon.style.marginBottom = 10;
            box.Add(narratorIcon);
            var text = Ui.Body("", 44, Ui.Brown, align: TextAnchor.UpperLeft);
            text.enableRichText = true;
            text.style.whiteSpace = WhiteSpace.Normal;
            box.Add(text);

            var dots = Ui.Row().NoPick();
            dots.style.position = Position.Absolute;
            dots.style.left = 60;
            dots.style.bottom = 40;
            var dotList = new List<VisualElement>();
            for (int i = 0; i < cards.Count; i++)
            {
                var d = new VisualElement { pickingMode = PickingMode.Ignore }.Round(9);
                d.Size(18, 18);
                d.style.marginRight = 10;
                dots.Add(d);
                dotList.Add(d);
            }
            if (cards.Count > 1) box.hierarchy.Add(dots);
            var more = Ui.Icon("keyboard_double_arrow_up", 64, Ui.AccentDark);
            more.style.rotate = new Rotate(new Angle(180));
            more.style.position = Position.Absolute;
            more.style.right = 44;
            more.style.bottom = 24;
            box.hierarchy.Add(more);
            long bobStart = (long)(Now * 1000);
            more.schedule.Execute(() =>
            {
                float t = ((long)(Now * 1000) - bobStart) / 1000f;
                more.style.translate = new Translate(0, Mathf.Abs(Mathf.Sin(t * 4f)) * 10f);
            }).Every(16);

            Action skipped = null;
            var skip = Ui.KitButton("SKIP", () => skipped?.Invoke(), Ui.Look.Cream, "skip_next", 104, 36);
            skip.style.position = Position.Absolute;
            skip.style.top = safeTop + 36;
            skip.style.right = 32;
            root.Add(skip);

            var title = Ui.Row().NoPick();
            title.style.position = Position.Absolute;
            title.style.left = 40;
            title.style.top = safeTop + 56;
            title.Add(Ui.Icon("auto_stories", 40, Ui.Gold));
            var tl = CareerWidgets.Caps("From the Harbour", 26, Ui.Gold);
            tl.style.marginLeft = 12;
            title.Add(tl);
            root.Add(title);

            var tap = Ui.Body("Tap to continue", 28, new Color(1, 1, 1, 0.55f), semibold: true);
            tap.style.position = Position.Absolute;
            tap.style.left = tap.style.right = 0;
            tap.style.bottom = safeBottom + 14;
            root.Add(tap);

            overlay.Add(root);
            root.style.opacity = 0;
            Tween.Fade(root, 0, 1, 220, Ease.OutQuad);
            Tween.Move(box, new Vector2(0, 160), Vector2.zero, 360, Ease.OutCubic);

            int index = -1;
            string lastSpeaker = null;
            string full = "";
            double startedAt = 0;
            bool typing = false;
            bool closed = false;
            IVisualElementScheduledItem typer = null;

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
                more.style.display = DisplayStyle.Flex;
            }

            void Close()
            {
                if (closed) return;
                closed = true;
                typer?.Pause();
                _finishLine = null;
                _tap = null;
                root.pickingMode = PickingMode.Ignore;
                Tween.Fade(root, 1, 0, 180, Ease.OutQuad, done: () =>
                {
                    root.RemoveFromHierarchy();
                    foreach (var h in hidden) h.style.visibility = StyleKeyword.Null;
                    _showing = false;
                    onDone?.Invoke();
                    Next();
                });
            }

            void Advance()
            {
                index++;
                if (index >= cards.Count)
                {
                    Close();
                    return;
                }
                var card = cards[index];
                var who = Who(card.Speaker);
                for (int i = 0; i < dotList.Count; i++)
                    dotList[i].Bg(i == index ? (who.Narrator ? Ui.Gold : Ui.AccentDark) : who.Narrator ? Ui.Hex("#ffffff", i < index ? 0.45f : 0.15f) : Ui.Hex("#5a3816", i < index ? 0.5f : 0.18f));

                bool newSpeaker = card.Speaker != lastSpeaker;
                lastSpeaker = card.Speaker;
                box.Skin(who.Narrator ? "panel" : "card_cream");
                more.style.color = who.Narrator ? Ui.Gold : Ui.AccentDark;
                portraitHolder.style.display = who.Narrator ? DisplayStyle.None : DisplayStyle.Flex;
                plate.style.display = who.Narrator ? DisplayStyle.None : DisplayStyle.Flex;
                narratorIcon.style.display = who.Narrator ? DisplayStyle.Flex : DisplayStyle.None;
                text.style.unityTextAlign = who.Narrator ? TextAnchor.UpperCenter : TextAnchor.UpperLeft;
                text.style.color = who.Narrator ? Ui.Ink : Ui.Brown;
                text.style.unityFontDefinition = who.Narrator ? Fonts.Bold : Fonts.Body;
                if (!who.Narrator)
                {
                    nameLabel.text = who.Name;
                    roleLabel.text = (who.Role ?? "").ToUpperInvariant();
                    roleLabel.style.display = string.IsNullOrEmpty(who.Role) ? DisplayStyle.None : DisplayStyle.Flex;
                    plate.Bg(who.Accent);
                    plate.style.borderBottomColor = Color.Lerp(who.Accent, Color.black, 0.45f);
                    plate.style.left = who.Right ? new StyleLength(StyleKeyword.Auto) : new StyleLength(48);
                    plate.style.right = who.Right ? new StyleLength(48) : new StyleLength(StyleKeyword.Auto);
                    face.style.left = who.Right ? new StyleLength(StyleKeyword.Auto) : new StyleLength(40);
                    face.style.right = who.Right ? new StyleLength(40) : new StyleLength(StyleKeyword.Auto);
                    glow.style.left = who.Right ? new StyleLength(StyleKeyword.Auto) : new StyleLength(-160);
                    glow.style.right = who.Right ? new StyleLength(-160) : new StyleLength(StyleKeyword.Auto);
                    glow.style.unityBackgroundImageTintColor = new Color(who.Accent.r, who.Accent.g, who.Accent.b, 0.55f);
                    if (newSpeaker)
                    {
                        Widgets.SetPortrait(face, who.Portrait);
                        float from = who.Right ? 640 : -640;
                        Tween.Move(face, new Vector2(from, 0), Vector2.zero, 340, Ease.OutCubic);
                        face.style.opacity = 0;
                        Tween.Fade(face, 0, 1, 220, Ease.OutQuad);
                        Tween.Scale(plate, 0.6f, 1f, 260, Ease.OutBack, 80);
                    }
                    else Tween.Scale(face, 0.96f, 1f, 220, Ease.OutBack);
                }

                full = card.Text ?? "";
                startedAt = Now;
                typing = true;
                more.style.display = DisplayStyle.None;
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
    }
}
