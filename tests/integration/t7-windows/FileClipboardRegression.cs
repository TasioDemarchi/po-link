using System.Buffers.Binary;
using System.Collections.Specialized;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using PoLink.Windows.Network;

internal static class FileClipboardRegression
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Invalid(Action action)
    {
        try { action(); throw new Exception("Invalid file input accepted"); }
        catch (InvalidDataException) { }
    }

    internal static async Task Run()
    {
        foreach (var name in new[] { "../a", "C:x", "a/b", "a\\b", "NUL", "COM¹.md", "a.", "a ", "a\0", "LPT2.txt" })
            Invalid(() => FileClipboardProtocol.Validate(new string('1', 32), [new ClipboardFileInfo(name, 0)]));
        Invalid(() => FileClipboardProtocol.Validate(new string('1', 32), [new("a", 1), new("A", 1)]));
        Invalid(() => FileClipboardProtocol.Validate(new string('1', 32), [new("a", FileClipboardProtocol.MaxTotal), new("b", 1)]));
        var offer = FileClipboardProtocol.Validate(new string('1', 32), [new("prueba á.md", 0), new("x.pdf", 12)]);
        using var wire = new MemoryStream();
        var protocol = new FileClipboardProtocol(wire);
        await protocol.OfferAsync(offer, CancellationToken.None);
        wire.Position = 0;
        var decoded = FileClipboardProtocol.ParseOffer(await protocol.ReadMessageAsync(CancellationToken.None));
        Assert(decoded.Id == offer.Id && decoded.Total == 12 && decoded.Files.SequenceEqual(offer.Files), "File offer roundtrip mismatch");
        foreach (var header in new[] { new byte[] { 1, 255, 255, 255, 255 }, new byte[] { 2, 0, 0, 0, 1 }, new byte[] { 1, 0, 0, 0, 0 } })
        {
            try { await new FileClipboardProtocol(new MemoryStream(header)).ReadMessageAsync(CancellationToken.None); throw new Exception("Invalid frame accepted"); }
            catch (InvalidDataException) { }
        }
        // A maximum-size Unicode manifest must fit without "\u" expansion,
        // including supplementary-plane characters (four-byte UTF-8).
        foreach (var suffix in new[] { new string('é', 120), string.Concat(Enumerable.Repeat("🚀", 63)) })
        {
            var unicode = FileClipboardProtocol.Validate(new string('3', 32), Enumerable.Range(0, 100)
                .Select(i => new ClipboardFileInfo(i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + suffix, 0)).ToArray());
            using var buffer = new MemoryStream(); var transport = new FileClipboardProtocol(buffer);
            await transport.OfferAsync(unicode, CancellationToken.None);
            Assert(buffer.Length <= FileClipboardProtocol.MaxControl + 5, "Unicode offer overflow");
            buffer.Position = 0;
            Assert(FileClipboardProtocol.ParseOffer(await transport.ReadMessageAsync(CancellationToken.None)).Files.SequenceEqual(unicode.Files), "Unicode offer altered");
        }
        // Force the ordinary H6 reply to arrive before H7 has processed the
        // local file sequence. The older text cannot replace the Windows copy.
        var rounds = new ClipboardRoundCoordinator();
        var link = new LinkCredential("192.168.1.2", new string('A', 64), new string('B', 64));
        var remoteText = ClipboardItem.Validate(1, System.Text.Encoding.UTF8.GetBytes("synthetic Linux text"));
        rounds.FilesReady(link, 1);
        Assert(rounds.PendingLocalFile(link, 2), "H7 local copy not prioritized");
        Assert(rounds.DeferIncoming(link, 2, remoteText, true), "H6 overwrote pending Windows file copy");
        Assert(rounds.TakeReleased(link, 2) is null, "H6 prematurely released pending text");
        rounds.FileProcessed(link, 2, sent: true);
        Assert(rounds.TakeReleased(link, 2) is null && rounds.DeferIncoming(link, 2, remoteText, true), "Late H6 reply overwrote completed Windows file copy");
        Assert(rounds.DeferIncoming(link, 3, remoteText, true), "Second pending file not prioritized");
        rounds.FilesDisconnected(link);
        Assert(rounds.TakeReleased(link, 3) == remoteText, "Aborted file lost the H6 update");
        rounds.FilesReady(link, 3);
        Assert(rounds.DeferIncoming(link, 4, remoteText, true), "Third pending file not prioritized");
        rounds.FilesDisconnected(link);
        Assert(rounds.TakeReleased(link, 5) is null, "Deferred H6 update replaced a newer local selection");
        // Reverse order: an empty Linux file could be published immediately
        // if H7 polls first, while H6 has not sent the new Windows text/PNG.
        // Exercise both actual H6 frame kinds via the production codec.
        foreach (var local in new[] {
            ClipboardItem.Validate(1, System.Text.Encoding.UTF8.GetBytes("synthetic Windows text")),
            ClipboardItem.Validate(2, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1sAAAAASUVORK5CYII=")) })
        {
            var inverse = new ClipboardRoundCoordinator();
            inverse.TextReady(link, 10);
            inverse.FilesReady(link, 10);
            var windows = new FileClipboardSelection(11, FileSelectionKind.Other, []);
            var linuxFile = FileClipboardProtocol.Validate(new string('4', 32), [new("empty.md", 0)]);
            Assert(linuxFile.Total == 0, "Empty-file fixture invalid");
            await inverse.Gate.WaitAsync(); // Force H7 to acquire the gate first.
            try { Assert(inverse.DeferFilePoll(link, windows, 10), "H7 polled before pending Windows H6 copy"); }
            finally { inverse.Gate.Release(); }
            // No file poll was sent, so Windows keeps its copy. H6 can now take
            // the same gate and deliver the original bytes to Linux.
            await inverse.Gate.WaitAsync();
            try
            {
                using var h6 = new MemoryStream();
                await ClipboardItem.WriteAsync(h6, local, CancellationToken.None);
                h6.Position = 0;
                var linux = await ClipboardItem.ReadAsync(h6, CancellationToken.None);
                Assert(linux is not null && linux.Kind == local.Kind && linux.Bytes.SequenceEqual(local.Bytes), "Linux lost the pending Windows copy");
                inverse.TextProcessed(link, windows.Sequence);
            }
            finally { inverse.Gate.Release(); }
            Assert(!inverse.DeferFilePoll(link, windows, 10), "H7 remained blocked after H6 delivered copy");
        }
        int captures = 0;
        var recovered = await FileClipboardSync.CaptureWithRetryAsync(() =>
        {
            captures++;
            if (captures == 1) throw new ClipboardSelectionChangedException();
            if (captures == 2) throw new System.Runtime.InteropServices.ExternalException("Clipboard temporarily busy", unchecked((int)0x800401D0));
            return Task.FromResult(new FileClipboardSelection(42, FileSelectionKind.Local, ["C:\\source.md"]));
        }, CancellationToken.None);
        Assert(captures == 3 && recovered.Sequence == 42 && recovered.Kind == FileSelectionKind.Local, "Recoverable clipboard capture lost the next copy");
        var root = Path.Combine(Path.GetTempPath(), "po-link-h7-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "source.md");
            File.WriteAllText(path, "synthetic file");
            using (var source = ClipboardFileSource.Open(path))
            {
                source.Verify();
                Assert(source.Info.Name == "source.md" && source.Info.Size == new FileInfo(path).Length, "source metadata");
                try { File.WriteAllText(path, "changed"); throw new Exception("Source sharing allowed write"); }
                catch (IOException) { }
            }
            try { using var invalid = ClipboardFileSource.Open(root); throw new Exception("Directory accepted as source"); }
            catch (IOException) { }
            var junction = Path.Combine(root, "junction");
            using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{junction}\" \"{root}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!)
            {
                process.WaitForExit(); Assert(process.ExitCode == 0, "Junction fixture failed");
            }
            try { using var invalid = ClipboardFileSource.Open(Path.Combine(junction, "source.md")); throw new Exception("Junction accepted as source"); }
            catch (Exception error) when (error is IOException or InvalidDataException) { }
            finally { Directory.Delete(junction); }
            var cache = new ClipboardFileCache(Path.Combine(root, "cache"));
            var recoveryDirectory = Path.Combine(root, "cache", "partial-" + new string('a', 32));
            Directory.CreateDirectory(recoveryDirectory);
            var recoveryFile = Path.Combine(recoveryDirectory, "pending.md");
            using (var locked = new FileStream(recoveryFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                try { cache.RecoverPartials(); throw new Exception("Locked partial unexpectedly removed"); }
                catch (IOException) { }
            }
            cache.RecoverPartials();
            Assert(!Directory.Exists(recoveryDirectory), "Recovery did not retry after release");

            // Exercise both production streaming loops with multiple blocks and
            // an empty file over a real local socket, independent of the UI.
            var payload = new byte[FileClipboardProtocol.Block + 733];
            new Random(123).NextBytes(payload);
            var binary = Path.Combine(root, "array.pdf"); var empty = Path.Combine(root, "empty.md");
            File.WriteAllBytes(binary, payload); File.WriteAllBytes(empty, []);
            using (var first = ClipboardFileSource.Open(binary))
            using (var second = ClipboardFileSource.Open(empty))
            {
                var transfer = FileClipboardProtocol.Validate(new string('2', 32), [first.Info, second.Info]);
                using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                listener.Start();
                using var outbound = new System.Net.Sockets.TcpClient();
                await outbound.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
                using var inbound = await listener.AcceptTcpClientAsync();
                var sender = new FileClipboardProtocol(outbound.GetStream()); var receiver = new FileClipboardProtocol(inbound.GetStream());
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var send = sender.SendFilesAsync([first, second], transfer, () => Task.CompletedTask, (_, _) => { }, timeout.Token);
                using var batch = cache.Stage(transfer);
                await receiver.ReceiveFilesAsync(batch, transfer, () => Task.CompletedTask, (_, _) => { }, timeout.Token);
                var received = batch.Finish(transfer);
                await receiver.MessageAsync("complete", timeout.Token); await send;
                Assert(File.ReadAllBytes(received[0]).SequenceEqual(payload) && new FileInfo(received[1]).Length == 0, "Streaming content mismatch");
            }

            using (var batch = cache.Stage(offer)) { using var partial = batch.Create("prueba á.md"); }
            Assert(!Directory.EnumerateFileSystemEntries(Path.Combine(root, "cache")).Any(), "Partial wasn't deleted");
            string[] paths;
            using (var batch = cache.Stage(offer))
            {
                foreach (var file in offer.Files) { using var output = batch.Create(file.Name); output.SetLength(file.Size); }
                paths = batch.Finish(offer); batch.Preserve();
            }
            var directory = Path.GetDirectoryName(paths[0])!;
            Directory.SetLastWriteTimeUtc(directory, DateTime.UtcNow.AddHours(-25));
            cache.Maintain(paths);
            Assert(File.Exists(paths[0]), "Active cache evicted");
            Directory.SetLastWriteTimeUtc(directory, DateTime.UtcNow.AddHours(-25));
            cache.Maintain([]);
            Assert(!Directory.Exists(directory), "Expired cache retained");
            var credential = new LinkCredential("192.168.1.2", new string('A', 64), new string('B', 64));
            var permission = Path.Combine(root, "files-enabled");
            Assert(!FileClipboardConsent.Enabled(credential, permission), "File consent enabled by default");
            FileClipboardConsent.Set(credential, true, permission);
            Assert(FileClipboardConsent.Enabled(credential, permission), "File consent not persisted");
            Assert(!FileClipboardConsent.Enabled(credential with { ClientToken = new string('C', 64) }, permission), "Re-pair inherited file consent");
            Assert(!FileClipboardConsent.Enabled(credential with { HostFingerprint = new string('C', 64) }, permission), "Different host inherited file consent");
            Assert(!FileClipboardConsent.Enabled(credential with { CancellationPending = true }, permission), "Pending revoke inherited file consent");
            FileClipboardConsent.Clear(permission);
            Assert(!FileClipboardConsent.Enabled(credential, permission), "File consent not cleared");
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS H7 file protocol, bounds, pinned source, cache and consent");
    }

    // Interactive test fixture. Paths must refer only to synthetic test files.
    internal static void Native(string action, string directory)
    {
        Exception? failure = null;
        var expected = Directory.GetFiles(directory).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var thread = new Thread(() =>
        {
            try
            {
                if (action is "set" or "cut" or "sensitive")
                {
                    var list = new StringCollection(); list.AddRange(expected);
                    var data = new DataObject(); data.SetFileDropList(list);
                    data.SetData("Preferred DropEffect", new MemoryStream(action == "cut" ? new byte[] { 2, 0, 0, 0 } : new byte[] { 5, 0, 0, 0 }));
                    if (action == "sensitive") data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([1]));
                    System.Windows.Clipboard.SetDataObject(data, true);
                    var kind = action == "cut" ? FileSelectionKind.Invalid : action == "sensitive" ? FileSelectionKind.Private : FileSelectionKind.Local;
                    Assert(FileClipboardNative.Capture().Kind == kind, "Native source kind mismatch");
                    Assert(ClipboardItem.Capture() is null, "File offered as H6 text/image");
                }
                else if (action == "check")
                {
                    var selected = FileClipboardNative.Capture();
                    Assert(selected.Kind == FileSelectionKind.Applied && selected.Paths.Length == expected.Length, "Remote file clipboard mismatch");
                    foreach (var path in selected.Paths)
                    {
                        var source = expected.Single(p => Path.GetFileName(p) == Path.GetFileName(path));
                        using var actual = File.OpenRead(path); using var reference = File.OpenRead(source);
                        Assert(SHA256.HashData(actual).SequenceEqual(SHA256.HashData(reference)), "Remote file hash mismatch");
                    }
                }
                else throw new ArgumentException("Unknown native fixture action");
                Console.WriteLine($"PASS H7 native {action}");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw failure;
    }
}
