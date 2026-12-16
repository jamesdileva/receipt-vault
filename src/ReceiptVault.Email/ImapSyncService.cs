using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Email;

/// <summary>Counts from one IMAP sync pass.</summary>
public sealed record ImapSyncOutcome(int Filed, int Duplicates, int SkippedSubject, int Failed, long LastUid);

/// <summary>
/// Drains IMAP sources (Sprint 5): for each source, fetch messages with
/// <c>UID &gt; last_synced_uid</c>, write each as a temp <c>.eml</c> under
/// <c>Inbox\_imap_tmp\</c>, and run it through the normal ingestion callback
/// (which dedupes by Message-ID, files attachments/renders HTML, queues AI…).
/// The UID high-water mark advances after every message — including skipped
/// shipping notices and failures — so one poison message can't stall sync forever.
/// </summary>
public sealed class ImapSyncService(
    IDocumentStore store,
    ICredentialStore credentials,
    IImapMailClient mailClient,
    VaultPaths paths,
    Func<string, CancellationToken, Task<IngestionResult>> processFile,
    ILogger<ImapSyncService> logger) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public static string CredentialTargetFor(EmailSourceRecord source) =>
        CredentialTargets.ForImap(source.ImapHost, source.ImapPort, source.Username);

    public Task<IReadOnlyList<string>> ListFoldersAsync(
        ImapConnectionSettings settings, CancellationToken cancellationToken = default) =>
        mailClient.ListFoldersAsync(settings, cancellationToken);

    public async Task<ImapSyncOutcome> SyncSourceAsync(long sourceId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await SyncSourceCoreAsync(sourceId, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ImapSyncOutcome> SyncAllAsync(CancellationToken cancellationToken = default)
    {
        var total = new ImapSyncOutcome(0, 0, 0, 0, 0);
        foreach (var source in store.GetEmailSources())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var outcome = await SyncSourceAsync(source.Id, cancellationToken);
                total = new ImapSyncOutcome(
                    total.Filed + outcome.Filed,
                    total.Duplicates + outcome.Duplicates,
                    total.SkippedSubject + outcome.SkippedSubject,
                    total.Failed + outcome.Failed,
                    Math.Max(total.LastUid, outcome.LastUid));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "IMAP sync failed for source {Host}/{Folder}", source.ImapHost, source.FolderName);
            }
        }
        return total;
    }

    private async Task<ImapSyncOutcome> SyncSourceCoreAsync(long sourceId, CancellationToken cancellationToken)
    {
        var source = store.GetEmailSourceById(sourceId)
            ?? throw new InvalidOperationException($"IMAP source {sourceId} not found.");

        var credential = credentials.Load(CredentialTargetFor(source))
            ?? throw new InvalidOperationException(
                $"No saved password for {source.Username}@{source.ImapHost} — re-enter the app password and Save.");

        var settings = new ImapConnectionSettings(
            Host: source.ImapHost,
            Port: source.ImapPort,
            Username: credential.Username,
            Password: credential.Password,
            UseSsl: source.ImapPort == 993);

        var messages = await mailClient.FetchNewAsync(settings, source.FolderName, source.LastSyncedUid, cancellationToken);
        if (messages.Count == 0)
        {
            logger.LogDebug("IMAP {Host}/{Folder}: no new messages (UID > {Uid})",
                source.ImapHost, source.FolderName, source.LastSyncedUid);
            return new ImapSyncOutcome(0, 0, 0, 0, source.LastSyncedUid);
        }

        var tmpDir = Path.Combine(paths.InboxDir, "_imap_tmp");
        Directory.CreateDirectory(tmpDir);

        var filed = 0;
        var duplicates = 0;
        var skippedSubject = 0;
        var failed = 0;
        var lastUid = source.LastSyncedUid;

        foreach (var message in messages.OrderBy(m => m.Uid))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!EmailSubjectFilter.ShouldSync(message.Subject))
            {
                skippedSubject++;
                logger.LogInformation("Skipped shipping notice (UID {Uid}): {Subject}", message.Uid, message.Subject);
                store.UpdateEmailSourceSync(source.Id, message.Uid);
                lastUid = message.Uid;
                continue;
            }

            var tempPath = Path.Combine(tmpDir, $"imap-{message.Uid}-{Guid.NewGuid():N}.eml");
            IngestionResult? result;
            try
            {
                await File.WriteAllBytesAsync(tempPath, message.RawBytes, cancellationToken);
                result = await processFile(tempPath, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "IMAP message UID {Uid} failed to ingest", message.Uid);
                result = null;
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
            }

            switch (result?.Status)
            {
                case IngestionStatus.Filed: filed++; break;
                case IngestionStatus.Duplicate: duplicates++; break;
                default: failed++; break;
            }

            store.UpdateEmailSourceSync(source.Id, message.Uid);
            lastUid = message.Uid;
        }

        logger.LogInformation(
            "IMAP {Host}/{Folder}: filed={Filed} duplicate={Dup} skippedSubject={Skipped} failed={Failed} lastUid={Uid}",
            source.ImapHost, source.FolderName, filed, duplicates, skippedSubject, failed, lastUid);

        return new ImapSyncOutcome(filed, duplicates, skippedSubject, failed, lastUid);
    }

    public void Dispose() => _gate.Dispose();
}
