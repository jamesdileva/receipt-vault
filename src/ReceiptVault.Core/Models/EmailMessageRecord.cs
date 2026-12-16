namespace ReceiptVault.Core.Models;

/// <summary>
/// One processed email (Sprint 4+, schema v4). The Message-ID dedupe key lives
/// here — not on <c>documents.email_message_id</c> alone — because one email can
/// file several documents (multiple attachments), all sharing one Message-ID.
/// </summary>
public sealed class EmailMessageRecord
{
    public long Id { get; set; }
    public string EmailMessageId { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string SourceType { get; set; } = "eml"; // eml | imap
    public DateOnly? ReceivedDate { get; set; }
}
