// Help & support: a few answers, and "Report a problem", which goes to the server
// (POST /support/reports) for the admin dashboard.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class HelpScreen
    {
        /// <summary>What a friendly room pays, which is nothing (docs/api.md, Online matches).</summary>
        public const string FriendlyRoomsAnswer =
            "No. Rooms are friendly matches, just for fun: no XP, coins, missions or rating. The room keeps its own scoreboard.";

        /// <summary>
        /// The answers, built when Help opens: the room-card numbers come from the server's
        /// config (or its defaults offline), so Help never describes a rule the server
        /// stopped playing.
        /// </summary>
        public static (string q, string a)[] Faq(AppConfig config) =>
            Faq(config, PlayGames.Shared.Available, AppleSignIn.Shared.Available && config.TakesProvider(Session.AppleProvider));

        /// <summary>The answers, naming Play Games only where this phone has it (never on an iPhone).</summary>
        public static (string q, string a)[] Faq(AppConfig config, bool playGamesHere) => Faq(config, playGamesHere, appleHere: false);

        /// <summary>
        /// The answers, naming Play Games only where this phone has it (never on an iPhone) and Apple
        /// only where this phone can sign in with it; link codes only where the server has them.
        /// </summary>
        public static (string q, string a)[] Faq(AppConfig config, bool playGamesHere, bool appleHere)
        {
            var cards = config.RoomCards;
            string howToGet = (cards.WelcomeSentence() + " " + cards.RefillSentence()).Trim();
            string keep = playGamesHere
                ? "Progress is saved on our server. Sign in with Play Games to keep it when you change phones."
                : appleHere
                    ? "Progress is saved on our server. Sign in with Apple to keep it when you change iPhones or reinstall."
                    : "Progress is saved on our server, for the account on this phone. Keep the game installed to keep it.";
            var faq = new System.Collections.Generic.List<(string, string)>
            {
                ("How do I get room cards?", howToGet),
                ("Rooms are free?", "Opening a room with friends is free. A match uses one room card when it starts."),
                ("Will I lose my progress?", keep),
            };
            if (config.LinkCodes)
                faq.Add(("Can I play on another phone too?",
                    "Yes. On the phone you play on, open Settings, then Account, then Link another device. Type the code it shows on the other phone, under I have a link code."));
            faq.Add(("Can I play offline?", "Yes: the career, training and games against the computer all work offline and sync later."));
            faq.Add(("Do room games earn XP?", FriendlyRoomsAnswer));
            return faq.ToArray();
        }

        public static void Show()
        {
            var box = PopupPanel.Build("HELP & SUPPORT", out var content, "blue", 940);
            foreach (var (q, a) in Faq(AppConfig.Current))
            {
                var title = Ui.Body(q, 34, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft);
                title.style.whiteSpace = WhiteSpace.Normal;
                title.style.marginTop = 22;
                content.Add(title);
                var answer = Ui.Body(a, 30, Ui.Muted, align: TextAnchor.MiddleLeft);
                answer.style.whiteSpace = WhiteSpace.Normal;
                answer.style.marginTop = 6;
                content.Add(answer);
            }
            Action close = null;
            var report = Ui.KitButton("REPORT A PROBLEM", () => { close?.Invoke(); Report(); }, Ui.Look.Primary, "flag", 150, 50);
            report.style.marginTop = 40;
            content.Add(report);
            close = PopupPanel.Open(box, screen: "help");
        }

        static readonly string[] Categories = { "bug", "account", "player", "other" };
        static readonly string[] CategoryNames = { "Bug", "Account", "Player", "Other" };

        public static void Report()
        {
            var box = PopupPanel.Build("REPORT A PROBLEM", out var content, "red", 940);
            int category = 0;
            content.Add(Ui.Segmented(CategoryNames, 0, i => category = i, 100, 32));
            var field = new TextField { multiline = true, maxLength = 2000 };
            field.style.marginTop = 26;
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 32;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.color = Ui.Ink;
                input.style.backgroundColor = Color.clear;
                input.style.height = 300;
                input.style.unityTextAlign = TextAnchor.UpperLeft;
                input.style.whiteSpace = WhiteSpace.Normal;
                input.Pad(20, 24);
                input.Skin("well", 0.92f);
            }
            content.Add(field);
            var hint = Ui.Body("What happened, and what did you expect?", 28, Ui.Dim);
            hint.style.marginTop = 8;
            content.Add(hint);

            bool attach = true;
            var row = Ui.Row();
            row.style.marginTop = 24;
            row.style.alignItems = Align.Center;
            var label = Ui.Body("Include the game's recent log", 30, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow();
            row.Add(label);
            row.Add(Ui.Toggle(true, v => attach = v));
            content.Add(row);

            Action close = null;
            var send = Ui.KitButton("SEND", () =>
            {
                string message = field.value?.Trim() ?? "";
                if (message.Length == 0)
                {
                    App.Instance?.Ui.Toast("Tell us what happened first");
                    return;
                }
                close?.Invoke();
                Send(Categories[category], message, attach ? LogTail.Text() : null).Forget("help.send");
            }, Ui.Look.Primary, "arrow_forward", 150, 50);
            send.style.marginTop = 34;
            content.Add(send);
            close = PopupPanel.Open(box, screen: "report_problem");
        }

        static async Awaitable Send(string category, string message, string log)
        {
            var body = new JObject
            {
                ["category"] = category,
                ["message"] = message,
                ["app_version"] = Application.version,
                ["device"] = SystemInfo.deviceModel,
            };
            if (!string.IsNullOrEmpty(log)) body["log"] = log;
            try
            {
                await Session.Shared.Authed("POST", "/support/reports", body);
                App.Instance?.Ui.Toast("Thanks! We got your report");
                Reported(category, log, "sent");
            }
            catch (ApiException e)
            {
                App.Instance?.Ui.Toast(e.Code == "too_many_reports" ? "We already have your reports from today" : "Couldn't send it. Check your connection");
                Reported(category, log, e.Code);
            }
        }

        // The report's own words stay on the server; analytics only counts them, and the
        // breadcrumb ties this phone's next crash report to the complaint.
        static void Reported(string category, string log, string result)
        {
            Analytics.Event(EventNames.ReportProblem, ("category", category), ("with_log", log != null), ("result", result));
            Crash.Log($"report a problem ({category}): {result}");
        }
    }
}
