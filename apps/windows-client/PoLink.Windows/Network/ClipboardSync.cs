using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PoLink.Windows.Network;

internal sealed record ClipboardItem(byte Kind, byte[] Bytes)
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    private const long MaxPixels = 40_000_000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static ClipboardItem Validate(byte kind, byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException();
        if (kind == 1)
        {
            if (bytes.Contains((byte)0)) throw new InvalidDataException();
            try { StrictUtf8.GetCharCount(bytes); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Texto de portapapeles inválido.", error); }
        }
        else if (kind == 2)
        {
            if (bytes.Length < 33 || !bytes.AsSpan(0, 16).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 }))
                throw new InvalidDataException();
            uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
            uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
            if (width == 0 || height == 0 || (ulong)width * height > MaxPixels) throw new InvalidDataException();
        }
        else throw new InvalidDataException();
        return new ClipboardItem(kind, bytes);
    }

    internal static async Task<ClipboardItem?> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[5];
        await stream.ReadExactlyAsync(header, token);
        var size = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
        if (header[0] == 0 && size == 0) return null;
        if (header[0] is not (1 or 2) || size == 0 || size > MaxBytes) throw new InvalidDataException();
        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token);
        return Validate(header[0], bytes);
    }

    internal static async Task WriteAsync(Stream stream, ClipboardItem? item, CancellationToken token)
    {
        var header = new byte[5];
        if (item is not null)
        {
            header[0] = item.Kind;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)item.Bytes.Length);
        }
        await stream.WriteAsync(header, token);
        if (item is not null) await stream.WriteAsync(item.Bytes, token);
        await stream.FlushAsync(token);
    }

    internal static ClipboardItem? Capture()
    {
        var data = System.Windows.Clipboard.GetDataObject();
        if (data is null || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) ||
            ExcludedFromHistory(data) || HasFileFormats(data)) return null;
        if (data.GetDataPresent("PNG", false))
        {
            var png = data.GetData("PNG", false);
            var bytes = png switch
            {
                MemoryStream stream when stream.Length <= MaxBytes => stream.ToArray(),
                byte[] raw when raw.Length <= MaxBytes => raw,
                _ => null
            };
            if (bytes is not null) return Validate(2, bytes);
        }
        if (data.GetDataPresent(DataFormats.Bitmap))
        {
            var bitmap = System.Windows.Clipboard.GetImage();
            if (bitmap is null || (long)bitmap.PixelWidth * bitmap.PixelHeight > MaxPixels) return null;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = new MemoryStream();
            encoder.Save(output);
            if (output.Length > MaxBytes) return null;
            return Validate(2, output.ToArray());
        }
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && text.Length > 0)
        {
            if (text.Length > MaxBytes || text.Contains('\0')) return null;
            var bytes = StrictUtf8.GetBytes(text);
            return bytes.Length <= MaxBytes ? Validate(1, bytes) : null;
        }
        return null;
    }

    internal static bool HasFileFormats(System.Windows.IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop, false) || data.GetDataPresent("FileGroupDescriptor", false) ||
        data.GetDataPresent("FileGroupDescriptorW", false) || data.GetDataPresent("FileContents", false);

    internal static bool ExcludedFromHistory(System.Windows.IDataObject data)
    {
        if (!data.GetDataPresent("CanIncludeInClipboardHistory", false)) return false;
        var value = data.GetData("CanIncludeInClipboardHistory", false);
        if (value is MemoryStream stream && stream.Length == 4)
            return BinaryPrimitives.ReadUInt32LittleEndian(stream.ToArray()) != 1;
        if (value is byte[] bytes && bytes.Length == 4)
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 1;
        return true; // Unknown privacy markers fail closed.
    }

    internal void Apply()
    {
        var data = new System.Windows.DataObject();
        if (Kind == 1) data.SetText(StrictUtf8.GetString(Bytes), TextDataFormat.UnicodeText);
        else
        {
            using var input = new MemoryStream(Bytes, writable: false);
            var decoder = new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count != 1) throw new InvalidDataException();
            var bitmap = decoder.Frames[0];
            if ((long)bitmap.PixelWidth * bitmap.PixelHeight > MaxPixels) throw new InvalidDataException();
            data.SetImage(bitmap);
            data.SetData("PNG", new MemoryStream(Bytes, writable: false));
        }
        // Win32's registered formats use a serialized DWORD. Allow the local
        // history, but do not opt the remote item's contents into cloud roaming.
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
        System.Windows.Clipboard.SetDataObject(data, true);
    }
}

/// Runs on the WPF dispatcher, where native clipboard operations have STA access.
/// The socket is separate from the renderer and is cancelled on consent changes.
internal sealed class ClipboardSync : IDisposable
{
    private readonly Func<LinkCredential?> link;
    private readonly Action<string> report;
    private readonly ClipboardRoundCoordinator rounds;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? operation;
    private LinkCredential? activeLink;
    private bool disposed;
    private DateTime retryAfter;

    internal ClipboardSync(Func<LinkCredential?> link, Action<string> report, ClipboardRoundCoordinator? rounds = null)
    {
        this.link = link;
        this.report = report;
        this.rounds = rounds ?? new ClipboardRoundCoordinator();
        timer.Tick += (_, _) => Refresh();
        timer.Start();
    }

    internal void Refresh()
    {
        if (disposed) return;
        var current = DesktopUnlocked() ? link() : null;
        if (operation is not null)
        {
            if (current != activeLink) operation.Cancel();
            return;
        }
        if (current is null) { retryAfter = DateTime.MinValue; report(link() is null ? "Pausado" : "Escritorio bloqueado"); return; }
        if (DateTime.UtcNow < retryAfter) return;
        activeLink = current;
        operation = new CancellationTokenSource();
        _ = RunAsync(current, operation);
    }

    private async Task RunAsync(LinkCredential credential, CancellationTokenSource session)
    {
        var token = session.Token;
        try
        {
            report("Conectando…");
            var connected = await SecureControl.ReconnectAsync(credential, token);
            using var channel = await SecureControl.OpenClipboardAsync(connected, token);
            uint sequence;
            await rounds.Gate.WaitAsync(token);
            try
            {
                if (!DesktopUnlocked() || link() != credential) throw new OperationCanceledException();
                sequence = GetClipboardSequenceNumber();
                if (await ExchangeAsync(channel, null, token) is not null) throw new InvalidDataException();
                rounds.TextReady(credential, sequence);
            }
            finally { rounds.Gate.Release(); }
            report("Sincronizando");
            while (!token.IsCancellationRequested && DesktopUnlocked() && link() == credential)
            {
                await rounds.Gate.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (!DesktopUnlocked() || link() != credential) break;
                    var current = GetClipboardSequenceNumber();
                    var deferred = rounds.TakeReleased(credential, current);
                    if (deferred is not null && DesktopUnlocked() && link() == credential && GetClipboardSequenceNumber() == current)
                    {
                        deferred.Apply();
                        current = sequence = GetClipboardSequenceNumber();
                    }
                    var filePendingAtStart = rounds.PendingLocalFile(credential, current);
                    ClipboardItem? outgoing = null;
                    if (current != 0 && current != sequence)
                    {
                        outgoing = ClipboardItem.Capture();
                        if (GetClipboardSequenceNumber() != current) outgoing = null;
                        // A local change during rendering is observed on the next round.
                        sequence = current;
                    }
                    if (!DesktopUnlocked() || link() != credential) break;
                    var incoming = await ExchangeAsync(channel, outgoing, token);
                    token.ThrowIfCancellationRequested();
                    if (!DesktopUnlocked() || link() != credential) break;
                    rounds.TextProcessed(credential, sequence);
                    if (incoming is not null && GetClipboardSequenceNumber() == sequence)
                    {
                        // A FileDrop can be new even though H6 has recorded the
                        // sequence. Preserve it for the file round, including
                        // when the ordinary exchange started first.
                        var priority = filePendingAtStart || rounds.PendingLocalFile(credential, sequence);
                        var apply = true;
                        if (priority)
                        {
                            try
                            {
                                var selected = FileClipboardNative.Capture();
                                apply = selected.Sequence == sequence &&
                                    (selected.Kind != FileSelectionKind.Local || !rounds.DeferIncoming(credential, sequence, incoming, filePendingAtStart));
                            }
                            catch (ClipboardSelectionChangedException) { apply = false; }
                            catch (ExternalException error) when (error.ErrorCode == unchecked((int)0x800401D0)) { apply = false; }
                        }
                        if (apply && GetClipboardSequenceNumber() == sequence)
                        {
                            incoming.Apply();
                            sequence = GetClipboardSequenceNumber();
                            rounds.TextProcessed(credential, sequence);
                        }
                    }
                }
                finally { rounds.Gate.Release(); }
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (SecureControlException error) when (error.Code == "clipboard_disabled") { report("Habilitá el portapapeles en Omarchy"); }
        catch (Exception error) when (error is IOException or InvalidDataException or SocketException or AuthenticationException or OperationCanceledException or ExternalException or ArgumentException or InvalidOperationException or NotSupportedException or System.Security.Cryptography.CryptographicException)
        {
            report(token.IsCancellationRequested ? "Pausado" : "Esperando equipo disponible");
        }
        finally
        {
            rounds.TextDisconnected(credential);
            retryAfter = DateTime.UtcNow.AddSeconds(token.IsCancellationRequested ? 0 : 3);
            operation = null;
            activeLink = null;
            session.Dispose();
        }
    }

    private static async Task<ClipboardItem?> ExchangeAsync(Stream stream, ClipboardItem? item, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        await ClipboardItem.WriteAsync(stream, item, deadline.Token);
        return await ClipboardItem.ReadAsync(stream, deadline.Token);
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        operation?.Cancel();
    }

    internal static bool DesktopUnlocked()
    {
        var desktop = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var name = new StringBuilder(128);
            return GetUserObjectInformation(desktop, 2, name, name.Capacity * sizeof(char), out _) &&
                name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }

    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder value, int length, out int needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
}
