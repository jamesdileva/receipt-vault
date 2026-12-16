# CHANGELOG.md

All notable changes to Receipt Vault. Format follows
[Keep a Changelog](https://keepachangelog.com/) · Versioning: [SemVer](https://semver.org/).

## [Unreleased]

### Added
- Dark mode toggle in the header (persisted in app settings; requested mid-Sprint-8).
- Empty states for Documents/Review/Warranties/Recurring/Email-sync lists.

### Changed
- Sprint 8 polish+audit: warnings-as-errors build, CI actions v4→v5, test packages updated
  (Microsoft.NET.Test.Sdk 18.13, coverlet 10.1.1, xunit runner 4.0.2), email subjects removed
  from logs, dead `EmailMessageRecord` removed, keyboard flows (Ctrl+F search, Esc clears),
  stale "planned" docs wording corrected.

## [1.0.0] - 2026-12-15

### Added
- **Sprint 7 — V1.0 release:** first-run wizard (vault folder picker, live Ollama detection,
  optional IMAP test/save — shown once), app settings in `%LocalAppData%\ReceiptVault\settings.json`,
  assembly/product version 1.0.0, single-file self-contained publish verified on a clean folder.
- **Sprint 6 — Export, Grabber handoff & repo polish:** CSV/ZIP-bundle export filtered by
  date range + category (manifest CSV inside the ZIP, missing files reported), double-charge
  guard (Vendor+Date+Total + receipt-text similarity: same receipt → `_duplicates` quarantine,
  different purchase → filed flagged `possible_duplicate`), OCR Grabber handoff via watched
  Inbox or `ReceiptVault.exe --add <file>` CLI (Help tab documents both), Windows OCR line
  preservation fix, GitHub issue/PR templates + area labels + `main` branch protection
  (required CI check, force-push/delete off).
- **Sprint 5 — Read-only IMAP sync:** MailKit client (EXAMINE-only, BODY.PEEK fetches, TLS 993),
  `email_sources` CRUD with UID high-water mark advancing per message, shipping-notice subject
  filter, app passwords stored only in Windows Credential Manager (CredWrite/CredRead, zero new
  dependencies), Email sync tab wizard (Test & list folders incl. Gmail label quirks, Save, Sync
  now, Delete; PasswordBox cleared after save), ~5-minute polling, Thunderbird mbox polling
  (path persisted in vault `settings.json` — paths only, never secrets).
- **Sprint 4 — Email ingestion (.eml):** new `ReceiptVault.Email` project (MimeKit parser,
  attachment filter skipping inline logos/`cid:` images, HtmlAgilityPack clean-text +
  forwarded-chain stripping), Message-ID dedupe via schema-v4 `email_messages`, attachments
  filed through the standard pipeline, HTML-only receipts archived as clean PDFs via an
  off-screen WebView2 renderer (external requests blocked — tracking pixels), `.msg` drops
  quarantined with save-as-.eml guidance. In-app **Help & email setup** tab + docs guide
  (`10-email-setup.md`): Gmail filter/label/IMAP/app-password training, Outlook/others, tips.
  PdfPig line reconstruction fixes Chromium-PDF text collapse. Roadmap gains **Sprint 8 —
  Polish pass + audit** (final sprint, requested by user).
- **Sprint 3 — Recurring bills, subscriptions & chores:** `recurring_items` CRUD + manual entry,
  schema v3 with `recurring_payments` history, auto-create recurring items from enriched
  subscription/bill invoices, vendor auto-match → cycle Paid with due-date advance (early/late
  aware), silent price-change flags (`price_increase`/`price_decrease`) on the Review Card,
  chores on the same cadence engine (mark done), Recurring tab with overdue/due-soon summary.
- **Sprint 2 — Local AI structuring + Review Card:** `ReceiptVault.Ai` Ollama client
  (`/api/generate`, JSON mode, default `llama3.1:8b`), async `enrichment_queue` with retry
  (max 5 attempts) + 60 s drain timer, deterministic regex-vs-LLM merger (regex wins,
  `*_mismatch`/`*_unverified` flags), schema v2 (`billing_cycle`, `review_flags`),
  page1+last-page prompt truncation, warranty (+12 mo default / stated months) and
  return (+30 d) deadlines, Review Card tab (editable fields, amber flags, confirm/skip)
  and Active Warranties tab. Watcher debounce rebuilt on timers (disposed-CTS race found in smoke).
- **Sprint 1 — Core Vault:** `ReceiptVault.sln` (.NET 10 WPF + Core/Store/Extraction/Ingestion
  libraries + xUnit tests). Watched `Inbox` with ~500 ms debounce + exclusive-read retry,
  SHA-256 dedupe, PdfPig native PDF text → `Windows.Media.Ocr` image fallback, regex
  date/total/vendor extraction, auto-rename into `YYYY\MM\`, SQLite (versioned schema v1)
  + FTS5 full-text search, WPF shell (inbox status, documents, search, details),
  single-file publish verified, GitHub Actions CI.
- Architecture suite (`docs/architecture-suite/01–09`) + sprint roadmap — Sprint 0.
- Project scaffolding docs: `README.md`, `AGENTS.md`, `WORKLOG.md`, MIT `LICENSE`.
- Original blueprints preserved under `docs/blueprints/`.

<!-- Per-sprint entries go here in the same commit as the work (see AGENTS.md).
     On release, move [Unreleased] into a dated [x.y.z] section and tag vX.Y.Z. -->
