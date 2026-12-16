using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Store;

/// <summary>
/// SQLite store (metadata + extracted text only — never file blobs).
/// Schema is versioned via <c>PRAGMA user_version</c>; a <c>vault.db.bak-*</c> backup
/// is taken before any upgrade. See docs/architecture-suite/03-data-model.md.
/// </summary>
public sealed partial class SqliteDocumentStore(VaultPaths paths, ILogger<SqliteDocumentStore> logger) : IDocumentStore
{
    public const int LatestVersion = 4;

    private const string SchemaV1 = """
        CREATE TABLE IF NOT EXISTS documents (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            file_hash TEXT UNIQUE NOT NULL,
            relative_path TEXT NOT NULL,
            vendor TEXT NOT NULL,
            purchase_date TEXT NOT NULL,
            total_amount REAL,
            currency TEXT DEFAULT 'USD',
            category TEXT,
            doc_type TEXT,
            warranty_expires TEXT,
            return_expires TEXT,
            items_summary TEXT,
            raw_ocr_text TEXT,
            needs_review INTEGER DEFAULT 1,
            source_type TEXT DEFAULT 'file',
            email_message_id TEXT UNIQUE,
            email_subject TEXT,
            created_at TEXT DEFAULT CURRENT_TIMESTAMP
        );
        CREATE VIRTUAL TABLE IF NOT EXISTS documents_fts USING fts5(
            vendor, items_summary, raw_ocr_text, content='documents', content_rowid='id'
        );
        CREATE TABLE IF NOT EXISTS recurring_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            vendor TEXT,
            kind TEXT NOT NULL,
            amount REAL,
            cadence_days INTEGER NOT NULL,
            next_due_date TEXT NOT NULL,
            auto_renew INTEGER DEFAULT 1,
            notes TEXT
        );
        CREATE TABLE IF NOT EXISTS email_sources (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            account_label TEXT NOT NULL,
            imap_host TEXT NOT NULL,
            imap_port INTEGER DEFAULT 993,
            username TEXT NOT NULL,
            folder_name TEXT NOT NULL,
            last_synced_uid INTEGER DEFAULT 0,
            last_synced_at TEXT
        );
        CREATE TABLE IF NOT EXISTS enrichment_queue (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            document_id INTEGER NOT NULL REFERENCES documents(id),
            status TEXT NOT NULL DEFAULT 'pending',
            attempts INTEGER DEFAULT 0,
            created_at TEXT DEFAULT CURRENT_TIMESTAMP
        );
        """;

    // v1 -> v2 (Sprint 2): AI billing cycle + Review Card uncertainty flags.
    private const string SchemaV2 = """
        ALTER TABLE documents ADD COLUMN billing_cycle TEXT;
        ALTER TABLE documents ADD COLUMN review_flags TEXT;
        """;

    // v2 -> v3 (Sprint 3): last-cycle tracking + matched-payment history for recurring items.
    private const string SchemaV3 = """
        ALTER TABLE recurring_items ADD COLUMN last_amount REAL;
        ALTER TABLE recurring_items ADD COLUMN last_paid_date TEXT;
        ALTER TABLE recurring_items ADD COLUMN last_document_id INTEGER;
        CREATE TABLE IF NOT EXISTS recurring_payments (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            recurring_item_id INTEGER NOT NULL REFERENCES recurring_items(id),
            document_id INTEGER,
            amount REAL,
            paid_date TEXT NOT NULL,
            created_at TEXT DEFAULT CURRENT_TIMESTAMP
        );
        """;

    // v3 -> v4 (Sprint 4): processed-email registry for Message-ID dedupe.
    // (documents.email_message_id stays the per-document provenance stamp;
    // this table is the authoritative "have we seen this email" check, since
    // one email can file several documents sharing a single Message-ID.)
    private const string SchemaV4 = """
        CREATE TABLE IF NOT EXISTS email_messages (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            email_message_id TEXT UNIQUE NOT NULL,
            subject TEXT,
            source_type TEXT NOT NULL DEFAULT 'eml',
            received_date TEXT,
            created_at TEXT DEFAULT CURRENT_TIMESTAMP
        );
        """;

    public void Initialize()
    {
        paths.EnsureCreated();
        var existed = File.Exists(paths.DatabasePath) && new FileInfo(paths.DatabasePath).Length > 0;

        using var conn = OpenConnection();
        var version = GetUserVersion(conn);
        if (version > LatestVersion)
            throw new InvalidOperationException(
                $"vault.db schema version {version} is newer than this app supports ({LatestVersion}).");

        if (version >= LatestVersion) return;

        if (existed)
        {
            var backup = paths.DatabasePath + ".bak-" +
                         DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            File.Copy(paths.DatabasePath, backup, overwrite: false);
            logger.LogInformation("Backed up vault.db to {Backup} before migration from v{Version}", Path.GetFileName(backup), version);
        }

        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            // Sequential migrations: v0 creates the base schema, then each step upgrades in place.
            string[] steps = [SchemaV1, SchemaV2, SchemaV3, SchemaV4];
            cmd.CommandText = string.Concat(steps.Skip(version));
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"PRAGMA user_version = {LatestVersion};";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        logger.LogInformation("Initialized vault.db at schema v{Version}", LatestVersion);
    }

    public DocumentRecord? GetByHash(string fileHash)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM documents WHERE file_hash = $hash LIMIT 1;";
        cmd.Parameters.AddWithValue("$hash", fileHash);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadDocument(reader) : null;
    }

    public long Insert(DocumentRecord document)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO documents
                    (file_hash, relative_path, vendor, purchase_date, total_amount, currency,
                     category, doc_type, warranty_expires, return_expires, items_summary,
                     raw_ocr_text, needs_review, source_type, email_message_id, email_subject,
                     billing_cycle, review_flags)
                VALUES
                    ($hash, $path, $vendor, $date, $total, $currency,
                     $category, $docType, $warranty, $returnBy, $summary,
                     $raw, $review, $source, $emailId, $emailSubject,
                     $billingCycle, $reviewFlags);
                """;
            cmd.Parameters.AddWithValue("$hash", document.FileHash);
            cmd.Parameters.AddWithValue("$path", document.RelativePath);
            cmd.Parameters.AddWithValue("$vendor", document.Vendor);
            cmd.Parameters.AddWithValue("$date", document.PurchaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$total", document.TotalAmount is { } t ? (object)(double)t : DBNull.Value);
            cmd.Parameters.AddWithValue("$currency", document.Currency);
            cmd.Parameters.AddWithValue("$category", (object?)document.Category ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$docType", (object?)document.DocType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$warranty", document.WarrantyExpires is { } w ? w.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
            cmd.Parameters.AddWithValue("$returnBy", document.ReturnExpires is { } r ? r.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
            cmd.Parameters.AddWithValue("$summary", (object?)document.ItemsSummary ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$raw", document.RawOcrText);
            cmd.Parameters.AddWithValue("$review", document.NeedsReview ? 1 : 0);
            cmd.Parameters.AddWithValue("$source", document.SourceType);
            cmd.Parameters.AddWithValue("$emailId", (object?)document.EmailMessageId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$emailSubject", (object?)document.EmailSubject ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$billingCycle", (object?)document.BillingCycle ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$reviewFlags", (object?)document.ReviewFlags ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        long id;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT last_insert_rowid();";
            id = (long)(cmd.ExecuteScalar() ?? 0L);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO documents_fts (rowid, vendor, items_summary, raw_ocr_text)
                VALUES ($id, $vendor, $summary, $raw);
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$vendor", document.Vendor);
            cmd.Parameters.AddWithValue("$summary", (object?)document.ItemsSummary ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$raw", document.RawOcrText);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
        document.Id = id;
        return id;
    }

    public IReadOnlyList<DocumentRecord> GetAll(int limit = 500)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM documents ORDER BY purchase_date DESC, id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAll(cmd);
    }

    public IReadOnlyList<DocumentRecord> Search(string query, int limit = 500)
    {
        var tokens = TokenRegex().Matches(query ?? string.Empty)
            .Select(m => m.Value).Where(t => t.Length > 0).ToArray();
        if (tokens.Length == 0) return GetAll(limit);

        var match = string.Join(" AND ", tokens.Select(t => $"\"{t.Replace("\"", "\"\"")}\""));

        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT d.* FROM documents d
                JOIN documents_fts f ON f.rowid = d.id
                WHERE documents_fts MATCH $match
                ORDER BY d.purchase_date DESC, d.id DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$match", match);
            cmd.Parameters.AddWithValue("$limit", limit);
            return ReadAll(cmd);
        }
        catch (SqliteException ex)
        {
            logger.LogDebug(ex, "FTS5 search failed for query; falling back to LIKE");
            return SearchLike(query ?? string.Empty, limit);
        }
    }

    private IReadOnlyList<DocumentRecord> SearchLike(string query, int limit)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM documents
            WHERE vendor LIKE $q OR items_summary LIKE $q OR raw_ocr_text LIKE $q
            ORDER BY purchase_date DESC, id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$q", $"%{query}%");
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAll(cmd);
    }

    public int Count()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM documents;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public DocumentRecord? GetById(long id)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM documents WHERE id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadDocument(reader) : null;
    }

    public void EnqueueEnrichment(long documentId)
    {
        ExecuteNonQuery("""
            INSERT INTO enrichment_queue (document_id, status, attempts)
            SELECT $id, 'pending', 0
            WHERE NOT EXISTS (
                SELECT 1 FROM enrichment_queue WHERE document_id = $id AND status = 'pending');
            """, ("$id", documentId));
    }

    public IReadOnlyList<long> GetPendingEnrichmentIds(int limit = 20)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT document_id FROM enrichment_queue
            WHERE status = 'pending' ORDER BY attempts ASC, id ASC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        var ids = new List<long>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) ids.Add(reader.GetInt64(0));
        return ids;
    }

    public void CompleteEnrichment(long documentId) => UpdateQueueRow(documentId, "done");

    public void FailEnrichment(long documentId, bool exhausted) =>
        UpdateQueueRow(documentId, exhausted ? "failed" : "pending");

    public int GetEnrichmentAttempts(long documentId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT attempts FROM enrichment_queue
            WHERE document_id = $id AND status = 'pending' ORDER BY id ASC LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", documentId);
        var result = cmd.ExecuteScalar();
        return result is null ? 0 : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public void UpdateDocumentFields(long id, DocumentFieldUpdate update)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE documents SET
                    vendor = $vendor, purchase_date = $date, total_amount = $total,
                    currency = $currency, category = $category, doc_type = $docType,
                    billing_cycle = $billingCycle, warranty_expires = $warranty,
                    return_expires = $returnBy, items_summary = $summary,
                    needs_review = $review, review_flags = $flags
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$vendor", update.Vendor);
            cmd.Parameters.AddWithValue("$date", FormatDate(update.PurchaseDate));
            cmd.Parameters.AddWithValue("$total", update.TotalAmount is { } t ? (object)(double)t : DBNull.Value);
            cmd.Parameters.AddWithValue("$currency", update.Currency);
            cmd.Parameters.AddWithValue("$category", (object?)update.Category ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$docType", (object?)update.DocType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$billingCycle", (object?)update.BillingCycle ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$warranty", FormatDate(update.WarrantyExpires));
            cmd.Parameters.AddWithValue("$returnBy", FormatDate(update.ReturnExpires));
            cmd.Parameters.AddWithValue("$summary", (object?)update.ItemsSummary ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$review", update.NeedsReview ? 1 : 0);
            cmd.Parameters.AddWithValue("$flags", (object?)update.ReviewFlags ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        // Keep the external-content FTS5 index in step with vendor/summary edits.
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO documents_fts(documents_fts) VALUES('rebuild');";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<DocumentRecord> GetReviewQueue(int limit = 500)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM documents WHERE needs_review = 1
            ORDER BY purchase_date DESC, id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAll(cmd);
    }

    public IReadOnlyList<DocumentRecord> GetActiveWarranties(DateOnly today, int limit = 500)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM documents
            WHERE warranty_expires IS NOT NULL AND warranty_expires >= $today
            ORDER BY warranty_expires ASC, id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$today", FormatDate(today));
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAll(cmd);
    }

    // ── Email messages (Sprint 4) ──────────────────────────────────────────

    public bool TryRecordEmailMessage(string messageId, string? subject, string sourceType, DateOnly? receivedDate)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO email_messages (email_message_id, subject, source_type, received_date)
            VALUES ($messageId, $subject, $sourceType, $receivedDate);
            """;
        cmd.Parameters.AddWithValue("$messageId", messageId);
        cmd.Parameters.AddWithValue("$subject", (object?)subject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sourceType", sourceType);
        cmd.Parameters.AddWithValue("$receivedDate", FormatDate(receivedDate));
        return cmd.ExecuteNonQuery() == 1;
    }

    public bool EmailMessageExists(string messageId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*) FROM email_messages WHERE email_message_id = $messageId;
            """;
        cmd.Parameters.AddWithValue("$messageId", messageId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    public DocumentRecord? GetByEmailMessageId(string messageId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM documents WHERE email_message_id = $messageId LIMIT 1;";
        cmd.Parameters.AddWithValue("$messageId", messageId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadDocument(reader) : null;
    }

    public void UpdateEmailProvenance(long documentId, string sourceType, string? messageId, string? subject)
    {
        ExecuteNonQuery("""
            UPDATE documents
            SET source_type = $sourceType, email_message_id = $messageId, email_subject = $subject
            WHERE id = $id;
            """,
            ("$id", (object)documentId),
            ("$sourceType", (object)sourceType),
            ("$messageId", (object?)messageId ?? DBNull.Value),
            ("$subject", (object?)subject ?? DBNull.Value));
    }

    // ── IMAP sync sources (Sprint 5) ───────────────────────────────────────

    public long InsertEmailSource(EmailSourceRecord source)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO email_sources
                (account_label, imap_host, imap_port, username, folder_name, last_synced_uid, last_synced_at)
            VALUES
                ($label, $host, $port, $username, $folder, $uid, $syncedAt);
            SELECT last_insert_rowid();
            """;
        AddEmailSourceParameters(cmd, source);
        var id = (long)(cmd.ExecuteScalar() ?? 0L);
        source.Id = id;
        return id;
    }

    public void UpdateEmailSource(EmailSourceRecord source)
    {
        ExecuteNonQuery("""
            UPDATE email_sources SET
                account_label = $label, imap_host = $host, imap_port = $port,
                username = $username, folder_name = $folder,
                last_synced_uid = $uid, last_synced_at = $syncedAt
            WHERE id = $id;
            """,
            ("$id", (object)source.Id),
            ("$label", (object)source.AccountLabel),
            ("$host", (object)source.ImapHost),
            ("$port", (object)source.ImapPort),
            ("$username", (object)source.Username),
            ("$folder", (object)source.FolderName),
            ("$uid", (object)source.LastSyncedUid),
            ("$syncedAt", source.LastSyncedAt is { } t
                ? (object)t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : DBNull.Value));
    }

    public void DeleteEmailSource(long id)
    {
        ExecuteNonQuery("DELETE FROM email_sources WHERE id = $id;", ("$id", (object)id));
    }

    public IReadOnlyList<EmailSourceRecord> GetEmailSources()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM email_sources ORDER BY id ASC;";
        var sources = new List<EmailSourceRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) sources.Add(ReadEmailSource(reader));
        return sources;
    }

    public EmailSourceRecord? GetEmailSourceById(long id)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM email_sources WHERE id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadEmailSource(reader) : null;
    }

    public void UpdateEmailSourceSync(long id, long lastSyncedUid)
    {
        ExecuteNonQuery("""
            UPDATE email_sources
            SET last_synced_uid = $uid,
                last_synced_at = $syncedAt
            WHERE id = $id;
            """,
            ("$id", (object)id),
            ("$uid", (object)lastSyncedUid),
            ("$syncedAt", (object)DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
    }

    private static void AddEmailSourceParameters(SqliteCommand cmd, EmailSourceRecord source)
    {
        cmd.Parameters.AddWithValue("$label", source.AccountLabel);
        cmd.Parameters.AddWithValue("$host", source.ImapHost);
        cmd.Parameters.AddWithValue("$port", source.ImapPort);
        cmd.Parameters.AddWithValue("$username", source.Username);
        cmd.Parameters.AddWithValue("$folder", source.FolderName);
        cmd.Parameters.AddWithValue("$uid", source.LastSyncedUid);
        cmd.Parameters.AddWithValue("$syncedAt", source.LastSyncedAt is { } t
            ? t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : DBNull.Value);
    }

    private static EmailSourceRecord ReadEmailSource(SqliteDataReader reader)
    {
        static string? GetString(SqliteDataReader r, string name)
        {
            var ordinal = r.GetOrdinal(name);
            return r.IsDBNull(ordinal) ? null : r.GetString(ordinal);
        }

        var syncedText = GetString(reader, "last_synced_at");
        return new EmailSourceRecord
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            AccountLabel = GetString(reader, "account_label") ?? string.Empty,
            ImapHost = GetString(reader, "imap_host") ?? string.Empty,
            ImapPort = reader.GetInt32(reader.GetOrdinal("imap_port")),
            Username = GetString(reader, "username") ?? string.Empty,
            FolderName = GetString(reader, "folder_name") ?? string.Empty,
            LastSyncedUid = reader.GetInt64(reader.GetOrdinal("last_synced_uid")),
            LastSyncedAt = syncedText is not null &&
                           DateTime.TryParseExact(syncedText, "yyyy-MM-dd HH:mm:ss",
                               CultureInfo.InvariantCulture, DateTimeStyles.None, out var synced)
                ? synced
                : null,
        };
    }

    // ── Export + double-charge guard (Sprint 6) ────────────────────────────

    public IReadOnlyList<DocumentRecord> GetDocumentsForExport(DateOnly? from, DateOnly? to, string? category)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string>();
        if (from is { } f) { clauses.Add("purchase_date >= $from"); cmd.Parameters.AddWithValue("$from", FormatDate(f)); }
        if (to is { } t) { clauses.Add("purchase_date <= $to"); cmd.Parameters.AddWithValue("$to", FormatDate(t)); }
        if (!string.IsNullOrWhiteSpace(category)) { clauses.Add("category = $category"); cmd.Parameters.AddWithValue("$category", category); }

        cmd.CommandText = "SELECT * FROM documents" +
            (clauses.Count > 0 ? " WHERE " + string.Join(" AND ", clauses) : string.Empty) +
            " ORDER BY purchase_date ASC, id ASC;";
        return ReadAll(cmd);
    }

    public IReadOnlyList<DocumentRecord> GetByVendorDateTotal(string vendor, DateOnly purchaseDate, decimal total)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM documents
            WHERE vendor = $vendor COLLATE NOCASE
              AND purchase_date = $date
              AND total_amount IS NOT NULL
              AND ABS(total_amount - $total) < 0.01
            ORDER BY id ASC;
            """;
        cmd.Parameters.AddWithValue("$vendor", vendor);
        cmd.Parameters.AddWithValue("$date", FormatDate(purchaseDate));
        cmd.Parameters.AddWithValue("$total", (double)total);
        return ReadAll(cmd);
    }

    // ── Recurring items (Sprint 3) ─────────────────────────────────────────

    public long InsertRecurring(RecurringItem item)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO recurring_items
                (title, vendor, kind, amount, cadence_days, next_due_date,
                 auto_renew, notes, last_amount, last_paid_date, last_document_id)
            VALUES
                ($title, $vendor, $kind, $amount, $cadence, $nextDue,
                 $autoRenew, $notes, $lastAmount, $lastPaid, $lastDoc);
            SELECT last_insert_rowid();
            """;
        AddRecurringParameters(cmd, item);
        var id = (long)(cmd.ExecuteScalar() ?? 0L);
        item.Id = id;
        return id;
    }

    public void UpdateRecurring(RecurringItem item)
    {
        ExecuteNonQuery("""
            UPDATE recurring_items SET
                title = $title, vendor = $vendor, kind = $kind, amount = $amount,
                cadence_days = $cadence, next_due_date = $nextDue, auto_renew = $autoRenew,
                notes = $notes, last_amount = $lastAmount, last_paid_date = $lastPaid,
                last_document_id = $lastDoc
            WHERE id = $id;
            """, RecurringParameters(item).Append(("$id", (object)item.Id)).ToArray());
    }

    public void DeleteRecurring(long id)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM recurring_payments WHERE recurring_item_id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM recurring_items WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<RecurringItem> GetAllRecurring()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM recurring_items ORDER BY next_due_date ASC, id ASC;
            """;
        return ReadAllRecurring(cmd);
    }

    public RecurringItem? GetRecurringById(long id)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM recurring_items WHERE id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRecurring(reader) : null;
    }

    public IReadOnlyList<RecurringPayment> GetPayments(long recurringItemId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM recurring_payments WHERE recurring_item_id = $id
            ORDER BY paid_date DESC, id DESC;
            """;
        cmd.Parameters.AddWithValue("$id", recurringItemId);
        var payments = new List<RecurringPayment>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            payments.Add(new RecurringPayment
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                RecurringItemId = recurringItemId,
                DocumentId = reader.IsDBNull(reader.GetOrdinal("document_id"))
                    ? null : reader.GetInt64(reader.GetOrdinal("document_id")),
                Amount = reader.IsDBNull(reader.GetOrdinal("amount"))
                    ? null : (decimal)reader.GetDouble(reader.GetOrdinal("amount")),
                PaidDate = DateOnly.TryParseExact(
                    reader.GetString(reader.GetOrdinal("paid_date")),
                    "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? d : DateOnly.MinValue,
            });
        }
        return payments;
    }

    public long InsertRecurringPayment(long recurringItemId, long? documentId, decimal? amount, DateOnly paidDate)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO recurring_payments (recurring_item_id, document_id, amount, paid_date)
            VALUES ($itemId, $docId, $amount, $paidDate);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$itemId", recurringItemId);
        cmd.Parameters.AddWithValue("$docId", documentId is { } d ? (object)d : DBNull.Value);
        cmd.Parameters.AddWithValue("$amount", amount is { } a ? (object)(double)a : DBNull.Value);
        cmd.Parameters.AddWithValue("$paidDate", FormatDate(paidDate));
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private static (string Name, object Value)[] RecurringParameters(RecurringItem item) =>
    [
        ("$title", (object)item.Title),
        ("$vendor", (object?)item.Vendor ?? DBNull.Value),
        ("$kind", (object)item.Kind),
        ("$amount", item.Amount is { } a ? (object)(double)a : DBNull.Value),
        ("$cadence", (object)item.CadenceDays),
        ("$nextDue", (object)FormatDate(item.NextDueDate)),
        ("$autoRenew", (object)(item.AutoRenew ? 1 : 0)),
        ("$notes", (object?)item.Notes ?? DBNull.Value),
        ("$lastAmount", item.LastAmount is { } la ? (object)(double)la : DBNull.Value),
        ("$lastPaid", FormatDate(item.LastPaidDate)),
        ("$lastDoc", item.LastDocumentId is { } ld ? (object)ld : DBNull.Value),
    ];

    private static void AddRecurringParameters(SqliteCommand cmd, RecurringItem item)
    {
        foreach (var (name, value) in RecurringParameters(item))
            cmd.Parameters.AddWithValue(name, value);
    }

    private static List<RecurringItem> ReadAllRecurring(SqliteCommand cmd)
    {
        var items = new List<RecurringItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) items.Add(ReadRecurring(reader));
        return items;
    }

    private static RecurringItem ReadRecurring(SqliteDataReader reader)
    {
        static string? GetString(SqliteDataReader r, string name)
        {
            var ordinal = -1;
            for (var i = 0; i < r.FieldCount; i++)
                if (r.GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase)) { ordinal = i; break; }
            return ordinal < 0 || r.IsDBNull(ordinal) ? null : r.GetString(ordinal);
        }

        static DateOnly? GetDate(SqliteDataReader r, string name)
        {
            var s = GetString(r, name);
            return s is not null && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        static int OrdinalOf(SqliteDataReader r, string name)
        {
            for (var i = 0; i < r.FieldCount; i++)
                if (r.GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static decimal? GetAmount(SqliteDataReader r, string name)
        {
            var ordinal = OrdinalOf(r, name);
            return ordinal < 0 || r.IsDBNull(ordinal) ? null : (decimal)r.GetDouble(ordinal);
        }

        static long? GetLong(SqliteDataReader r, string name)
        {
            var ordinal = OrdinalOf(r, name);
            return ordinal < 0 || r.IsDBNull(ordinal) ? null : r.GetInt64(ordinal);
        }

        return new RecurringItem
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            Title = GetString(reader, "title") ?? string.Empty,
            Vendor = GetString(reader, "vendor"),
            Kind = GetString(reader, "kind") ?? RecurringItem.KindBill,
            Amount = GetAmount(reader, "amount"),
            CadenceDays = reader.GetInt32(reader.GetOrdinal("cadence_days")),
            NextDueDate = GetDate(reader, "next_due_date") ?? DateOnly.MinValue,
            AutoRenew = reader.GetInt32(reader.GetOrdinal("auto_renew")) != 0,
            Notes = GetString(reader, "notes"),
            LastAmount = GetAmount(reader, "last_amount"),
            LastPaidDate = GetDate(reader, "last_paid_date"),
            LastDocumentId = GetLong(reader, "last_document_id"),
        };
    }

    private void UpdateQueueRow(long documentId, string status)
    {
        ExecuteNonQuery("""
            UPDATE enrichment_queue
            SET status = $status, attempts = attempts + 1
            WHERE id = (
                SELECT id FROM enrichment_queue
                WHERE document_id = $id AND status = 'pending'
                ORDER BY id ASC LIMIT 1);
            """, ("$id", documentId), ("$status", status));
    }

    private void ExecuteNonQuery(string sql, params (string Name, object Value)[] parameters)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object FormatDate(DateOnly? date) =>
        date is { } d ? FormatDate(d) : DBNull.Value;

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection($"Data Source={paths.DatabasePath};Mode=ReadWriteCreate;Foreign Keys=True");
        conn.Open();
        return conn;
    }

    private static int GetUserVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<DocumentRecord> ReadAll(SqliteCommand cmd)
    {
        var results = new List<DocumentRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) results.Add(ReadDocument(reader));
        return results;
    }

    private static DocumentRecord ReadDocument(SqliteDataReader reader)
    {
        static string? GetString(SqliteDataReader r, string name)
        {
            var ordinal = -1;
            for (var i = 0; i < r.FieldCount; i++)
                if (r.GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase)) { ordinal = i; break; }
            return ordinal < 0 || r.IsDBNull(ordinal) ? null : r.GetString(ordinal);
        }

        static DateOnly? GetDate(SqliteDataReader r, string name)
        {
            var s = GetString(r, name);
            return s is not null && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        var createdText = GetString(reader, "created_at");
        var totalOrdinal = reader.GetOrdinal("total_amount");

        return new DocumentRecord
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            FileHash = GetString(reader, "file_hash") ?? string.Empty,
            RelativePath = GetString(reader, "relative_path") ?? string.Empty,
            Vendor = GetString(reader, "vendor") ?? string.Empty,
            PurchaseDate = GetDate(reader, "purchase_date") ?? DateOnly.MinValue,
            TotalAmount = reader.IsDBNull(totalOrdinal) ? null : (decimal)reader.GetDouble(totalOrdinal),
            Currency = GetString(reader, "currency") ?? "USD",
            Category = GetString(reader, "category"),
            DocType = GetString(reader, "doc_type"),
            WarrantyExpires = GetDate(reader, "warranty_expires"),
            ReturnExpires = GetDate(reader, "return_expires"),
            ItemsSummary = GetString(reader, "items_summary"),
            RawOcrText = GetString(reader, "raw_ocr_text") ?? string.Empty,
            NeedsReview = reader.GetInt32(reader.GetOrdinal("needs_review")) != 0,
            BillingCycle = GetString(reader, "billing_cycle"),
            ReviewFlags = GetString(reader, "review_flags"),
            SourceType = GetString(reader, "source_type") ?? "file",
            EmailMessageId = GetString(reader, "email_message_id"),
            EmailSubject = GetString(reader, "email_subject"),
            CreatedAt = createdText is not null &&
                        DateTime.TryParseExact(createdText, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)
                ? created
                : DateTime.MinValue,
        };
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex TokenRegex();
}
