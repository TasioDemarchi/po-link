using System.IO;
using System.Text;
using PoLink.Windows.Network;

internal static class ClipboardRegression
{
    // Requires an interactive, unlocked Windows desktop. The fixtures contain
    // only synthetic data; never print an actual clipboard item's contents.
    internal static void Native(string action, byte kind, string path)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var expected = ClipboardItem.Validate(kind, File.ReadAllBytes(path));
                if (action == "set") expected.Apply();
                var actual = ClipboardItem.Capture();
                if (actual?.Kind != kind) throw new Exception("Clipboard format mismatch");
                var same = kind == 1 ? actual.Bytes.SequenceEqual(expected.Bytes) : Pixels(actual.Bytes).SequenceEqual(Pixels(expected.Bytes));
                if (!same) throw new Exception("Clipboard content mismatch");
                Console.WriteLine($"PASS native clipboard {action} kind {kind}");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw failure;
    }

    private static byte[] Pixels(byte[] png)
    {
        using var input = new MemoryStream(png);
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(input,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var bitmap = new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var stride = bitmap.PixelWidth * 4;
        var bytes = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(bytes, stride, 0);
        return bytes;
    }

    internal static async Task Run()
    {
        var text = ClipboardItem.Validate(1, Encoding.UTF8.GetBytes("Hola 🌎\nsegunda línea\n"));
        using var stream = new MemoryStream();
        await ClipboardItem.WriteAsync(stream, text, CancellationToken.None);
        await ClipboardItem.WriteAsync(stream, null, CancellationToken.None);
        stream.Position = 0;
        var read = await ClipboardItem.ReadAsync(stream, CancellationToken.None);
        if (read?.Kind != text.Kind || !read.Bytes.SequenceEqual(text.Bytes) ||
            await ClipboardItem.ReadAsync(stream, CancellationToken.None) is not null) throw new Exception("Frame mismatch");
        foreach (var header in new byte[][] { [1, 1, 0, 0, 1], [0, 0, 0, 0, 1], [3, 0, 0, 0, 1], [1, 0, 0, 0, 0] })
        {
            try { await ClipboardItem.ReadAsync(new MemoryStream(header), CancellationToken.None); throw new Exception("Invalid frame accepted"); }
            catch (InvalidDataException) { }
        }
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var preferences = new ClientPreferences();
            var pin = new string('A', 64);
            preferences.Devices[pin] = new DevicePreferences("Omarchy", 60, true);
            ClientPreferencesStore.Save(preferences, path);
            if (!ClientPreferencesStore.Load(path).ForDevice(pin).ClipboardSync ||
                ClientPreferencesStore.Load(path).ForDevice(new string('B', 64)).ClipboardSync)
                throw new Exception("Clipboard consent persisted incorrectly");
        }
        finally { File.Delete(path); }
        Console.WriteLine("PASS clipboard frame, malformed length/type, Unicode and per-device preference");
    }
}
