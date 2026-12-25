using System.IO;
using System.Security.Cryptography;

namespace PoLink.Windows.Network;

/// Separate, non-secret marker bound to the exact credential. The H6 preference
/// schema stays readable by earlier clients, and re-pairing cannot inherit H7.
internal static class FileClipboardConsent
{
    private static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "clipboard-files-enabled");

    private static byte[] Digest(LinkCredential credential)
    {
        var token = Convert.FromHexString(credential.ClientToken);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Convert.FromHexString(credential.HostFingerprint));
            hash.AppendData(token);
            return hash.GetHashAndReset();
        }
        finally { CryptographicOperations.ZeroMemory(token); }
    }

    internal static bool Enabled(LinkCredential credential, string? path = null)
    {
        if (credential.CancellationPending) return false;
        try
        {
            using var stream = new FileStream(path ?? DefaultPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length != 32) return false;
            var saved = new byte[32];
            stream.ReadExactly(saved);
            return stream.ReadByte() == -1 && CryptographicOperations.FixedTimeEquals(saved, Digest(credential));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException) { return false; }
    }

    internal static void Set(LinkCredential credential, bool enabled, string? path = null)
    {
        path ??= DefaultPath;
        if (!enabled) { Clear(path); return; }
        if (credential.CancellationPending) throw new InvalidDataException("Vínculo pendiente de revocación.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(Digest(credential)); stream.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal static void Clear(string? path = null) => File.Delete(path ?? DefaultPath);
}
