using System.Security.Cryptography;

namespace ReceiptVault.Core.Services;

/// <summary>SHA-256 of a file — the dedupe key (same file dropped twice warns instead of duplicating).</summary>
public static class FileHasher
{
    public static string ComputeFileHash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ComputeHash(stream);
    }

    public static string ComputeHash(Stream stream)
    {
        var bytes = SHA256.HashData(stream);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
