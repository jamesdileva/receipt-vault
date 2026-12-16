namespace ReceiptVault.Email;

/// <summary>
/// Decides which email attachments are receipts worth filing (pitfall #5):
/// PDFs/images/text as attachments always qualify (within size limits); inline parts
/// need to be at least 20 KB and not <c>cid:</c>-referenced logos/icons to qualify.
/// </summary>
public static class EmailAttachmentFilter
{
    public const int MinInlineBytes = 20 * 1024;
    public const int MaxAttachmentBytes = 25 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp", ".gif", ".txt",
    };

    public static bool IsQualifying(EmailAttachmentData attachment)
    {
        if (attachment.Data.Length == 0 || attachment.Data.Length > MaxAttachmentBytes) return false;

        var ext = Path.GetExtension(attachment.FileName);
        if (!AllowedExtensions.Contains(ext)) return false;

        var disposition = attachment.ContentDisposition?.Trim().ToLowerInvariant();
        if (disposition == "inline")
        {
            // Company logos / social icons live here: cid-referenced or tiny → not a receipt.
            if (!string.IsNullOrWhiteSpace(attachment.ContentId)) return false;
            if (attachment.Data.Length < MinInlineBytes) return false;
        }

        return true;
    }
}
