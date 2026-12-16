using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Email;

/// <summary>Volatile credential store for tests (and non-Windows dev runs). Never for real passwords.</summary>
public sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, CredentialRecord> _store = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public void Save(string target, string username, string password)
    {
        lock (_lock) _store[target] = new CredentialRecord(username, password);
    }

    public CredentialRecord? Load(string target)
    {
        lock (_lock) return _store.TryGetValue(target, out var credential) ? credential : null;
    }

    public void Delete(string target)
    {
        lock (_lock) _store.Remove(target);
    }
}
