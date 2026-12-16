# Receipt Vault

**Local Smart Receipt, Bill & Warranty Vault — 100% local Windows desktop app, shipped as a single `.exe`.**

Drop any receipt PDF, screenshot, invoice, warranty card, or emailed receipt into a watched folder (or your `Receipts` mailbox). Receipt Vault extracts fields with Windows OCR + a local LLM (Ollama), renames the file cleanly, tracks recurring bills/subscriptions and repeat chores, and alerts you before warranties expire or renewals hit.

Zero cloud accounts. Zero bank-linking. Your files stay as plain PDFs/PNGs in ordinary Windows folders — never trapped in a database blob.

> **Status:** **V1.0 released** — Core Vault + Ollama enrichment + Review/warranties + recurring + email (`.eml` drops and automatic read-only IMAP sync) + CSV/ZIP export + double-charge guard + OCR Grabber handoff. Sprint 8 polish+audit (incl. dark mode) is complete on `main` and will ride the next release. See the [sprint roadmap](docs/architecture-suite/07-sprint-roadmap.md).

## Download

Grab `ReceiptVault-1.0.0-win-x64.zip` from the [latest GitHub release](https://github.com/jamesdileva/receipt-vault/releases/latest),
extract anywhere, and run `ReceiptVault.exe` — no installer, and no .NET runtime needed (self-contained).
First run shows a short wizard: pick your vault folder, see whether local Ollama was detected, optionally set up IMAP email sync. Everything else (Inbox folder, database) is created for you.

![License: MIT](https://img.shields.io/badge/License-MIT-success.svg)

## Why

- **vs. Paperless-ngx:** No Docker, database server, or Linux/NAS maintenance — a native Windows app with SQLite and a watched folder in one executable.
- **vs. Rocket Money / subscription trackers:** No bank credentials (no Plaid), no subscription fee to tell you what you pay for. It reads *your own* invoices locally and works for cash, card, PayPal, and crypto purchases alike.

## Features

| Area | What |
|---|---|
| Ingestion | Watched `Inbox` folder + drag-and-drop (PDF, PNG/JPG, `.eml`/`.msg`); read-only IMAP sync of a single `Receipts` folder |
| Extraction | Native PDF text first (`PdfPig`), `Windows.Media.Ocr` for images/scans, local Ollama JSON extraction with regex fallbacks — works even if Ollama is stopped (enrichment queues) |
| Organization | Auto-rename to `YYYY-MM-DD_Vendor_Item_Amount.pdf`, SHA-256 dedupe, SQLite FTS5 full-text search over every line item |
| Review | Review/Confirm Card for new items; uncertain fields flagged, LLM totals cross-checked against raw OCR text |
| Tracking | Recurring bills/subscriptions + repeat chores (e.g. HVAC filter, oil change), silent price-hike detection, warranty & return-window countdowns |
| Export | One-click CSV / ZIP bundle by date range or category for tax time |
| Email | `.eml` drop → attachments saved / HTML body → clean PDF archive (WebView2), tracking pixels blocked, credentials in Windows Credential Manager (DPAPI) — never plaintext |

## Architecture at a glance

```
Inbox / IMAP / .eml / OCR Grabber
        │
        ▼
┌──────────────────────────────┐   vault.db (SQLite + FTS5, metadata + text only)
│  Receipt Vault (.NET 10 WPF) │◄──►  %UserProfile%\Documents\ReceiptVault\YYYY\MM\
│  Ingestion → OCR/PDF → AI    │      (plain renamed PDFs/PNGs — never blobs in DB)
│  → Review → Recurring/Warranty│
└──────────────────────────────┘
        │  http://localhost:11434 (optional)
        ▼
   Ollama local LLM (Qwen 2.5 7B / Llama 3.1 8B class)
```

Full detail: [architecture suite](docs/architecture-suite/) — overview, architecture, data model, modules, tech stack, security, sprint roadmap, testing, risks.

## Tech stack (decided)

- **C# / .NET 10 (`net10.0-windows`), WPF UI** — native `Windows.Media.Ocr`, single-file `dotnet publish` `.exe`
- **SQLite** (`Microsoft.Data.Sqlite`) + FTS5 — one local `vault.db`, files stay on disk as plain PDFs
- **PdfPig** (native PDF text), **Ollama** local LLM (`format: "json"`) + deterministic regex fallback
- **MailKit/MimeKit** (IMAP/MIME), **HtmlAgilityPack** + **WebView2** (HTML email → PDF, tracking-pixel block)
- **MVVM** — CommunityToolkit.Mvvm

## Requirements

- Windows 10/11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (build only — released `.exe` is self-contained)
- [Ollama](https://ollama.com) running locally — **optional**; the vault still indexes everything without it

## Build & run

```powershell
dotnet restore
dotnet build -c Release
dotnet test
dotnet publish src/ReceiptVault -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
# → ReceiptVault.exe (self-contained; no installer, plus a few WPF/SQLite native DLLs beside it)
```

Drop receipt files (PDF/PNG/JPG/TXT) into `%UserProfile%\Documents\ReceiptVault\Inbox\`;
the app files them renamed into `YYYY\MM\` and indexes them for full-text search.

## Sprint workflow

Every sprint: **Plan + Scope → Implement → Test + Verify → Commit + Push.**
Details and gates: [`docs/architecture-suite/07-sprint-roadmap.md`](docs/architecture-suite/07-sprint-roadmap.md). Progress log: [`WORKLOG.md`](WORKLOG.md). Agent rules: [`AGENTS.md`](AGENTS.md).

## Privacy rules (non-negotiable)

- Local-first: no telemetry, no cloud, no bank-linking.
- IMAP passwords only in Windows Credential Manager / DPAPI — never in `.json`/`.env`, never committed.
- Real receipts are private data: **never commit receipts, `vault.db`, or anything from the vault folder** (see `.gitignore`) — tests use synthetic fixtures only.

## Source blueprints

- `docs/blueprints/local-receipt-bill-warranty-vault-blueprint.md` — original product blueprint
- `docs/blueprints/email-imap-receipt-ingestion-module.md` — email/IMAP ingestion add-on

## Licence

MIT — see [`LICENSE`](LICENSE).
