// Players this phone has blocked (App Store guideline 1.2: names, avatars
// and voice are other players' content, so a player must be able to shut one
// out). Kept on the phone by public id. A blocked player is never heard in
// room voice, their name shows as "Blocked player" in rooms and matches, and
// their friend requests are not shown. Blocking also ends a friendship, which
// is what stops their room invites: the server sends invites only between
// friends. The server keeps no block list yet (docs/ios-release.md lists the
// server work), so a reinstall forgets it.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Carrom.Game.Services
{
    public sealed class Blocklist
    {
        public const string HiddenName = "Blocked player";
        const string PrefsKey = "blocked_players";

        public static Blocklist Shared { get; set; } = new Blocklist(
            () => PlayerPrefs.GetString(PrefsKey, ""),
            text =>
            {
                PlayerPrefs.SetString(PrefsKey, text);
                PlayerPrefs.Save();
            });

        readonly Func<string> _load;
        readonly Action<string> _save;
        HashSet<string> _ids;

        /// <summary>Raised after a block or unblock, so screens showing names can redraw.</summary>
        public event Action Changed;

        /// <param name="load">The saved list ("" when none); <paramref name="save"/> stores a new one.</param>
        public Blocklist(Func<string> load, Action<string> save)
        {
            _load = load;
            _save = save;
        }

        HashSet<string> Ids
        {
            get
            {
                if (_ids != null) return _ids;
                _ids = new HashSet<string>();
                foreach (var id in (_load() ?? "").Split('\n'))
                    if (id.Trim().Length > 0) _ids.Add(id.Trim());
                return _ids;
            }
        }

        /// <summary>Every blocked public id, in no order.</summary>
        public IReadOnlyCollection<string> All => Ids;

        public bool IsBlocked(string publicId) => !string.IsNullOrEmpty(publicId) && Ids.Contains(publicId);

        /// <summary>The name to show for a player: theirs, or <see cref="HiddenName"/> once blocked.</summary>
        public string Shown(string publicId, string name) => IsBlocked(publicId) ? HiddenName : name;

        public void Block(string publicId) => Set(publicId, true);

        public void Unblock(string publicId) => Set(publicId, false);

        void Set(string publicId, bool blocked)
        {
            if (string.IsNullOrEmpty(publicId)) return;
            bool changed = blocked ? Ids.Add(publicId) : Ids.Remove(publicId);
            if (!changed) return;
            _save(string.Join("\n", Ids.OrderBy(id => id, StringComparer.Ordinal)));
            Changed?.Invoke();
        }
    }
}
