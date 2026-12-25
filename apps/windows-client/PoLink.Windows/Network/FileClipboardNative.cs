using System.Buffers.Binary;
using System.Collections.Specialized;
using System.IO;
using System.Windows;

namespace PoLink.Windows.Network;

internal enum FileSelectionKind { Other, Private, Invalid, Local, Applied }
internal sealed record FileClipboardSelection(uint Sequence, FileSelectionKind Kind, string[] Paths)
{
    internal IReadOnlyList<string>? CachePaths => Kind is FileSelectionKind.Private or FileSelectionKind.Invalid ? null : Paths;
}

internal sealed class ClipboardSelectionChangedException : IOException
{
    internal ClipboardSelectionChangedException() : base("Cambió el portapapeles durante la captura.") { }
}

internal static class FileClipboardNative
{
    private const string CopyMarker = "PoLink.FileClipboard.Applied";
    private const string PreferredEffect = "Preferred DropEffect";

    // Called only on the interactive STA dispatcher. The sequence is checked
    // after reading the same data object and before its paths can be opened.
    internal static FileClipboardSelection Capture()
    {
        var sequence = ClipboardSync.GetClipboardSequenceNumber();
        if (sequence == 0) throw new InvalidDataException("Portapapeles no disponible.");
        var data = System.Windows.Clipboard.GetDataObject();
        var result = Classify(sequence, data);
        if (ClipboardSync.GetClipboardSequenceNumber() != sequence) throw new ClipboardSelectionChangedException();
        return result;
    }

    internal static FileClipboardSelection Classify(uint sequence, IDataObject? data)
    {
        if (data is null) return new(sequence, FileSelectionKind.Other, []);
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false)) return new(sequence, FileSelectionKind.Private, []);
        var applied = data.GetDataPresent(CopyMarker, false);
        if (!applied && ClipboardItem.ExcludedFromHistory(data)) return new(sequence, FileSelectionKind.Private, []);
        if (!data.GetDataPresent(DataFormats.FileDrop, false))
            return new(sequence, ClipboardItem.HasFileFormats(data) ? FileSelectionKind.Invalid : FileSelectionKind.Other, []);
        if (!applied && data.GetDataPresent(PreferredEffect, false))
        {
            var effect = data.GetData(PreferredEffect, false);
            var value = effect switch
            {
                MemoryStream stream when stream.Length == 4 => BinaryPrimitives.ReadUInt32LittleEndian(stream.ToArray()),
                byte[] bytes when bytes.Length == 4 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                uint integer => integer,
                int integer when integer >= 0 => (uint)integer,
                _ => 0u
            };
            // Explorer advertises COPY | LINK for Ctrl+C, MOVE for Ctrl+X.
            if ((value & 1) == 0 || (value & 2) != 0) return new(sequence, FileSelectionKind.Invalid, []);
        }
        if (data.GetData(DataFormats.FileDrop, false) is not string[] paths || paths.Length is 0 or > FileClipboardProtocol.MaxFiles ||
            paths.Any(path => string.IsNullOrEmpty(path) || path.Length > 32767))
            return new(sequence, FileSelectionKind.Invalid, []);
        return new(sequence, applied ? FileSelectionKind.Applied : FileSelectionKind.Local, paths);
    }

    internal static void Apply(string[] paths)
    {
        var list = new StringCollection();
        list.AddRange(paths);
        var data = new DataObject();
        data.SetFileDropList(list);
        data.SetData(PreferredEffect, new MemoryStream([1, 0, 0, 0]));
        data.SetData(CopyMarker, new MemoryStream([1]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
        System.Windows.Clipboard.SetDataObject(data, true);
    }
}
