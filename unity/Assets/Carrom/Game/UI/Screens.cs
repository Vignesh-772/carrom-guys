// The entry points App calls for home, setup and settings. The screens
// themselves live in HomeScreen, SetupSheet and friends; everything here works
// with no account and no network.
using System;
using System.Collections.Generic;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.Services.Online;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class Screens
    {
        static HomeScreen.Actions _home;

        public static VisualElement Home(Action vsComputer, Action passAndPlay, Action online, Action shop, Action settings)
        {
            _home = new HomeScreen.Actions { VsComputer = vsComputer, PassAndPlay = passAndPlay, Online = online, Shop = shop, Settings = settings };
            return HomeScreen.Build(_home);
        }

        /// <summary>A still copy of the lobby to sit behind sheets opened from it.</summary>
        static VisualElement LobbyBehind() => _home == null ? null : HomeScreen.Build(_home);

        public sealed class SetupChoice
        {
            public Mode Mode = Mode.Freestyle;
            public int Players = 2;
            /// <summary>Computer strength, 1–10.</summary>
            public int Level = Settings.LastLevel;
        }

        /// <summary>Mode, player count and (against the computer) strength.</summary>
        public static VisualElement Setup(bool vsComputer, Action<SetupChoice> start, Action back) =>
            SetupSheet.Build(vsComputer, start, back, LobbyBehind());

        public static string Describe(Mode mode) => mode switch
        {
            Mode.Freestyle => "Pocket any coin. White 20, black 10, queen 50 once covered. First to 160.",
            Mode.Classic => "Pocket your own colour. The queen must be covered, and only after your first coin.",
            _ => "Pocket your colour, then cover the queen. Relaxed classic rules.",
        };

        static readonly System.Random NameDraw = new System.Random();

        /// <summary>One game's computer opponents' names, drawn from Remote Config's list (ClientConfig.DrawComputerNames).</summary>
        public static IReadOnlyList<string> ComputerNames(SetupChoice c) =>
            ClientConfig.Current.DrawComputerNames(Math.Max(0, c.Players - 1), Settings.PlayerName, NameDraw);

        /// <summary>
        /// The seats of a local game. Against the computer, <paramref name="computerNames"/> names its
        /// seats in order (a rematch passes the first game's, so the opponents stay who they were);
        /// without them a fresh set is drawn.
        /// </summary>
        public static SeatInfo[] Seats(SetupChoice c, bool vsComputer, IReadOnlyList<string> computerNames = null)
        {
            var seats = new SeatInfo[c.Players];
            string[] names = { Settings.PlayerName, "Player 2", "Player 3", "Player 4" };
            var bots = vsComputer ? computerNames ?? ComputerNames(c) : null;
            if (bots != null && bots.Count == 0) bots = ClientConfig.Defaults.ComputerNames;
            for (int p = 0; p < c.Players; p++)
            {
                if (!vsComputer)
                {
                    seats[p] = new SeatInfo { Name = names[p], Kind = SeatKind.Local };
                    continue;
                }
                // Against the computer the human is player 0; in 4-player Classic
                // the partner (player 2) is a computer too. The HUD shows the strength.
                seats[p] = p == 0
                    ? new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local }
                    : new SeatInfo { Name = bots[(p - 1) % bots.Count], Kind = SeatKind.Computer, Level = c.Level };
            }
            return seats;
        }

        /// <summary>
        /// The settings sheet alone, for UiRoot.Push over whatever screen is showing. It used to
        /// be a whole screen that rebuilt the lobby behind it (and the lobby again on close),
        /// which re-rendered home every time the gear was tapped.
        /// </summary>
        /// <summary>The settings row that turns telemetry off (PlatformRules.UsageSharing: not on iOS).</summary>
        public const string ShareUsageLabel = "Share usage and crash data";

        public static VisualElement SettingsSheet(Action back, Action onQualityChanged, Action account = null)
        {
            var sheet = Ui.Sheet();
            sheet.style.paddingTop = 110;
            var ribbon = Widgets.Ribbon("SETTINGS", "blue", 700, 60);
            ribbon.style.position = Position.Absolute;
            ribbon.style.top = -76;
            ribbon.style.left = new Length(50, LengthUnit.Percent);
            ribbon.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            sheet.hierarchy.Add(ribbon);

            sheet.Add(Toggle("volume_up", "Sound", Settings.Sound, v => Settings.Sound = v));
            sheet.Add(Toggle("vibration", "Vibration", Settings.Haptics, v => Settings.Haptics = v));
            sheet.Add(Toggle("my_location", "Aim guide", Settings.AimGuide, v => Settings.AimGuide = v));
            sheet.Add(Toggle("swap_horiz", "Left-handed slider", Settings.LeftHanded, v => Settings.LeftHanded = v));

            sheet.Add(Section("GRAPHICS"));
            var levels = (Quality[])Enum.GetValues(typeof(Quality));
            // Auto says what it picked for this phone, so a player on Low knows why the table looks plainer.
            var auto = DeviceTier.Resolve(Quality.Auto, QualityTier.Detected, QualityTier.Cap);
            var names = Array.ConvertAll(levels, q => DeviceTier.Label(q, auto));
            sheet.Add(Ui.Segmented(names, Math.Max(0, Array.IndexOf(levels, Settings.Quality)), i =>
            {
                Settings.Quality = levels[i];
                onQualityChanged?.Invoke();
            }, 120, 32));

            sheet.Add(Section("HELP AND LEGAL"));
            if (PlatformRules.Teasers) sheet.Add(LinkRow("language", "Language", "English", () => App.Instance?.Ui.Toast("More languages are on the way")));
            sheet.Add(LinkRow("support_agent", "Help and support", null, () => { back(); HelpScreen.Show(); }));
            sheet.Add(LinkRow("flag", "Report a problem", null, () => { back(); HelpScreen.Report(); }));
            // On unless the player turns it off (owner, 21 October 2026); off sends nothing at all.
            // One row and no note: the sheet does not scroll, so every row costs height on a
            // short phone; the privacy policy just below says what is sent.
            if (PlatformRules.UsageSharing)
                sheet.Add(Toggle("bar_chart", ShareUsageLabel, Settings.ShareUsage, v =>
                {
                    Settings.ShareUsage = v;
                    TelemetryHooks.ApplyConsent();
                }));
            sheet.Add(LinkRow("privacy_tip", "Privacy policy", null, () => Links.Open(ClientConfig.Current.PrivacyUrl)));
            // Google's form for the consent given for ads, where the law asks for one (the privacy
            // policy promises it here). Known once ads have asked Google this session or before.
            if (RewardedAds.Shared.PrivacyOptionsRequired)
                sheet.Add(LinkRow("shield", "Privacy choices", null, () => RewardedAds.Shared.ShowPrivacyOptions().Forget("settings.ad_privacy")));
            sheet.Add(LinkRow("gavel", "Terms of service", null, () => Links.Open(ClientConfig.Current.TermsUrl)));

            // The developers' server field: hidden from players, shown by seven taps on the
            // version (on iOS only in a development build: PlatformRules), or while an override
            // is set, so nobody forgets they are on one.
            var dev = Ui.Column();
            dev.Add(Section("SERVER (DEVELOPERS)"));
            var server = new TextField { value = Settings.ServerOverride };
            server.style.fontSize = 32;
            server.style.color = Ui.Ink;
            server.style.marginLeft = server.style.marginRight = 0;
            var input = server.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.color = Ui.Ink;
                input.style.backgroundColor = Color.clear;
                input.style.height = 96;
                input.Pad(0, 30);
                input.Skin("well", 0.92f);
                input.style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            server.RegisterValueChangedCallback(e => Settings.ServerOverride = e.newValue.Trim());
            dev.Add(server);
            var hint = Ui.Body(PlatformRules.Ios
                ? "e.g. http://192.168.1.20:8080, a laptop on the same Wi-Fi. Empty = production."
                : "e.g. http://10.0.2.2:8080 from the Android emulator. Empty = production.", 28, Ui.Dim);
            hint.style.marginTop = 8;
            dev.Add(hint);
            // A development build sends crash reports (keyed dev_build) but no analytics unless
            // asked, so testers' taps stay out of the players' numbers.
            if (Debug.isDebugBuild && PlatformRules.UsageSharing)
                dev.Add(Toggle("bar_chart", "Analytics from this build", Settings.DevAnalytics, v =>
                {
                    Settings.DevAnalytics = v;
                    TelemetryHooks.ApplyConsent();
                }));
            dev.style.display = string.IsNullOrEmpty(Settings.ServerOverride) ? DisplayStyle.None : DisplayStyle.Flex;
            sheet.Add(dev);

            var row = Ui.Row();
            row.style.marginTop = 40;
            if (account != null)
            {
                var acc = Ui.KitButton("Account", account, Ui.Look.Cream, "person", 140, 44);
                acc.style.flexGrow = 1;
                acc.style.flexBasis = 0;
                acc.style.marginRight = 20;
                row.Add(acc);
            }
            var done = Ui.KitButton("DONE", back, Ui.Look.Primary, "check", 140, 48);
            done.style.flexGrow = 1;
            done.style.flexBasis = 0;
            row.Add(done);
            sheet.Add(row);
            var version = Ui.Body($"Version {Application.version}", 28, Ui.Dim);
            version.style.marginTop = 20;
            version.pickingMode = PickingMode.Position;
            int taps = 0;
            version.RegisterCallback<ClickEvent>(_ =>
            {
                if (++taps < 7 || !PlatformRules.DeveloperServer(Debug.isDebugBuild)) return;
                dev.style.display = DisplayStyle.Flex;
            });
            sheet.Add(version);
            return sheet;
        }

        /// <summary>A settings row that goes somewhere: icon, label, an optional value, and a chevron.</summary>
        static VisualElement LinkRow(string icon, string label, string value, Action go)
        {
            var row = new TapButton(() =>
            {
                Feedback.Tap();
                go?.Invoke();
            });
            CareerMap.ResetButton(row);
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 120;
            row.style.paddingLeft = row.style.paddingRight = 0;
            row.style.borderBottomWidth = 2;
            row.style.borderBottomColor = new Color(0, 0, 0, 0.25f);
            row.Add(Ui.Icon(icon, 52, Ui.Gold));
            var text = Ui.Body(label, 38, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
            text.style.marginLeft = 26;
            row.Add(text);
            if (value != null)
            {
                var v = Ui.Body(value, 34, Ui.Muted, semibold: true);
                v.style.marginRight = 8;
                row.Add(v);
            }
            row.Add(Ui.Icon("chevron_right", 56, Ui.Dim));
            Tween.Pressable(row, 0.98f);
            return row;
        }

        static VisualElement Toggle(string icon, string label, bool on, Action<bool> set)
        {
            var row = Ui.Row();
            row.style.height = 120;
            row.style.borderBottomWidth = 2;
            row.style.borderBottomColor = new Color(0, 0, 0, 0.25f);
            row.Add(Ui.Icon(icon, 52, Ui.Gold));
            var text = Ui.Body(label, 38, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
            text.style.marginLeft = 26;
            row.Add(text);
            row.Add(Ui.Toggle(on, set));
            return row;
        }

        static Label Section(string text)
        {
            var l = Ui.Body(text, 28, Ui.Gold, semibold: true, align: TextAnchor.MiddleLeft);
            l.style.letterSpacing = 3;
            l.style.marginTop = 34;
            l.style.marginBottom = 14;
            return l;
        }
    }

    /// <summary>Pages outside the game. The addresses are ClientConfig's (Remote Config).</summary>
    public static class Links
    {
        public static void Open(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                App.Instance?.Ui.Toast("This page opens from the store listing for now");
                return;
            }
            Application.OpenURL(url);
        }
    }
}
