using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Store;

namespace ReceiptVault.Tests;

public sealed class SqliteDocumentStoreTests
{
    [Fact]
    public void Initialize_CreatesSchemaV2_AndIsIdempotent()
    {
        using var vault = new TestVault();
        Assert.True(File.Exists(vault.Paths.DatabasePath));
        Assert.Equal(0, vault.Store.Count());

        using var conn = new SqliteConnection($"Data Source={vault.Paths.DatabasePath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal(2, Convert.ToInt32(cmd.ExecuteScalar()));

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
    public void Initialize_V1Database_UpgradesToV2WithBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        var paths = new ReceiptVault.Core.VaultPaths(root);
        paths.EnsureCreated();
        try
        {
            // Simulate a Sprint 1 vault: v1 documents table, user_version = 1.
            using (var conn = new SqliteConnection($"Data Source={paths.DatabasePath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE documents (id INTEGER PRIMARY KEY, vendor TEXT);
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
                Assert.Equal(2, Convert.ToInt32(cmd.ExecuteScalar()));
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
}
