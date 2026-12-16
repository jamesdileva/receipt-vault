namespace ReceiptVault.Core.Models;

/// <summary>Everything needed to open one IMAP connection (password in memory only).</summary>
public sealed record ImapConnectionSettings(
    string Host,
    int Port,
    string Username,
    string Password,
    bool UseSsl = true);

/// <summary>One fetched IMAP message as raw RFC822 bytes plus its UID/high-water data.</summary>
public sealed record ImapFetchedMessage(
    long Uid,
    byte[] RawBytes,
    string? MessageId,
    string? Subject);
