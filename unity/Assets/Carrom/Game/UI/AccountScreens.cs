// The account's popups for link codes, Sign in with Apple and a deletion made
// on another phone (docs/api.md, Accounts). The rules live in Net/AccountLink,
// Net/AppleAccount and Net/Session; these only ask and show. The views are
// built from plain data (CodeView, ConfirmView) so their look can be tested
// without a server.
//
// Words: nothing on an iPhone names Play Games, Google or Android, and the
// server's own messages are never shown.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class AccountScreens
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            var apple = AppleAccount.Shared;
            apple.AskAge = async () => App.Instance == null ? null : await OnlineScreens.AskAgeBracket(App.Instance);
            apple.AskSwitch = () => OnlineScreens.AskSwitch("SIGN IN WITH APPLE", "This Apple ID already has a Carrom profile. Switch to it?", "apple-switch");
            apple.AskKeep = AskKeepDeleted;
            apple.Tell = text => App.Instance?.Ui.Toast(text);
            PlayGamesAccount.Shared.AskKeep = AskKeepDeleted;
        }

        // ---- a new install's first sign-in ------------------------------------------------------

        public enum WayIn
        {
            /// <summary>A new player: the age gate, then a new account.</summary>
            New,
            Apple,
            LinkCode,
        }

        /// <summary>Whether a new install's first sign-in has more to offer than starting fresh.</summary>
        public static bool OffersAnotherWayIn => AccountLink.Offered || AppleAccount.Shared.Offered;

        /// <summary>
        /// "Played before?": before the age gate makes a new account, a player who has one can bring
        /// it here instead. Null when the popup was closed.
        /// </summary>
        public static async Awaitable<WayIn?> AskWayIn()
        {
            var done = new AwaitableCompletionSource<WayIn?>();
            var box = PopupPanel.Build("WELCOME", out var content, "blue", 900);
            content.Add(Ui.Title("Played before?", 56, Ui.Ink));
            content.Add(Wrapped(Ui.Body("Bring your coins and progress to this phone, or start fresh.", 30, Ui.Muted), 6));
            Action close = null;
            void Pick(WayIn way)
            {
                done.TrySetResult(way);
                close?.Invoke();
            }
            if (AppleAccount.Shared.Offered)
            {
                var apple = AppleButton.Build(() => Pick(WayIn.Apple), 130);
                apple.style.marginTop = 30;
                content.Add(apple);
            }
            if (AccountLink.Offered)
            {
                var code = Ui.KitButton("I have a link code", () => Pick(WayIn.LinkCode), Ui.Look.Secondary, "lock_open", 130, 40);
                code.name = "way-in-link-code";
                code.style.marginTop = 24;
                content.Add(code);
            }
            var fresh = Ui.KitButton("I'm new here", () => Pick(WayIn.New), Ui.Look.Primary, "arrow_forward", 140, 44);
            fresh.name = "way-in-new";
            fresh.style.marginTop = 24;
            content.Add(fresh);
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(null));
            return await done.Awaitable;
        }

        // ---- an account deleted on another phone ------------------------------------------------

        /// <summary>
        /// The account this phone signs in to is waiting to be deleted (from this phone or another).
        /// True keeps it ("Keep my account"), false lets it go, null closes without either.
        /// </summary>
        public static async Awaitable<bool?> AskKeepDeleted(DeletedAccount account)
        {
            var done = new AwaitableCompletionSource<bool?>();
            var box = PopupPanel.Build("ACCOUNT", out var content, "red", 900);
            content.Add(Ui.Title("Keep your account?", 56, Ui.Ink));
            content.Add(Wrapped(Ui.Body(AccountWords.Deleted(account, DateTime.UtcNow), 32, Ui.Ink), 10));
            content.Add(Wrapped(Ui.Body("Keep it to play on with everything you have, or let it go.", 28, Ui.Muted), 10));
            Action close = null;
            void Pick(bool keep)
            {
                done.TrySetResult(keep);
                close?.Invoke();
            }
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var letGo = Ui.KitButton("Let it go", () => Pick(false), Ui.Look.Cream, null, 130, 40);
            letGo.name = "deleted-let-go";
            letGo.style.flexGrow = 1;
            letGo.style.flexBasis = 0;
            buttons.Add(letGo);
            var keepIt = Ui.KitButton("Keep my account", () => Pick(true), Ui.Look.Primary, "check", 130, 40);
            keepIt.name = "deleted-keep";
            keepIt.style.flexGrow = 1.4f;
            keepIt.style.flexBasis = 0;
            keepIt.style.marginLeft = 20;
            buttons.Add(keepIt);
            content.Add(buttons);
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(null));
            return await done.Awaitable;
        }

        // ---- Sign in with Apple -----------------------------------------------------------------

        /// <summary>The account popup's and the profile's "Sign in with Apple".</summary>
        public static Awaitable<bool> SignInWithApple() => AppleAccount.Shared.SignInFromButton();

        /// <summary>
        /// After a link code brought an account to this iPhone: Sign in with Apple links it, so a
        /// reinstall keeps it. The redeem never shows Apple's sheet by itself.
        /// </summary>
        static async Awaitable OfferApple()
        {
            var done = new AwaitableCompletionSource<bool>();
            var box = PopupPanel.Build("KEEP IT HERE", out var content, "blue", 900);
            content.Add(Ui.Title("Keep this account on this iPhone", 50, Ui.Ink));
            content.Add(Wrapped(Ui.Body("Sign in with Apple and you'll get it back even if you delete the game.", 30, Ui.Muted), 10));
            Action close = null;
            var apple = AppleButton.Build(() =>
            {
                done.TrySetResult(true);
                close?.Invoke();
            }, 130);
            apple.style.marginTop = 30;
            content.Add(apple);
            var later = Ui.KitButton("Not now", () => close?.Invoke(), Ui.Look.Cream, null, 120, 38);
            later.style.marginTop = 20;
            content.Add(later);
            close = PopupPanel.Open(box, onClose: () => done.TrySetResult(false));
            if (await done.Awaitable) await AppleAccount.Shared.SignInFromButton();
        }

        // ---- Link another device: the phone that has the account --------------------------------

        /// <summary>
        /// Makes a code and shows it until it is used, expires or the popup closes; closing cancels
        /// a code that was not used.
        /// </summary>
        public static void ShowLinkCode(App app)
        {
            var show = new LinkCodeShow(AccountLink.Shared);
            var box = PopupPanel.Build("LINK A DEVICE", out var content, "blue", 900);
            var view = new VisualElement();
            content.Add(view);
            void Render()
            {
                view.Clear();
                view.Add(CodeView(show.State, show.Code, show.SecondsLeft, show.Message,
                    copy: () =>
                    {
                        GUIUtility.systemCopyBuffer = show.Code ?? "";
                        app.Ui.Toast("Code copied");
                    },
                    share: () => OnlineScreens.ShareText($"My Carrom Guys link code: {LinkCode.Grouped(show.Code)} (it works for 10 minutes)", "Link code", "Code copied"),
                    cancel: () => show.CancelCode().Forget("account.link_code_cancel"),
                    again: () => show.Start(Time.realtimeSinceStartupAsDouble).Forget("account.link_code_again")));
            }
            show.Changed += () =>
            {
                // The countdown's second changed, or the phase did: only the phase rebuilds the view.
                var countdown = view.Q<Label>("link-code-countdown");
                if (countdown != null && show.State == LinkCodeShow.Phase.Live && view.Q<Label>("link-code")?.text == LinkCode.Grouped(show.Code))
                    countdown.text = "Expires in " + LinkCode.Countdown(show.SecondsLeft);
                else Render();
            };
            Render();
            PopupPanel.Open(box, onClose: () => show.Close().Forget("account.link_code_close"));
            box.schedule.Execute(() => show.Tick(Time.realtimeSinceStartupAsDouble)).Every(250).Until(() => box.panel == null);
            show.Start(Time.realtimeSinceStartupAsDouble).Forget("account.link_code_start");
        }

        /// <summary>The code popup's body for one moment of a code's life.</summary>
        public static VisualElement CodeView(LinkCodeShow.Phase phase, string code, double secondsLeft, string message,
                                             Action copy = null, Action share = null, Action cancel = null, Action again = null)
        {
            var column = Ui.Column();
            column.style.alignItems = Align.Stretch;
            if (phase == LinkCodeShow.Phase.Making || phase == LinkCodeShow.Phase.Live)
            {
                column.Add(Wrapped(Ui.Body("On your other phone, open Settings, then Account, then I have a link code, and type:", 30, Ui.Ink), 0));
                var shown = Ui.Title(phase == LinkCodeShow.Phase.Live ? LinkCode.Grouped(code) : "…", 120, Ui.Gold);
                shown.name = "link-code";
                shown.style.letterSpacing = 14;
                shown.style.marginTop = 20;
                column.Add(shown);
                var countdown = Ui.Body(phase == LinkCodeShow.Phase.Live ? "Expires in " + LinkCode.Countdown(secondsLeft) : "Making a code…", 30, Ui.Muted, semibold: true);
                countdown.name = "link-code-countdown";
                column.Add(countdown);
                column.Add(Wrapped(Ui.Body("Anyone with this code can sign in as you. Only type it on your own phone.", 26, Ui.Dim), 18));
                if (phase == LinkCodeShow.Phase.Live)
                {
                    var row = Ui.Row();
                    row.style.marginTop = 28;
                    var copyButton = Ui.KitButton("Copy", copy, Ui.Look.Cream, "content_copy", 120, 38);
                    copyButton.name = "link-code-copy";
                    copyButton.style.flexGrow = 1;
                    copyButton.style.flexBasis = 0;
                    row.Add(copyButton);
                    var shareButton = Ui.KitButton("Share", share, Ui.Look.Secondary, PlatformRules.Ios ? "ios_share" : "share", 120, 38);
                    shareButton.name = "link-code-share";
                    shareButton.style.flexGrow = 1;
                    shareButton.style.flexBasis = 0;
                    shareButton.style.marginLeft = 20;
                    row.Add(shareButton);
                    column.Add(row);
                    var cancelButton = Ui.KitButton("Cancel code", cancel, Ui.Look.Cream, "close", 120, 38);
                    cancelButton.name = "link-code-cancel";
                    cancelButton.style.marginTop = 20;
                    column.Add(cancelButton);
                }
                return column;
            }
            var title = phase == LinkCodeShow.Phase.Used ? "Linked!" : phase == LinkCodeShow.Phase.Failed ? "No code" : "Code ended";
            column.Add(Ui.Title(title, 60, phase == LinkCodeShow.Phase.Used ? Ui.Good : Ui.Ink));
            var said = Wrapped(Ui.Body(message ?? "", 32, Ui.Ink), 10);
            said.name = "link-code-message";
            column.Add(said);
            if (phase != LinkCodeShow.Phase.Used)
            {
                var newCode = Ui.KitButton("New code", again, Ui.Look.Primary, "refresh", 130, 40);
                newCode.name = "link-code-new";
                newCode.style.marginTop = 30;
                column.Add(newCode);
            }
            return column;
        }

        // ---- I have a link code: the other phone ------------------------------------------------

        /// <summary>
        /// The player types a code; the phone signs in to the code's account once they confirm. True
        /// when this phone switched. <paramref name="leaveOnline"/> closes online play first (the
        /// account popup's entry: a socket open as the old account must not stay).
        /// </summary>
        public static async Awaitable<bool> EnterLinkCode(App app, bool leaveOnline = false)
        {
            var entry = await AskCode();
            if (entry == null) return false;
            var (code, check) = entry.Value;
            LinkAccount leaving = check.LeaveBehindRequired ? check.Current : null;
            while (true)
            {
                if (!await Confirm(check.Account, leaving)) return false;
                try
                {
                    var result = await AccountLink.Shared.Redeem(code, leaving);
                    if (leaveOnline) OnlineScreens.Leave(app);
                    app.Ui.Toast($"Signed in as {Session.Shared.User?.Name ?? check.Account.Name}");
                    if (PlatformRules.Ios && AppleAccount.Shared.Offer && !result.Attached.Contains(Session.AppleProvider)) await OfferApple();
                    return true;
                }
                catch (ApiException e) when (e.Code == ErrorCodes.LeaveBehindRequired && leaving == null)
                {
                    // The phone's account gained progress since the check: say what stays behind, and ask again.
                    leaving = LinkAccount.From(e.Body?["current"]) ?? check.Current;
                    if (leaving == null)
                    {
                        app.Ui.Toast(AccountLink.Generic);
                        return false;
                    }
                }
                catch (Exception e)
                {
                    app.Ui.Toast(AccountLink.Says(e));
                    return false;
                }
            }
        }

        /// <summary>The code entry, which checks the code before it closes. Null when closed.</summary>
        static async Awaitable<(string code, LinkCodeCheck check)?> AskCode()
        {
            var done = new AwaitableCompletionSource<(string, LinkCodeCheck)?>();
            var box = PopupPanel.Build("LINK CODE", out var content, "blue", 900);
            content.Add(Wrapped(Ui.Body("Type the code your other phone shows under Account, Link another device.", 30, Ui.Muted), 0));
            var field = new TextField { maxLength = LinkCode.Length + 1, name = "link-code-field" };
            field.keyboardType = TouchScreenKeyboardType.ASCIICapable;
            field.autoCorrection = false;
            field.style.marginTop = 26;
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 76;
            field.style.unityFontDefinition = Fonts.Title;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = Color.clear;
                input.style.color = Ui.Gold;
                input.style.unityTextAlign = TextAnchor.MiddleCenter;
                input.style.height = 150;
                input.style.borderLeftWidth = input.style.borderRightWidth = input.style.borderTopWidth = input.style.borderBottomWidth = 0;
                input.style.letterSpacing = 14;
                input.Skin("well");
            }
            content.Add(field);
            var said = Wrapped(Ui.Body("", 28, Ui.Bad, semibold: true), 14);
            said.name = "link-code-error";
            content.Add(said);
            void Put(string typed)
            {
                string shown = LinkCode.Grouped(LinkCode.Clean(typed));
                if (shown != field.value) field.SetValueWithoutNotify(shown);
                field.cursorIndex = field.selectIndex = shown.Length;
                said.text = "";
            }
            field.RegisterValueChangedCallback(e => Put(e.newValue));
            var row = Ui.Row();
            row.style.marginTop = 26;
            var paste = Ui.KitButton("Paste", () => Put(GUIUtility.systemCopyBuffer), Ui.Look.Cream, "content_copy", 130, 40);
            paste.name = "link-code-paste";
            paste.style.flexGrow = 1;
            paste.style.flexBasis = 0;
            row.Add(paste);
            Button go = null;
            bool checking = false;
            Action close = null;
            go = Ui.KitButton("Continue", async () =>
            {
                if (checking) return;
                string code = LinkCode.Clean(field.value);
                if (!LinkCode.IsComplete(code))
                {
                    said.text = Friendly.Error(ErrorCodes.BadLinkCodeFormat);
                    return;
                }
                checking = true;
                go.SetEnabled(false);
                try
                {
                    var check = await AccountLink.Shared.Check(code);
                    if (check.SameAccount)
                    {
                        said.text = $"This phone is already signed in as {check.Account.Name}.";
                        return;
                    }
                    done.TrySetResult((code, check));
                    close?.Invoke();
                }
                catch (Exception e)
                {
                    said.text = AccountLink.Says(e);
                }
                finally
                {
                    checking = false;
                    go.SetEnabled(true);
                }
            }, Ui.Look.Primary, "arrow_forward", 130, 44);
            go.name = "link-code-continue";
            go.style.flexGrow = 1.4f;
            go.style.flexBasis = 0;
            go.style.marginLeft = 20;
            row.Add(go);
            content.Add(row);
            close = PopupPanel.Open(box, onClose: () => done.TrySetResult(null));
            return await done.Awaitable;
        }

        /// <summary>"Sign in as {name}, level {level}?", naming what stays behind when it must. True confirms.</summary>
        static async Awaitable<bool> Confirm(LinkAccount account, LinkAccount leaving)
        {
            var done = new AwaitableCompletionSource<bool>();
            var box = PopupPanel.Build("LINK CODE", out var content, leaving != null ? "red" : "blue", 900);
            Action close = null;
            content.Add(ConfirmView(account, leaving, PlatformRules.Ios,
                yes: () =>
                {
                    done.TrySetResult(true);
                    close?.Invoke();
                },
                no: () => close?.Invoke()));
            close = PopupPanel.Open(box, tapOutsideCloses: false, onClose: () => done.TrySetResult(false));
            return await done.Awaitable;
        }

        /// <summary>The confirmation's body: the code's account, and what this phone leaves behind if anything must be named.</summary>
        public static VisualElement ConfirmView(LinkAccount account, LinkAccount leaving, bool ios, Action yes, Action no)
        {
            var column = Ui.Column();
            column.style.alignItems = Align.Stretch;
            var ask = Wrapped(Ui.Title(AccountWords.SignInAs(account), 50, Ui.Ink), 0);
            ask.name = "link-confirm-question";
            column.Add(ask);
            column.Add(Wrapped(Ui.Body("Your coins, items and progress on that account come with it.", 28, Ui.Muted), 10));
            if (leaving != null)
            {
                var warn = Wrapped(Ui.Body(AccountWords.LeaveBehind(leaving, ios), 30, Ui.Bad, semibold: true), 22);
                warn.name = "link-leave-behind";
                column.Add(warn);
            }
            var buttons = Ui.Row();
            buttons.style.marginTop = 34;
            var cancel = Ui.KitButton("Cancel", no, Ui.Look.Cream, null, 130, 40);
            cancel.style.flexGrow = 1;
            cancel.style.flexBasis = 0;
            buttons.Add(cancel);
            var go = leaving != null
                ? Ui.KitButton("Leave it and switch", yes, Ui.Look.Danger, "swap_horiz", 130, 36)
                : Ui.KitButton("Sign in", yes, Ui.Look.Primary, "check", 130, 44);
            go.name = "link-confirm";
            go.style.flexGrow = 1.6f;
            go.style.flexBasis = 0;
            go.style.marginLeft = 20;
            buttons.Add(go);
            column.Add(buttons);
            return column;
        }

        static Label Wrapped(Label label, float marginTop)
        {
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginTop = marginTop;
            return label;
        }
    }
}
