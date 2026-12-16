namespace ReceiptVault.Email;

/// <summary>A parsed email attachment with its bytes already loaded (capped at read time).</summary>
public sealed record EmailAttachmentData(
    string FileName,
    string ContentType,
    string? ContentId,
    string? ContentDisposition,
    byte[] Data);

/// <summary>Everything the ingestion service needs from one email — no MimeKit types leak out.</summary>
public sealed record ParsedEmail(
    string? MessageId,
    string? Subject,
    string? FromAddress,
    DateOnly? ReceivedDate,
    string? TextBody,
    string? HtmlBody,
    IReadOnlyList<EmailAttachmentData> Attachments);
