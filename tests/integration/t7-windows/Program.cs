using System.IO;
using System.Security.Authentication;
using System.Security.Cryptography;
using PoLink.Windows.Network;

// Run while the isolated T7 host and the real WPF test pairing are active.
// Do not expose or modify the user's stored credential.
var credential = LinkCredentialStore.Load() ?? throw new InvalidOperationException("No test link stored.");
await SecureControl.AuthenticateAsync(credential, CancellationToken.None);
Console.WriteLine("PASS persisted DPAPI credential and TLS 1.3 authentication");

try
{
    var wrongPin = credential with { HostFingerprint = new string('0', 64) };
    await SecureControl.AuthenticateAsync(wrongPin, CancellationToken.None);
    throw new InvalidOperationException("Wrong TLS pin accepted.");
}
catch (AuthenticationException)
{
    Console.WriteLine("PASS wrong TLS pin rejected by Windows client");
}

try
{
    var wrongToken = credential with { ClientToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
    await SecureControl.AuthenticateAsync(wrongToken, CancellationToken.None);
    throw new InvalidOperationException("Wrong token accepted.");
}
catch (SecureControlException error) when (error.Unauthorized)
{
    Console.WriteLine("PASS unknown token rejected over TLS");
}

if (args.Contains("--wait-revocation"))
{
    Console.WriteLine("Revoke the link in the WPF client, then press Enter.");
    Console.ReadLine();
    try
    {
        await SecureControl.AuthenticateAsync(credential, CancellationToken.None);
        throw new InvalidOperationException("Revoked token accepted.");
    }
    catch (SecureControlException error) when (error.Unauthorized)
    {
        Console.WriteLine("PASS revoked credential rejected over TLS");
    }
    if (LinkCredentialStore.Load() is not null)
        throw new InvalidOperationException("Local credential remains after revocation.");
    Console.WriteLine("PASS DPAPI credential removed by WPF revocation");
}
