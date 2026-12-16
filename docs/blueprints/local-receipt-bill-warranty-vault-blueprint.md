# Standalone App Blueprint: Local Smart Receipt, Bill & Subscription Vault

**Target Replacements:** Expensify + Paperless-ngx (Simplified) + Rocket Money / Bobby (Subscription & Bill Trackers)  
**Core Philosophy:** Drop any receipt PDF, screenshot, invoice, or warranty card into a folder (or snap it with the OCR grabber). A 100% local pipeline extracts key fields using Windows OCR + a local LLM, renames the file cleanly, tracks recurring bills/subscriptions, and alerts you before warranties expire or renewals hit—zero cloud accounts, zero bank-linking privacy risks.

---

## 1. Why This Beats Existing Tools

* **vs. Paperless-ngx:** Paperless-ngx is awesome, but requires Docker, a database server, and Linux/NAS maintenance. A native Windows desktop app with SQLite + a local watched folder gives 90% of the value in a single executable.
* **vs. Rocket Money / Mint / Subscription Trackers:** Commercial subscription trackers demand bank-account credentials (Plaid) and charge recurring fees just to tell you what you're paying for. Reading your own invoices/receipts locally gives complete privacy and works for cash, card, crypto, and PayPal purchases alike.

---

## 2. Recommended Tech Stack

* **Backend / Core Engine:** **C# (.NET 8/9)** or **Python + FastAPI / Electron / Tauri**
  * **Storage:** **SQLite** (single local `vault.db` file) + a plain organized folder of renamed PDFs/images (`%UserProfile%\Documents\ReceiptVault\YYYY\MM\`) so your files are never trapped in a proprietary format.
  * **OCR Layer:** Built-in `Windows.Media.Ocr` for images/screenshots + `PdfPig` / `PyMuPDF` (`fitz`) to extract native text from digital PDFs directly (falling back to OCR only for scanned/image PDFs).
  * **AI Extraction Layer:** Local LLM via **Ollama** (`http://localhost:11434/api/generate` with `format: "json"`) running a fast 3B–8B model (e.g., Qwen 2.5 7B or Llama 3.1 8B) with deterministic regex fallbacks for dates and dollar amounts.

---

## 3. Core Modules

### Module 1: Watched-Folder Ingestion & Auto-Renamer
* **How It Works:**
  1. Monitor a `ReceiptVault\Inbox` folder via `FileSystemWatcher` (or drag-and-drop onto the app window).
  2. Extract raw text (native PDF text first; `Windows.Media.Ocr` for PNG/JPG/scanned PDFs).
  3. Pass the raw text to the local LLM with a strict JSON schema prompt requesting:
     * `vendor` (normalized name, e.g., `"Amazon"`, `"Newegg"`, `"Best Buy"`)
     * `date` (`YYYY-MM-DD`)
     * `total_amount` (decimal)
     * `currency` (`USD`, etc.)
     * `category` (`Hardware`, `Software/Subscription`, `Utilities`, `Groceries`, `Medical`, `Auto`, `Other`)
     * `document_type` (`One-Time Receipt`, `Recurring Bill/Subscription`, `Warranty/Manual`)
     * `billing_cycle` (`null`, `Monthly`, `Yearly`, `Quarterly`)
     * `warranty_months` (inferred or explicit warranty duration)
     * `items_summary` (1-line summary of what was bought)
  4. Move and rename the original file to:  
     `YYYY-MM-DD_Vendor_ItemSummary_Amount.pdf` (e.g., `2026-12-15_Amazon_RTX3060_249.99.pdf`).

### Module 2: Recurring Bills, Subscriptions & Repeat Chores Tracker
* **Automated Detection + Manual Schedules:**
  * Whenever a document is tagged as `Recurring Bill/Subscription` (or you log a recurring item manually without a receipt, like rent, internet, gym, or domain renewals), it adds an entry to the **Upcoming & Recurring** timeline.
  * **Auto-Matching New Invoices:** When next month's invoice hits the `Inbox`, the app matches the vendor and marks that cycle **Paid**, updating your actual spend history and flagging any silent price increases (e.g., *"Spotify increased from $11.99 to $12.99"*).
* **Repeat Chores / Maintenance Reminders (Home, Auto & Tech):**
  * Extend the exact same recurrence engine to track physical/digital maintenance tied to your purchases—for example:
    * *"Replace HVAC air filter"* (every 90 days)
    * *"Car oil change / tire rotation"* (every 6 months)
    * *"Clean PC dust filters / backup drives"* (every 6 months)
    * *"Cancel free trial before billing date"* (one-time countdown alert)

### Module 3: Warranty & Return-Window Countdown
* Every hardware or electronics receipt automatically calculates two dates:
  * **Return Deadline** (default +30 days from purchase date, customizable per vendor).
  * **Warranty Expiration Date** (default +12 months, or parsed from receipt/manual).
* Displays an **"Active Warranties"** tab so if a monitor, GPU, or appliance dies 10 months later, you find the exact PDF receipt in 2 seconds.

---

## 4. High-Value Enhancements

* **Quick-Search & Tax/Expense Export:** Instant full-text search across every OCR'd receipt line item (e.g., searching `"thermal paste"` finds the exact Amazon invoice from 2024) + one-click **CSV / ZIP Bundle Export** filtered by date range or category for tax time.
* **Duplicate File & Double-Charge Guard:** Compute a SHA-256 hash of every ingested file (plus check for same `Vendor + Date + Total`) so dropping the same PDF twice warns you instead of creating duplicate records.
* **Offline Fallback (Works Even If Ollama Is Stopped):** If Ollama isn't running when you drop a file in, queue the LLM enrichment for later while still immediately running OCR, regex date/total extraction, and indexing the file so nothing ever blocks.
* **Integration with Global OCR Grabber:** Add a **"Send to Receipt Vault"** button in your Global OCR Grabber so you can crop an on-screen order confirmation screen in a browser and file it directly without even printing to PDF.

---

## 5. Pitfalls & Caveats

1. **LLM Hallucinating Totals or Dates on Messy Receipts:**
   * *Problem:* Small local models occasionally confuse a `Subtotal`, `Tax`, `Reward Points`, or `Order ID` with the `Total Amount`, or swap `MM/DD` vs. `DD/MM`.
   * *Mitigation:* Always show a quick **Review / Confirm Card** for newly ingested items (highlighting uncertain fields in amber) and cross-check the LLM's extracted `total_amount` against regex matches of `Total[:\s]*\$?([0-9]+\.[0-9]{2})` in the raw OCR text.
2. **Multi-Page PDF Invoices:**
   * *Problem:* A 5-page invoice often has the line items on pages 1–3 and the grand total on page 4, or terms & conditions on page 5 that blow up token counts.
   * *Mitigation:* Extract text per page, truncate boilerplate legal pages, and pass **Page 1 + Last Page** (or max ~3,000 characters) to the local LLM while storing the full text in SQLite FTS5 (Full-Text Search).
3. **File Locking on `FileSystemWatcher`:**
   * *Problem:* When saving a PDF from Chrome or moving a file into `Inbox`, `FileSystemWatcher.Created` fires *before* the browser finishes writing the file, causing an `IOException: file is being used by another process`.
   * *Mitigation:* Debounce new file events by ~500ms and wrap file reads in a short retry loop checking exclusive read access before processing.
4. **Never Trap User Files in a Database:**
   * *Problem:* Storing PDFs as binary blobs inside SQLite makes the database huge and leaves users stranded if they stop using the app.
   * *Mitigation:* Keep all receipts as standard human-readable PDFs/PNGs in regular Windows folders (`YYYY/Vendor_Date_Amount.pdf`) and store only metadata, extracted text, and relative file paths in SQLite.

---

## 6. SQLite Starter Schema

```sql
CREATE TABLE documents (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    file_hash TEXT UNIQUE NOT NULL,
    relative_path TEXT NOT NULL,
    vendor TEXT NOT NULL,
    purchase_date TEXT NOT NULL,
    total_amount REAL,
    currency TEXT DEFAULT 'USD',
    category TEXT,
    doc_type TEXT, -- 'receipt', 'subscription', 'warranty'
    warranty_expires TEXT,
    return_expires TEXT,
    items_summary TEXT,
    raw_ocr_text TEXT,
    needs_review INTEGER DEFAULT 1,
    created_at TEXT DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE recurring_items (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    title TEXT NOT NULL,
    vendor TEXT,
    kind TEXT NOT NULL, -- 'subscription', 'bill', 'chore'
    amount REAL,
    cadence_days INTEGER NOT NULL, -- 30, 90, 365, etc.
    next_due_date TEXT NOT NULL,
    auto_renew INTEGER DEFAULT 1,
    notes TEXT
);

CREATE VIRTUAL TABLE documents_fts USING fts5(
    vendor, items_summary, raw_ocr_text, content='documents', content_rowid='id'
);
```

---

## 7. Phased Roadmap

* **V1 (Core Vault):** Watched `Inbox` folder + native PDF/Windows OCR text extraction + SQLite FTS5 full-text search + clean file auto-renaming.
* **V2 (Local AI Structuring):** Ollama JSON extraction for Vendor, Date, Total, Category, and Warranty/Return countdown dates + Review Card UI.
* **V3 (Recurring Bills & Chores):** Recurring subscription/bill schedule, price-hike detection when matching new invoices, and repeat maintenance/chore reminders.
