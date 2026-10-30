// Another player's card, from their seat in a room or their face on the
// Friends page: their face and player ID, Report and Block (App Store guideline 1.2: names, avatars and voice are
// other players' content, and the App Store asks for a way to report it and
// to block whoever posts it). Muting for this room stays on the portrait
// (VoiceUi). Blocking is kept on the phone (Services/Blocklist) and ends a
// friendship with them, which stops their room invites.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class MemberCard
    {
        public const string ReportName = "member-card-report";
        public const string BlockName = "member-card-block";

        /// <param name="name">Their real name (for the report), or null when unknown.</param>
        /// <param name="roomCode">The room they were met in, for the report; null elsewhere.</param>
        /// <param name="changed">Called after a block or unblock, so the screen behind redraws its names.</param>
        /// <param name="avatar">The avatar they picked, when the screen behind shows it.</param>
        public static void Show(string publicId, string name, string roomCode, Action changed, string avatar = null)
        {
            if (string.IsNullOrEmpty(publicId)) return;
            var blocks = Blocklist.Shared;
            bool blocked = blocks.IsBlocked(publicId);
            string shown = blocks.Shown(publicId, name ?? "Player");
            var box = PopupPanel.Build("PLAYER", out var content, "blue", 900);
            // A blocked player's picked avatar is hidden with their name.
            var face = Widgets.Portrait(blocked ? Portraits.ForComputer(shown) : Portraits.ForPlayer(shown, avatar), 180, "wood");
            face.style.alignSelf = Align.Center;
            content.Add(face);
            content.Add(Ui.Title(shown, 56, Ui.Ink));
            content.Add(Ui.Body($"Player ID {publicId}", 28, Ui.Gold, semibold: true));

            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var report = Ui.KitButton("Report", () =>
            {
                close?.Invoke();
                Report(publicId, name, roomCode, changed);
            }, Ui.Look.Cream, "flag", 130, 40);
            report.name = ReportName;
            report.style.flexGrow = 1;
            report.style.flexBasis = 0;
            buttons.Add(report);
            var block = Ui.KitButton(blocked ? "Unblock" : "Block", () =>
            {
                close?.Invoke();
                if (blocked) Unblock(publicId, changed);
                else ConfirmBlock(publicId, shown, changed);
            }, blocked ? Ui.Look.Cream : Ui.Look.Danger, "block", 130, 40);
            block.name = BlockName;
            block.style.flexGrow = 1;
            block.style.flexBasis = 0;
            block.style.marginLeft = 20;
            buttons.Add(block);
            content.Add(buttons);
            close = PopupPanel.Open(box);
        }

        /// <summary>The report form: what it is about, the player's own words, and whether to block them too.</summary>
        public static void Report(string publicId, string name, string roomCode, Action changed)
        {
            var box = PopupPanel.Build("REPORT PLAYER", out var content, "red", 940);
            var who = Ui.Body($"About {Blocklist.Shared.Shown(publicId, name ?? "this player")}", 32, Ui.Ink, semibold: true);
            who.style.marginBottom = 18;
            content.Add(who);
            int reason = 0;
            content.Add(Ui.Segmented(PlayerReport.ReasonNames, 0, i => reason = i, 100, 32));
            var field = new TextField { multiline = true, maxLength = PlayerReport.MaxDetails };
            field.style.marginTop = 26;
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 32;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.color = Ui.Ink;
                input.style.backgroundColor = Color.clear;
                input.style.height = 220;
                input.style.unityTextAlign = TextAnchor.UpperLeft;
                input.style.whiteSpace = WhiteSpace.Normal;
                input.Pad(20, 24);
                input.Skin("well", 0.92f);
            }
            content.Add(field);
            var hint = Ui.Body("What happened? (optional)", 28, Ui.Dim);
            hint.style.marginTop = 8;
            content.Add(hint);

            bool alsoBlock = !Blocklist.Shared.IsBlocked(publicId);
            if (alsoBlock)
            {
                var row = Ui.Row();
                row.style.marginTop = 24;
                row.style.alignItems = Align.Center;
                row.Add(Ui.Body("Also block this player", 30, Ui.Ink, semibold: true, align: TextAnchor.MiddleLeft).Grow());
                row.Add(Ui.Toggle(true, v => alsoBlock = v));
                content.Add(row);
            }

            Action close = null;
            var send = Ui.KitButton("SEND", () =>
            {
                close?.Invoke();
                Send(publicId, name, PlayerReport.Reasons[reason], field.value, roomCode, alsoBlock, changed).Forget("member.report");
            }, Ui.Look.Primary, "arrow_forward", 150, 50);
            send.style.marginTop = 34;
            content.Add(send);
            close = PopupPanel.Open(box);
        }

        static async Awaitable Send(string publicId, string name, string reason, string details, string roomCode, bool alsoBlock, Action changed)
        {
            // Blocking does not wait for the report: it is the player's protection, and works offline.
            if (alsoBlock) Block(publicId, changed);
            try
            {
                await PlayerReport.Send(publicId, name, reason, details, roomCode);
                App.Instance?.Ui.Toast("Thanks. We'll look into it.");
            }
            catch (ApiException e)
            {
                App.Instance?.Ui.Toast(e.Code == "too_many_reports" ? "We already have your reports from today" : "Couldn't send it. Check your connection");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[carrom] player report: " + e.Message);
                App.Instance?.Ui.Toast("Couldn't send it. Check your connection");
            }
        }

        static void ConfirmBlock(string publicId, string shown, Action changed)
        {
            var box = PopupPanel.Build("BLOCK PLAYER?", out var content, "red", 900);
            var line = Ui.Body($"You won't hear {shown} in voice chat or see their name, and they can't invite you to rooms.", 30, Ui.Ink);
            line.style.whiteSpace = WhiteSpace.Normal;
            content.Add(line);
            Action close = null;
            var buttons = Ui.Row();
            buttons.style.marginTop = 36;
            var block = Ui.KitButton("Block", () =>
            {
                close?.Invoke();
                Block(publicId, changed);
                App.Instance?.Ui.Toast("Blocked");
            }, Ui.Look.Danger, "block", 130, 40);
            block.style.flexGrow = 1;
            block.style.flexBasis = 0;
            buttons.Add(block);
            var keep = Ui.KitButton("Cancel", () => close?.Invoke(), Ui.Look.Primary, "close", 130, 44);
            keep.style.flexGrow = 1.4f;
            keep.style.flexBasis = 0;
            keep.style.marginLeft = 20;
            buttons.Add(keep);
            content.Add(buttons);
            close = PopupPanel.Open(box);
        }

        /// <summary>Blocks on this phone at once (voice and names follow), and ends any friendship on the server.</summary>
        public static void Block(string publicId, Action changed)
        {
            Blocklist.Shared.Block(publicId);
            changed?.Invoke();
            Unfriend(publicId).Forget("member.unfriend");
        }

        static void Unblock(string publicId, Action changed)
        {
            Blocklist.Shared.Unblock(publicId);
            changed?.Invoke();
            App.Instance?.Ui.Toast("Unblocked");
        }

        /// <summary>
        /// Ends a friendship on the server, quietly. The Friends page calls it again for a
        /// blocked player it still finds there (the block was made offline, or this failed).
        /// </summary>
        public static async Awaitable Unfriend(string publicId)
        {
            if (!Session.Shared.IsSignedIn && !Session.Shared.HasStoredSession) return;
            try
            {
                await SocialApi.Shared.Remove(publicId);
            }
            catch (Exception)
            {
                // Not friends (or offline): nothing to end, or the Friends page tries again.
            }
        }
    }
}
