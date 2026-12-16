# 02 — System Architecture

## Context

```
User ──drops files──► Inbox / drag-drop / "Receipts" mailbox (IMAP, read-only)
  │                          │
  │                          ▼
  └──────────────► ┌───────────────────────────────┐
                   │  Receipt Vault (WPF, .NET 10)  │
                   │  Ingestion → Extraction → AI   │
                   │  → Review → Filing → Search    │
                   │  → Recurring/Warranty alerts   │
                   └──────┬───────────────┬─────────┘
                          │               │ localhost:11434 (optional)
                   vault.db (SQLite)   Ollama LLM
                   + plain files       (queues if down)
                   %UserProfile%\Documents\ReceiptVault\YYYY\MM\
```

## Principles

1. **Files are not blobs.** PDFs/PNGs live as plain files under
   `ReceiptVault\YYYY\MM\YYYY-MM-DD_Vendor_Item_Amount.ext`. SQLite stores
   metadata, extracted text, SHA-256 hashes, and *relative* paths only.
2. **Deterministic before clever.** Regex/OCR extraction runs always;
   the LLM only enriches. LLM `total_amount`/dates are cross-checked against
   regex matches on raw text (see `04-modules.md`).
3. **Offline-tolerant.** Ollama down → queue enrichment, keep indexing.
   IMAP down → vault still works from the local Inbox.
4. **Read-only email.** IMAP `EXAMINE`, single user-scoped `Receipts` folder,
   `last_synced_uid` high-water mark. Never marks/deletes mail server-side.
5. **UI stays thin.** WPF view-models call plain C# services; ingestion,
   extraction, store, and email logic are testable without WPF.

## Component diagram (solution layout, Sprint 1)

```
ReceiptVault.sln
├── src/ReceiptVault            WPF app (shell, views, view-models) ──► single .exe
├── src/ReceiptVault.Core       models, rename rules, regex extractors, recurrence math
├── src/ReceiptVault.Ingestion  FileSystemWatcher, hashing, inbox pipeline, .eml drop
├── src/ReceiptVault.Extraction PdfPig text, Windows OCR, HTML→text
├── src/ReceiptVault.Store      SQLite (Microsoft.Data.Sqlite), FTS5, migrations
├── src/ReceiptVault.Ai         Ollama client, JSON schema prompt, enrichment queue
├── src/ReceiptVault.Email      MailKit IMAP (EXAMINE), MimeKit parse, WebView2 HTML→PDF
└── tests/ReceiptVault.Tests    xUnit — synthetic fixtures only (see 08-testing-qa.md)
```

> One module = one concern. Extract a project only when it earns it; Sprint 1
> may start with fewer projects and split along these seams as modules land.

## Ingestion data flow (file drop)

```
Created event → debounce ~500 ms → exclusive-read retry loop
  → SHA-256 hash → duplicate? (warn, don't re-file)
  → extract text (PdfPig native → Windows OCR fallback for scans/images)
  → regex fields (date/total/vendor candidates)
  → [async] Ollama enrich (queued if offline) → cross-check vs regex
  → Review Card (uncertain = amber) → confirm
  → rename + move to YYYY\MM\ → insert row + FTS5 index
  → recurring match? (mark cycle Paid, flag price hike)
  → warranty/return deadlines computed
```

## Deployment

- **Dev:** `dotnet run` / `dotnet build -c Release` (needs .NET 10 SDK).
- **Shipped (V1.0):** `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true`
  → `ReceiptVault.exe` plus a few native DLLs beside it (WPF/WebView2/SQLite) — ship the
  folder as one ZIP (see the GitHub release). First run shows the setup wizard (vault folder,
  Ollama detection, optional IMAP), then creates the vault + `vault.db` at the chosen root;
  the chosen root persists in `%LocalAppData%\ReceiptVault\settings.json`.
- **Runtime data:** vault files + `vault.db` in the user's Documents;
  logs (redacted) under `%LocalAppData%\ReceiptVault\logs\`.

## Key cross-cuts

- **Logging:** structured, file-sunk (Serilog), secrets/receipt bodies redacted.
- **Errors:** ingestion never blocks on one bad file — quarantine to
  `Inbox\_failed\` + log + Review flag.
- **Config:** local JSON under vault dir for paths/ports only — never passwords.
