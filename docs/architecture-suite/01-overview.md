# 01 — Product Overview

**Receipt Vault** is a local-first Windows desktop app that files, searches, and
tracks receipts, bills, subscriptions, and warranties — in a single `.exe`, with
no cloud account and no bank linking.

## Problem

Receipts arrive scattered: downloaded PDFs, screenshots/OCR crops, and HTML
receipt emails. Finding one months later ("that GPU invoice from 2024") means
digging through Downloads/email. Cloud tools charge fees and demand bank
credentials (Plaid/Rocket Money); Paperless-ngx needs Docker/Linux upkeep.

## Product in one sentence

Drop anything receipt-like into a watched folder (or a `Receipts` mailbox);
the vault extracts text locally, renames the file cleanly, indexes it for
full-text search, structuring fields with a local LLM when available — and
never puts your files inside a proprietary database.

## Goals

1. **Find any receipt in seconds** — FTS5 full-text search over every OCR'd line item.
2. **File it automatically** — clean rename `YYYY-MM-DD_Vendor_Item_Amount.pdf`, dedupe by hash.
3. **Know what's due** — recurring bills/subscriptions/chores calendar + price-hike flags.
4. **Never miss a warranty/return window** — countdown dates computed per document.
5. **100% private** — local files + SQLite, optional local Ollama, read-only IMAP, credentials only in DPAPI/Credential Manager.
6. **Ship one `.exe`** — self-contained publish, no installer/runtime prerequisite.

## Non-goals (V1)

- Bank linking / Plaid / transaction sync — receipts only, by design.
- Multi-user / server / NAS hosting — single-user Windows desktop.
- Cloud sync or mobile apps.
- Editing PDFs — archive and index only.

## Target user

A Windows power user who buys hardware/software/subscriptions/digital goods,
keeps emailed invoices, wants tax-time export, and refuses cloud credential sharing.

## Success criteria (V1)

- Drop a PDF/PNG/`.eml` in `Inbox` → filed, renamed, searchable within ~seconds (Ollama optional).
- Search `thermal paste` finds the right invoice from a vault of hundreds.
- A hardware receipt shows return + warranty deadlines; a subscription shows next due date and flags price changes.
- HTML receipt email becomes a clean archived PDF with no tracking-pixel leakage.
- Single `ReceiptVault.exe` runs on a clean Windows 10/11 x64 machine with no .NET installed.

## Glossary

| Term | Meaning |
|---|---|
| Vault | `%UserProfile%\Documents\ReceiptVault\` — user files + Inbox |
| Document | One ingested receipt/bill/warranty record (row in `documents`) |
| Inbox | Watched folder where files/emails land before filing |
| Review Card | Confirm UI for newly ingested items; uncertain fields highlighted |
| Recurring item | A bill, subscription, or repeat chore on a cadence |
| OCR Grabber | Companion crop/OCR tool; "Send to Receipt Vault" files a screenshot directly |
