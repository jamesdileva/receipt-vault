# WORKLOG.md — Receipt Vault

Running log of sprints, decisions, and verification evidence. Newest first.
Every sprint entry must include: date · goal · scope · test/verify evidence · commit.

## 2026-12-15 — Sprint 1: Core Vault ✅

**Goal:** Drop a PDF/PNG in `Inbox` → text extracted → filed, renamed, searchable in a WPF shell.
**Scope (in):** solution scaffold; SQLite v1 + FTS5 + backup-before-upgrade; debounced watcher +
exclusive-read retry + SHA-256 dedupe; PdfPig → Windows OCR extraction; regex fields; auto-rename;
WPF shell w/ Serilog; GitHub Actions CI. **Out:** LLM, Review Card, email, recurring (later sprints).

**Implemented:** `ReceiptVault.sln` — `src/ReceiptVault` (WPF/MVVM shell), `.Core` (models, Renamer,
RegexFieldExtractor, FileHasher, VaultPaths), `.Store` (SqliteDocumentStore), `.Extraction`
(PdfPig/Windows OCR/txt), `.Ingestion` (InboxProcessor + InboxWatcherService), xUnit tests,
`.github/workflows/build.yml`.

**Decisions:** platform-versioned TFM `net10.0-windows10.0.26100.0` (enables WinRT projections in the
Extraction library — plain `net10.0-windows` fails CS0246 on `Windows.*`); Ingestion depends on Core
interfaces only, app composes implementations; PdfPig pinned `1.7.0-custom-5` (1.6.0 incompatible with net10).

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings, 0 errors**.
- `dotnet test -c Release` — **19/19 passed**: renamer, regex (subtotal excluded, grand-total wins),
  store (schema v1, backup-before-migration, FTS5 line-item search, duplicate-hash throw),
  ingestion (txt filed+renamed+searchable; same file twice → Duplicate; **locked PDF** released after
  ~900 ms → filed; empty file → `_failed` quarantine), extraction (synthetic PDF native text,
  **PNG screenshot via Windows OCR**, txt).
- Pre-commit catch: `.gitignore` patterns `ReceiptVault/` + `models/` were swallowing
  `src/ReceiptVault/` and `Core/Models/` — root-anchored (`/ReceiptVault/`, `/models/`) and re-verified
  with `git check-ignore` (vault.db / real PDFs still ignored, source files staged).
- Manual smoke: published single-file exe (156.7 MB) launched — window "Receipt Vault" alive after 7 s,
  `Documents\ReceiptVault\vault.db` + `Inbox` created, clean exit code 0; smoke vault deleted afterwards.
  GUI interaction beyond startup is covered by the same pipeline tests the UI drives.

**Commit:** `7f07932` `feat(core): watched inbox, PDF/OCR extraction, SQLite FTS5 vault and WPF shell (Sprint 1)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 0: Repo setup + architecture suite

**Goal:** Turn the two blueprint docs into a build-ready project: architecture suite,
`AGENTS.md`, README, `.gitignore`, licence, public GitHub repo — sprints planned,
no application code yet.

**Decisions made (with user):**

| Decision | Choice | Why |
|---|---|---|
| Stack / exe | C# .NET 10 (`net10.0-windows`) WPF, single-file self-contained publish | Native `Windows.Media.Ocr`; SDK 10.0.301 is what's installed (no 8/9); one `.exe`, no installer |
| Repo name | `receipt-vault` (public, `jamesdileva/receipt-vault`) | Matches the blueprint product; folder name was a working title |
| V1 scope | Core Vault + Ollama AI + Email/IMAP, phased over Sprints 1–6 | Full vision, but sequenced so each sprint ships something testable |
| Licence | MIT | Simple/permissive for a personal OSS tool |

**Plan + Scope:** Architecture suite (`docs/architecture-suite/01–09`), sprint roadmap
with per-sprint Plan→Implement→Test→Commit gates, root README/AGENTS/WORKLOG/.gitignore/LICENSE/CHANGELOG.
Original blueprints preserved under `docs/blueprints/`.

**Test + Verify:**
- OpenCode upgraded 1.19.0 → **1.19.6** (`opencode upgrade v1.19.6`).
- Env confirmed: `gh` 2.98.0 logged in as `jamesdileva`; Git 2.53; .NET SDK 10.0.301; Python 3.14.3; Node 24.
- `gh repo view jamesdileva/receipt-vault` → not found before creation (no name clash).
- No code to build yet — docs-only sprint; verified file list + `git status` clean after push.

**Not yet (best practices queued into the roadmap, not forgotten):**
GitHub Actions CI (Sprint 1, once the solution exists) · issue/PR templates +
branch protection (Sprint 6/7, at first release) · versioned DB migrations +
`vault.db` backup-before-upgrade (Sprint 1) · structured logging with redaction (Sprint 1) ·
synthetic-only test fixtures + secrets scan habit (Sprint 1 test project).

**Commit:** `acccb0f` — pushed to `main` on https://github.com/jamesdileva/receipt-vault (this hash-fill is the follow-up docs commit).

---

## Template (copy per sprint)

### YYYY-MM-DD — Sprint N: <name>

**Goal:**
**Scope (in / out):**
**Implemented:**
**Test + Verify:** commands run + results, manual smoke notes
**Commit:** `<hash>` — pushed to `main`
**Follow-ups:**
