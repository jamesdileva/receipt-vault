# AGENTS.md — Receipt Vault

Local Smart Receipt, Bill & Warranty Vault. Windows desktop app (C# / .NET 10, WPF),
shipped as a **single-file self-contained `.exe`**. 100% local-first: SQLite + plain
files on disk, optional local Ollama LLM, zero cloud/bank-linking.

Read first: `README.md`, then `docs/architecture-suite/` (especially
`07-sprint-roadmap.md`), then the source blueprints in `docs/blueprints/`.

## Sprint workflow (every sprint, no exceptions)

1. **Plan + Scope** — state goal, in-scope / out-of-scope, acceptance criteria in
   `docs/architecture-suite/07-sprint-roadmap.md` *before* coding. Tick boxes as you go.
2. **Implement** — smallest change that meets the criteria. Update docs in the same commit.
3. **Test + Verify** — run the build/tests below; do a manual smoke check of the actual
   behaviour (watched folder, rename, search…). Paste results into `WORKLOG.md`.
   **Never commit on a red build.**
4. **Commit + Push** — one commit per sprint milestone, conventional message
   (`feat:`, `fix:`, `docs:`, `test:`, `chore:`), push to `main`. Update `WORKLOG.md`
   and the roadmap checkboxes in that same commit.

## Build / test commands (Sprint 1+ — keep updated here)

```powershell
dotnet restore
dotnet build -c Release          # must be warning-clean enough to ship; fix new warnings
dotnet test                      # unit/integration tests (synthetic fixtures only)
dotnet publish src/ReceiptVault -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

Solution `ReceiptVault.sln` (Sprint 1, locked): `src/ReceiptVault` (WPF app),
`src/ReceiptVault.Core`, `src/ReceiptVault.Store`, `src/ReceiptVault.Extraction`,
`src/ReceiptVault.Ingestion`, `src/ReceiptVault.Ai` (Sprint 2), `src/ReceiptVault.Email` (Sprint 4),
`tests/ReceiptVault.Tests`. Windows projects target
`net10.0-windows10.0.26100.0` (platform-versioned TFM enables WinRT projections in libraries).

## Architecture invariants (do not break)

- **Files are never blobs in SQLite.** Receipts live as plain PDFs/PNGs under
  `%UserProfile%\Documents\ReceiptVault\YYYY\MM\`; SQLite holds metadata, extracted
  text, hashes, and *relative* paths only.
- **Local-first, offline-tolerant.** If Ollama (`http://localhost:11434`) is down,
  ingestion still completes via OCR + regex; LLM enrichment queues for later.
- **Read-only email.** IMAP uses `EXAMINE` (never `SELECT`), scoped to the user's
  single `Receipts` folder. Passwords only via Windows Credential Manager / DPAPI.
- **Deterministic before clever.** Cross-check every LLM `total_amount`/date against
  regex matches on raw OCR text; flag mismatches for the Review Card.
- **Schema is versioned.** Every SQLite change goes through a migration keyed on
  `PRAGMA user_version`, with a `vault.db` backup before upgrade. No silent drops.
- **Watched-folder safety.** Debounce `FileSystemWatcher` events (~500 ms) and retry
  exclusive-read access — browsers lock files mid-save.

## Privacy / security rules (hard stops)

- **Never commit:** real receipts/invoices, `vault.db*`, vault folder contents, IMAP
  passwords, API keys, `.env`, or anything under a user's `ReceiptVault` dir.
  `.gitignore` enforces this — if git wants to add one of these, stop and fix the ignore.
- Tests/fixtures must be **synthetic** (invented vendors/amounts). Strip EXIF/headers.
- Block external tracking pixels during HTML-email → PDF rendering (WebView2
  `WebResourceRequested`); nothing about a user's open-time/IP may leave the machine.
- No telemetry, no analytics, no phone-home. Adding any network call needs a doc update + user OK.

## Conventions

- Target `net10.0-windows`, WPF + MVVM (CommunityToolkit.Mvvm), nullable + warnings on.
- One module = one project/concern inside the solution (`Ingestion`, `Extraction`,
  `Store`, `Ai`, `Email`, `Ui`…) — keep UI thin; logic testable without WPF.
- Prefer battle-tested libraries already chosen in `docs/architecture-suite/05-tech-stack.md`
  (PdfPig, Microsoft.Data.Sqlite, MailKit/MimeKit, HtmlAgilityPack, WebView2) over hand-rolled parsers.
- Docs: architecture changes update the suite + `WORKLOG.md` in the same commit. ADRs live in
  `05-tech-stack.md` §Decision log — append, never rewrite history.
- Commit messages: `type(scope): summary` e.g. `feat(ingestion): debounced inbox watcher with hash dedupe`.

## Definition of done (per sprint)

- [ ] Roadmap scope + acceptance criteria met and ticked
- [ ] `dotnet build` + `dotnet test` pass; manual smoke check done
- [ ] `WORKLOG.md` entry added (date, scope, verify evidence, commit hash)
- [ ] `CHANGELOG.md` `[Unreleased]` updated
- [ ] Committed + pushed; working tree clean (`git status`)
