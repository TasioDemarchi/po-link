using System.IO;
using System.Text.Json;
using PoLink.Windows.Network;

internal static class PreferencesRegression
{
    public static void Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), "po-link-preferences-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "preferences.json");
        try
        {
            Assert(ClientPreferencesStore.Load(path) == new ClientPreferences(), "Invalid defaults");
            foreach (var autoConnect in new[] { false, true })
            foreach (var fps in new[] { 30, 60 })
            foreach (var overlay in new[] { "hidden", "basic", "detailed" })
            {
                var expected = new ClientPreferences(autoConnect, fps, overlay);
                ClientPreferencesStore.Save(expected, path);
                Assert(ClientPreferencesStore.Load(path) == expected, "Preference roundtrip failed");
                using var document = JsonDocument.Parse(File.ReadAllBytes(path));
                Assert(document.RootElement.EnumerateObject().Select(property => property.Name).ToHashSet()
                    .SetEquals(["version", "auto_connect", "video_fps", "overlay"]), "Unexpected data in preferences");
            }

            var last = File.ReadAllBytes(path);
            Reject(() => ClientPreferencesStore.Save(new ClientPreferences(true, 120, "basic"), path));
            Reject(() => ClientPreferencesStore.Save(new ClientPreferences(true, 60, "unknown"), path));
            Assert(File.ReadAllBytes(path).SequenceEqual(last), "Invalid save changed valid preferences");
            Assert(Directory.GetFiles(directory).Length == 1, "Temporary files leaked");
            foreach (var invalid in new[]
            {
                "{}",
                "{",
                """{"version":2,"auto_connect":true,"video_fps":60,"overlay":"basic"}""",
                """{"version":1,"auto_connect":"true","video_fps":60,"overlay":"basic"}""",
                """{"version":1,"auto_connect":true,"video_fps":120,"overlay":"basic"}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"overlay":"other"}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"overlay":"basic","extra":1}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"video_fps":30}"""
            })
            {
                File.WriteAllText(path, invalid);
                Reject(() => ClientPreferencesStore.Load(path));
            }
            Console.WriteLine("PASS missing, 12 valid combinations, invalid saves and 8 invalid JSON configurations");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid preferences accepted.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
