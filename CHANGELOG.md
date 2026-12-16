# CHANGELOG.md

All notable changes to Receipt Vault. Format follows
[Keep a Changelog](https://keepachangelog.com/) · Versioning: [SemVer](https://semver.org/).

## [Unreleased]

### Added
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
