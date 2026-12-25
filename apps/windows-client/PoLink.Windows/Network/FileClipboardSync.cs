using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Windows.Threading;

namespace PoLink.Windows.Network;

/// The transfer worker owns disk and TLS operations. Only capture, validity
/// checks and final clipboard publication run on the native STA dispatcher.
internal sealed class FileClipboardSync : IDisposable
{
    private readonly Func<LinkCredential?> link;
    private readonly Action<string, bool> report;
    private readonly ClipboardRoundCoordinator rounds;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly string cacheRoot;
    private Task? startupRecovery;
    private CancellationTokenSource? operation;
    private LinkCredential? active;
    private DateTime retryAfter;
    private bool disposed;

    internal FileClipboardSync(Func<LinkCredential?> link, Action<string, bool> report, ClipboardRoundCoordinator rounds, string? cacheRoot = null)
    {
        this.link = link;
        this.report = report;
        this.rounds = rounds;
        dispatcher = Dispatcher.CurrentDispatcher;
        this.cacheRoot = cacheRoot ?? ClipboardFileCache.DefaultRoot;
        startupRecovery = Task.Run(() => new ClipboardFileCache(this.cacheRoot, create: false).RecoverPartials());
        timer.Tick += (_, _) => Refresh();
        timer.Start();
    }

    internal void Refresh()
    {
        if (disposed) return;
        var credential = ClipboardSync.DesktopUnlocked() ? link() : null;
        if (operation is not null)
        {
            if (credential != active) operation.Cancel();
            return;
        }
        if (credential is null)
        {
            retryAfter = DateTime.MinValue;
            report(link() is null ? "Pausado" : "Escritorio bloqueado", false);
            return;
        }
        if (DateTime.UtcNow < retryAfter) return;
        active = credential;
        operation = new CancellationTokenSource();
        var session = operation;
        _ = Task.Run(() => RunAsync(credential, session));
    }

    internal void Cancel() => operation?.Cancel();

    private void Report(string status, bool transferring = false)
    {
        if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(() => { if (!disposed) report(status, transferring); });
    }

    private void Ensure(LinkCredential credential, CancellationToken token, uint? sequence = null)
    {
        token.ThrowIfCancellationRequested();
        if (link() != credential || !ClipboardSync.DesktopUnlocked() ||
            sequence is uint expected && ClipboardSync.GetClipboardSequenceNumber() != expected)
            throw new OperationCanceledException("Cambió el portapapeles o el permiso.");
    }

    private Task CheckAsync(LinkCredential credential, uint sequence, CancellationToken token) =>
        dispatcher.InvokeAsync(() => Ensure(credential, token, sequence), DispatcherPriority.Normal, token).Task;

    private Task<FileClipboardSelection> SnapshotAsync(LinkCredential credential, CancellationToken token) =>
        CaptureWithRetryAsync(() => dispatcher.InvokeAsync(() =>
        { Ensure(credential, token); return FileClipboardNative.Capture(); }, DispatcherPriority.Normal, token).Task, token);

    internal static async Task<FileClipboardSelection> CaptureWithRetryAsync(Func<Task<FileClipboardSelection>> capture, CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (true)
        {
            try
            {
                return await capture();
            }
            catch (Exception error) when (DateTime.UtcNow < deadline &&
                (error is ClipboardSelectionChangedException || error is ExternalException { ErrorCode: unchecked((int)0x800401D0) }))
            {
                // Explorer may render FileDrop lazily or another application may
                // briefly own the clipboard. Before a round starts, retry in
                // this same session instead of losing the new copy to baseline.
                await Task.Delay(TimeSpan.FromMilliseconds(50), token);
            }
        }
    }

    private async Task RunAsync(LinkCredential credential, CancellationTokenSource session)
    {
        var token = session.Token;
        try
        {
            // Consume startup recovery once, even if it failed. Later rounds
            // retry actual cleanup instead of awaiting a permanently faulted task.
            var startup = Interlocked.Exchange(ref startupRecovery, null);
            if (startup is not null) await startup;
            token.ThrowIfCancellationRequested();
            var cache = new ClipboardFileCache(cacheRoot);
            cache.RecoverPartials();
            var initial = await SnapshotAsync(credential, token);
            cache.Maintain(initial.CachePaths);
            Report("Conectando archivos…");
            var connected = await SecureControl.ReconnectAsync(credential, token);
            using var channel = await SecureControl.OpenClipboardFilesAsync(connected, token);
            var protocol = new FileClipboardProtocol(channel);
            FileClipboardSelection previous;
            await rounds.Gate.WaitAsync(token);
            try
            {
                previous = await SnapshotAsync(credential, token);
                await protocol.MessageAsync("hello", token);
                await protocol.ExpectAsync("ready", token);
                rounds.FilesReady(credential, previous.Sequence);
            }
            finally { rounds.Gate.Release(); }
            Report("Sincronizando archivos");
            var lastMaintenance = DateTime.UtcNow;
            while (!token.IsCancellationRequested)
            {
                var current = await SnapshotAsync(credential, token);
                if (current.Sequence != previous.Sequence || DateTime.UtcNow - lastMaintenance >= TimeSpan.FromMinutes(1))
                {
                    if (current.Sequence != previous.Sequence) cache.Touch(previous.CachePaths);
                    cache.Maintain(current.CachePaths);
                    lastMaintenance = DateTime.UtcNow;
                }
                var sources = new List<ClipboardFileSource>();
                try
                {
                    ClipboardFileOffer? offer = null;
                    if (current.Sequence != previous.Sequence && current.Kind == FileSelectionKind.Local)
                    {
                        try
                        {
                            foreach (var path in current.Paths) { token.ThrowIfCancellationRequested(); sources.Add(ClipboardFileSource.Open(path)); }
                            offer = FileClipboardProtocol.Validate(Guid.NewGuid().ToString("N"), sources.Select(s => s.Info).ToArray());
                        }
                        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        { Report("Selección de archivos no admitida"); }
                    }
                    else if (current.Sequence != previous.Sequence && current.Kind == FileSelectionKind.Invalid)
                        Report("Selección de archivos no admitida");

                    System.Text.Json.JsonElement? response = null;
                    await rounds.Gate.WaitAsync(token);
                    try
                    {
                        // If H7 wins the semaphore before H6 has sent a new
                        // ordinary selection, yield instead of asking for files
                        // that could overwrite that local Windows copy.
                        var observed = await SnapshotAsync(credential, token);
                        if (observed.Sequence == current.Sequence &&
                            (offer is not null || !rounds.DeferFilePoll(credential, observed, previous.Sequence)))
                        {
                            if (offer is null) await protocol.MessageAsync("poll", token);
                            else await protocol.OfferAsync(offer, token);
                            response = await protocol.ReadMessageAsync(token);
                        }
                    }
                    finally { rounds.Gate.Release(); }
                    if (response is not { } reply)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(100), token);
                        continue;
                    }
                    previous = current;
                    Task Check() => CheckAsync(credential, current.Sequence, token);
                    var type = FileClipboardProtocol.MessageType(reply);
                    if (offer is not null)
                    {
                        if (type == "accept")
                        {
                            FileClipboardProtocol.Fields(reply, "type");
                            var progress = Progress("Enviando archivos");
                            progress(0, offer.Total);
                            await protocol.SendFilesAsync(sources, offer, Check, progress, token);
                            rounds.FileProcessed(credential, current.Sequence, sent: true);
                            Report("Archivos enviados");
                        }
                        else if (type == "reject")
                        {
                            FileClipboardProtocol.Fields(reply, "type", "reason");
                            var reason = reply.GetProperty("reason").GetString();
                            if (reason is not ("capacity" or "invalid_manifest" or "unavailable")) throw new InvalidDataException();
                            rounds.FileProcessed(credential, current.Sequence, sent: false);
                            Report(reason == "capacity" ? "Espacio insuficiente en Omarchy" : "Omarchy rechazó los archivos");
                        }
                        else throw new InvalidDataException("Respuesta de archivos inesperada.");
                    }
                    else if (type == "idle")
                    {
                        FileClipboardProtocol.Fields(reply, "type");
                        rounds.FileProcessed(credential, current.Sequence, sent: false);
                    }
                    else if (type == "offer")
                    {
                        rounds.FileProcessed(credential, current.Sequence, sent: false);
                        ClipboardFileOffer incoming;
                        try { incoming = FileClipboardProtocol.ParseOffer(reply); }
                        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or FormatException)
                        { await protocol.RejectAsync("invalid_manifest", token); continue; }
                        ClipboardFileBatch batch;
                        try { batch = cache.Stage(incoming); }
                        catch (ClipboardCapacityException) { await protocol.RejectAsync("capacity", token); Report("Espacio o cuota insuficiente"); continue; }
                        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                        { await protocol.RejectAsync("unavailable", token); Report("Caché de archivos no disponible"); continue; }
                        using (batch)
                        {
                            await Check();
                            await protocol.MessageAsync("accept", token);
                            var progress = Progress("Recibiendo archivos");
                            progress(0, incoming.Total);
                            await protocol.ReceiveFilesAsync(batch, incoming, Check, progress, token);
                            var paths = batch.Finish(incoming);
                            await rounds.Gate.WaitAsync(token);
                            try
                            {
                                var applied = await dispatcher.InvokeAsync(() =>
                                {
                                    Ensure(credential, token, current.Sequence);
                                    // Once publication begins the complete files may
                                    // be referenced even if OLE reports a late error.
                                    batch.Preserve();
                                    FileClipboardNative.Apply(paths);
                                    try { return FileClipboardNative.Capture(); }
                                    catch (ClipboardSelectionChangedException) { return null; }
                                }, DispatcherPriority.Normal, token);
                                if (applied is { Kind: FileSelectionKind.Applied } && applied.Paths.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase))
                                {
                                    previous = applied;
                                    rounds.FileProcessed(credential, applied.Sequence, sent: false);
                                }
                            }
                            finally { rounds.Gate.Release(); }
                            await protocol.MessageAsync("complete", token);
                            Report("Archivos listos para pegar");
                        }
                    }
                    else throw new InvalidDataException("Ronda de archivos inválida.");
                }
                finally { foreach (var source in sources) source.Dispose(); }
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (SecureControlException error) when (error.Code == "unsupported_type") { Report("Omarchy necesita actualizar po-link"); }
        catch (SecureControlException error) when (error.Code == "clipboard_files_disabled") { Report("Activá archivos en Omarchy"); }
        catch (OperationCanceledException) { Report("Transferencia cancelada"); }
        catch (Exception error) when (error is IOException or InvalidDataException or SocketException or AuthenticationException or ExternalException or ArgumentException or InvalidOperationException or NotSupportedException or CryptographicException or UnauthorizedAccessException)
        { Report("Error de archivos. Volvé a copiar."); }
        finally
        {
            rounds.FilesDisconnected(credential);
            if (!dispatcher.HasShutdownStarted)
                await dispatcher.InvokeAsync(() =>
                {
                    retryAfter = DateTime.UtcNow.AddSeconds(3);
                    operation = null;
                    active = null;
                    session.Dispose();
                });
            else session.Dispose();
        }
    }

    private Action<long, long> Progress(string action)
    {
        var previous = -1;
        return (transferred, total) =>
        {
            var percent = total == 0 ? 100 : (int)(100 * transferred / total);
            if (percent == previous) return;
            previous = percent;
            Report($"{action}… {percent}%", true);
        };
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        operation?.Cancel();
    }
}
