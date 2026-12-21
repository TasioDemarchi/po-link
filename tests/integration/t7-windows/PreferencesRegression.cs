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
        var first = new string('A', 64);
        var second = new string('B', 64);
        try
        {
            var defaults = ClientPreferencesStore.Load(path);
            Assert(!defaults.AutoConnect && defaults.Overlay == "basic" && defaults.Devices.Count == 0, "Invalid defaults");
            foreach (var legacy in new[]
            {
                """{"version":1,"auto_connect":true,"video_fps":30,"overlay":"detailed"}""",
                """{"version":1,"auto_connect":true,"video_fps":30,"overlay":"detailed","device_name":"Trabajo"}"""
            })
            {
                File.WriteAllText(path, legacy);
                var migrated = ClientPreferencesStore.Load(path, first);
                Assert(migrated.AutoConnect && migrated.Overlay == "detailed", "Global settings lost");
                Assert(migrated.ForDevice(first) == new DevicePreferences(legacy.Contains("Trabajo") ? "Trabajo" : "Omarchy", 30), "Old settings not assigned to existing link");
                Assert(migrated.ForDevice(second) == new DevicePreferences(), "Different device inherited legacy settings");
                Assert(ClientPreferencesStore.Load(path, second).ForDevice(second) == new DevicePreferences(), "Migration repeated for a different device");
            }

            File.WriteAllText(path, """{"version":1,"auto_connect":true,"video_fps":30,"overlay":"detailed","device_name":"Legacy"}""");
            var unlinked = ClientPreferencesStore.Load(path);
            Assert(unlinked.Devices.Count == 0 && unlinked.AutoConnect && unlinked.Overlay == "detailed", "Unlinked migration assigned a device");
            Assert(ClientPreferencesStore.Load(path, second).ForDevice(second) == new DevicePreferences(), "Unlinked preferences leaked to next link");

            foreach (var autoConnect in new[] { false, true })
            foreach (var fps in new[] { 30, 60 })
            foreach (var overlay in new[] { "hidden", "basic", "detailed" })
            {
                var expected = new ClientPreferences(autoConnect, overlay);
                expected.Devices[first] = new DevicePreferences("Notebook · Trabajo", fps);
                expected.Devices[second] = new DevicePreferences("PC Windows", fps == 30 ? 60 : 30);
                ClientPreferencesStore.Save(expected, path);
                var restored = ClientPreferencesStore.Load(path);
                Assert(restored.AutoConnect == autoConnect && restored.Overlay == overlay, "Global roundtrip failed");
                Assert(restored.ForDevice(first.ToLowerInvariant()) == expected.ForDevice(first), "First identity roundtrip failed");
                Assert(restored.ForDevice(second) == expected.ForDevice(second), "Second identity roundtrip failed");
                restored.Devices[first] = new DevicePreferences("Personal", 60);
                ClientPreferencesStore.Save(restored, path);
                Assert(ClientPreferencesStore.Load(path).ForDevice(second) == expected.ForDevice(second), "Editing one connection changed another");

                using var document = JsonDocument.Parse(File.ReadAllBytes(path));
                Assert(document.RootElement.EnumerateObject().Select(property => property.Name).ToHashSet()
                    .SetEquals(["version", "auto_connect", "overlay", "devices"]), "Unexpected global data in preferences");
            }

            var last = File.ReadAllBytes(path);
            foreach (var invalid in new[] { new DevicePreferences("A", 120), new DevicePreferences("bad\nname"), new DevicePreferences(new string('a', 49)) })
            {
                var preferences = new ClientPreferences();
                preferences.Devices[first] = invalid;
                Reject(() => ClientPreferencesStore.Save(preferences, path));
            }
            Reject(() => ClientPreferencesStore.Save(new ClientPreferences(true, "unknown"), path));
            Assert(File.ReadAllBytes(path).SequenceEqual(last), "Invalid save changed valid preferences");
            Assert(Directory.GetFiles(directory).Length == 1, "Temporary files leaked");
            foreach (var invalid in new[]
            {
                "{}",
                "{",
                """{"version":3,"auto_connect":true,"overlay":"basic","devices":{}}""",
                """{"version":2,"auto_connect":"true","overlay":"basic","devices":{}}""",
                """{"version":1,"auto_connect":true,"video_fps":120,"overlay":"basic"}""",
                """{"version":2,"auto_connect":true,"overlay":"other","devices":{}}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"overlay":"basic","extra":1}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"video_fps":30}""",
                """{"version":1,"auto_connect":true,"video_fps":60,"overlay":"basic","device_name":""}""",
                """{"version":2,"auto_connect":true,"overlay":"basic","devices":{"bad":{"name":"Test","video_fps":60}}}""",
                $$$$"""{"version":2,"auto_connect":true,"overlay":"basic","devices":{"{{{{first}}}}":{"name":"Test","video_fps":60},"{{{{first.ToLowerInvariant()}}}}":{"name":"Other","video_fps":30}}}""",
                $$$$"""{"version":2,"auto_connect":true,"overlay":"basic","devices":{"{{{{first}}}}":{"name":"Test","video_fps":120}}}"""
            })
            {
                File.WriteAllText(path, invalid);
                Reject(() => ClientPreferencesStore.Load(path));
            }
            Console.WriteLine("PASS defaults, linked/unlinked migration, 12 two-device roundtrips, isolated edits, invalid saves and 12 invalid JSON configurations");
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
