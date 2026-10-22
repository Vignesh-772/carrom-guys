# 0008 — One account on many phones: link codes, never merges

**Decided:** a player has one account on the server, and a phone reaches it
through **identities**: the phone's own device id (a guest), Play Games on
Android, Sign in with Apple on the iPhone, and a Google identity the server
records from Play Games for later. To carry an account to another phone, on
either platform, a signed-in phone shows a **link code**: six characters,
single use, ten minutes. Typed on the other phone, it signs that phone into
the account and attaches the phone's own identities where nothing is lost.
Two accounts are never merged. A phone that holds a different account with
progress shows exactly what it leaves behind and asks before switching. Owner,
22 October 2026, after asking how Clash of Clans does it. The contract is
docs/api.md, "Accounts".

**Why a code:** it is the only path that works between an Android phone and
an iPhone today. Play Games exists only on Android, Apple's sign-in is foreign
on Android, and Google sign-in on iOS is not in this release. Most players are
guests, and a code works for a guest as well as for a signed-in account. It
needs no email, no password and no personal data, which matters for under-13
accounts. It adds no SDK. A code is worth little to a thief: it lasts ten
minutes, works once, is stored only as a keyed hash, and locks after five
wrong tries. Supercell's old "link a device" worked the same way.

**Why not merge:** every table would need a merge rule: wallets, the ledger
and its idempotency keys, inventories, ratings, Journey stars, the career,
friends, and match history. Some have no sensible answer (two ratings). A
merge would also be a farm: make guests for their welcome grants, merge them
into one. The server has always refused to move an identity from one account
to another (`identity_taken`), and `/auth/link` still does. The one exception
is a link code's redeem: it may move a Play Games or Apple identity off an
account with no progress at all, where nothing is taken from anyone. Without
it, an Android phone whose Play Games made an empty account at first launch
would keep restoring that empty account rather than the one the code joined.

**Why not a Supercell-ID-style email account:** the shared server already
has email-and-password identities (chess's Argon2id ones). Using them would
mean passwords and resets for a casual game many children play, sending
verification mail, storing children's email addresses, and supporting a
third way to sign in. A code covers the case players actually have, a second
phone in hand. Sign in with Apple and Play Games cover a reinstall on the
same platform.

**Why Sign in with Apple:** an iPhone loses its PlayerPrefs on uninstall, and
with them the guest's device id and refresh token. Apple's identity survives
a reinstall, as Play Games does on Android. It is Apple's own sign-in, so
offering it never triggers guideline 4.8. Once accounts can be signed into,
guideline 5.1.1(v) requires in-app deletion, which exists, and revocation of
Apple's tokens on deletion. That revocation runs once the owner gives the
server an Apple key.

**Consequences:**
- An account can be on several phones at once, but only one is online at a
  time: a second socket replaces the first (`4005`).
- A refresh-token reuse anywhere revokes every phone's session. Each phone
  then comes back through its own device id, which is why a code attaches one.
- Deleting the account on one phone deletes it everywhere. Because signing in
  cancels a deletion, a linked phone's ordinary launch would undo it. So only
  the player's own "Keep my account" (`restore: true`) may restore an account;
  a "Switch profiles?" prompt, which says nothing of a deletion, asks it too.
- A guest left behind with no Play Games or Apple identity cannot be reached
  again. The confirmation says so.
- Codes are a brute-force target. Defences: keyed hashes, a ten-minute life,
  single use, a lock after five wrong tries on one code, per-caller and
  server-wide limits, and a log entry for every link. The 31-character
  alphabet leaves out 0, O, 1, I and L.
- `user.guest` keeps its old meaning ("made by a device id"). Which sign-ins
  an account has is `identities` on `/me`.

**Reverse if:**
- Players lose accounts with no second phone and no Play Games or Apple
  identity, often enough to show in support: add a recovery identity (email,
  or Google sign-in on both platforms, which the recorded Google identities
  already prepare for).
- Wrong-code traffic shows guessing despite the limits: lengthen the code.
- A store rule or a regulator requires cross-platform account merging.
