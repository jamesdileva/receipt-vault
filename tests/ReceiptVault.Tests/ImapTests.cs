using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Email;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class ImapTests
{
    private sealed class FakeImapMailClient : IImapMailClient
    {
        public List<string> Folders { get; set; } = ["INBOX", "Receipts", "Receipts/2026"];
        public List<ImapFetchedMessage> Messages { get; set; } = [];
        public ImapConnectionSettings? LastSettings { get; private set; }
        public string? LastFolder { get; private set; }

        public Task<IReadOnlyList<string>> ListFoldersAsync(
            ImapConnectionSettings settings, CancellationToken cancellationToken = default)
        {
            LastSettings = settings;
            return Task.FromResult<IReadOnlyList<string>>(Folders);
        }

        public Task<IReadOnlyList<ImapFetchedMessage>> FetchNewAsync(
            ImapConnectionSettings settings, string folderName, long lastSyncedUid,
            CancellationToken cancellationToken = default)
        {
            LastSettings = settings;
            LastFolder = folderName;
            // Mimic UID-range search on the server side.
            return Task.FromResult<IReadOnlyList<ImapFetchedMessage>>(
                Messages.Where(m => m.Uid > lastSyncedUid).OrderBy(m => m.Uid).ToArray());
        }
    }

    private static byte[] BuildEmlBytes(string messageId, string subject, byte[]? pdfAttachment = null)
    {
        var message = new MimeMessage
        {
            From = { new MailboxAddress("Acme", "receipts@acme.example") },
            To = { new MailboxAddress("Me", "me@example.com") },
            Subject = subject,
            MessageId = messageId,
            Date = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
        };
        var builder = new BodyBuilder { TextBody = "receipt body Total $42.50" };
        if (pdfAttachment is not null)
            builder.Attachments.Add("invoice.pdf", pdfAttachment, new MimeKit.ContentType("application", "pdf"));
        message.Body = builder.ToMessageBody();

        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }

    [Fact]
    public void SubjectFilter_SkipsPureShippingNotices_KeepsReceiptSubjects()
    {
        Assert.True(EmailSubjectFilter.ShouldSync("Your receipt from Acme"));
        Assert.True(EmailSubjectFilter.ShouldSync("Invoice #123"));
        Assert.True(EmailSubjectFilter.ShouldSync("Your order shipped — final details inside"));
        Assert.True(EmailSubjectFilter.ShouldSync(null));
        Assert.False(EmailSubjectFilter.ShouldSync("Your order has shipped"));
        Assert.False(EmailSubjectFilter.ShouldSync("Package on its way"));
    }

    [Fact]
    public async Task Sync_FilesNewMessagesAdvancesHighWaterAndSecondSyncIsEmpty()
    {
        using var vault = new TestVault();
        var pdf = SyntheticPdf.Build("Acme Parts Store Total $42.50");
        var pdf2 = SyntheticPdf.Build("Acme Parts Store Total $43.50"); // distinct bytes: same file would dedupe by hash

        var source = new EmailSourceRecord
        {
            AccountLabel = "me@example.com",
            ImapHost = "imap.example.com",
            ImapPort = 993,
            Username = "me@example.com",
            FolderName = "Receipts",
        };
        var sourceId = vault.Store.InsertEmailSource(source);

        var credentials = new InMemoryCredentialStore();
        credentials.Save(CredentialTargets.ForImap(source.ImapHost, source.ImapPort, source.Username),
            source.Username, "fake-app-password");

        var fake = new FakeImapMailClient
        {
            Messages =
            [
                new(1, BuildEmlBytes("m1@acme.example", "Your receipt", pdf), "m1@acme.example", "Your receipt"),
                new(2, BuildEmlBytes("m2@acme.example", "Invoice #42", pdf2), "m2@acme.example", "Invoice #42"),
                new(3, BuildEmlBytes("m3@acme.example", "Your order has shipped"), "m3@acme.example", "Your order has shipped"),
            ],
        };

        using var processor = new InboxProcessor(
            vault.Paths, vault.Store,
            new TextExtractionService(NullLogger<TextExtractionService>.Instance),
            NullLogger<InboxProcessor>.Instance,
            enrichment: null,
            email: new EmailIngestionService(vault.Store, vault.Paths, null,
                NullLogger<EmailIngestionService>.Instance));

        using var sync = new ImapSyncService(vault.Store, credentials, fake, vault.Paths,
            (path, ct) => processor.ProcessAsync(path, ct), NullLogger<ImapSyncService>.Instance);

        var outcome = await sync.SyncSourceAsync(sourceId);

        Assert.Equal(2, outcome.Filed);
        Assert.Equal(1, outcome.SkippedSubject);
        Assert.Equal(3, outcome.LastUid);
        Assert.Equal(2, vault.Store.Count());
        Assert.Equal("fake-app-password", fake.LastSettings!.Password);
        Assert.Equal("Receipts", fake.LastFolder);

        var stored = vault.Store.GetEmailSourceById(sourceId)!;
        Assert.Equal(3, stored.LastSyncedUid);
        Assert.NotNull(stored.LastSyncedAt);

        var second = await sync.SyncSourceAsync(sourceId);
        Assert.Equal(0, second.Filed);
        Assert.Equal(0, second.SkippedSubject);
        Assert.Equal(2, vault.Store.Count()); // nothing re-filed
    }

    [Fact]
    public async Task Sync_MissingCredential_ThrowsWithGuidance()
    {
        using var vault = new TestVault();
        var sourceId = vault.Store.InsertEmailSource(new EmailSourceRecord
        {
            AccountLabel = "me@example.com",
            ImapHost = "imap.example.com",
            ImapPort = 993,
            Username = "me@example.com",
            FolderName = "Receipts",
        });

        using var sync = new ImapSyncService(vault.Store, new InMemoryCredentialStore(),
            new FakeImapMailClient(), vault.Paths,
            (path, _) => Task.FromResult(new IngestionResult(IngestionStatus.Failed, path, "unused")),
            NullLogger<ImapSyncService>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SyncSourceAsync(sourceId));
        Assert.Contains("No saved password", ex.Message);
    }

    [Fact]
    public async Task MboxPoll_ProcessesAppendedMessagesOnlyOnce()
    {
        using var vault = new TestVault();
        var seen = new List<string>();
        var poller = new MboxPollService(vault.Paths, (path, ct) =>
        {
            seen.Add(File.ReadAllText(path));
            return Task.FromResult(new IngestionResult(IngestionStatus.Filed, path, "stub"));
        }, NullLogger<MboxPollService>.Instance);

        var dir = Directory.CreateTempSubdirectory("ReceiptVaultMbox-").FullName;
        try
        {
            var mbox = Path.Combine(dir, "Receipts");
            string Eml(string id, string subject) =>
                System.Text.Encoding.UTF8.GetString(BuildEmlBytes(id, subject));
            var sep = "From - Mon Dec 15 10:00:00 2026\n";
            await File.WriteAllTextAsync(mbox, sep + Eml("b1@x.example", "First") + "\n" + sep + Eml("b2@x.example", "Second") + "\n");

            Assert.Equal(2, await poller.PollAsync(mbox));
            Assert.Equal(0, await poller.PollAsync(mbox)); // no appends → nothing new

            await File.AppendAllTextAsync(mbox, sep + Eml("b3@x.example", "Third") + "\n");
            Assert.Equal(1, await poller.PollAsync(mbox));

            Assert.Equal(3, seen.Count);
            Assert.Contains("b3@x.example", seen[2]);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void InMemoryCredentialStore_RoundTrips()
    {
        var store = new InMemoryCredentialStore();
        var target = CredentialTargets.ForImap("imap.gmail.com", 993, "Me@Example.com ");
        store.Save(target, "me@example.com", "s3cret");
        Assert.Equal("s3cret", store.Load(target)!.Password);
        store.Delete(target);
        Assert.Null(store.Load(target));
    }

    [Fact]
    public void WindowsCredentialStore_RoundTripsAndDeletes()
    {
        if (!OperatingSystem.IsWindows()) return; // CI runs on Windows; guard is belt-and-braces

        var store = new WindowsCredentialStore();
        var target = $"ReceiptVault.IMAP.test-{Guid.NewGuid():N}";
        try
        {
            store.Save(target, "me@example.com", "s3cret-test");
            var loaded = store.Load(target);
            Assert.NotNull(loaded);
            Assert.Equal("me@example.com", loaded!.Username);
            Assert.Equal("s3cret-test", loaded.Password);
        }
        finally
        {
            store.Delete(target);
        }
        Assert.Null(store.Load(target));
    }
}
