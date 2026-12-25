using System.Buffers.Binary;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed record ClipboardFileInfo(string Name, long Size);
internal sealed record ClipboardFileOffer(string Id, IReadOnlyList<ClipboardFileInfo> Files, long Total);

internal sealed class FileClipboardProtocol(Stream stream)
{
    internal const int Block = 256 * 1024;
    internal const int MaxControl = 64 * 1024;
    internal const int MaxFiles = 100;
    internal const long MaxTotal = 1024L * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static bool PortableName(string name)
    {
        if (name.Length is 0 or > 255 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) return false;
        try { if (StrictUtf8.GetByteCount(name) > 255) return false; }
        catch (EncoderFallbackException) { return false; }
        var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
            stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]));
    }

    internal static ClipboardFileOffer Validate(string id, IReadOnlyList<ClipboardFileInfo> files)
    {
        if (id.Length != 32 || !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ||
            files.Count is 0 or > MaxFiles) throw new InvalidDataException("Lote de archivos inválido.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var file in files)
        {
            if (!PortableName(file.Name) || !names.Add(file.Name) || file.Size < 0 || file.Size > MaxTotal - total)
                throw new InvalidDataException("Nombre, cantidad o tamaño de archivos inválido.");
            total += file.Size;
        }
        return new ClipboardFileOffer(id, files, total);
    }

    internal static string MessageType(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String) throw new InvalidDataException("Mensaje de archivos inválido.");
        return type.GetString()!;
    }

    internal static void Fields(JsonElement message, params string[] fields)
    {
        if (message.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var names = message.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Length != fields.Length || !names.ToHashSet(StringComparer.Ordinal).SetEquals(fields))
            throw new InvalidDataException("Campos de archivos inválidos.");
    }

    internal static ClipboardFileOffer ParseOffer(JsonElement message)
    {
        Fields(message, "type", "id", "files");
        if (MessageType(message) != "offer" || message.GetProperty("id").ValueKind != JsonValueKind.String ||
            message.GetProperty("files").ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        var files = new List<ClipboardFileInfo>();
        foreach (var entry in message.GetProperty("files").EnumerateArray())
        {
            if (files.Count == MaxFiles) throw new InvalidDataException();
            Fields(entry, "name", "size");
            if (entry.GetProperty("name").ValueKind != JsonValueKind.String || !entry.GetProperty("size").TryGetInt64(out var size))
                throw new InvalidDataException();
            files.Add(new ClipboardFileInfo(entry.GetProperty("name").GetString()!, size));
        }
        return Validate(message.GetProperty("id").GetString()!, files);
    }

    internal async Task<JsonElement> ReadMessageAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var length = await ReadHeaderAsync(1, MaxControl, null, deadline.Token);
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, deadline.Token);
        try { using var document = JsonDocument.Parse(bytes); return document.RootElement.Clone(); }
        catch (JsonException error) { throw new InvalidDataException("Mensaje de archivos inválido.", error); }
    }

    internal async Task ExpectAsync(string expected, CancellationToken token)
    {
        var message = await ReadMessageAsync(token);
        Fields(message, "type");
        if (MessageType(message) != expected) throw new InvalidDataException("Respuesta de archivos inesperada.");
    }

    internal Task MessageAsync(string type, CancellationToken token) => ControlAsync(new { type }, token);
    internal Task RejectAsync(string reason, CancellationToken token) => ControlAsync(new { type = "reject", reason }, token);
    internal Task OfferAsync(ClipboardFileOffer offer, CancellationToken token)
    {
        // Validated names contain no JSON delimiters, backslashes or controls.
        // Encode them directly as UTF-8 so even 100 maximum-byte Unicode names
        // fit the agreed control frame, including non-BMP characters.
        var valid = Validate(offer.Id, offer.Files);
        var entries = string.Join(",", valid.Files.Select(file =>
            $"{{\"name\":\"{file.Name}\",\"size\":{file.Size.ToString(CultureInfo.InvariantCulture)}}}"));
        var bytes = StrictUtf8.GetBytes($"{{\"type\":\"offer\",\"id\":\"{valid.Id}\",\"files\":[{entries}]}}");
        if (bytes.Length > MaxControl) throw new InvalidDataException();
        return WriteFrameAsync(1, bytes, token);
    }
    private Task HashAsync(string sha256, CancellationToken token) => ControlAsync(new { type = "file_end", sha256 }, token);

    private Task ControlAsync<T>(T message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaxControl) throw new InvalidDataException();
        return WriteFrameAsync(1, bytes, token);
    }

    private async Task WriteFrameAsync(byte kind, ReadOnlyMemory<byte> data, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var header = new byte[5];
        header[0] = kind;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)data.Length);
        await stream.WriteAsync(header, deadline.Token);
        await stream.WriteAsync(data, deadline.Token);
        await stream.FlushAsync(deadline.Token);
    }

    private async Task<int> ReadHeaderAsync(byte kind, int maximum, int? exact, CancellationToken token)
    {
        var header = new byte[5];
        await stream.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
        if (header[0] != kind || length == 0 || length > maximum || exact is int expected && length != expected)
            throw new InvalidDataException("Frame de archivos inválido.");
        return (int)length;
    }

    private async Task ReadDataAsync(Memory<byte> buffer, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        await ReadHeaderAsync(2, Block, buffer.Length, deadline.Token);
        await stream.ReadExactlyAsync(buffer, deadline.Token);
    }

    internal async Task SendFilesAsync(IReadOnlyList<ClipboardFileSource> sources, ClipboardFileOffer offer,
        Func<Task> check, Action<long, long> report, CancellationToken token)
    {
        var buffer = new byte[Block];
        long transferred = 0;
        foreach (var source in sources)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var remaining = source.Info.Size;
            await check();
            source.Verify();
            while (remaining > 0)
            {
                await check();
                source.Verify();
                var count = (int)Math.Min(remaining, Block);
                await source.Stream.ReadExactlyAsync(buffer.AsMemory(0, count), token);
                source.Verify();
                hash.AppendData(buffer, 0, count);
                await check();
                await WriteFrameAsync(2, buffer.AsMemory(0, count), token);
                await ExpectAsync("continue", token);
                remaining -= count;
                transferred += count;
                report(transferred, offer.Total);
            }
            source.Verify();
            await check();
            await HashAsync(Convert.ToHexStringLower(hash.GetHashAndReset()), token);
            await ExpectAsync("continue", token);
        }
        foreach (var source in sources) source.Verify();
        await check();
        await MessageAsync("finish", token);
        await ExpectAsync("complete", token);
    }

    internal async Task ReceiveFilesAsync(ClipboardFileBatch batch, ClipboardFileOffer offer,
        Func<Task> check, Action<long, long> report, CancellationToken token)
    {
        long transferred = 0;
        var buffer = new byte[Block];
        foreach (var file in offer.Files)
        {
            await check();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var output = batch.Create(file.Name);
            var remaining = file.Size;
            while (remaining > 0)
            {
                var count = (int)Math.Min(remaining, Block);
                await ReadDataAsync(buffer.AsMemory(0, count), token);
                await check();
                await output.WriteAsync(buffer.AsMemory(0, count), token);
                hash.AppendData(buffer, 0, count);
                remaining -= count;
                transferred += count;
                report(transferred, offer.Total);
                await check();
                await MessageAsync("continue", token);
            }
            var end = await ReadMessageAsync(token);
            Fields(end, "type", "sha256");
            if (MessageType(end) != "file_end" || end.GetProperty("sha256").ValueKind != JsonValueKind.String ||
                end.GetProperty("sha256").GetString() != Convert.ToHexStringLower(hash.GetHashAndReset()))
                throw new InvalidDataException("Verificación de archivo incorrecta.");
            output.Flush(flushToDisk: true);
            await check();
            await MessageAsync("continue", token);
        }
        await ExpectAsync("finish", token);
        await check();
    }
}
