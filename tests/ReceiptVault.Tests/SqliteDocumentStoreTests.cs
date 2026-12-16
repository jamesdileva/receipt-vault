using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Store;

namespace ReceiptVault.Tests;

public sealed class SqliteDocumentStoreTests
{
    [Fact]
    public void Initialize_CreatesSchemaV4_AndIsIdempotent()
    {
        using var vault = new TestVault();
        Assert.True(File.Exists(vault.Paths.DatabasePath));
        Assert.Equal(0, vault.Store.Count());

        using var conn = new SqliteConnection($"Data Source={vault.Paths.DatabasePath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal(4, Convert.ToInt32(cmd.ExecuteScalar()));

        vault.Store.Initialize(); // reopening an up-to-date DB is a no-op
        Assert.Equal(0, vault.Store.Count());
    }

    [Fact]
    public void Initialize_ExistingUnversionedDb_IsBackedUpBeforeMigration()
    {
        var root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        var paths = new ReceiptVault.Core.VaultPaths(root);
        paths.EnsureCreated();
        try
        {
            // Simulate a pre-existing (unversioned) vault.db
            using (var conn = new SqliteConnection($"Data Source={paths.DatabasePath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE legacy (id INTEGER); INSERT INTO legacy VALUES (1);";
                cmd.ExecuteNonQuery();
            }

            var store = new SqliteDocumentStore(paths, NullLogger<SqliteDocumentStore>.Instance);
            store.Initialize();

            Assert.Single(Directory.EnumerateFiles(root, "vault.db.bak-*"));
            Assert.Equal(0, store.Count());
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Insert_ThenSearch_FindsByLineItemAndVendor()
    {
        using var vault = new TestVault();
        var doc = vault.SampleDocument();
        var id = vault.Store.Insert(doc);

        Assert.True(id > 0);
        Assert.Equal(id, doc.Id);
        Assert.Single(vault.Store.Search("thermal paste"));
        Assert.Single(vault.Store.Search("Acme"));
        Assert.Empty(vault.Store.Search("nonexistentterm"));
        Assert.NotNull(vault.Store.GetByHash("abc123"));
    }

    [Fact]
    public void Insert_DuplicateHash_Throws()
    {
        using var vault = new TestVault();
        vault.Store.Insert(vault.SampleDocument());
        Assert.ThrowsAny<SqliteException>(() => vault.Store.Insert(vault.SampleDocument()));
    }

    [Fact]
    public void Initialize_V1Database_UpgradesToLatestWithBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        var paths = new ReceiptVault.Core.VaultPaths(root);
        paths.EnsureCreated();
        try
        {
            // Simulate a Sprint 1 vault: v1 schema (documents + recurring_items), user_version = 1.
            using (var conn = new SqliteConnection($"Data Source={paths.DatabasePath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE documents (id INTEGER PRIMARY KEY, vendor TEXT);
                    CREATE TABLE recurring_items (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, vendor TEXT,
                        kind TEXT NOT NULL, amount REAL, cadence_days INTEGER NOT NULL,
                        next_due_date TEXT NOT NULL, auto_renew INTEGER DEFAULT 1, notes TEXT);
                    INSERT INTO documents VALUES (1, 'Legacy');
                    PRAGMA user_version = 1;
                    """;
                cmd.ExecuteNonQuery();
            }

            var store = new SqliteDocumentStore(paths, NullLogger<SqliteDocumentStore>.Instance);
            store.Initialize();

            using var conn2 = new SqliteConnection($"Data Source={paths.DatabasePath}");
            conn2.Open();
            using (var cmd = conn2.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version;";
                Assert.Equal(4, Convert.ToInt32(cmd.ExecuteScalar()));
            }
            using (var cmd = conn2.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(documents);";
                using var reader = cmd.ExecuteReader();
                var columns = new List<string>();
                while (reader.Read()) columns.Add(reader.GetString(1));
                Assert.Contains("billing_cycle", columns);
                Assert.Contains("review_flags", columns);
            }
            Assert.Single(Directory.EnumerateFiles(root, "vault.db.bak-*"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Queue_Lifecycle_EnqueueDedupesFailIncrementsCompleteClears()
    {
        using var vault = new TestVault();
        var id = vault.Store.Insert(vault.SampleDocument());

        vault.Store.EnqueueEnrichment(id);
        vault.Store.EnqueueEnrichment(id); // duplicate enqueue is a no-op
        Assert.Single(vault.Store.GetPendingEnrichmentIds());

        vault.Store.FailEnrichment(id, exhausted: false);
        Assert.Equal(1, vault.Store.GetEnrichmentAttempts(id));
        Assert.Contains(id, vault.Store.GetPendingEnrichmentIds());

        vault.Store.CompleteEnrichment(id);
        Assert.Empty(vault.Store.GetPendingEnrichmentIds());
    }

    [Fact]
    public void UpdateDocumentFields_ReviewQueueAndWarranties()
    {
        using var vault = new TestVault();
        var doc = vault.SampleDocument();
        doc.WarrantyExpires = new DateOnly(2027, 12, 15);
        var id = vault.Store.Insert(doc);

        Assert.Single(vault.Store.GetReviewQueue());
        Assert.Single(vault.Store.GetActiveWarranties(new DateOnly(2026, 12, 15)));
        Assert.Empty(vault.Store.GetActiveWarranties(new DateOnly(2028, 1, 1)));

        vault.Store.UpdateDocumentFields(id, new ReceiptVault.Core.Models.DocumentFieldUpdate(
            Vendor: "Acme Updated", PurchaseDate: doc.PurchaseDate, TotalAmount: 42.50m,
            Currency: "USD", Category: "Hardware", DocType: "receipt", BillingCycle: "Yearly",
            WarrantyExpires: doc.WarrantyExpires, ReturnExpires: doc.ReturnExpires,
            ItemsSummary: "Thermal Paste Tube", NeedsReview: false, ReviewFlags: null));

        var updated = vault.Store.GetById(id)!;
        Assert.Equal("Acme Updated", updated.Vendor);
        Assert.Equal("Yearly", updated.BillingCycle);
        Assert.False(updated.NeedsReview);
        Assert.Empty(vault.Store.GetReviewQueue());
        Assert.Single(vault.Store.Search("Acme Updated")); // FTS rebuilt with new vendor
    }

    [Fact]
    public void Initialize_V2Database_UpgradesToLatestWithPaymentsTable()
    {
        var root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        var paths = new ReceiptVault.Core.VaultPaths(root);
        paths.EnsureCreated();
        try
        {
            using (var conn = new SqliteConnection($"Data Source={paths.DatabasePath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE recurring_items (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, vendor TEXT,
                        kind TEXT NOT NULL, amount REAL, cadence_days INTEGER NOT NULL,
                        next_due_date TEXT NOT NULL, auto_renew INTEGER DEFAULT 1, notes TEXT);
                    PRAGMA user_version = 2;
                    """;
                cmd.ExecuteNonQuery();
            }

            var store = new SqliteDocumentStore(paths, NullLogger<SqliteDocumentStore>.Instance);
            store.Initialize();

            using var conn2 = new SqliteConnection($"Data Source={paths.DatabasePath}");
            conn2.Open();
            using (var cmd = conn2.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version;";
                Assert.Equal(4, Convert.ToInt32(cmd.ExecuteScalar()));
            }
            using (var cmd = conn2.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT COUNT(*) FROM sqlite_master
                    WHERE type = 'table' AND name = 'recurring_payments';
                    """;
                Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));
            }
            Assert.Single(Directory.EnumerateFiles(root, "vault.db.bak-*"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Recurring_CrudAndPayments()
    {
        using var vault = new TestVault();
        var item = new ReceiptVault.Core.Models.RecurringItem
        {
            Title = "Rent",
            Vendor = "Landlord LLC",
            Kind = ReceiptVault.Core.Models.RecurringItem.KindBill,
            Amount = 1500m,
            CadenceDays = 30,
            NextDueDate = new DateOnly(2027, 1, 1),
            AutoRenew = true,
        };
        var id = vault.Store.InsertRecurring(item);
        Assert.True(id > 0);

        var fetched = vault.Store.GetRecurringById(id)!;
        Assert.Equal("Rent", fetched.Title);
        Assert.Null(fetched.LastAmount);

        fetched.Amount = 1600m;
        fetched.LastAmount = 1500m;
        fetched.LastPaidDate = new DateOnly(2026, 12, 1);
        vault.Store.UpdateRecurring(fetched);
        Assert.Equal(1600m, vault.Store.GetRecurringById(id)!.Amount);

        vault.Store.InsertRecurringPayment(id, null, 1500m, new DateOnly(2026, 12, 1));
        vault.Store.InsertRecurringPayment(id, null, 1600m, new DateOnly(2027, 1, 1));
        var payments = vault.Store.GetPayments(id);
        Assert.Equal(2, payments.Count);
        Assert.Equal(1600m, payments[0].Amount); // newest first
        Assert.Equal(new DateOnly(2027, 1, 1), payments[0].PaidDate);

        vault.Store.DeleteRecurring(id);
        Assert.Null(vault.Store.GetRecurringById(id));
        Assert.Empty(vault.Store.GetPayments(id));
    }

    [Fact]
    public void EmailMessages_RecordDedupesAndProvenanceStampsDocument()
    {
        using var vault = new TestVault();
        var doc = vault.SampleDocument();
        var id = vault.Store.Insert(doc);

        Assert.False(vault.Store.EmailMessageExists("msg1@acme.example"));
        Assert.True(vault.Store.TryRecordEmailMessage("msg1@acme.example", "Receipt", "eml", new DateOnly(2026, 12, 15)));
        Assert.True(vault.Store.EmailMessageExists("msg1@acme.example"));
        Assert.False(vault.Store.TryRecordEmailMessage("msg1@acme.example", "Receipt", "eml", new DateOnly(2026, 12, 15)));

        vault.Store.UpdateEmailProvenance(id, "eml", "msg1@acme.example", "Receipt");
        var stamped = vault.Store.GetByEmailMessageId("msg1@acme.example")!;
        Assert.Equal(id, stamped.Id);
        Assert.Equal("eml", stamped.SourceType);
        Assert.Equal("Receipt", stamped.EmailSubject);
    }

    [Fact]
    public void EmailSources_CrudAndHighWater()
    {
        using var vault = new TestVault();
        var source = new ReceiptVault.Core.Models.EmailSourceRecord
        {
            AccountLabel = "me@example.com",
            ImapHost = "imap.gmail.com",
            ImapPort = 993,
            Username = "me@example.com",
            FolderName = "Receipts",
        };
        var id = vault.Store.InsertEmailSource(source);
        Assert.True(id > 0);

        vault.Store.UpdateEmailSourceSync(id, 42);
        var fetched = vault.Store.GetEmailSourceById(id)!;
        Assert.Equal(42, fetched.LastSyncedUid);
        Assert.NotNull(fetched.LastSyncedAt);
        Assert.Single(vault.Store.GetEmailSources());

        fetched.FolderName = "Receipts/2026";
        vault.Store.UpdateEmailSource(fetched);
        Assert.Equal("Receipts/2026", vault.Store.GetEmailSourceById(id)!.FolderName);
        Assert.Equal(42, vault.Store.GetEmailSourceById(id)!.LastSyncedUid); // preserved

        vault.Store.DeleteEmailSource(id);
        Assert.Null(vault.Store.GetEmailSourceById(id));
        Assert.Empty(vault.Store.GetEmailSources());
    }

    [Fact]
    public void Initialize_FullChainFromRealV1Schema_PreservesDocumentAndBacksUp()
    {
        // Sprint 8 audit: rebuild an authentic Sprint-1 (v1) vault and run the whole
        // migration chain v1 -> v2 -> v3 -> v4 through the production store.
        var root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        var paths = new ReceiptVault.Core.VaultPaths(root);
        paths.EnsureCreated();
        try
        {
            using (var conn = new SqliteConnection($"Data Source={paths.DatabasePath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE documents (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, file_hash TEXT UNIQUE NOT NULL,
                        relative_path TEXT NOT NULL, vendor TEXT NOT NULL, purchase_date TEXT NOT NULL,
                        total_amount REAL, currency TEXT DEFAULT 'USD', category TEXT, doc_type TEXT,
                        warranty_expires TEXT, return_expires TEXT, items_summary TEXT,
                        raw_ocr_text TEXT, needs_review INTEGER DEFAULT 1,
                        source_type TEXT DEFAULT 'file', email_message_id TEXT UNIQUE,
                        email_subject TEXT, created_at TEXT DEFAULT CURRENT_TIMESTAMP);
                    CREATE VIRTUAL TABLE documents_fts USING fts5(
                        vendor, items_summary, raw_ocr_text, content='documents', content_rowid='id');
                    CREATE TABLE recurring_items (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, vendor TEXT,
                        kind TEXT NOT NULL, amount REAL, cadence_days INTEGER NOT NULL,
                        next_due_date TEXT NOT NULL, auto_renew INTEGER DEFAULT 1, notes TEXT);
                    CREATE TABLE email_sources (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, account_label TEXT NOT NULL,
                        imap_host TEXT NOT NULL, imap_port INTEGER DEFAULT 993, username TEXT NOT NULL,
                        folder_name TEXT NOT NULL, last_synced_uid INTEGER DEFAULT 0, last_synced_at TEXT);
                    CREATE TABLE enrichment_queue (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        document_id INTEGER NOT NULL REFERENCES documents(id),
                        status TEXT NOT NULL DEFAULT 'pending', attempts INTEGER DEFAULT 0,
                        created_at TEXT DEFAULT CURRENT_TIMESTAMP);
                    INSERT INTO documents (file_hash, relative_path, vendor, purchase_date, total_amount,
                        currency, items_summary, raw_ocr_text, needs_review)
                    VALUES ('chainhash', '2026\01\sprint1-receipt.txt', 'ACME PARTS STORE',
                        '2026-01-15', 9.99, 'USD', 'Thermal Paste Tube',
                        'ACME PARTS STORE thermal paste total 9.99', 1);
                    INSERT INTO documents_fts (rowid, vendor, items_summary, raw_ocr_text)
                    VALUES (1, 'ACME PARTS STORE', 'Thermal Paste Tube',
                        'ACME PARTS STORE thermal paste total 9.99');
                    PRAGMA user_version = 1;
                    """;
                cmd.ExecuteNonQuery();
            }

            var store = new SqliteDocumentStore(paths, NullLogger<SqliteDocumentStore>.Instance);
            store.Initialize();

            using var conn2 = new SqliteConnection($"Data Source={paths.DatabasePath}");
            conn2.Open();
            using (var cmd = conn2.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version;";
                Assert.Equal(SqliteDocumentStore.LatestVersion, Convert.ToInt32(cmd.ExecuteScalar()));
            }

            var doc = Assert.Single(store.GetAll());
            Assert.Equal("ACME PARTS STORE", doc.Vendor);
            Assert.Equal(9.99m, doc.TotalAmount);
            Assert.Equal(new DateOnly(2026, 1, 15), doc.PurchaseDate);
            Assert.Single(store.Search("thermal paste"));
            Assert.Single(Directory.EnumerateFiles(root, "vault.db.bak-*"));

            // Newer tables/columns exist and are usable.
            Assert.True(store.TryRecordEmailMessage("chain@x.example", "hi", "eml", null));
            var itemId = store.InsertRecurring(new ReceiptVault.Core.Models.RecurringItem
            {
                Title = "Rent", Kind = "bill", Amount = 1500m, CadenceDays = 30,
                NextDueDate = new DateOnly(2026, 2, 1),
            });
            Assert.True(itemId > 0);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
