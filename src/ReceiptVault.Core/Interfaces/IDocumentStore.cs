using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>SQLite-backed document store. Implemented in ReceiptVault.Store.</summary>
public interface IDocumentStore
{
    /// <summary>Create directories, run versioned migrations (with backup-before-upgrade).</summary>
    void Initialize();

    DocumentRecord? GetByHash(string fileHash);

    /// <summary>Insert a document + its FTS5 row in one transaction. Sets <see cref="DocumentRecord.Id"/>.</summary>
    long Insert(DocumentRecord document);

    /// <summary>Most recent documents (no search).</summary>
    IReadOnlyList<DocumentRecord> GetAll(int limit = 500);

    /// <summary>Full-text search (FTS5) across vendor, summary and raw text.</summary>
    IReadOnlyList<DocumentRecord> Search(string query, int limit = 500);

    int Count();
}
