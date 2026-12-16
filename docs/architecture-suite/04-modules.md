# 04 — Modules

Each module maps to a solution concern (see `02-architecture.md`). Sprint
ownership is in `07-sprint-roadmap.md`.

## M1 · Ingestion & auto-renamer (Sprint 1)

- Watch `ReceiptVault\Inbox` via `FileSystemWatcher` + drag-and-drop onto the window.
- **Debounce ~500 ms**, then exclusive-read retry loop (Chrome locks files mid-save → `IOException`).
- SHA-256 the file; if hash (or `Vendor+Date+Total`) matches, warn instead of duplicating.
- Rename to `YYYY-MM-DD_Vendor_ItemSummary_Amount.pdf` and move under `YYYY\MM\`.

## M2 · Text extraction (Sprint 1)

- **Digital PDFs:** PdfPig native text first.
- **Images/scans:** `Windows.Media.Ocr` (built into Windows — no engine download).
- **Multi-page PDFs:** extract per page; send Page 1 + last page (~3k chars max)
  to the LLM, store the *full* text in FTS5. Truncate boilerplate/legal pages.

## M3 · AI structuring + Review Card (Sprint 2)

Local Ollama (`POST http://localhost:11434/api/generate`, `format:"json"`,
3B–8B model e.g. Qwen 2.5 7B / Llama 3.1 8B) returns:

`vendor · date · total_amount · currency · category · document_type ·
billing_cycle · warranty_months · items_summary`

**Hallucination guard (deterministic before clever):**
- Regex-extract totals/dates from raw text (`Total[:\s]*\$?([0-9]+\.[0-9]{2})`, date patterns).
- If LLM `total_amount`/date disagrees → flag uncertain field **amber** on the Review Card; never silently trust the LLM.
- Ollama offline → document still filed via regex; enrichment queued (`enrichment_queue`).

## M4 · Search & export (Sprints 1, 6)

- Instant FTS5 search across vendor, summary, and every OCR'd line item.
- One-click **CSV / ZIP bundle** export filtered by date range/category (tax time).

## M5 · Recurring bills, subscriptions & chores (Sprint 3)

- Document tagged `Recurring Bill/Subscription` (or manual entry) → timeline entry.
- New invoice from same vendor → match cycle **Paid**; compare amount → flag silent price hikes (*"Spotify $11.99 → $12.99"*).
- Same engine for physical chores: HVAC filter (90d), oil change (6mo), PC clean/backup (6mo), free-trial cancel countdown.

## M6 · Warranty & return countdowns (Sprint 2)

- Return deadline: default +30 days (per-vendor overridable). Warranty: default +12 months or parsed duration.
- **Active Warranties** tab: find the exact PDF in seconds when gear dies at month 10.

## M7 · Email ingestion (Sprints 4–5)

Pipeline per message (from `docs/blueprints/email-imap-receipt-ingestion-module.md`):

1. **Dedupe first:** check `email_message_id` — already seen → skip.
2. **Attachments:** `.pdf/.png/.jpg` (ignore <15–20 KB inline logos / `cid:` images) → Inbox pipeline.
3. **HTML body only:** HtmlAgilityPack → clean text for LLM (strip style/script/tracking links, forwarded-chain noise); WebView2 `PrintToPdfAsync` → archived PDF `2026-12-15_Steam_Game_29.99.pdf`.
4. **Privacy:** block external `http/https` image requests in WebView2 (`WebResourceRequested`) — no tracking-pixel IP/open-time leakage.
5. **IMAP (Tier 2):** MailKit, TLS 993, **read-only `EXAMINE`**, only the user's `Receipts` folder (LIST picker, handles Gmail `Receipts/2026` + quoted names), `UID > last_synced_uid` polling/IDLE. Password → Windows Credential Manager/DPAPI only.
6. **Fallbacks:** `.eml`/`.msg` drag-drop and Thunderbird `mbox` watcher need zero credentials.

Also filter split-shipment noise: prefer `Order confirmation`/`Invoice`/`Final Details` over `Shipped` subjects; flag same `Vendor+Date` for confirmation.

## M8 · OCR Grabber integration (Sprint 6) ✅

"Send to Receipt Vault" from the Global OCR Grabber: crop an on-screen order
confirmation → file directly, skipping print-to-PDF. Handoff = watched Inbox
folder (simplest, most robust) or a named-pipe/socket if the grabber is ours to change.
**Implemented:** both folder drop and `ReceiptVault.exe --add <file> [--add …] [--inbox <dir>]`
CLI (shared `InboxHandoff.CopyToInbox`, collision-safe, exits 0 — safe beside a running
instance). The Help tab documents wiring a Grabber button to either form.
