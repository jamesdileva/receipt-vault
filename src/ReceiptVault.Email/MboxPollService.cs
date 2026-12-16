using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Email;

/// <summary>
/// Tier 3 (optional): poll a Thunderbird local mbox file for appended messages.
/// Thunderbird stores synced IMAP folders as mbox files under
/// <c>%AppData%\Thunderbird\Profiles\…\ImapMail\…</c> — watching one ingests mail
/// off disk with zero credentials in this app. Offsets are kept in memory; a restart
/// re-reads the file but Message-ID dedupe makes re-processing harmless.
/// New segments are staged as temp <c>.eml</c> files under <c>Inbox\_imap_tmp\</c>
/// and run through the supplied pipeline callback.
/// </summary>
public sealed partial class MboxPollService(
    VaultPaths paths,
    Func<string, CancellationToken, Task<IngestionResult>> processFile,
    ILogger<MboxPollService> logger)
{
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);

    [GeneratedRegex(@"(?m)^From [^\n]*\n")]
    private static partial Regex MboxSeparatorRegex();

    /// <summary>Process any messages appended since the last poll. Returns how many were processed.</summary>
    public async Task<int> PollAsync(string mboxPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mboxPath) || !File.Exists(mboxPath)) return 0;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var length = new FileInfo(mboxPath).Length;
            var offset = _offsets.TryGetValue(mboxPath, out var known) ? known : 0;
            if (length < offset) offset = 0; // file rotated/truncated
            if (length == offset) return 0;

            byte[] appended;
            using (var stream = new FileStream(mboxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                stream.Seek(offset, SeekOrigin.Begin);
                appended = new byte[length - offset];
                await stream.ReadExactlyAsync(appended, cancellationToken);
            }

            var text = Encoding.UTF8.GetString(appended).Replace("\r\n", "\n");
            var segments = MboxSeparatorRegex().Split(text)
                .Select(s => s.Trim())
                .Where(s => s.Contains("Subject:", StringComparison.OrdinalIgnoreCase) ||
                            s.Contains("\n\n", StringComparison.Ordinal))
                .ToArray();

            var tmpDir = Path.Combine(paths.InboxDir, "_imap_tmp");
            Directory.CreateDirectory(tmpDir);

            var processed = 0;
            foreach (var segment in segments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tempPath = Path.Combine(tmpDir, $"mbox-{Guid.NewGuid():N}.eml");
                try
                {
                    await File.WriteAllTextAsync(tempPath, segment + "\n", Encoding.UTF8, cancellationToken);
                    var result = await processFile(tempPath, cancellationToken);
                    logger.LogInformation("Mbox message processed: {Message}", result.Message);
                    processed++;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Mbox message failed to ingest");
                }
                finally
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
                }
            }

            _offsets[mboxPath] = length;
            return processed;
        }
        finally
        {
            _gate.Release();
        }
    }
}
