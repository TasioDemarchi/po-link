using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed record PairEnrollment(string HostFingerprint, string EnrollmentToken)
{
    public override string ToString() => "PairEnrollment";
}

// This credential is provisioned via an already verified local/administrative
// channel, never from discovery. It permits requesting approval, not access.
internal static class PairEnrollmentStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "enrollment.v1");

    public static PairEnrollment? Load()
    {
        byte[] ciphertext;
        try { ciphertext = File.ReadAllBytes(Path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        var plaintext = ProtectedData.Unprotect(ciphertext, null, DataProtectionScope.CurrentUser);
        try
        {
            using var document = JsonDocument.Parse(plaintext);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2)
                throw new InvalidDataException("Inscripción de instalación inválida.");
            var pin = root.GetProperty("HostFingerprint").GetString();
            var token = root.GetProperty("EnrollmentToken").GetString();
            if (!ValidHex(pin) || !ValidHex(token))
                throw new InvalidDataException("Inscripción de instalación inválida.");
            return new PairEnrollment(pin!, token!);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("Inscripción de instalación inválida.", error);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static bool ValidHex(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
