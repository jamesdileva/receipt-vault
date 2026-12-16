namespace ReceiptVault.Core.Models;

/// <summary>A username/password pair retrieved from the credential store. Never log these.</summary>
public sealed record CredentialRecord(string Username, string Password);
