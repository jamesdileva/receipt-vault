# 10 — Email Setup Guide (Gmail, Outlook, others)

How emailed receipts get into Receipt Vault. The same training is in the app's
**Help & email setup** tab; keep the two in sync (polish sprint verifies).

## The three routes

| Route | Needs password? | Sprint |
|---|---|---|
| Drop files (PDF/PNG/TXT) into `Inbox` | No | 1 |
| Save email as **.eml**, drop into `Inbox` | No | 4 (this sprint) |
| Automatic read-only IMAP sync of one `Receipts` folder/label | App password (DPAPI) | 5 |

Everything is local. Attachments file as-is; HTML-only receipts archive as a clean
PDF (tracking pixels blocked); duplicates are skipped by SHA-256 (files) and
Message-ID (`email_messages`, schema v4).

## Gmail today — .eml (no account setup)

1. Open the receipt email in Gmail.
2. ⋮ menu (top-right of the message) → **Download message** → a `.eml` file downloads.
3. Drag it into `Documents\ReceiptVault\Inbox` (or copy it there → **Rescan inbox**).

`File → Save As` from desktop Outlook works the same way. Outlook `.msg` files are
**not** parsed — save as `.eml` instead. The app says so and quarantines `.msg` drops
to `Inbox\_failed` with instructions.

## Gmail automatic — prepare the filter + label (do once, in a browser)

Receipt Vault syncs **one** label only. Create it and a filter that fills it:

1. *(Optional label first)* Left sidebar → **Labels → +** → name `Receipts`.
2. Click the tune icon (**Show search options**) at the right of the Gmail search box.
3. **Has the words:** paste
   `subject:(receipt OR invoice OR "order confirmation" OR "payment received")`
4. Click **Search** and review the matches — tighten the words if unrelated mail matches.
5. Click **Create filter** → tick **Apply the label: Receipts** (create it here if needed).
   Optional: **Skip Inbox (archive it)**; **Also apply filter to matching conversations**
   runs the filter once over the backlog (filters otherwise only affect new mail).
6. **Create filter.** Manage later: Settings (gear) → **See all settings →
   Filters and Blocked Addresses** (edit/delete/export).

Tips:

- Append `-subject:shipped` to skip "your order shipped" notices and wait for the
  final invoice (Amazon split-shipment pitfall #8).
- Add sender terms to limit noise, e.g. `from:(amazon.com OR steam.tv)`.
- Over IMAP, Gmail labels appear as folders: `Receipts`, nested `Receipts/2026`, etc.
  (The Email sync tab's folder picker lists them via `LIST`; quoted names with spaces are handled.)

## Gmail automatic — IMAP + app password (Email sync tab)

- **IMAP access:** personal Gmail has IMAP on by default (check: gear → **See all
  settings → Forwarding and POP/IMAP**). Workspace accounts may need the admin to
  enable IMAP and allow non-OAuth clients — an OAuth-only restriction blocks
  app-password clients entirely.
- **Server:** `imap.gmail.com`, port **993**, SSL/TLS. Username = full Gmail address.
- **2-Step Verification is required** before app passwords exist
  (Google Account → Security → 2-Step Verification).
- **App password:** visit `myaccount.google.com/apppasswords`, sign in again, name it
  `Receipt Vault`, copy the 16-character password (spaces are cosmetic). Treat it like
  a password; revoke it on that page any time.
  Google Advanced Protection accounts **cannot** use app passwords → use .eml drops.
- **In the app:** Email sync tab → enter server/username/app password →
  **Test connection & list folders** → pick `Receipts` → **Save source** → **Sync now**.
  Saved sources poll automatically about every 5 minutes.
  It is stored only in Windows Credential Manager / DPAPI — never in `vault.db` or a
  config file. Sync uses read-only **`EXAMINE`** on the single `Receipts` folder:
  mail is never marked read/unread or deleted server-side, and re-syncs fetch
  `UID > last_synced_uid` only.

## Outlook / Microsoft 365

- **Today (.eml):** message → **… → Save as** (.eml on web) or **File → Save As**
  (desktop) → drop into `Inbox`.
- **Rule:** Home → Rules → Create Rule: subject contains `receipt`/`invoice` →
  move to folder `Receipts` (create it when prompted).
- **IMAP:** `outlook.office365.com:993`, full email address username (Email sync tab).
  Microsoft accounts need 2-step verification + an app password (account.microsoft.com
  → Security → Advanced security → App passwords, where offered). Many work accounts
  are OAuth-only by admin policy — .eml drops always work.

## Other providers

- **iCloud Mail:** IMAP `imap.mail.me.com:993`; app-specific password from
  appleid.apple.com → Sign-In and Security. Apply a rule/folder named `Receipts`
  in iCloud Mail web → Rules.
- **Yahoo / AOL:** `imap.mail.yahoo.com:993`; needs an app password
  (Account Security → Generate app password) with 2-step on.
- **Fastmail/Gmail-like:** create a folder `Receipts` + filing rule; use an
  app password scoped to mail only (most flexible option).
- **Proton Mail:** no direct IMAP — use the local **Proton Mail Bridge** IMAP
  endpoint, folder `Receipts`.

Generic pattern for all: host/port from the provider's IMAP settings page → app
password (not your account password) → one folder only.

## Troubleshooting

| Symptom | Fix |
|---|---|
| File sits in Inbox, nothing filed | Unsupported type (`.msg` → save as `.eml`); or press **Rescan inbox** if it was mid-download |
| Reason in status bar / file in `Inbox\_failed` | Read the message — usually unparseable/corrupt; re-download and re-drop |
| Same email filed again? | It shouldn't: Message-ID dedupe (`email_messages`). A re-drop reports *Duplicate* and the copy is removed from Inbox |
| Ollama stopped | Receipts still file (OCR+regex); AI enrichment queues and drains within a minute of Ollama returning |
| IMAP folder empty | Filter must say **Also apply…** for backlog; exact label name; IMAP enabled (Workspace admin) |
| App password rejected | Use the *app* password (not account password), 2-Step on, IMAP enabled, not Advanced Protection / OAuth-only Workspace |
