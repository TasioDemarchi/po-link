using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal static class SecureControl
{
    public const int Port = 48127;

    public static LinkCredential CreateCredential(string address, string fingerprint)
    {
        var target = LanDiscovery.ParseLanAddress(address);
        var pin = NormalizeHex(fingerprint, 64, "La huella SHA-256 debe tener 64 dígitos hexadecimales.");
        return new LinkCredential(target.ToString(), pin, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    public static Task PairAsync(LinkCredential credential, string code, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        var normalized = NormalizePairCode(code);
        return SendAsync(credential, new { version = 1, type = "pair", client_token = credential.ClientToken, pair_code = normalized }, "paired", cancellationToken);
    }

    public static Task RequestApprovalAsync(LinkCredential credential, PairEnrollment enrollment, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        if (!string.Equals(credential.HostFingerprint, enrollment.HostFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new AuthenticationException("La inscripción pertenece a otra identidad TLS.");
        return SendAsync(credential, new { version = 1, type = "pair_request", client_token = credential.ClientToken, enrollment_token = enrollment.EnrollmentToken }, "pair_pending", cancellationToken);
    }

    public static async Task WaitForApprovalAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));
        while (true)
        {
            try
            {
                await SendAsync(credential, new { version = 1, type = "pair_poll", client_token = credential.ClientToken }, "paired", timeout.Token);
                return;
            }
            catch (SecureControlException error) when (error.Code == "pair_pending")
            {
                await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token);
            }
        }
    }

    public static Task CancelApprovalAsync(LinkCredential credential, CancellationToken cancellationToken) =>
        SendAsync(credential, new { version = 1, type = "pair_cancel", client_token = credential.ClientToken }, "pair_cancelled", cancellationToken);

    public static string NormalizePairCode(string code) => NormalizeHex(code, 32, "El código de autorización debe tener 32 dígitos hexadecimales.");

    public static Task AuthenticateAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return SendAsync(credential, new { version = 1, type = "authenticate", client_token = credential.ClientToken }, "authenticated", cancellationToken);
    }

    // Only the exact cancelled candidate is used. A pinned host's acknowledgement
    // or verified rejection of that token after revoke is definitive.
    public static async Task ReconcileCancellationAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        if (!credential.CancellationPending) throw new InvalidOperationException("No hay una cancelación pendiente.");
        await TryLinkedAddressAsync(credential, async (candidate, token) =>
        {
            try { await CancelApprovalAsync(candidate, token); }
            catch (SecureControlException error) when (error.Code == "already_linked")
            {
                try { await RevokeAsync(candidate, token); }
                catch (SecureControlException revoked) when (revoked.Unauthorized) { }
            }
        }, cancellationToken);
    }

    private static void RequireUsableLink(LinkCredential credential)
    {
        if (credential.CancellationPending)
            throw new InvalidDataException("La cancelación del vínculo está pendiente.");
    }

    // An announcement only supplies an address. Every candidate must pass the
    // existing pinned TLS identity and token checks before it can be remembered.
    public static Task<LinkCredential> ReconnectAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return TryLinkedAddressAsync(credential, AuthenticateAsync, cancellationToken);
    }

    private static async Task<LinkCredential> TryLinkedAddressAsync(LinkCredential credential,
        Func<LinkCredential, CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await action(credential, cancellationToken);
            return credential;
        }
        catch (Exception original) when (CanTryAnotherAddress(original, cancellationToken))
        {
            using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            search.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var hosts = await LanDiscovery.DiscoverAsync(search.Token);
                foreach (var host in hosts.Where(host => host.Address.ToString() != credential.Address))
                {
                    var candidate = credential with { Address = host.Address.ToString() };
                    try
                    {
                        await action(candidate, search.Token);
                        return candidate;
                    }
                    catch (Exception error) when (CanTryAnotherAddress(error, search.Token) || error is InvalidDataException)
                    {
                        // A different or unreachable host cannot replace the link.
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static bool CanTryAnotherAddress(Exception error, CancellationToken token) =>
        !token.IsCancellationRequested &&
        (error is SocketException or OperationCanceledException or AuthenticationException ||
         error is IOException && error is not SecureControlException && error is not InvalidDataException);

    public static Task RevokeAsync(LinkCredential credential, CancellationToken cancellationToken) =>
        SendAsync(credential, new { version = 1, type = "revoke", client_token = credential.ClientToken }, "revoked", cancellationToken);

    private static async Task SendAsync<T>(LinkCredential credential, T request, string expectedType, CancellationToken cancellationToken)
    {
        using var channel = await OpenChannelAsync(credential, request, expectedType, cancellationToken);
    }

    public static Task<SslStream> OpenClipboardAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return OpenChannelAsync(credential, new { version = 1, type = "clipboard_open", client_token = credential.ClientToken }, "clipboard_opened", cancellationToken);
    }

    public static Task<SslStream> OpenClipboardFilesAsync(LinkCredential credential, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return OpenChannelAsync(credential, new { version = 1, type = "clipboard_files_open", client_token = credential.ClientToken }, "clipboard_files_opened", cancellationToken);
    }

    public static Task<SslStream> OpenVideoAsync(LinkCredential credential, int maxFps, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return OpenChannelAsync(credential, new { version = 1, type = "video_open", client_token = credential.ClientToken, max_fps = maxFps }, "video_opened", cancellationToken);
    }

    public static Task<SslStream> OpenInteractiveAsync(LinkCredential credential, int maxFps, CancellationToken cancellationToken)
    {
        RequireUsableLink(credential);
        return OpenChannelAsync(credential, new { version = 1, type = "interactive_open", client_token = credential.ClientToken, max_fps = maxFps }, "interactive_opened", cancellationToken);
    }

    private static async Task<SslStream> OpenChannelAsync<T>(LinkCredential credential, T request, string expectedType, CancellationToken cancellationToken)
    {
        System.Net.IPAddress address;
        try { address = LanDiscovery.ParseLanAddress(credential.Address); }
        catch (InvalidDataException error) { throw new LanUnavailableException(error); }
        var expectedPin = Convert.FromHexString(credential.HostFingerprint);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(address, Port, timeout.Token);
            client.NoDelay = true;
            var tls = new SslStream(client.GetStream(), false, (_, certificate, _, errors) =>
            {
                if (certificate is not X509Certificate2 peer ||
                    (errors & (SslPolicyErrors.RemoteCertificateNotAvailable | SslPolicyErrors.RemoteCertificateNameMismatch)) != 0 ||
                    DateTime.UtcNow < peer.NotBefore.ToUniversalTime() || DateTime.UtcNow > peer.NotAfter.ToUniversalTime())
                    return false;
                return CryptographicOperations.FixedTimeEquals(peer.GetCertHash(HashAlgorithmName.SHA256), expectedPin);
            });
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "po-link-host",
                EnabledSslProtocols = SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, timeout.Token);
            if (!tls.IsAuthenticated || !tls.IsEncrypted || tls.SslProtocol != SslProtocols.Tls13)
                throw new AuthenticationException("No se estableció un canal TLS 1.3 autenticado.");

            var payload = JsonSerializer.SerializeToUtf8Bytes(request);
            try { await tls.WriteAsync(payload, timeout.Token); }
            finally { CryptographicOperations.ZeroMemory(payload); }
            await tls.WriteAsync(new byte[] { (byte)'\n' }, timeout.Token);
            await tls.FlushAsync(timeout.Token);

            using var response = new MemoryStream();
            var buffer = new byte[1];
            while (response.Length <= 4096 && await tls.ReadAsync(buffer, timeout.Token) != 0)
            {
                if (buffer[0] == (byte)'\n')
                {
                    ValidateResponse(response.ToArray(), expectedType);
                    return tls;
                }
                response.WriteByte(buffer[0]);
            }
            throw new InvalidDataException("Respuesta de control incompleta o demasiado extensa.");
        }
        catch { client.Dispose(); throw; }
    }

    private static void ValidateResponse(byte[] response, string expectedType)
    {
        try
        {
            using var json = JsonDocument.Parse(response);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().GroupBy(property => property.Name).Any(group => group.Count() != 1) ||
                root.GetProperty("version").GetUInt32() != 1)
                throw new InvalidDataException("Versión de control incompatible.");
            var type = root.GetProperty("type").GetString();
            if (type == expectedType && root.EnumerateObject().Count() == 2) return;
            if (type == "error" && root.EnumerateObject().Count() == 3)
            {
                var code = root.GetProperty("code").GetString();
                throw new SecureControlException(code switch
                {
                    "unauthorized" => "Credencial no autorizada o revocada.",
                    "pairing_denied" => "Solicitud de autorización rechazada, vencida o inscripción inválida.",
                    "pair_busy" => "Ya hay una solicitud de vinculación pendiente en Omarchy.",
                    "already_linked" => "El host ya tiene un vínculo activo.",
                    _ => "El host rechazó la solicitud de control."
                }, code == "unauthorized", code);
            }
            throw new InvalidDataException("Respuesta de control inesperada.");
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Respuesta de control inválida.", error);
        }
    }

    private static string NormalizeHex(string input, int length, string error)
    {
        var normalized = input.Replace(":", "", StringComparison.Ordinal).Trim();
        if (normalized.Length != length || !normalized.All(Uri.IsHexDigit))
            throw new InvalidDataException(error);
        return normalized.ToUpperInvariant();
    }
}

internal sealed class SecureControlException(string message, bool unauthorized, string? code = null) : IOException(message)
{
    public bool Unauthorized { get; } = unauthorized;
    public string? Code { get; } = code;
}

internal sealed class LanUnavailableException(Exception inner) : IOException("La dirección guardada no está en una LAN conectada.", inner);
