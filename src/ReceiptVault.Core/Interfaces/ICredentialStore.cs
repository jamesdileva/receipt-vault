using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>
/// Secret storage (Sprint 5). Implementations must never persist secrets in plaintext
/// files/SQLite: Windows Credential Manager (CredWrite/CredRead) on Windows.
/// </summary>
public interface ICredentialStore
{
    void Save(string target, string username, string password);

    CredentialRecord? Load(string target);

    void Delete(string target);
}
