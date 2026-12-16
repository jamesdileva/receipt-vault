# 05 — Tech Stack & Decision Log

## Stack

| Layer | Choice | Why |
|---|---|---|
| Runtime / UI | **C# .NET 10 `net10.0-windows`, WPF** | Native `Windows.Media.Ocr` + WebView2; SDK 10.0.301 installed; mature desktop tooling |
| MVVM | CommunityToolkit.Mvvm | Source-gen commands/observables, thin UI |
| Storage | **SQLite** via `Microsoft.Data.Sqlite` + FTS5 | One `vault.db`; FTS5 full-text search built in |
| PDF text | **PdfPig** (UglyToad) | Managed, no native deps — fits single-file exe |
| OCR (images) | `Windows.Media.Ocr` | Ships with Windows 10/11, no engine install |
| LLM | **Ollama** HTTP API, `format:"json"` (Qwen 2.5 7B / Llama 3.1 8B class) | Local, private, optional — regex fallback always runs |
| Email | **MailKit/MimeKit** | Gold-standard .NET IMAP/MIME; read-only `EXAMINE` |
| HTML | **HtmlAgilityPack** (text) + **WebView2** (HTML→PDF) | Clean LLM text; visual archive with tracking-pixel block |
| Logging | Serilog (redacted file sink) | Structured local logs, no phone-home |
| Tests | xUnit | Logic testable without WPF; synthetic fixtures only |
| Packaging | `dotnet publish` single-file, self-contained, `win-x64` | One `ReceiptVault.exe`, no installer-prerequisite |

## Why not the alternatives (decided 2026-12-15)

- **Python + PyInstaller:** would still need WinRT interop for Windows OCR; bigger/slower exe, weaker IMAP/PDF story. Rejected.
- **Tauri (Rust):** small exe, but all OCR/IMAP/PDF logic becomes custom Rust. Rejected for V1.
- **WinUI 3:** modern UI, but Windows App SDK packaging fights the "one dropped-in `.exe`" goal. Revisit post-V1 only if WPF hurts.
- **.NET 8/9:** blueprint-era suggestion; only SDK 10.0.301 is installed here, and 10 is the LTS line. Target `net10.0-windows`.

## Decision log (append-only)

| Date | Decision | Rationale |
|---|---|---|
| 2026-12-15 | C# .NET 10 WPF, single-file self-contained `.exe` | Windows OCR native; one exe; installed SDK is 10.0.301 |
| 2026-12-15 | Repo `receipt-vault`, public, MIT | Matches blueprint product name; simple OSS licence |
| 2026-12-15 | V1 = Core + AI + Email, phased Sprints 1–6 | Full vision, each sprint independently shippable/testable |
| 2026-12-15 | Files on disk, metadata in SQLite — never blobs | Portability; `vault.db` stays small; user keeps their PDFs |
| 2026-12-15 | IMAP `EXAMINE` read-only, single `Receipts` folder, DPAPI/Credential Manager passwords | Never mutates the mailbox; no plaintext secrets |
| 2026-12-15 | SQLite migrations keyed on `PRAGMA user_version` + backup before upgrade | No silent data loss across versions |
| 2026-12-15 | Windows projects use platform-versioned TFM `net10.0-windows10.0.26100.0` | Plain `net10.0-windows` library gets no WinRT projections (`Windows.Media.Ocr` unavailable); versioned TFM enables them |
| 2026-12-15 | `Ingestion` depends on `Core` interfaces only; the WPF app composes Store/Extraction | Avoids net10.0 → net10.0-windows reference incompatibility; pipeline stays testable headless |
| 2026-12-15 | PdfPig pinned to `1.7.0-custom-5` | Current published build compatible with net10.0 (1.6.0 restores as incompatible) |
| 2026-12-15 | Enrichment is async via `enrichment_queue`; regex wins total/date conflicts (`EnrichmentMerger`), LLM-only values flagged `*_unverified` | Filing never blocks on the LLM; deterministic-before-clever with Review Card as the human backstop |
| 2026-12-15 | Schema v2 adds `documents.billing_cycle` + `review_flags`; default Ollama model `llama3.1:8b` (env `RECEIPTVAULT_OLLAMA_MODEL` / `RECEIPTVAULT_OLLAMA_URL` override) | Billing cycle has no v1 home; Review Card needs persisted uncertainty; installed-model default that actually resolves |
| 2026-12-15 | Watcher debounce uses per-file `Timer`s, not `CancellationTokenSource` | Sprint 2 smoke hit `ObjectDisposedException` racing disposed CTS tokens; timers reset cleanly per event |
| 2026-12-15 | Recurring matching runs inside enrichment (and Review save): vendor match within one cycle early, chores excluded from auto-match, price deltas flagged not auto-trusted | Subscription-ness is only known after AI enrichment; fuzzy vendor matching + due-date window avoids closing cycles on one-off purchases |
| 2026-12-15 | Schema v3 adds `recurring_payments` history; migrations are an ordered step list applied from current `user_version` | Price-hike baseline needs last-paid amount even after later edits; step list keeps fresh/v1/v2 upgrades uniform |
| 2026-12-15 | Email dedupe lives in a dedicated `email_messages` table (v4); `documents.email_message_id` is provenance on the first filed doc only | One email can file many documents sharing one Message-ID — a UNIQUE column on documents would reject siblings |
| 2026-12-15 | WebView2 HTML→PDF renderer lives in the WPF app behind Core's `IHtmlPdfRenderer`; extracted email files stage in `Inbox\_email_tmp\` (unwatched subdir) | WebView2 needs a UI thread/window; staging outside the watcher recursion avoids double-processing |
| 2026-12-15 | PdfPig extraction reconstructs lines from word bounding boxes (+ total-label lookbehind instead of `\b`) | Chromium-rendered PDFs collapse lines ("…42.50Total: $42.50") in raw Page.Text, breaking line regexes (Sprint 4 smoke) |
| 2026-12-15 | IMAP via MailKit with `FolderAccess.ReadOnly` (EXAMINE) + `BODY.PEEK` fetches; passwords in Windows Credential Manager via zero-dependency `CredWrite`/`CredRead` P/Invoke | EXAMINE + PEEK double-guarantee the mailbox is never marked read; no new dependency for secret storage |
| 2026-12-15 | UID high-water advances after every message (filed, duplicate, subject-skipped, or failed) | One poison/shipping message must not stall sync forever; Message-ID dedupe makes any re-read harmless |
| 2026-12-15 | Double-charge guard = hash dedupe, then Vendor+Date+Total candidates split by receipt-text Jaccard similarity (≥0.85 quarantine to `_duplicates`, else file + `possible_duplicate` flag) | Same receipt in two forms must not double-count spend; two real same-day purchases must not be silently dropped |
| 2026-12-15 | Grabber handoff is folder + `--add` CLI only (no IPC/socket) | Works beside a running instance, survives either app restarting, zero protocol to version |

## Dependency policy

Prefer the battle-tested libraries above over hand-rolled parsers. New
dependencies (or any new network call) need a row in this log + doc update.
Pin versions in the solution; update deliberately in a chore commit, not silently.
