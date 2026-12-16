using MimeKit;

namespace ReceiptVault.Email;

/// <summary>
/// Parses <c>.eml</c> files with MimeKit. Attachment bytes are read with a hard cap
/// (<see cref="MaxAttachmentReadBytes"/>) so one huge attachment can't exhaust memory;
/// oversized parts come back with empty data and are filtered out downstream.
/// </summary>
public sealed class EmlParser
{
    public const int MaxAttachmentReadBytes = 26 * 1024 * 1024;

    public async Task<ParsedEmail> ParseAsync(string path, CancellationToken cancellationToken = default)
    {
        var message = await MimeMessage.LoadAsync(path, cancellationToken);

        var attachments = new List<EmailAttachmentData>();
        foreach (var part in message.Attachments.OfType<MimePart>())
        {
            var data = await ReadCappedAsync(part, cancellationToken);
            attachments.Add(new EmailAttachmentData(
                FileName: string.IsNullOrWhiteSpace(part.FileName) ? "attachment" : part.FileName,
                ContentType: part.ContentType?.MimeType ?? "application/octet-stream",
                ContentId: part.ContentId,
                ContentDisposition: part.ContentDisposition?.Disposition,
                Data: data));
        }

        return new ParsedEmail(
            MessageId: NormalizeMessageId(message.MessageId),
            Subject: message.Subject,
            FromAddress: message.From.Mailboxes.FirstOrDefault()?.Address,
            ReceivedDate: message.Date is { } d ? DateOnly.FromDateTime(d.LocalDateTime) : null,
            TextBody: message.TextBody,
            HtmlBody: message.HtmlBody,
            Attachments: attachments);
    }

    private static string? NormalizeMessageId(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId)) return null;
        var trimmed = messageId.Trim().Trim('<', '>');
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static async Task<byte[]> ReadCappedAsync(MimePart part, CancellationToken cancellationToken)
    {
        if (part.Content is null) return Array.Empty<byte>();
        using var output = new MemoryStream();
        await using var stream = part.Content.Open();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > MaxAttachmentReadBytes)
                return Array.Empty<byte>(); // oversized: filter drops it on size
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
