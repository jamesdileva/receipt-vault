using System.Text.Json;

namespace ReceiptVault.Core.Services;

/// <summary>App-level settings (Sprint 7): where the vault lives + Thunderbird mbox path. Never secrets.</summary>
public sealed record AppSettings(string? VaultRoot, string? MboxPath, bool DarkTheme = false);

/// <summary>
/// Persists <see cref="AppSettings"/> as JSON at
/// <c>%LocalAppData%\ReceiptVault\settings.json</c> (next to the logs).
/// Corrupt/missing files load as defaults. (Sprint 5 stored the mbox path in the
/// vault's own settings.json; the VM migrates it on first load.)
/// </summary>
public sealed class AppSettingsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    public static AppSettingsStore CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ReceiptVault", "settings.json"));

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings(null, null);
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            return new AppSettings(
                GetString(doc.RootElement, "VaultRoot"),
                GetString(doc.RootElement, "MboxPath"),
                DarkTheme: doc.RootElement.TryGetProperty("DarkTheme", out var dark) &&
                           dark.ValueKind == JsonValueKind.True);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings(null, null);
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
