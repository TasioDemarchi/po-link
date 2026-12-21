using System.IO;
using System.Security.Authentication;
using System.Security.Cryptography;
using PoLink.Windows.Network;

if (Environment.GetEnvironmentVariable("PO_LINK_TEST_VIDEO_CHILD") is { } childMode)
{
    VideoReviewRegression.RunChild(args, childMode);
    return;
}
if (args is ["--review-video-lifecycle"])
{
    await VideoReviewRegression.RunAsync();
    return;
}
if (args is ["--hold-instance-lock"])
{
    FileStream instance;
    try { instance = LinkCredentialStore.AcquireInstanceLock(); }
    catch (IOException) { Console.WriteLine("PASS exclusive instance rejected"); Environment.ExitCode = 3; return; }
    using (instance)
    {
        Console.WriteLine("Instance lock held");
        Console.ReadLine();
    }
    return;
}
if (args is ["--review-recover", var host])
{
    ReviewRegression.Run(() => ReviewRegression.RecoverAsync(host));
    return;
}
if (args is ["--review-manual", var actual, var previous])
{
    ReviewRegression.Run(() => ReviewRegression.ManualAsync(actual, previous));
    return;
}
if (args is ["--review-prepare-ui", var staleAddress])
{
    // Only for the isolated test link, with the real client closed.
    using var instance = LinkCredentialStore.AcquireInstanceLock();
    var linked = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Missing test link.");
    LinkCredentialStore.Save(linked with { Address = LanDiscovery.ParseLanAddress(staleAddress).ToString() });
    Console.WriteLine("Prepared stale address for the native WPF regression");
    return;
}

// Run while the isolated T7 host and the real WPF test pairing are active.
// Do not expose or modify the user's stored credential.
var credential = LinkCredentialStore.Load() ?? throw new InvalidOperationException("No test link stored.");
if (args.Length == 3 && args[0] == "--reconnect-from")
{
    var stale = credential with { Address = args[1] };
    var expected = args[2];
    var recovered = await SecureControl.ReconnectAsync(stale, CancellationToken.None);
    if (recovered != credential with { Address = expected })
        throw new InvalidOperationException("Reconnect changed identity or selected the wrong address.");
    if (LinkCredentialStore.Load() != credential)
        throw new InvalidOperationException("The network check changed the stored credential.");
    Console.WriteLine("PASS authenticated rediscovery with unchanged pinned identity and token");
    return;
}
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
