using System.Net;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Email;

/// <summary>
/// MailKit IMAP client (Sprint 5). Connections are per-operation. Folders are opened
/// <see cref="FolderAccess.ReadOnly"/> — MailKit sends <c>EXAMINE</c>, never
/// <c>SELECT</c> — so the server never sees \Seen flag changes or deletes from us.
/// (06-security-privacy.md: read-only email is a hard rule.)
/// </summary>
public sealed class MailKitImapClient(ILogger<MailKitImapClient> logger) : IImapMailClient
{
    public async Task<IReadOnlyList<string>> ListFoldersAsync(
        ImapConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        using var client = await ConnectAsync(settings, cancellationToken);
        try
        {
            var root = client.PersonalNamespaces.FirstOrDefault();
            if (root is null) return ["INBOX"];

            var folders = await client.GetFoldersAsync(root, subscribedOnly: false, cancellationToken);

            return folders
                .Select(f => f.FullName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        finally
        {
            await DisconnectQuietlyAsync(client, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<ImapFetchedMessage>> FetchNewAsync(
        ImapConnectionSettings settings,
        string folderName,
        long lastSyncedUid,
        CancellationToken cancellationToken = default)
    {
        using var client = await ConnectAsync(settings, cancellationToken);
        try
        {
            var folder = await client.GetFolderAsync(folderName, cancellationToken);
            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken); // EXAMINE, not SELECT

            // Folder is user-scoped to Receipts, so fetching the UID list and filtering
            // by the high-water mark here is cheap and version-proof.
            var allUids = await folder.SearchAsync(SearchQuery.All, cancellationToken);
            var uids = allUids.Where(u => u.Id > lastSyncedUid).ToArray();

            var messages = new List<ImapFetchedMessage>();
            foreach (var uid in uids.OrderBy(u => u.Id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var message = await folder.GetMessageAsync(uid, cancellationToken);
                using var buffer = new MemoryStream();
                message.WriteTo(buffer); // RFC822 bytes — re-enters the normal .eml pipeline
                messages.Add(new ImapFetchedMessage(
                    Uid: uid.Id,
                    RawBytes: buffer.ToArray(),
                    MessageId: message.MessageId,
                    Subject: message.Subject));
            }
            return messages;
        }
        finally
        {
            await DisconnectQuietlyAsync(client, cancellationToken);
        }
    }

    private async Task<ImapClient> ConnectAsync(ImapConnectionSettings settings, CancellationToken cancellationToken)
    {
        var client = new ImapClient();
        try
        {
            var options = settings.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None;
            await client.ConnectAsync(settings.Host, settings.Port, options, cancellationToken);
            await client.AuthenticateAsync(
                new NetworkCredential(settings.Username, settings.Password), cancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private async Task DisconnectQuietlyAsync(ImapClient client, CancellationToken cancellationToken)
    {
        try { await client.DisconnectAsync(true, cancellationToken); }
        catch (Exception ex) { logger.LogDebug(ex, "IMAP disconnect failed (ignored)"); }
    }
}
