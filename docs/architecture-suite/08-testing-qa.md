# 08 — Testing & QA

## Strategy

- **Unit tests (xUnit):** rename rules, regex extractors (totals/dates/vendors),
  recurrence math, warranty/return date math, price-hike detection, migration scripts.
  Logic lives outside WPF so it runs headless.
- **Integration tests:** synthetic PDF/email fixtures through the full pipeline
  (Inbox → text → DB → FTS5 query → renamed file in a temp vault dir).
- **No live services in CI:** Ollama and IMAP are faked/mocked (recorded JSON
  responses; in-memory/temp mailbox). Live smoke checks are manual, listed below.

## Fixtures policy (privacy)

- Only **synthetic** data: invented vendors (`Acme Parts`, `ExampleSoft`), fake
  order numbers, round-trip amounts. Strip EXIF and headers.
- Fixtures live in `tests/ReceiptVault.Tests/Fixtures/` (the one place `.gitignore`
  deliberately allows committed PDFs/PNGs/.eml).
- Never generate fixtures by running a real receipt through the app.

## Manual smoke checklist (per sprint — paste evidence into WORKLOG.md)

- [ ] Drop a synthetic PDF into `Inbox` while Chrome-locked → debounce + retry handles it, file lands renamed.
- [ ] Drop same file twice → duplicate warning, one row.
- [ ] PNG screenshot receipt → Windows OCR text extracted, searchable.
- [ ] Ollama stopped → file still filed via regex; enrichment queued; start Ollama → queue drains.
- [ ] Search a line-item phrase → correct document opens.
- [ ] `.eml` with PDF attachment → attachment filed; HTML-only `.eml` → clean PDF archived, no external images fetched.
- [ ] (Sprint 5+) IMAP sync marks nothing read on the server; second sync fetches zero new messages (UID high-water mark).
- [ ] Published single-file `ReceiptVault.exe` runs from a fresh folder on a machine without the .NET SDK.

## CI (Sprint 1 task)

GitHub Actions on push/PR: `dotnet restore → build -c Release → test`.
Docs-only commits may skip build via paths-ignore. CI must be green before merge —
same gate as local (see `AGENTS.md`: never commit on a red build).
