# 09 — Risks & Pitfalls

From the source blueprints, with the mitigation each sprint must implement.
(If a mitigation isn't built yet, the matching roadmap task must say so.)

| # | Risk | Mitigation |
|---|---|---|
| 1 | **LLM hallucinates totals/dates** on messy receipts (subtotal/tax/reward-points vs total; MM/DD vs DD/MM) | Regex cross-check on raw OCR text; mismatches → amber Review Card. Deterministic first, LLM second |
| 2 | **Multi-page PDFs** blow the LLM context (legal boilerplate) | Per-page extraction; LLM gets Page 1 + last page (~3k chars); full text still stored in FTS5 |
| 3 | **File locking** — `FileSystemWatcher.Created` fires before Chrome finishes saving | Debounce ~500 ms + exclusive-read retry loop |
| 4 | **Files trapped in SQLite blobs** | Plain files in `YYYY\MM\`; DB holds metadata/relative paths only |
| 5 | **Inline logos mistaken for receipts** in email (social icons, spacers) | Ignore <15–20 KB parts, tiny dimensions, and `cid:`-referenced inline images |
| 6 | **Gmail folder quirks** (`Receipts/2026`, quoted names with spaces) | `LIST "" "*"` picker dropdown — never make users type raw IMAP paths |
| 7 | **App-password prerequisites** (2FA required; Advanced Protection blocks them) | Wizard documents the 3 steps; `.eml` drop + OCR Grabber as zero-config fallbacks |
| 8 | **Split-shipment emails** (Amazon "Ordered" + partial "Shipped") | Prefer Order-confirmation/Invoice subjects; flag same Vendor+Date for user confirm |
| 9 | **Tracking pixels** leak IP/open-time when rendering HTML mail | Block external requests in WebView2 `WebResourceRequested` |
| 10 | **Silent price hikes** missed on renewals | Vendor match on new invoice → compare amount → flag change |
| 11 | **Schema drift** breaks existing `vault.db` | Versioned migrations + backup-before-upgrade; never silent drops |
| 12 | **Real user data lands in git** | `.gitignore` + synthetic fixtures + pre-commit `git status` check (hard stop in AGENTS.md) |

## Open questions (revisit at sprint planning)

- Default warranty/return windows per vendor category (30d returns / 12mo warranty are starting defaults)?
- OCR Grabber handoff: Inbox folder (simplest) vs named pipe — depends on that tool's interface.
- Should the published exe offer a portable mode (vault beside the exe) vs Documents default? Decide Sprint 7.
