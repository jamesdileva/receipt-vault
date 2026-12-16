namespace ReceiptVault.Email;

/// <summary>Deterministic Credential Manager target names for IMAP sources.</summary>
public static class CredentialTargets
{
    public static string ForImap(string host, int port, string username) =>
        $"ReceiptVault.IMAP.{host.Trim().ToLowerInvariant()}:{port}:{username.Trim().ToLowerInvariant()}";
}
