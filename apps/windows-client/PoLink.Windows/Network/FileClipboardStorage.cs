using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PoLink.Windows.Network;

/// The source's directory handles prohibit replacement of path components. Its
/// file handle denies write/delete sharing and is checked before every block.
internal sealed class ClipboardFileSource : IDisposable
{
    private readonly List<SafeFileHandle> parents;
    private readonly FileIdentity identity;
    internal FileStream Stream { get; }
    internal ClipboardFileInfo Info { get; }

    private ClipboardFileSource(FileStream stream, ClipboardFileInfo info, FileIdentity identity, List<SafeFileHandle> parents)
    { Stream = stream; Info = info; this.identity = identity; this.parents = parents; }

    internal static ClipboardFileSource Open(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\' ||
            !Path.IsPathFullyQualified(path) || path.Contains('/') ||
            !string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase) ||
            new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom))
            throw new InvalidDataException("El origen debe ser un archivo local.");
        var components = path[root.Length..].Split('\\');
        if (components.Any(part => part is "" or "." or ".." || part.Contains(':')) ||
            !FileClipboardProtocol.PortableName(components[^1])) throw new InvalidDataException("Ruta de archivo no admitida.");
        var parents = new List<SafeFileHandle>();
        SafeFileHandle? file = null;
        try
        {
            var current = root;
            parents.Add(OpenDirectory(current));
            foreach (var part in components[..^1])
            {
                current = Path.Combine(current, part);
                parents.Add(OpenDirectory(current));
            }
            file = OpenHandle(path, 0x80000000, 1, 0x00200000 | 0x40000000 | 0x08000000);
            var identity = Inspect(file);
            if ((identity.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 || GetFileType(file) != 1)
                throw new InvalidDataException("El origen no es un archivo regular.");
            var stream = new FileStream(file, FileAccess.Read, 64 * 1024, isAsync: true);
            file = null; // FileStream now owns it.
            return new ClipboardFileSource(stream, new ClipboardFileInfo(components[^1], identity.Size), identity, parents);
        }
        catch
        {
            file?.Dispose();
            foreach (var parent in parents) parent.Dispose();
            throw;
        }
    }

    private static SafeFileHandle OpenDirectory(string path)
    {
        var handle = OpenHandle(path, 0x80, 3, 0x00200000 | 0x02000000);
        try
        {
            var info = Inspect(handle);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || (info.Attributes & FileAttributes.Directory) == 0)
                throw new InvalidDataException("Ruta con enlace o punto de reanálisis.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static SafeFileHandle OpenHandle(string path, uint access, uint share, uint flags)
    {
        var handle = CreateFileW(@"\\?\" + path, access, share, IntPtr.Zero, 3, flags, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        throw new IOException("No se pudo abrir el archivo o su carpeta de forma segura.");
    }

    internal void Verify()
    {
        if (Inspect(Stream.SafeFileHandle) != identity) throw new InvalidDataException("El archivo cambió durante la copia.");
    }

    public void Dispose()
    {
        Stream.Dispose();
        foreach (var parent in parents) parent.Dispose();
    }

    private readonly record struct FileIdentity(FileAttributes Attributes, uint Volume, ulong Index, long Size, ulong Modified);
    private static FileIdentity Inspect(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info)) throw new IOException("No se pudo verificar el archivo.");
        return new FileIdentity((FileAttributes)info.Attributes, info.VolumeSerialNumber,
            ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow,
            checked((long)(((ulong)info.FileSizeHigh << 32) | info.FileSizeLow)),
            ((ulong)info.LastWriteHigh << 32) | info.LastWriteLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleInformation
    {
        public uint Attributes, CreationLow, CreationHigh, LastAccessLow, LastAccessHigh, LastWriteLow, LastWriteHigh,
            VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr attributes, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleInformation information);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(SafeFileHandle handle);
}

internal sealed class ClipboardFileCache
{
    private const long MaxBytes = 2 * FileClipboardProtocol.MaxTotal;
    private const int MaxBatches = 128, MaxCachedFiles = 1000;
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    internal static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "clipboard-files");
    private readonly string root;

    internal ClipboardFileCache(string root, bool create = true)
    {
        this.root = Path.GetFullPath(root);
        if (!create && !Directory.Exists(root)) return;
        var parent = Directory.GetParent(this.root) ?? throw new InvalidDataException();
        parent.Create();
        RejectReparse(parent);
        var info = new DirectoryInfo(this.root);
        var sid = WindowsIdentity.GetCurrent().User ?? throw new UnauthorizedAccessException();
        var security = new DirectorySecurity();
        security.SetOwner(sid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (!info.Exists) info.Create(security);
        RejectReparse(info);
        // The cache is scoped to the current user, including after an upgrade.
        if (!sid.Equals(info.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException("Caché de archivos ajena.");
        info.SetAccessControl(security);
    }

    private static void RejectReparse(FileSystemInfo entry)
    {
        entry.Refresh();
        if (!entry.Exists || (entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Caché con enlace o punto de reanálisis.");
    }

    private static bool IsBatch(string name, string prefix) => name.StartsWith(prefix, StringComparison.Ordinal) &&
        name.Length == prefix.Length + 32 && name[prefix.Length..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private IEnumerable<DirectoryInfo> Batches(string prefix) => Directory.Exists(root)
        ? new DirectoryInfo(root).EnumerateDirectories().Where(dir => IsBatch(dir.Name, prefix)) : [];

    private static void Remove(DirectoryInfo directory)
    {
        RejectReparse(directory);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            RejectReparse(entry);
            if (entry is not FileInfo) throw new InvalidDataException("Contenido de caché inesperado.");
            entry.Delete();
        }
        directory.Delete();
    }

    internal void RecoverPartials()
    {
        foreach (var directory in Batches("partial-")) Remove(directory);
    }

    internal void Maintain(IReadOnlyList<string>? paths)
    {
        if (paths is null) return;
        foreach (var directory in Batches("ready-"))
        {
            RejectReparse(directory);
            if (paths.Any(path => string.Equals(Path.GetDirectoryName(path), directory.FullName, StringComparison.OrdinalIgnoreCase)))
                directory.LastWriteTimeUtc = DateTime.UtcNow;
            else if (DateTime.UtcNow - directory.LastWriteTimeUtc >= Retention) Remove(directory);
        }
    }

    internal void Touch(IReadOnlyList<string>? paths)
    {
        if (paths is null) return;
        foreach (var directory in Batches("ready-"))
            if (paths.Any(path => string.Equals(Path.GetDirectoryName(path), directory.FullName, StringComparison.OrdinalIgnoreCase)))
            { RejectReparse(directory); directory.LastWriteTimeUtc = DateTime.UtcNow; }
    }

    internal ClipboardFileBatch Stage(ClipboardFileOffer offer)
    {
        RejectReparse(new DirectoryInfo(root));
        long used = 0;
        int batches = 0, count = 0;
        foreach (var directory in Batches("ready-").Concat(Batches("partial-")))
        {
            RejectReparse(directory);
            batches++;
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                RejectReparse(entry);
                if (entry is not FileInfo file) throw new InvalidDataException("Contenido de caché inesperado.");
                count++;
                if (file.Length > MaxBytes - used) throw new ClipboardCapacityException();
                used += file.Length;
            }
        }
        if (offer.Total > MaxBytes - used || batches >= MaxBatches || offer.Files.Count > MaxCachedFiles - count ||
            new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < offer.Total) throw new ClipboardCapacityException();
        var id = Guid.NewGuid().ToString("N");
        var partial = Path.Combine(root, "partial-" + id);
        Directory.CreateDirectory(partial);
        return new ClipboardFileBatch(partial, Path.Combine(root, "ready-" + id));
    }

    internal static void RemoveBatch(string path)
    {
        if (Directory.Exists(path)) Remove(new DirectoryInfo(path));
    }
}

internal sealed class ClipboardCapacityException : IOException
{
    internal ClipboardCapacityException() : base("Espacio o cuota de archivos insuficiente.") { }
}

internal sealed class ClipboardFileBatch(string partial, string ready) : IDisposable
{
    private string path = partial;
    private bool keep;
    internal FileStream Create(string name)
    {
        if (!FileClipboardProtocol.PortableName(name)) throw new InvalidDataException();
        return new FileStream(Path.Combine(path, name), FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }
    internal string[] Finish(ClipboardFileOffer offer)
    {
        Directory.Move(path, ready);
        path = ready;
        Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        return offer.Files.Select(file => Path.Combine(path, file.Name)).ToArray();
    }
    internal void Preserve() => keep = true;
    public void Dispose()
    {
        if (!keep) try { ClipboardFileCache.RemoveBatch(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
