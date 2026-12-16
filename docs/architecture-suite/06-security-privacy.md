# 06 — Security & Privacy

Receipt Vault handles sensitive data (purchases reveal finances, health,
location). Privacy is a core feature, not a setting. Rules:

## Hard rules

1. **Local-first, no cloud.** No accounts, no telemetry/analytics, no phone-home.
   The only optional network calls are (a) Ollama on `localhost:11434` and
   (b) the user's own IMAP server on port 993. Any new call = doc update + explicit user OK.
2. **Never commit private data.** Real receipts, `vault.db*`, vault folder contents,
   `.env`, API keys, IMAP passwords — enforced by `.gitignore`; if `git status`
   offers one of these, stop and fix the ignore. Tests use **synthetic** fixtures
   (invented vendors/amounts), EXIF/headers stripped.
3. **Credentials only in Windows Credential Manager / DPAPI**
   (`ProtectedData.Protect`, `CurrentUser`). Never in `.json`/`.env`/SQLite plaintext.
4. **Read-only email.** IMAP `EXAMINE` (never `SELECT`), scoped to the single
   `Receipts` folder. The app must never mark mail read/unread or delete anything.
5. **No tracking-pixel leakage.** During HTML-email→PDF (WebView2), block external
   `http/https` image requests (`WebResourceRequested`) or strip remote `src`s —
   opening/viewing old mail must not leak IP or open-time to merchants.
6. **Redacted logs.** Never log receipt bodies, passwords, or full email addresses
   in cleartext. Log document IDs, vendors, and errors.

## Threat notes (by design)

| Risk | Mitigation |
|---|---|
| `vault.db` / files copied by malware/backups | Document that the vault folder is sensitive (like browser profiles); optional: user encrypts the folder (BitLocker) — out of scope to implement in V1 |
| LLM returns wrong total/date | Regex cross-check + Review Card amber flags; LLM never writes silently |
| Malicious PDF/email attachment | Parse defensively (PdfPig/MimeKit), quarantine failures to `Inbox\_failed\`; no macro execution — files are archived, never opened automatically |
| Accidental public-repo leak | `.gitignore` + pre-commit eyeball of `git status`; synthetic fixtures only |
| Forwarded email noise | Strip content above `---------- Forwarded message ---------` before LLM parsing |

## Users' mailbox setup (document in-app wizard)

Gmail/Yahoo app passwords require 2-Step Verification first; Google *Advanced
Protection* disables app passwords entirely — in those cases `.eml` drag-drop
and the OCR Grabber remain the zero-config fallbacks. The wizard must say so plainly.
