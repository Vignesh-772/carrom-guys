// Edit profile: a display name and one of the game's 24 avatars, saved to the server
// (PATCH /me) and kept on the phone so the face shows offline too.
using System;
using Carrom.Game.Net;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Carrom.Game.UI
{
    public static class ProfileEdit
    {
        public static void Show(Action saved)
        {
            var box = PopupPanel.Build("EDIT PROFILE", out var content, "gold", 960);
            string chosen = Settings.Avatar;

            content.Add(Label("NAME"));
            var field = new TextField { maxLength = 16, value = Settings.PlayerName == "You" ? "" : Settings.PlayerName };
            field.style.marginLeft = field.style.marginRight = 0;
            field.style.fontSize = 40;
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.color = Ui.Ink;
                input.style.backgroundColor = Color.clear;
                input.style.height = 110;
                input.Pad(0, 30);
                input.Skin("well", 0.92f);
            }
            content.Add(field);
            var hint = Ui.Body("3 to 16 letters or numbers", 28, Ui.Dim);
            hint.style.marginTop = 6;
            content.Add(hint);

            content.Add(Label("AVATAR"));
            var grid = Ui.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.Center;
            var tiles = new VisualElement[Portraits.AvatarCount];
            void Mark()
            {
                for (int i = 0; i < tiles.Length; i++)
                {
                    bool on = Portraits.AvatarId(i + 1) == chosen;
                    var c = on ? Ui.Gold : new Color(0, 0, 0, 0);
                    tiles[i].style.borderLeftColor = tiles[i].style.borderRightColor = c;
                    tiles[i].style.borderTopColor = tiles[i].style.borderBottomColor = c;
                    tiles[i].style.scale = new Scale(on ? new Vector3(1.08f, 1.08f, 1) : Vector3.one);
                }
            }
            for (int n = 1; n <= Portraits.AvatarCount; n++)
            {
                string id = Portraits.AvatarId(n);
                var tile = new TapButton(() => { chosen = id; Feedback.Tap(); Mark(); });
                CareerMap.ResetButton(tile);
                tile.Size(124, 124);
                tile.style.marginLeft = tile.style.marginRight = tile.style.marginTop = tile.style.marginBottom = 8;
                tile.style.borderTopLeftRadius = tile.style.borderTopRightRadius = 62;
                tile.style.borderBottomLeftRadius = tile.style.borderBottomRightRadius = 62;
                tile.style.borderLeftWidth = tile.style.borderRightWidth = tile.style.borderTopWidth = tile.style.borderBottomWidth = 6;
                tile.style.backgroundImage = new StyleBackground(Portraits.Avatar(id));
                tiles[n - 1] = tile;
                grid.Add(tile);
            }
            Mark();
            content.Add(grid);

            Action close = null;
            var save = Ui.KitButton("SAVE", () =>
            {
                string name = (field.value ?? "").Trim();
                if (name.Length > 0 && name.Length < 3)
                {
                    App.Instance?.Ui.Toast("A name needs at least 3 letters");
                    return;
                }
                close?.Invoke();
                Save(name, chosen, saved).Forget("profile.save");
            }, Ui.Look.Primary, "check", 150, 52);
            save.style.marginTop = 30;
            content.Add(save);
            close = PopupPanel.Open(box, screen: "profile_edit");
        }

        static VisualElement Label(string text)
        {
            var l = CareerWidgets.Caps(text, 28, Ui.Dim);
            l.style.marginTop = 26;
            l.style.marginBottom = 10;
            return l;
        }

        static async Awaitable Save(string name, string avatar, Action saved)
        {
            var body = new JObject();
            if (name.Length > 0 && name != Settings.PlayerName) body["display_name"] = name;
            if (!string.IsNullOrEmpty(avatar) && avatar != Settings.Avatar) body["avatar"] = avatar;
            if (body.Count == 0)
            {
                saved?.Invoke();
                return;
            }
            try
            {
                await Session.Shared.Authed("PATCH", "/me", body);
                if (body["display_name"] != null) Settings.PlayerName = name;
                if (body["avatar"] != null) Settings.Avatar = avatar;
                App.Instance?.Ui.Toast("Profile saved");
            }
            catch (ApiException e) when (e.IsNetwork)
            {
                // Offline: the phone shows the new face and name now; the server learns
                // them the next time the profile is saved online.
                if (body["display_name"] != null) Settings.PlayerName = name;
                if (body["avatar"] != null) Settings.Avatar = avatar;
                App.Instance?.Ui.Toast("Saved on this phone");
            }
            catch (ApiException e)
            {
                App.Instance?.Ui.Toast(e.Code == "bad_name" ? e.Message : e.Code == "name_locked" ? "Names can't be changed on this account" : "Couldn't save. Try again");
                return;
            }
            saved?.Invoke();
        }
    }
}
