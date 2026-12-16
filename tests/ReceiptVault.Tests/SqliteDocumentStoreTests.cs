using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Store;

namespace ReceiptVault.Tests;

public sealed class SqliteDocumentStoreTests
{
    [Fact]
    public void Initialize_CreatesSchemaV1_AndIsIdempotent()
    {
        using var vault = new TestVault();
        Assert.True(File.Exists(vault.Paths.DatabasePath));
        Assert.Equal(0, vault.Store.Count());

        using var conn = new SqliteConnection($"Data Source={vault.Paths.DatabasePath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));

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
}
