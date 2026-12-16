namespace ReceiptVault.Core;

/// <summary>
/// Vault directory layout (docs/architecture-suite/02-architecture.md):
/// <c>%UserProfile%\Documents\ReceiptVault\</c> with <c>Inbox\</c>, <c>YYYY\MM\</c> archive
/// folders and <c>vault.db</c>. Files are plain on disk; the DB stores relative paths only.
/// </summary>
public sealed class VaultPaths
{
    public VaultPaths(string? root = null)
    {
        Root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "ReceiptVault");
    }

    public string Root { get; }
    public string InboxDir => Path.Combine(Root, "Inbox");
    public string FailedDir => Path.Combine(InboxDir, "_failed");
    public string DuplicatesDir => Path.Combine(InboxDir, "_duplicates");
    public string DatabasePath => Path.Combine(Root, "vault.db");

    /// <summary>Directory a document dated <paramref name="date"/> is filed into: <c>YYYY\MM</c>.</summary>
    public string ArchiveDir(DateOnly date) =>
        Path.Combine(Root, date.Year.ToString("0000"), date.Month.ToString("00"));

    /// <summary>DB-relative path stored in SQLite, e.g. <c>2026\12\2026-12-15_Amazon_RTX_249.99.pdf</c>.</summary>
    public static string RelativeArchivePath(DateOnly date, string fileName) =>
        $"{date.Year:0000}\\{date.Month:00}\\{fileName}";

    public string AbsolutePath(string relativePath) => Path.Combine(Root, relativePath);

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(InboxDir);
        Directory.CreateDirectory(FailedDir);
        Directory.CreateDirectory(DuplicatesDir);
    }
}
