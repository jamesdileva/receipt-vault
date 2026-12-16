using ReceiptVault.Core.Services;

namespace ReceiptVault.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void SaveLoad_RoundTrips()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultSettings-").FullName;
        try
        {
            var file = Path.Combine(dir, "settings.json");
            var store = new AppSettingsStore(file);

            Assert.Equal(new AppSettings(null, null), store.Load());

            store.Save(new AppSettings(@"D:\Vaults\Main", @"C:\Thunderbird\Receipts"));
            Assert.Equal(new AppSettings(@"D:\Vaults\Main", @"C:\Thunderbird\Receipts"), store.Load());
            Assert.True(File.Exists(file));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultSettings-").FullName;
        try
        {
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{not json!!");
            Assert.Equal(new AppSettings(null, null), new AppSettingsStore(file).Load());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
