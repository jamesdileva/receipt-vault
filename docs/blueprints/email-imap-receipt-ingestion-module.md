# Add-On Module Blueprint: Local Email & IMAP Receipt Ingestion

**Companion To:** `local-receipt-bill-warranty-vault-blueprint.md`  
**Core Philosophy:** Most receipts arrive as HTML emails rather than downloaded PDFs. Instead of complex cloud OAuth verifications or bank-linking APIs, use a read-only IMAP connection scoped strictly to a user-created `"Receipts"` folder/label (plus local `.eml` / Thunderbird support) to pull, render, and archive emailed receipts completely locally.

---

## 1. Ingestion Tiers (From Simplest to Full Auto-Sync)

### Tier 1: Drag-and-Drop `.eml` / `.msg` Files (Zero Credentials)
* **How It Works:** Support dropping saved email files (`.eml` from Thunderbird/webmail or `.msg` from Outlook) directly into `ReceiptVault\Inbox`.
* **Why Start Here:** Zero network code, zero password storage, and reuses the exact same `FileSystemWatcher` pipeline built for PDFs and screenshots.

### Tier 2: Read-Only IMAP Polling on a Single `"Receipts"` Folder (Recommended Automation)
* **How It Works:**
  1. The user sets up a standard filter in Gmail, Outlook, Fastmail, or Proton Mail Bridge (e.g., `subject:(receipt OR invoice OR "order confirmation" OR "payment received")`) that auto-applies a **`Receipts`** label/folder.
  2. The desktop app connects via **IMAP over TLS (Port 993)** using a dedicated **App Password** and selects *only* that `Receipts` folder (`SELECT Receipts`).
  3. On each poll (or IMAP `IDLE` push), it fetches messages whose `UID` is greater than `last_synced_uid` stored in SQLite.
* **Recommended Libraries:**
  * **C# (.NET):** `MailKit` + `MimeKit` (the gold standard for .NET IMAP/MIME parsing).
  * **Python:** Built-in `imaplib` + `email` + `beautifulsoup4`.

### Tier 3: Local Mail Client Bridge (Thunderbird `mbox` Watcher)
* If the user already runs Mozilla Thunderbird on Windows, Thunderbird stores synced folders locally in `%AppData%\Thunderbird\Profiles\...\ImapMail\`.
* Watching a local `"Receipts"` `mbox` file lets the vault ingest emails off disk without storing any email credentials inside the receipt app.

---

## 2. Processing Pipeline: Turning an Email into a Vault Document

When a new email arrives from IMAP or `.eml` drop, run a 4-step local pipeline:

1. **Deduplication Check (Before Heavy Processing):**
   * Extract the email's globally unique `Message-ID` header (e.g., `<abc123@amazon.com>`).
   * Check `email_message_id` in SQLite—if already processed, skip immediately.
2. **Attachment Inspection:**
   * Iterate through MIME parts (`Content-Disposition: attachment`).
   * If a `.pdf`, `.png`, or `.jpg` attachment is present (and isn't a tiny inline logo `< 15 KB` like a social media footer icon), save it directly into `ReceiptVault\Inbox` for standard ingestion.
3. **HTML-to-PDF Archiving + Plain-Text Extraction (When No PDF Attachment Exists):**
   * Many merchants (Amazon, Steam, Apple, Uber, digital subscriptions) put the entire receipt inside the HTML email body with no PDF attached.
   * **Text Extraction for LLM:** Strip `<style>`, `<script>`, and tracking links using `HtmlAgilityPack` (C#) or `BeautifulSoup` (Python) to get clean plain text, then pass it to your local Ollama JSON extractor.
   * **Visual PDF Archive:** Render the HTML email into a clean, self-contained `.pdf` using **WebView2 (`PrintToPdfAsync`)** on Windows so you keep a permanent visual receipt alongside extracted metadata (`2026-12-15_Steam_GamePurchase_29.99.pdf`).
4. **Post-Sync State:**
   * Keep the IMAP connection strictly **read-only** (`EXAMINE` instead of `SELECT`) so the app never accidentally marks emails unread/read or deletes anything from the user's mailbox.

---

## 3. Security & Privacy Best Practices

* **Windows Credential Manager (`DPAPI`):** Never store IMAP app passwords in plaintext `.json` or `.env` files. Encrypt them using Windows `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` or Windows Credential Manager (`CredWrite`).
* **Block Remote Tracking Pixels During HTML-to-PDF Rendering:**
  * Marketing and transactional receipt emails embed `1x1` tracking images (`<img src="https://track.merchant.com/open?id=...">`).
  * Intercept WebView2's `WebResourceRequested` event and block external `http/https` image requests (or strip external `src` attributes before rendering) so viewing or archiving old receipts never leaks your IP address or open timestamps.
* **Strip Forwarded Chain Noise:** If the user manually forwards a receipt email to themselves, strip everything above the `---------- Forwarded message ---------` divider so the LLM parses the merchant's original header/date rather than the user's own email address.

---

## 4. Pitfalls & Caveats

1. **Inline Signature Logos Mistaken for Receipt Images:**
   * *Problem:* HTML emails frequently attach company logos, Twitter/X icons, and spacer GIFs as MIME image parts (`Content-Disposition: inline`).
   * *Mitigation:* Ignore MIME attachments that have a `Content-ID` referenced inside `<img src="cid:...">` or whose file size is under `20 KB` / dimensions under `150x150px`.
2. **Gmail Label Folder Naming Quirks:**
   * *Problem:* In Gmail IMAP, nested labels use forward slashes (`Receipts/2026`), and selecting a folder with spaces requires quotes (`"Receipts Archive"`).
   * *Mitigation:* Query `LIST "" "*"` on initial setup and present a clean dropdown of the user's existing IMAP folders/labels rather than making them type raw folder paths.
3. **App Password Prerequisites:**
   * *Problem:* Gmail and Yahoo require **2-Step Verification (2FA)** to be enabled before generating an App Password, and Google accounts enrolled in *Advanced Protection* disable App Passwords entirely.
   * *Mitigation:* Document the 3-step App Password setup clearly in the app's connection wizard, and keep **`.eml` drag-and-drop** and **Global OCR Grabber** available as zero-config fallbacks.
4. **Multi-Item / Split-Shipment Emails (e.g., Amazon):**
   * *Problem:* Amazon often sends one `"Ordered"` email for 3 items, followed by separate `"Shipped"` emails with partial totals.
   * *Mitigation:* Filter for `"Order confirmation"` / `"Final Details"` / `"Invoice"` subjects rather than `"Shipped"` notifications, and flag items with the same `Vendor + Date` for quick user confirmation.

---

## 5. SQLite Schema Additions (Side-by-Side Extension)

Add these columns/tables to your existing `vault.db` schema to support email tracking cleanly:

```sql
-- Track synced IMAP folders and high-water mark UIDs
CREATE TABLE email_sources (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    account_label TEXT NOT NULL,
    imap_host TEXT NOT NULL,
    imap_port INTEGER DEFAULT 993,
    username TEXT NOT NULL,
    folder_name TEXT NOT NULL, -- e.g., 'Receipts'
    last_synced_uid INTEGER DEFAULT 0,
    last_synced_at TEXT
);

-- Add email provenance columns to the existing documents table
ALTER TABLE documents ADD COLUMN source_type TEXT DEFAULT 'file'; -- 'file', 'imap', 'eml', 'ocr'
ALTER TABLE documents ADD COLUMN email_message_id TEXT UNIQUE;
ALTER TABLE documents ADD COLUMN email_subject TEXT;
```

---

## 6. Phased Implementation Order

1. **Step 1 (`.eml` Parser):** Add `MimeKit` / Python `email` parsing to the existing `Inbox` watcher so any dropped `.eml` file extracts PDF attachments or converts HTML body → PDF + OCR text.
2. **Step 2 (Read-Only IMAP Sync):** Add the IMAP folder picker + Windows Credential Manager password storage + `EXAMINE` UID polling loop.
3. **Step 3 (Tracking Pixel Blocker & Forward Cleaner):** Harden WebView2 HTML-to-PDF rendering to block external tracking pixels and clean forwarded email headers.
