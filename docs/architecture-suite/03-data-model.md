# 03 — Data Model (SQLite)

One local `vault.db`. **Metadata + extracted text only — never file blobs.**
All schema changes are versioned migrations keyed on `PRAGMA user_version`,
with a `vault.db.bak` backup taken before any upgrade (see `05-tech-stack.md`).

## Tables

### `documents` — one filed receipt/bill/warranty

```sql
CREATE TABLE documents (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    file_hash TEXT UNIQUE NOT NULL,          -- SHA-256, dedupe key
    relative_path TEXT NOT NULL,             -- e.g. 2026\12\2026-12-15_Amazon_RTX3060_249.99.pdf
    vendor TEXT NOT NULL,
    purchase_date TEXT NOT NULL,             -- YYYY-MM-DD
    total_amount REAL,
    currency TEXT DEFAULT 'USD',
    category TEXT,                           -- Hardware|Software/Subscription|Utilities|Groceries|Medical|Auto|Other
    doc_type TEXT,                           -- receipt|subscription|warranty
    warranty_expires TEXT,
    return_expires TEXT,
    items_summary TEXT,
    raw_ocr_text TEXT,                       -- full text for FTS5 (not the file)
    needs_review INTEGER DEFAULT 1,
    source_type TEXT DEFAULT 'file',         -- file|imap|eml|ocr
    email_message_id TEXT UNIQUE,            -- dedupe for email path
    email_subject TEXT,
    created_at TEXT DEFAULT CURRENT_TIMESTAMP
);
```

### `documents_fts` — full-text search (FTS5)

```sql
CREATE VIRTUAL TABLE documents_fts USING fts5(
    vendor, items_summary, raw_ocr_text,
    content='documents', content_rowid='id'
);
-- keep in sync via triggers or insert/update in the same transaction as documents
```

### `recurring_items` — bills, subscriptions, repeat chores

```sql
CREATE TABLE recurring_items (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    title TEXT NOT NULL,
    vendor TEXT,
    kind TEXT NOT NULL,                      -- subscription|bill|chore
    amount REAL,
    cadence_days INTEGER NOT NULL,           -- 30, 90, 365, …
    next_due_date TEXT NOT NULL,
    auto_renew INTEGER DEFAULT 1,
    notes TEXT
);
-- matched payments link back to documents (vendor + amount + cycle) in Sprint 3
```

### `email_sources` — IMAP sync state (no passwords stored here)

```sql
CREATE TABLE email_sources (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    account_label TEXT NOT NULL,
    imap_host TEXT NOT NULL,
    imap_port INTEGER DEFAULT 993,
    username TEXT NOT NULL,
    folder_name TEXT NOT NULL,               -- e.g. 'Receipts'
    last_synced_uid INTEGER DEFAULT 0,       -- high-water mark
    last_synced_at TEXT
    -- the app password lives in Windows Credential Manager / DPAPI, never here
);
```

### `enrichment_queue` — LLM work when Ollama is offline

```sql
CREATE TABLE enrichment_queue (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    document_id INTEGER NOT NULL REFERENCES documents(id),
    status TEXT NOT NULL DEFAULT 'pending',  -- pending|done|failed
    attempts INTEGER DEFAULT 0,
    created_at TEXT DEFAULT CURRENT_TIMESTAMP
);
```

## Invariants

- `file_hash` unique → same file dropped twice = warn, not duplicate row.
- `email_message_id` unique → same email synced twice = skip before heavy work.
- `relative_path` is relative to the vault root — vault stays movable.
- FTS5 indexes `raw_ocr_text` so `"thermal paste"` finds the 2024 invoice.
- Deletes remove the row **and** ask about the file (never silently delete user PDFs).

## Schema versions

- **v1 (Sprint 1):** tables above as written.
- **v2 (Sprint 2):** `ALTER TABLE documents ADD COLUMN billing_cycle TEXT; ADD COLUMN review_flags TEXT;`
  (semicolon-separated flags, e.g. `total_mismatch;date_unverified` — see `EnrichmentMerger`).
  Fresh DBs apply v1+v2 in one init; existing v1 DBs back up to `vault.db.bak-*` then upgrade.
- **v3 (Sprint 3):** `recurring_items` gains `last_amount`, `last_paid_date`, `last_document_id`;
  new `recurring_payments` table (matched-invoice history: item, document, amount, paid_date)
  is the price-change baseline. Migrations now apply sequentially (v1→v2→v3) in one transaction.
- **v4 (Sprint 4):** new `email_messages` table (`email_message_id` UNIQUE, subject, source_type,
  received_date) — the authoritative Message-ID dedupe registry. `documents.email_message_id`
  stays a per-document provenance stamp (first filed document of an email carries it; siblings
  from the same email share subject/source only, since that column is UNIQUE).

## Migration policy

1. Bump `PRAGMA user_version`; migration `n → n+1` is a single ordered script.
2. Copy `vault.db` → `vault.db.bak-<date>` before applying.
3. Wrap in a transaction; never drop a table silently.
4. Test each migration against a synthetic DB in `08-testing-qa.md`.
