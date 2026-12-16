# CHANGELOG.md

All notable changes to Receipt Vault. Format follows
[Keep a Changelog](https://keepachangelog.com/) · Versioning: [SemVer](https://semver.org/).

## [Unreleased]

### Added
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
