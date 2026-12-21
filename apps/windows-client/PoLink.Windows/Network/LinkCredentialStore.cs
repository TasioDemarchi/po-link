using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed record LinkCredential(string Address, string HostFingerprint, string ClientToken, bool CancellationPending = false)
{
    public override string ToString() => $"LinkCredential {{ Address = {Address} }}";
}

internal static class LinkCredentialStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "link.v1");

    public static FileStream AcquireInstanceLock()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        // Keep the file open exclusively for the lifetime of the live client.
        return new FileStream(Path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public static LinkCredential? Load()
    {
        byte[] ciphertext;
        try { ciphertext = File.ReadAllBytes(Path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        var plaintext = ProtectedData.Unprotect(ciphertext, null, DataProtectionScope.CurrentUser);
        try
        {
            var credential = JsonSerializer.Deserialize<LinkCredential>(plaintext);
            if (credential is null || !IPAddress.TryParse(credential.Address, out _) ||
                !IsHex(credential.HostFingerprint, 64) || !IsHex(credential.ClientToken, 64))
                throw new InvalidDataException("Credencial de vínculo inválida.");
            return credential;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public static void Save(LinkCredential credential)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(credential);
        byte[] ciphertext;
        try { ciphertext = ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(ciphertext);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, Path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static void Delete() => File.Delete(Path);

    private static bool IsHex(string? value, int length) =>
        value is not null && value.Length == length && value.All(Uri.IsHexDigit);
}
