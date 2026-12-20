using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace PoLink.Windows.Network;

public sealed record LanHost(IPAddress Address, string Version)
{
    public string Description => $"{Address} · po-link-host {Version} · Identidad sin verificar";
}

public static class LanDiscovery
{
    public const int Port = 48126;
    private static readonly byte[] Hello = "{\"version\":1,\"type\":\"hello\"}\n"u8.ToArray();

    private static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10 ||
            bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && bytes[1] == 168);
    }

    private static IEnumerable<(IPAddress Address, IPAddress Broadcast, byte[] Mask)> Interfaces()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
                continue;

            foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
            {
                if (!IsPrivate(unicast.Address)) continue;
                var address = unicast.Address.GetAddressBytes();
                var mask = unicast.IPv4Mask.GetAddressBytes();
                var broadcast = address.Zip(mask, (a, m) => (byte)(a | ~m)).ToArray();
                yield return (unicast.Address, new IPAddress(broadcast), mask);
            }
        }
    }

    public static async Task<IReadOnlyList<LanHost>> DiscoverAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var results = await Task.WhenAll(Interfaces().Select(pair =>
            DiscoverInterfaceAsync(pair.Address, pair.Broadcast, pair.Mask, timeout.Token)));
        cancellationToken.ThrowIfCancellationRequested();
        return results.SelectMany(hosts => hosts).DistinctBy(host => host.Address).ToArray();
    }

    private static async Task<List<LanHost>> DiscoverInterfaceAsync(IPAddress address, IPAddress broadcast, byte[] mask, CancellationToken token)
    {
        var hosts = new List<LanHost>();
        try
        {
            using var socket = new UdpClient(new IPEndPoint(address, 0)) { EnableBroadcast = true };
            await socket.SendAsync(Hello, new IPEndPoint(broadcast, Port), token);
            while (!token.IsCancellationRequested)
            {
                var response = await socket.ReceiveAsync(token);
                if (response.RemoteEndPoint.Port != Port || !IsPrivate(response.RemoteEndPoint.Address) || !SameSubnet(response.RemoteEndPoint.Address, address, broadcast, mask)) continue;
                try { hosts.Add(Parse(response.Buffer, response.RemoteEndPoint.Address)); }
                catch (InvalidDataException) { }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (SocketException) { }
        return hosts;
    }

    public static async Task<LanHost> ProbeAsync(string input, CancellationToken cancellationToken)
    {
        var address = ParseLanAddress(input);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(address, Port, timeout.Token);
        using var stream = client.GetStream();
        await stream.WriteAsync(Hello, timeout.Token);
        var response = new List<byte>();
        var b = new byte[1];
        while (response.Count <= 4096 && await stream.ReadAsync(b, timeout.Token) != 0)
        {
            response.Add(b[0]);
            if (b[0] == (byte)'\n') return Parse(response.ToArray(), address);
        }
        throw new InvalidDataException("Respuesta incompleta o demasiado extensa.");
    }

    internal static IPAddress ParseLanAddress(string input)
    {
        if (!IPAddress.TryParse(input, out var address) || !IsPrivate(address) ||
            !Interfaces().Any(pair => SameSubnet(address, pair.Address, pair.Broadcast, pair.Mask)))
            throw new InvalidDataException("Ingresá una dirección IPv4 privada de una red local conectada.");
        return address;
    }

    private static bool SameSubnet(IPAddress target, IPAddress local, IPAddress broadcast, byte[] mask)
    {
        return !target.Equals(broadcast) && !target.Equals(local) &&
            target.GetAddressBytes().Zip(mask, (a, m) => (a & ~m) != 0).Any(nonzero => nonzero) &&
            target.GetAddressBytes().Zip(local.GetAddressBytes(), (a, b) => a ^ b)
                .Zip(mask, (difference, m) => (difference & m) == 0).All(equal => equal);
    }

    private static LanHost Parse(byte[] data, IPAddress address)
    {
        if (data.Length is < 2 or > 4097 || data[^1] != (byte)'\n')
            throw new InvalidDataException("Framing inválido.");
        try
        {
            using var json = JsonDocument.Parse(data.AsMemory(0, data.Length - 1));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().GroupBy(field => field.Name).Any(group => group.Count() != 1) ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetUInt32(out var number) || number != 1)
                throw new InvalidDataException("Versión de protocolo incompatible.");
            if (root.EnumerateObject().Count() != 5 || root.GetProperty("type").GetString() != "hello" ||
                root.GetProperty("state").GetString() != "idle" ||
                root.GetProperty("streaming_available").ValueKind != JsonValueKind.False ||
                root.GetProperty("host_version").GetString() is not { Length: > 0 and <= 64 } hostVersion)
                throw new InvalidDataException("Respuesta de disponibilidad inválida.");
            return new LanHost(address, hostVersion);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("Respuesta de disponibilidad inválida.", error);
        }
    }
}
