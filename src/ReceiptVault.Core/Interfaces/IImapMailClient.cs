using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>
/// Minimal IMAP surface Receipt Vault needs (Sprint 5): list folders and fetch
/// messages newer than a UID high-water mark — read-only (<c>EXAMINE</c> semantics:
/// the server must never see SELECT, flag changes, or deletes).
/// Implemented with MailKit in ReceiptVault.Email; faked in tests.
/// </summary>
public interface IImapMailClient
{
    Task<IReadOnlyList<string>> ListFoldersAsync(
        ImapConnectionSettings settings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ImapFetchedMessage>> FetchNewAsync(
        ImapConnectionSettings settings,
        string folderName,
        long lastSyncedUid,
        CancellationToken cancellationToken = default);
}
