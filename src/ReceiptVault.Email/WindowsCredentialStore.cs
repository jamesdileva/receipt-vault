using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Email;

/// <summary>
/// Windows Credential Manager via P/Invoke (<c>CredWriteW</c>/<c>CredReadW</c>) —
/// the Sprint 5 password store (06-security-privacy.md: passwords only via
/// Credential Manager/DPAPI, never plaintext files or SQLite).
/// Generic credentials, persisted for the current user.
/// </summary>
public sealed class WindowsCredentialStore : ICredentialStore
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public void Save(string target, string username, string password)
    {
        EnsureWindows();
        var blobBytes = Encoding.Unicode.GetBytes(password);
        var blobPtr = Marshal.AllocHGlobal(blobBytes.Length);
        try
        {
            Marshal.Copy(blobBytes, 0, blobPtr, blobBytes.Length);
            var credential = new Credential
            {
                Type = GenericCredential,
                TargetName = target,
                Comment = "Receipt Vault IMAP app password",
                CredentialBlobSize = (uint)blobBytes.Length,
                CredentialBlob = blobPtr,
                Persist = PersistLocalMachine,
                UserName = username,
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to save credential to Windows Credential Manager.");
        }
        finally
        {
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    public CredentialRecord? Load(string target)
    {
        EnsureWindows();
        if (!CredReadW(target, GenericCredential, 0, out var ptr))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound) return null;
            throw new Win32Exception(error, "Failed to read credential from Windows Credential Manager.");
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(ptr);
            var password = credential.CredentialBlobSize == 0
                ? string.Empty
                : Marshal.PtrToStringUni(credential.CredentialBlob, (int)(credential.CredentialBlobSize / 2)) ?? string.Empty;
            return new CredentialRecord(credential.UserName ?? string.Empty, password);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public void Delete(string target)
    {
        EnsureWindows();
        _ = CredDeleteW(target, GenericCredential, 0); // not-found is fine
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WindowsCredentialStore requires Windows.");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public FileTime LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr credential);
}
