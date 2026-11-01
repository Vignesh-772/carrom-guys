// The in-game overlay. It keeps to the framing contract (overhaul.md section
// 1): the board square, centred at 47% of the screen and as wide as the screen
// less 16 px gutters, is never covered. The top band above it holds the pause
// button, the headline (career event, Journey stage or game mode) and a panel
// per player: portrait in a turn-timer ring, name, level or title, and score;
// a Journey stage, being solo, shows its objective card instead. The bottom
// band holds the striker slider and the hint, then what is left on the board
// and the road through a career knockout (or the Journey chapter's stages),
// dropping those extras on screens too short for them. Everything not a
// button ignores touches, so aiming reaches the board through the gaps.
using System;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI.Dev;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public sealed class Hud : IMatchHud
    {
        /// <summary>The match's title plate: a toast during play takes its place for a moment.</summary>
        public const string PlateName = "hud-plate";

        /// <summary>Board centre as a fraction of screen height, and its side gutters (framing contract).</summary>
        public const float BoardCentre = 0.47f, BoardGutter = 16f;

        sealed class SeatPanel
        {
            public VisualElement Root, Face;
            public RingMeter Ring;
            public VisualElement RingTrack;
            public Label Score, ScoreSub;
            public VisualElement Chip;
            public int ShownScore = int.MinValue;
        }

        readonly UiRoot _ui;
        VisualElement _screen, _top, _bottom, _placement, _challengeBox;
        SeatPanel[] _panels = Array.Empty<SeatPanel>();
        Label _hint, _strikes, _goal;
        Label _leftWhite, _leftBlack, _leftQueen;
        VisualElement _tray, _road, _chapterTrack;
        VisualElement _strikePips, _thresholds;
        Action<float> _setSlider;
        IMatchSession _session;
        IChallengeSession _challenge;
        long _turnEndsAtMs = -1;
        bool _mirrored;
        float _turnSeconds;
        int _turn = -1;
        IProgression _progress;
        readonly List<Grant> _grants = new List<Grant>();
        Action<Grant> _liveGrant;

        public Action OnQuit;
        public Action OnRematch;
        public MatchController Controller;
        /// <summary>A watcher's way back to the bracket (stops the watch); set before a spectating session starts.</summary>
        public Action SpectatorBack;
        /// <summary>A watcher's "Switch match": the other live matches to pick from; null hides it.</summary>
        public Action SpectatorSwitch;

        /// <summary>Names the tests find: the watcher's bar, its count and buttons, and a player's count.</summary>
        public const string SpectatorBarName = "hud-spectator", WatchersName = "hud-watchers";
        public const string SwitchLabel = "Switch match", BracketLabel = "Bracket", StopWatchingLabel = "Stop watching";

        Label _watchers;
        IWatchedMatch _watched;

        public Hud(UiRoot ui) => _ui = ui;

        public VisualElement Screen => _screen;

        /// <summary>Where the top and bottom bands sit, in panel coordinates (tests check the framing contract).</summary>
        public Rect TopBand => _top?.worldBound ?? default;
        public Rect BottomBand => _bottom?.worldBound ?? default;

        const string FadeName = "hud-fade";

        /// <summary>The lowest edge of anything shown in the top band (tests: it must stay above the board).</summary>
        public float TopContentBottom => Lowest(_top);

        /// <summary>The lowest edge of anything shown in the bottom band (tests: it must stay on screen).</summary>
        public float BottomContentBottom => Lowest(_bottom);

        static float Lowest(VisualElement band)
        {
            if (band == null) return 0;
            float lowest = band.worldBound.yMin;
            void Walk(VisualElement e)
            {
                foreach (var child in e.hierarchy.Children())
                {
                    // Hidden subtrees, the backing fade and kit skins (whose shadows may overhang) don't count.
                    if (child.resolvedStyle.display == DisplayStyle.None || child.name == FadeName || child.name == Kit.SkinLayer) continue;
                    lowest = Mathf.Max(lowest, child.worldBound.yMax);
                    Walk(child);
                }
            }
            Walk(band);
            return lowest;
        }

        /// <summary>The board square the bands keep clear of, in panel coordinates.</summary>
        public Rect BoardSquare
        {
            get
            {
                var root = _ui.Root;
                if (root == null) return default;
                float w = root.layout.width, h = root.layout.height;
                float side = w - 2 * BoardGutter;
                return new Rect(BoardGutter, BoardCentre * h - side / 2, side, side);
            }
        }

        public void Bind(IMatchSession session)
        {
            DevServices.Ensure();
            Popups.Watch();
            if (_watched != null) _watched.WatchersChanged -= OnWatchers;
            _watched = null;
            _watchers = null;
            _session = session;
            _challenge = session as IChallengeSession;
            var career = session as ICareerSession;
            var spectator = session as ISpectatorSession;
            _turn = -1;
            _turnEndsAtMs = -1;
            WatchGrants();

            _screen = new VisualElement().Grow();
            _screen.pickingMode = PickingMode.Ignore;
            _screen.AddToClassList(UiRoot.NoEntrance);

            _top = Ui.Column();
            _top.pickingMode = PickingMode.Ignore;
            _top.style.position = Position.Absolute;
            _top.style.left = _top.style.right = _top.style.top = 0;
            _top.style.height = 300;
            // The band is taller than its two rows on a 20:9 phone: share the slack evenly
            // above, between and below them rather than piling it up at the top.
            _top.style.justifyContent = Justify.SpaceEvenly;
            _top.style.paddingLeft = _top.style.paddingRight = 20;
            _top.style.paddingTop = 8;
            _top.style.paddingBottom = 10;
            var fade = new VisualElement { name = FadeName, pickingMode = PickingMode.Ignore }.Picture(Kit.Sprite("fade_down"));
            fade.style.position = Position.Absolute;
            fade.style.left = fade.style.right = 0;
            fade.style.top = -200;
            fade.style.bottom = -40;
            _top.Add(fade);
            _screen.Add(_top);

            // Header: pause, the event or stage, and a balancing gap.
            var header = Ui.Row();
            header.pickingMode = PickingMode.Ignore;
            header.style.alignItems = Align.FlexStart;
            var pause = Ui.IconButton("pause", ShowPause, "wood", 100);
            header.Add(pause);
            var middle = Ui.Column().NoPick().Grow();
            middle.style.alignItems = Align.Center;
            middle.style.marginLeft = middle.style.marginRight = 16;
            if (career != null)
            {
                var plate = Widgets.Plate(career.Headline ?? "", 100, 40);
                plate.name = PlateName;
                middle.Add(plate);
                if (!string.IsNullOrEmpty(career.Detail))
                {
                    var detail = Widgets.Tag(career.Detail, new Color(0, 0, 0, 0.45f), Ui.Gold, 26);
                    detail.style.marginTop = 12;
                    middle.Add(detail);
                }
            }
            else if (_challenge != null)
            {
                var plate = Widgets.Plate(StageTitle(_challenge.StageId), 100, 40);
                plate.name = PlateName;
                middle.Add(plate);
            }
            else if (spectator != null)
            {
                // Someone else's match: the plate says whose, so the table is never taken for one's own.
                var plate = Widgets.Plate(spectator.Headline ?? "Watching", 100, spectator.Headline != null && spectator.Headline.Length > 24 ? 32 : 40);
                plate.name = PlateName;
                middle.Add(plate);
            }
            else
            {
                var plate = Widgets.Plate(ModeName(session.State.Config.Mode, session.Seats.Length), 100, 40);
                plate.name = PlateName;
                middle.Add(plate);
            }
            header.Add(middle);
            // The right of the header balances pause. In a room's match it holds the mic,
            // which draws nothing outside a room, so the gap stays either way. A watcher is in
            // the room's voice too, all through the tournament.
            var right = Ui.Space(100);
            if (session is Net.OnlineSession || spectator != null) right.Add(VoiceUi.MicButton(100));
            header.Add(right);
            _top.Add(header);

            // Player panels, or for a Journey stage (a solo puzzle) the objective card.
            int n = session.Seats.Length;
            var row = Ui.Row().NoPick();
            row.style.alignItems = Align.Stretch;
            row.style.justifyContent = Justify.Center;
            if (_challenge != null)
            {
                _panels = Array.Empty<SeatPanel>();
                row.Add(ObjectiveCard());
            }
            else if (n <= 2)
            {
                _panels = new SeatPanel[n];
                for (int p = 0; p < n; p++)
                {
                    _panels[p] = WidePanel(session.Seats[p], mirrored: p == 1, you: p == Viewer());
                    if (p == 1) row.Add(Versus());
                    row.Add(_panels[p].Root);
                }
            }
            else
            {
                _panels = new SeatPanel[n];
                for (int p = 0; p < n; p++)
                {
                    _panels[p] = CompactPanel(session.Seats[p], p == Viewer());
                    row.Add(_panels[p].Root);
                }
            }
            _top.Add(row);
            if (session is Net.OnlineSession online && online.Players != null)
                foreach (var player in online.Players)
                    if (player.Player >= 0 && player.Player < _panels.Length)
                    {
                        var face = _panels[player.Player].Face;
                        VoiceUi.SpeakingRing(face, player.PublicId, face.style.width.value.value);
                    }

            // Bottom: the striker slider right under the board, the hint under it, and
            // in a career knockout the road through its rounds, centred in what is left.
            _bottom = Ui.Column();
            _bottom.pickingMode = PickingMode.Ignore;
            _bottom.style.position = Position.Absolute;
            _bottom.style.left = _bottom.style.right = _bottom.style.bottom = 0;
            _bottom.style.top = new Length(80, LengthUnit.Percent);
            _bottom.style.paddingLeft = _bottom.style.paddingRight = 40;
            _bottom.style.paddingTop = 30;
            _bottom.style.paddingBottom = 24;
            var placeRow = Ui.Column().NoPick();
            placeRow.style.height = 150;
            placeRow.style.flexShrink = 0;
            placeRow.style.justifyContent = Justify.Center;
            // Left-handed mirrors the slider as drawn. The slider reads the finger in its own,
            // mirrored, frame: undone here, or the striker went the opposite way to the finger.
            _mirrored = Settings.LeftHanded;
            _placement = Ui.Slider(0.5f, v => Controller?.Aim.SetPlaceNormalised(PlaceFromSlider(v, _mirrored)), out _setSlider);
            _placement.style.display = DisplayStyle.None;
            if (_mirrored) _placement.style.scale = new Scale(new Vector3(-1, 1, 1));
            placeRow.Add(_placement);
            // A watcher has no striker to place: the row holds the way back and the other matches.
            if (spectator != null) placeRow.Add(SpectatorBar());
            _bottom.Add(placeRow);
            _hint = Ui.Body("", 30, Ui.Muted, semibold: true);
            _hint.style.textShadow = new TextShadow { offset = new Vector2(0, 2), color = new Color(0, 0, 0, 0.6f) };
            _hint.style.marginTop = 14;
            _hint.style.minHeight = 44;
            _bottom.Add(_hint);
            // What is left on the board and the road sit at a fixed rhythm under the hint, not
            // floated in the middle of the band.
            var context = Ui.Column().NoPick().Grow();
            context.style.justifyContent = Justify.FlexStart;
            context.style.paddingTop = 34;
            context.style.alignItems = Align.Center;
            _tray = _road = _chapterTrack = null;
            if (_challenge != null)
            {
                _chapterTrack = ChapterTrack(_challenge.StageId);
                if (_chapterTrack != null) context.Add(_chapterTrack);
            }
            else
            {
                _tray = BoardTray();
                context.Add(_tray);
                _road = career != null ? RoundTracker(career.EventId) : null;
                if (_road != null)
                {
                    _road.style.marginTop = 36;
                    context.Add(_road);
                }
            }
            _bottom.Add(context);
            _screen.Add(_bottom);

            _screen.RegisterCallback<GeometryChangedEvent>(_ => Layout());
            _screen.schedule.Execute(TickTimer).Every(50);
            Tween.Move(_top, new Vector2(0, -80), Vector2.zero, 360, Ease.OutCubic);
            _top.style.opacity = 0;
            Tween.Fade(_top, 0, 1, 240);
        }

        int Viewer() => _session.Viewer >= 0 ? _session.Viewer : 0;

        /// <summary>
        /// How many watch a tournament match: its players see it by what is left on the board,
        /// its watchers in their bar under it. Never in the top band, which must keep its height
        /// over the board on a short phone (framing contract).
        /// </summary>
        VisualElement WatcherChip(IWatchedMatch watched)
        {
            if (_watched != null) _watched.WatchersChanged -= OnWatchers;
            _watched = watched;
            var count = Ui.Row().NoPick().Bg(new Color(0, 0, 0, 0.45f)).Round(24);
            count.name = WatchersName;
            count.Pad(4, 18);
            count.Add(Ui.Icon("visibility", 30, Ui.Gold));
            _watchers = Ui.Body("", 26, Ui.Gold, semibold: true);
            _watchers.style.marginLeft = 8;
            _watchers.style.whiteSpace = WhiteSpace.NoWrap;
            count.Add(_watchers);
            OnWatchers(watched.Watchers);
            watched.WatchersChanged += OnWatchers;
            return count;
        }

        /// <summary>The server's count (a watcher is in it): shown once anyone watches.</summary>
        void OnWatchers(int n)
        {
            if (_watchers == null) return;
            _watchers.text = Net.TournamentBracket.WatcherLine(n);
            _watchers.parent.style.display = n > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Under the board while watching: Bracket (back, stops the watch) and Switch match.</summary>
        VisualElement SpectatorBar()
        {
            var bar = Ui.Row();
            bar.name = SpectatorBarName;
            bar.pickingMode = PickingMode.Ignore;
            bar.style.alignItems = Align.Center;
            if (_session is IWatchedMatch watched)
            {
                var chip = WatcherChip(watched);
                chip.style.marginRight = 20;
                bar.Add(chip);
            }
            var back = Ui.KitButton(BracketLabel, () => SpectatorBack?.Invoke(), Ui.Look.Cream, "route", 120, 40);
            back.style.flexGrow = 1;
            back.style.flexBasis = 0;
            bar.Add(back);
            if (SpectatorSwitch != null)
            {
                var other = Ui.KitButton(SwitchLabel, () => SpectatorSwitch?.Invoke(), Ui.Look.Secondary, "swap_horiz", 120, 40);
                other.style.flexGrow = 1.3f;
                other.style.flexBasis = 0;
                other.style.marginLeft = 20;
                bar.Add(other);
            }
            return bar;
        }

        /// <summary>
        /// A seat's name as the panel shows it: a computer named "Guddu (5)" is shown as "Guddu",
        /// since the panel already says its strength on the line below.
        /// </summary>
        public static string DisplayName(SeatInfo seat)
        {
            string n = seat?.Name ?? "";
            if (seat != null && seat.Kind == SeatKind.Computer && n.EndsWith(")"))
            {
                int open = n.LastIndexOf(" (", StringComparison.Ordinal);
                if (open > 0 && int.TryParse(n.Substring(open + 2, n.Length - open - 3), out _)) n = n.Substring(0, open);
            }
            return n;
        }

        /// <summary>Fit the bands around the board square (framing contract).</summary>
        void Layout()
        {
            var root = _ui.Root;
            if (root == null || _screen.panel == null) return;
            float w = root.layout.width, h = root.layout.height;
            if (w <= 0 || h <= 0) return;
            float side = w - 2 * BoardGutter;
            float boardTop = BoardCentre * h - side / 2;
            float boardBottom = BoardCentre * h + side / 2;
            float y0 = _screen.worldBound.yMin;
            float topBand = Mathf.Max(0, boardTop - y0);
            float bottomStart = Mathf.Max(0, boardBottom - y0);
            _top.style.height = Mathf.Max(topBand, 220);
            _bottom.style.top = bottomStart;

            // A 16:9 phone has a much shorter bottom band than a 20:9 one: drop the
            // extras that would not fit (the road first, then the tray) rather than
            // let them run off the bottom of the screen.
            float spare = _screen.layout.height - bottomStart - BottomBase;
            Show(_chapterTrack, spare >= 130);
            Show(_tray, spare >= 140);
            Show(_road, spare >= 330);
        }

        /// <summary>The bottom band's fixed part: padding, the slider row and the hint.</summary>
        const float BottomBase = 30 + 150 + 14 + 44 + 24;

        static void Show(VisualElement e, bool visible)
        {
            if (e != null) e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ---- player panels -------------------------------------------------------------------

        SeatPanel WidePanel(SeatInfo seat, bool mirrored, bool you)
        {
            var sp = new SeatPanel();
            var panel = Ui.Row();
            panel.pickingMode = PickingMode.Ignore;
            panel.style.flexDirection = mirrored ? FlexDirection.RowReverse : FlexDirection.Row;
            panel.style.flexGrow = 1;
            panel.style.flexBasis = 0;
            panel.style.height = 176;
            panel.style.paddingLeft = panel.style.paddingRight = 16;
            panel.Skin("hud_panel");
            sp.Root = panel;

            sp.Face = Face(seat, 148, out sp.Ring, out sp.RingTrack);
            AddLevelStar(sp.Face, seat, you, 60, mirrored);
            panel.Add(sp.Face);

            var who = Ui.Column().NoPick();
            who.style.flexGrow = 1;
            who.style.flexShrink = 1;
            who.style.marginLeft = who.style.marginRight = 14;
            who.style.justifyContent = Justify.Center;
            var align = mirrored ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            var name = Ui.Body(DisplayName(seat), 32, Ui.Ink, semibold: true, align: align);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            who.Add(name);
            var sub = Ui.Body(SubLine(seat, you), 23, Ui.Dim, semibold: true, align: align);
            sub.style.whiteSpace = WhiteSpace.NoWrap;
            sub.style.overflow = Overflow.Hidden;
            sub.style.textOverflow = TextOverflow.Ellipsis;
            who.Add(sub);
            panel.Add(who);

            var score = Ui.Column().NoPick();
            score.style.alignItems = Align.Center;
            score.style.minWidth = 92;
            // The name gives way (it ellipsises); the score never wraps onto a second line.
            score.style.flexShrink = 0;
            sp.Score = Ui.Title("0", 66, Ui.Gold);
            sp.Score.style.whiteSpace = WhiteSpace.NoWrap;
            sp.Score.style.marginBottom = -14;
            score.Add(sp.Score);
            var subRow = Ui.Row().NoPick();
            sp.Chip = new VisualElement { pickingMode = PickingMode.Ignore };
            sp.Chip.Size(30, 30);
            sp.Chip.style.marginRight = 6;
            sp.Chip.style.display = DisplayStyle.None;
            subRow.Add(sp.Chip);
            sp.ScoreSub = Ui.Body("pts", 22, Ui.Dim, semibold: true);
            subRow.Add(sp.ScoreSub);
            score.Add(subRow);
            panel.Add(score);
            return sp;
        }

        SeatPanel CompactPanel(SeatInfo seat, bool you)
        {
            var sp = new SeatPanel();
            var panel = Ui.Column();
            panel.pickingMode = PickingMode.Ignore;
            panel.style.flexGrow = 1;
            panel.style.flexBasis = 0;
            panel.style.marginLeft = panel.style.marginRight = 6;
            panel.style.alignItems = Align.Center;
            panel.style.paddingTop = 14;
            panel.style.paddingBottom = 12;
            panel.Skin("hud_panel", 0.8f);
            sp.Root = panel;
            sp.Face = Face(seat, 118, out sp.Ring, out sp.RingTrack);
            AddLevelStar(sp.Face, seat, you, 50, false);
            panel.Add(sp.Face);
            var name = Ui.Body(DisplayName(seat), 24, Ui.Ink, semibold: true);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.maxWidth = 220;
            name.style.marginTop = 4;
            panel.Add(name);
            var row = Ui.Row().NoPick();
            sp.Chip = new VisualElement { pickingMode = PickingMode.Ignore };
            sp.Chip.Size(28, 28);
            sp.Chip.style.marginRight = 8;
            sp.Chip.style.display = DisplayStyle.None;
            row.Add(sp.Chip);
            sp.Score = Ui.Title("0", 48, Ui.Gold);
            sp.Score.style.whiteSpace = WhiteSpace.NoWrap;
            sp.Score.style.flexShrink = 0;
            row.Add(sp.Score);
            sp.ScoreSub = Ui.Body("", 20, Ui.Dim, semibold: true);
            sp.ScoreSub.style.marginLeft = 4;
            row.Add(sp.ScoreSub);
            panel.Add(row);
            return sp;
        }

        static VisualElement Face(SeatInfo seat, float size, out RingMeter ring, out VisualElement track)
        {
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.Size(size, size);
            face.style.alignItems = Align.Center;
            face.style.justifyContent = Justify.Center;
            track = Kit.ImageWidth("ring_track", size);
            track.style.position = Position.Absolute;
            track.style.left = track.style.top = 0;
            track.style.display = DisplayStyle.None;
            face.Add(track);
            string portrait = Portraits.ForSeat(seat);
            var frame = seat.Kind == SeatKind.Local ? "gold" : !string.IsNullOrEmpty(seat.CharacterId) ? "silver" : "wood";
            face.Add(Widgets.Portrait(portrait, size * 0.84f, frame));
            ring = new RingMeter { Thickness = size * 0.065f };
            ring.style.position = Position.Absolute;
            ring.style.left = ring.style.top = ring.style.right = ring.style.bottom = 0;
            ring.style.display = DisplayStyle.None;
            face.Add(ring);
            return face;
        }

        /// <summary>The player's level star, tucked under the outer edge of their face.</summary>
        static void AddLevelStar(VisualElement face, SeatInfo seat, bool you, float size, bool mirrored)
        {
            if (!you || seat.Kind != SeatKind.Local) return;
            var level = Progress.Service?.Level;
            if (level == null || level.Level <= 0) return;
            var star = Widgets.LevelBadge(level.Level, size);
            star.style.position = Position.Absolute;
            star.style.bottom = -size * 0.12f;
            if (mirrored) star.style.left = -size * 0.12f;
            else star.style.right = -size * 0.12f;
            face.Add(star);
        }

        static VisualElement Versus()
        {
            var vs = Ui.Column().NoPick();
            vs.style.justifyContent = Justify.Center;
            vs.style.width = 64;
            var t = Ui.Title("VS", 40, Ui.Gold, shadow: Ui.Hex("#000000", 0.6f));
            t.style.unityTextOutlineWidth = 2;
            t.style.unityTextOutlineColor = Ui.Hex("#5e2503");
            vs.Add(t);
            return vs;
        }

        static string SubLine(SeatInfo seat, bool you)
        {
            if (!string.IsNullOrEmpty(seat.CharacterId))
            {
                var c = CareerMode.Service?.Character(seat.CharacterId);
                if (c != null && !string.IsNullOrEmpty(c.Title)) return c.Title;
            }
            if (seat.Kind == SeatKind.Computer)
            {
                // The style is on the opponent's card; here it would only be cut short.
                return $"Strength {seat.Level}";
            }
            if (you && seat.Kind == SeatKind.Local)
            {
                var level = Progress.Service?.Level;
                if (level != null) return $"Level {level.Level} · {level.Rank}";
            }
            return seat.Kind == SeatKind.Remote ? "Online" : "Player";
        }

        /// <summary>What is still on the board: whites, blacks and the queen, counted down as they fall.</summary>
        VisualElement BoardTray()
        {
            var box = Ui.Column().NoPick();
            box.style.alignItems = Align.Center;
            var caption = Ui.Body("ON THE BOARD", 24, Ui.Gold, semibold: true);
            caption.style.letterSpacing = 4;
            var head = Ui.Row().NoPick();
            head.style.marginBottom = 14;
            head.style.alignItems = Align.Center;
            head.style.justifyContent = Justify.Center;
            head.Add(caption);
            // The players of a tournament match see how many watch, beside what is left to pot.
            if (_session is Net.OnlineSession online && online.IsTournament)
            {
                var chip = WatcherChip(online);
                chip.style.marginLeft = 18;
                head.Add(chip);
            }
            box.Add(head);
            var tray = Ui.Row().NoPick();
            tray.style.height = 92;
            tray.Pad(0, 30);
            tray.Skin("well", 92f / 112f);
            Label Count(string sprite, bool first)
            {
                var coin = Kit.ImageWidth(sprite, 58);
                if (!first) coin.style.marginLeft = 34;
                tray.Add(coin);
                var n = Ui.Title("9", 44, Ui.Ink);
                n.style.marginLeft = 10;
                n.style.marginBottom = 2;
                n.style.minWidth = 30;
                tray.Add(n);
                return n;
            }
            _leftWhite = Count("coin_white", true);
            _leftBlack = Count("coin_black", false);
            _leftQueen = Count("coin_queen", false);
            box.Add(tray);
            return box;
        }

        void RefreshTray(GameState s)
        {
            if (_leftWhite == null) return;
            int white = 0, black = 0;
            for (int id = 1; id < Carrom.Core.Layout.Queen; id++)
            {
                if (!s.Pieces[id].OnBoard) continue;
                if (Carrom.Core.Layout.KindOf(id) == Kind.White) white++;
                else black++;
            }
            SetCount(_leftWhite, white);
            SetCount(_leftBlack, black);
            SetCount(_leftQueen, s.Pieces[Carrom.Core.Layout.Queen].OnBoard ? 1 : 0);
        }

        static void SetCount(Label label, int value)
        {
            string text = value.ToString();
            if (label.text == text) return;
            bool first = label.userData == null;
            label.text = text;
            label.userData = text;
            label.style.color = value == 0 ? Ui.Dim : Ui.Ink;
            if (!first) Tween.Scale(label, 1.5f, 1f, 380, Ease.OutBack);
        }

        /// <summary>The road through a knockout: rounds won, the one being played, the ones ahead.</summary>
        static VisualElement RoundTracker(string eventId)
        {
            var career = CareerMode.Service;
            if (career == null) return null;
            CareerEvent ev = null;
            foreach (var tier in career.Tiers)
            {
                foreach (var e in tier.Events) if (e.Id == eventId) ev = e;
                if (tier.Championship != null && tier.Championship.Id == eventId) ev = tier.Championship;
            }
            if (ev == null || ev.Rounds.Count < 2) return null;
            int current = Mathf.Clamp(ev.NextRound, 0, ev.Rounds.Count - 1);
            var box = Ui.Column().NoPick();
            box.style.alignItems = Align.Center;
            var caption = Ui.Body("ROAD TO THE TITLE", 24, Ui.Gold, semibold: true);
            caption.style.letterSpacing = 4;
            caption.style.marginBottom = 14;
            box.Add(caption);
            var row = Ui.Row().NoPick();
            for (int i = 0; i < ev.Rounds.Count; i++)
            {
                if (i > 0)
                {
                    var link = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(i <= current ? Ui.Gold : new Color(0, 0, 0, 0.5f)).Round(3);
                    link.Size(34, 6);
                    row.Add(link);
                }
                bool done = i < current, now = i == current;
                var step = Ui.Row().NoPick();
                step.style.height = now ? 84 : 72;
                step.Pad(0, 26);
                if (now) step.Skin("seg_on", 84f / 88f);
                else step.Skin("well", 0.72f);
                string icon = done ? "check_circle" : now ? "play_arrow" : i == ev.Rounds.Count - 1 ? "emoji_events" : "lock";
                var glyph = Icons.Icon(icon, now ? 36 : 32, done ? Ui.Good : now ? Ui.AccentDark : Ui.Dim);
                glyph.style.marginRight = 10;
                glyph.style.marginBottom = now ? 6 : 0;
                step.Add(glyph);
                // One face for every round's name (the data's own sentence case); only the colour says which is now.
                var name = Ui.Body(ev.Rounds[i].Name, now ? 28 : 26, now ? Ui.Brown : done ? Ui.Ink : Ui.Dim, semibold: true);
                name.style.whiteSpace = WhiteSpace.NoWrap;
                name.style.marginBottom = now ? 6 : 0;
                step.Add(name);
                row.Add(step);
            }
            box.Add(row);
            return box;
        }

        /// <summary>Where a Journey stage sits in its chapter: cleared stages, this one, and the checkpoint chests.</summary>
        static VisualElement ChapterTrack(string stageId)
        {
            var progress = Progress.Service;
            if (progress == null) return null;
            ChapterInfo chapter = null;
            foreach (var c in progress.Chapters)
            foreach (var st in c.Stages)
                if (st.Id == stageId) chapter = c;
            if (chapter == null || chapter.Stages.Count == 0) return null;
            var box = Ui.Column().NoPick();
            box.style.alignItems = Align.Center;
            var caption = Ui.Body($"CHAPTER {chapter.Number} · {chapter.Name}".ToUpperInvariant(), 24, Ui.Gold, semibold: true);
            caption.style.letterSpacing = 4;
            caption.style.marginBottom = 16;
            box.Add(caption);
            var row = Ui.Row().NoPick();
            int count = chapter.Stages.Count;
            float node = count > 12 ? 52 : 64;
            for (int i = 0; i < count; i++)
            {
                var st = chapter.Stages[i];
                bool now = st.Id == stageId, done = st.Status == StageStatus.Cleared;
                if (i > 0)
                {
                    var link = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(done || now ? Ui.Gold : new Color(0, 0, 0, 0.5f)).Round(3);
                    link.Size(node * 0.22f, 6);
                    row.Add(link);
                }
                string sprite = now ? "node_current" : done ? "node_done" : st.Status == StageStatus.Locked ? "node_locked" : "node_open";
                var disc = Kit.ImageWidth(sprite, now ? node * 1.25f : node);
                disc.style.alignItems = Align.Center;
                disc.style.justifyContent = Justify.Center;
                float size = now ? node * 1.25f : node;
                VisualElement mark = st.IsCheckpoint
                    ? Icons.Icon("redeem", size * 0.46f, Color.white)
                    : Ui.Title(st.Number.ToString(), size * 0.42f, Color.white, shadow: Ui.Hex("#000000", 0.35f));
                mark.style.marginBottom = size * 0.07f;
                disc.Add(mark);
                if (st.Status == StageStatus.Locked) disc.style.opacity = 0.75f;
                row.Add(disc);
            }
            box.Add(row);
            return box;
        }

        static string ModeName(Mode mode, int players)
        {
            string name = mode switch
            {
                Mode.Freestyle => "Freestyle · First to 160",
                Mode.Classic => "Classic",
                _ => "Disc Pool",
            };
            return players > 2 && mode != Mode.Freestyle ? $"{name} · {players} players" : name;
        }

        // ---- Journey stage brief -------------------------------------------------------------

        /// <summary>
        /// The stage's objective: the brief and the goal so far, then a striker per strike
        /// (lit while still to play) and the star tiers, which dim once out of reach.
        /// </summary>
        VisualElement ObjectiveCard()
        {
            var card = new Kit.Surface("hud_panel");
            card.style.flexGrow = 1;
            card.style.paddingLeft = card.style.paddingRight = 30;
            card.style.paddingTop = 24;
            card.style.paddingBottom = 26;
            card.pickingMode = PickingMode.Ignore;

            var top = Ui.Row().NoPick();
            var disc = Kit.ImageWidth("disc_primary", 96);
            disc.style.alignItems = Align.Center;
            disc.style.justifyContent = Justify.Center;
            var target = Icons.Icon("target", 54, Color.white);
            target.style.marginBottom = 8;
            target.style.textShadow = new TextShadow { offset = new Vector2(0, 3), color = Ui.Hex("#8a3a00", 0.9f) };
            disc.Add(target);
            top.Add(disc);
            var brief = Ui.Title(_challenge.Brief ?? "", 40, Ui.Ink, TextAnchor.MiddleLeft);
            brief.style.flexGrow = 1;
            brief.style.flexShrink = 1;
            brief.style.marginLeft = 22;
            brief.style.marginRight = 16;
            top.Add(brief);
            var goal = Ui.Row().NoPick();
            goal.style.height = 76;
            goal.style.flexShrink = 0;
            goal.Pad(0, 26);
            goal.Skin("well", 76f / 112f);
            _goal = Ui.Title("", 36, Ui.Gold);
            _goal.style.whiteSpace = WhiteSpace.NoWrap;
            goal.Add(_goal);
            top.Add(goal);
            card.Add(top);

            var divider = new VisualElement { pickingMode = PickingMode.Ignore }.Bg(Ui.Hex("#000000", 0.3f));
            divider.style.height = 3;
            divider.style.marginTop = 20;
            divider.style.marginBottom = 16;
            divider.style.borderBottomWidth = 2;
            divider.style.borderBottomColor = Ui.Hex("#ffffff", 0.06f);
            card.Add(divider);

            var bottom = Ui.Row().NoPick();
            _strikePips = Ui.Row().NoPick();
            bottom.Add(_strikePips);
            _strikes = Ui.Body("", 26, Ui.Muted, semibold: true, align: TextAnchor.MiddleLeft);
            _strikes.style.marginLeft = 10;
            _strikes.style.whiteSpace = WhiteSpace.NoWrap;
            bottom.Add(_strikes);
            bottom.Add(Ui.Space(0).Grow());
            _thresholds = Ui.Row().NoPick();
            bottom.Add(_thresholds);
            card.Add(bottom);
            _challengeBox = card;
            RefreshChallenge();
            return card;
        }

        void RefreshChallenge()
        {
            if (_challenge == null || _challengeBox == null) return;
            int used = _challenge.ShotsUsed, allowed = Math.Max(1, _challenge.ShotsAllowed);
            int left = Math.Max(0, allowed - used);
            _strikes.text = left == 1 ? "1 strike left" : $"{left} strikes left";
            _strikes.style.color = left <= 1 ? Ui.Bad : Ui.Muted;
            _strikePips.Clear();
            float pip = allowed > 8 ? 38 : 52;
            for (int i = 0; i < allowed; i++)
            {
                var s = Kit.ImageWidth("striker", pip);
                s.style.marginRight = 4;
                if (i >= left) s.style.opacity = 0.22f;
                _strikePips.Add(s);
            }
            _thresholds.Clear();
            var t = _challenge.StarThresholds ?? Array.Empty<int>();
            for (int i = 0; i < t.Length && i < 3; i++)
            {
                // A tier the stage does not set (0) is left out rather than guessed.
                if (t[i] <= 0) continue;
                bool still = used <= t[i];
                var tier = Ui.Row().NoPick();
                tier.style.marginLeft = 16;
                // Three stars for the first tier, two, then one, overlapping like a printed medal.
                for (int k = 0; k < 3 - i; k++)
                {
                    var star = Kit.ImageWidth(still ? "star_on" : "star_empty", 40);
                    if (k > 0) star.style.marginLeft = -14;
                    tier.Add(star);
                }
                var n = Ui.Body($"≤{t[i]}", 27, still ? Ui.Ink : Ui.Dim, semibold: true);
                n.style.marginLeft = 4;
                tier.Add(n);
                _thresholds.Add(tier);
            }
            _goal.text = _challenge.ProgressText ?? "";
        }

        static string StageTitle(string stageId)
        {
            var progress = Progress.Service;
            if (progress != null)
                foreach (var c in progress.Chapters)
                foreach (var s in c.Stages)
                    if (s.Id == stageId) return $"Stage {s.Id} · {s.Name}";
            return $"Stage {stageId}";
        }

        // ---- IMatchHud ------------------------------------------------------------------------

        public void ShowTurn(int player, long remainingMs, bool localTurn)
        {
            _turn = player;
            for (int p = 0; p < _panels.Length; p++)
            {
                bool on = p == player;
                var sp = _panels[p];
                sp.Root.Skin(on ? "hud_panel_active" : "hud_panel", _panels.Length > 2 ? 0.8f : 1f);
                sp.Ring.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                sp.RingTrack.style.display = on && remainingMs >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
                sp.Ring.Fraction = 1;
                sp.Ring.Colour = on && remainingMs < 0 ? Ui.Gold : Ui.Good;
                sp.Root.style.opacity = on ? 1f : 0.82f;
                if (on) Tween.Scale(sp.Face, 0.9f, 1f, 260, Ease.OutBack);
            }
            string who = _session.Seats[player].Name;
            _hint.text = localTurn
                ? "Slide to place · pull back from the striker to shoot"
                : _session.Seats[player].Kind == SeatKind.Computer ? $"{who} is thinking…" : $"{who} is aiming…";
            if (_session is ISpectatorSession) _hint.text = $"Watching · {who} to shoot";
            if (remainingMs >= 0)
            {
                _turnSeconds = Mathf.Max(1, remainingMs / 1000f);
                _turnEndsAtMs = NowMs() + remainingMs;
            }
            else
            {
                _turnEndsAtMs = -1;
            }
        }

        static long NowMs() => (long)(Time.realtimeSinceStartupAsDouble * 1000);

        void TickTimer()
        {
            if (_turnEndsAtMs < 0 || _turn < 0 || _turn >= _panels.Length) return;
            float left = Mathf.Max(0, (_turnEndsAtMs - NowMs()) / 1000f);
            float f = left / _turnSeconds;
            var ring = _panels[_turn].Ring;
            ring.Fraction = f;
            ring.Colour = f > 0.5f ? Color.Lerp(Ui.Accent, Ui.Good, (f - 0.5f) * 2) : Color.Lerp(Ui.Bad, Ui.Accent, f * 2);
        }

        public void ShowScores(GameState s)
        {
            for (int p = 0; p < _panels.Length; p++)
            {
                var sp = _panels[p];
                int value;
                if (s.Config.Mode == Mode.Freestyle)
                {
                    value = s.Scores[p];
                    sp.ScoreSub.text = "pts";
                    sp.Chip.style.display = DisplayStyle.None;
                }
                else
                {
                    int team = s.TeamOf(p);
                    value = s.OwnPocketed(team);
                    sp.ScoreSub.text = "/ 9";
                    sp.Chip.style.display = DisplayStyle.Flex;
                    sp.Chip.Skin(team == 0 ? "coin_white" : "coin_black", 30f / 80f);
                }
                if (sp.ShownScore == int.MinValue) sp.Score.text = value.ToString();
                else if (value != sp.ShownScore)
                {
                    Tween.Count(sp.Score, sp.ShownScore, value, v => v.ToString(), 500);
                    Tween.Scale(sp.Score, 1.4f, 1f, 420, Ease.OutBack);
                }
                sp.ShownScore = value;
            }
            RefreshTray(s);
            RefreshChallenge();
        }

        public void Flash(string text) => _ui.Toast(text, 1.4f);

        /// <summary>
        /// The striker's place (-1..1, left to right as the player sees it) for the slider's
        /// reading (0..1 in its own frame, which a left-handed slider mirrors).
        /// </summary>
        public static float PlaceFromSlider(float value01, bool mirrored) => (mirrored ? 1f - value01 : value01) * 2f - 1f;

        /// <summary>The slider's own reading (0..1) for the striker's place: the inverse of PlaceFromSlider.</summary>
        public static float SliderFromPlace(float normalised, bool mirrored)
        {
            float v = (normalised + 1f) / 2f;
            return mirrored ? 1f - v : v;
        }

        public void ShowPlacement(bool visible, float normalised)
        {
            bool was = _placement.style.display == DisplayStyle.Flex;
            _placement.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _setSlider?.Invoke(SliderFromPlace(normalised, _mirrored));
            if (visible && !was)
            {
                _placement.style.opacity = 0;
                Tween.Fade(_placement, 0, 1, 160);
                Tween.Move(_placement, new Vector2(0, 40), Vector2.zero, 240, Ease.OutCubic);
            }
        }

        void ShowPause()
        {
            var box = Ui.Dialog();
            box.style.width = 820;
            box.style.paddingTop = 120;
            var ribbon = Widgets.Ribbon("PAUSED", "blue", 700, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -66;
            ribbon.style.left = 60;
            box.hierarchy.Add(ribbon);
            Action close = null;
            box.Add(Ui.KitButton("RESUME", () => close(), Ui.Look.Primary, "play_arrow", 150, 52));
            var view = Ui.KitButton(Controller != null && Controller.TopDown ? "Angled view" : "Top view", () =>
            {
                if (Controller != null) Controller.TopDown = !Controller.TopDown;
                close();
            }, Ui.Look.Cream, "visibility", 140, 44);
            view.style.marginTop = 22;
            box.Add(view);
            bool watching = _session is ISpectatorSession;
            if (_session is Net.OnlineSession || watching)
            {
                // A room's match (played or watched): where its voice is heard. Draws nothing
                // unless the room's voice is live with somewhere else to go.
                var output = VoiceUi.OutputMenuButton();
                output.style.marginTop = 22;
                box.Add(output);
            }
            // A watcher has nothing to resign: leaving is going back to the bracket.
            var leave = Ui.KitButton(watching ? StopWatchingLabel : "Leave game", () =>
            {
                close();
                if (watching && SpectatorBack != null)
                {
                    SpectatorBack();
                    return;
                }
                _session?.Resign();
                OnQuit?.Invoke();
            }, watching ? Ui.Look.Cream : Ui.Look.Danger, "logout", 140, 44);
            leave.style.marginTop = 22;
            box.Add(leave);
            close = _ui.Push(box);
        }

        // ---- result --------------------------------------------------------------------------

        void WatchGrants()
        {
            var progress = Progress.Service;
            if (_progress != progress)
            {
                if (_progress != null) _progress.Granted -= OnGranted;
                _progress = progress;
                if (_progress != null) _progress.Granted += OnGranted;
            }
            _grants.Clear();
            _liveGrant = null;
        }

        void OnGranted(Grant g)
        {
            _grants.Add(g);
            _liveGrant?.Invoke(g);
        }

        /// <summary>One beat of the start countdown ("3", "2", "1", "GO!") over the board: it pops in and fades by the end of <paramref name="seconds"/>.</summary>
        public void ShowCountdown(string text, float seconds)
        {
            if (_screen == null) return;
            var label = Ui.Title(text, text.Length > 1 ? 180 : 260, Ui.Gold, shadow: Ui.Hex("#5e2503"));
            label.pickingMode = PickingMode.Ignore;
            label.style.position = Position.Absolute;
            label.style.left = label.style.right = 0;
            label.style.top = new Length(BoardCentre * 100f, LengthUnit.Percent);
            label.style.translate = new Translate(0, new Length(-50, LengthUnit.Percent));
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            _screen.Add(label);
            int ms = Mathf.Max(200, Mathf.RoundToInt(seconds * 1000f));
            Tween.Scale(label, 0.35f, 1f, Mathf.Min(260, ms / 3), Ease.OutBack);
            Tween.Fade(label, 1, 0, ms / 3, Ease.InCubic, ms - ms / 3, () => label.RemoveFromHierarchy());
        }

        public void ShowResult(GameOverInfo info, IMatchSession session)
        {
            _hint.text = "";
            _liveGrant = ResultScreen.Show(_ui, info, session, _grants, OnRematch, OnQuit);
        }
    }
}
