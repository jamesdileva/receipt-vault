using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>SQLite-backed document store. Implemented in ReceiptVault.Store.</summary>
public interface IDocumentStore
{
    /// <summary>Create directories, run versioned migrations (with backup-before-upgrade).</summary>
    void Initialize();

    DocumentRecord? GetByHash(string fileHash);

    DocumentRecord? GetById(long id);

    /// <summary>Insert a document + its FTS5 row in one transaction. Sets <see cref="DocumentRecord.Id"/>.</summary>
    long Insert(DocumentRecord document);

    /// <summary>Most recent documents (no search).</summary>
    IReadOnlyList<DocumentRecord> GetAll(int limit = 500);

    /// <summary>Full-text search (FTS5) across vendor, summary and raw text.</summary>
    IReadOnlyList<DocumentRecord> Search(string query, int limit = 500);

    int Count();

    // ── Sprint 2: enrichment queue, review, warranties ───────────────────

    /// <summary>Queue a filed document for LLM enrichment (no-op if unknown id).</summary>
    void EnqueueEnrichment(long documentId);

    /// <summary>Pending enrichment document ids, least-attempted first.</summary>
    IReadOnlyList<long> GetPendingEnrichmentIds(int limit = 20);

    void CompleteEnrichment(long documentId);

    /// <summary>Record a failed attempt; <paramref name="exhausted"/> marks the queue row failed for good.</summary>
    void FailEnrichment(long documentId, bool exhausted);

    /// <summary>Attempts recorded on the pending queue row for a document (0 if none).</summary>
    int GetEnrichmentAttempts(long documentId);

    /// <summary>Apply merged/reviewed fields to a document.</summary>
    void UpdateDocumentFields(long id, DocumentFieldUpdate update);

    /// <summary>Documents awaiting human confirmation, newest first.</summary>
    IReadOnlyList<DocumentRecord> GetReviewQueue(int limit = 500);

    /// <summary>Documents whose warranty has not yet expired, soonest expiry first.</summary>
    IReadOnlyList<DocumentRecord> GetActiveWarranties(DateOnly today, int limit = 500);

    // ── Sprint 3: recurring bills, subscriptions & chores ──────────────────

    long InsertRecurring(RecurringItem item);

    void UpdateRecurring(RecurringItem item);

    void DeleteRecurring(long id);

    /// <summary>All recurring items, soonest due first.</summary>
    IReadOnlyList<RecurringItem> GetAllRecurring();

    RecurringItem? GetRecurringById(long id);

    /// <summary>Matched-invoice history for an item, newest payment first.</summary>
    IReadOnlyList<RecurringPayment> GetPayments(long recurringItemId);

    long InsertRecurringPayment(long recurringItemId, long? documentId, decimal? amount, DateOnly paidDate);

    // ── Sprint 4: email provenance + Message-ID dedupe ─────────────────────

    /// <summary>Record a processed email. Returns false if this Message-ID was already recorded.</summary>
    bool TryRecordEmailMessage(string messageId, string? subject, string sourceType, DateOnly? receivedDate);

    /// <summary>Has this Message-ID already been ingested? (dedupe check before heavy processing)</summary>
    bool EmailMessageExists(string messageId);

    DocumentRecord? GetByEmailMessageId(string messageId);

    /// <summary>Stamp a filed document with its email provenance (source type, Message-ID, subject).</summary>
    void UpdateEmailProvenance(long documentId, string sourceType, string? messageId, string? subject);

    // ── Sprint 5: IMAP sync sources (passwords never stored here) ──────────

    long InsertEmailSource(EmailSourceRecord source);

    void UpdateEmailSource(EmailSourceRecord source);

    void DeleteEmailSource(long id);

    IReadOnlyList<EmailSourceRecord> GetEmailSources();

    EmailSourceRecord? GetEmailSourceById(long id);

    /// <summary>Advance the UID high-water mark + last-sync timestamp after processing a message.</summary>
    void UpdateEmailSourceSync(long id, long lastSyncedUid);

    // ── Sprint 6: export + double-charge guard ─────────────────────────────

    /// <summary>Documents for export, optionally bounded by inclusive date range and/or exact category.</summary>
    IReadOnlyList<DocumentRecord> GetDocumentsForExport(DateOnly? from, DateOnly? to, string? category);

    /// <summary>Same vendor + purchase date + total (within a cent) — double-charge candidates.</summary>
    IReadOnlyList<DocumentRecord> GetByVendorDateTotal(string vendor, DateOnly purchaseDate, decimal total);
}
