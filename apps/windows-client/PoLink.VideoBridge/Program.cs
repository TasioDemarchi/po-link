using System.IO;
using PoLink.Windows.Network;

// Gliff's existing stdio transport accepts a process in place of ssh.exe.
// Only the linked address and the fixed video invocation are accepted here.
try
{
    var linked = LinkCredentialStore.Load() ?? throw new InvalidDataException("No hay vínculo guardado.");
    var separator = Array.IndexOf(args, "--");
    if (separator < 0 || separator + 2 >= args.Length || args[separator + 1] != linked.Address)
        throw new InvalidDataException("Destino de video incompatible con el vínculo.");
    var command = args[(separator + 2)..];
    int fps = command switch
    {
        ["gliff-server", "--stdio", "--headless"] => 60,
        ["gliff-server", "--stdio", "--headless", "--max-fps", "30"] => 30,
        ["gliff-server", "--stdio", "--headless", "--max-fps", "60"] => 60,
        _ => throw new InvalidDataException("Solicitud de video incompatible.")
    };
    using var cancellation = new CancellationTokenSource();
    using var channel = Environment.GetEnvironmentVariable("PO_LINK_SESSION_MODE") == "interactive"
        ? await SecureControl.OpenInteractiveAsync(linked, fps, cancellation.Token)
        : await SecureControl.OpenVideoAsync(linked, fps, cancellation.Token);
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    var upload = input.CopyToAsync(channel, cancellation.Token);
    var download = channel.CopyToAsync(output, cancellation.Token);
    var ended = await Task.WhenAny(upload, download);
    await ended;
    cancellation.Cancel();
    return 0;
}
catch (Exception error)
{
    // Neither the token nor any exception supplied by a remote peer is logged.
    Console.Error.WriteLine($"po-link video: {error.GetType().Name}");
    return 1;
}
