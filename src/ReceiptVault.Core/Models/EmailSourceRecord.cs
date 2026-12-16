namespace ReceiptVault.Core.Models;

/// <summary>
/// One IMAP sync source (Sprint 5). Mirrors <c>email_sources</c> — note there is
/// deliberately **no password column**: the app password lives only in Windows
/// Credential Manager (see <c>ICredentialStore</c>), keyed by host+username.
/// </summary>
public sealed class EmailSourceRecord
{
    public long Id { get; set; }
    public string AccountLabel { get; set; } = string.Empty;
    public string ImapHost { get; set; } = string.Empty;
    public int ImapPort { get; set; } = 993;
    public string Username { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public long LastSyncedUid { get; set; }
    public DateTime? LastSyncedAt { get; set; }

    public string DisplayText =>
        $"{AccountLabel} — {ImapHost}:{ImapPort}/{FolderName} (UID {LastSyncedUid})";
}
