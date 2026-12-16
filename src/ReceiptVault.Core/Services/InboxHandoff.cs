namespace ReceiptVault.Core.Services;

/// <summary>
/// The OCR Grabber handoff contract (Sprint 6, module M8): companion tools drop/crop a
/// receipt file into the vault <c>Inbox</c> — via the watched folder or by invoking
/// <c>ReceiptVault.exe --add &lt;file&gt;</c> — and the normal pipeline files it.
/// This copier is the shared implementation: creates the inbox, never overwrites
/// (collision suffixes), refuses directories.
/// </summary>
public static class InboxHandoff
{
    /// <summary>
    /// Parse <c>--add &lt;file&gt;</c> (repeatable) and optional <c>--inbox &lt;dir&gt;</c> from CLI args.
    /// Returns true when at least one <c>--add</c> was present (files may still be empty on a malformed invocation).
    /// </summary>
    public static bool TryParseAddArgs(string[] args, string defaultInboxDir, out List<string> files, out string inboxDir)
    {
        files = [];
        inboxDir = defaultInboxDir;
        var found = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--add", StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                if (i + 1 < args.Length) files.Add(args[++i]);
            }
            else if (args[i].Equals("--inbox", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                inboxDir = args[++i];
            }
        }
        return found;
    }

    public static string CopyToInbox(string sourcePath, string inboxDir)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Handoff source file not found.", sourcePath);

        Directory.CreateDirectory(inboxDir);

        var destination = Path.Combine(inboxDir, Path.GetFileName(sourcePath));
        if (Path.GetFullPath(destination).Equals(Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
            return destination; // already in the inbox — nothing to copy

        var extension = Path.GetExtension(destination);
        var stem = Path.GetFileNameWithoutExtension(destination);
        var candidate = destination;
        for (var i = 2; File.Exists(candidate); i++)
            candidate = Path.Combine(inboxDir, $"{stem}-{i}{extension}");

        File.Copy(sourcePath, candidate, overwrite: false);
        return candidate;
    }
}
