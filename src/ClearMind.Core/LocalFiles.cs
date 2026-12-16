using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ClearMind.Core;

internal readonly record struct FileId(ulong Volume, ulong Low, ulong High);
internal readonly record struct Stamp(FileId Id, long Length, long Written, long Changed,
                                       long Created, FileAttributes Attributes, uint Links, long Allocated, long? UpdateSequence = null)
{
    internal DateTime LastWrite => DateTime.FromFileTimeUtc(Written);
}

// Metadata only. The app never requests read access to the contents of a candidate.
internal static class LocalFiles
{
    internal const FileAttributes Indirect = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x40000 | (FileAttributes)0x400000; // RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS

    internal static bool IsCloud(FileAttributes attributes) =>
        (attributes & (Indirect & ~FileAttributes.ReparsePoint)) != 0;

    internal static string UnsafeKind(FileAttributes attributes) =>
        IsCloud(attributes) ? "仅在线或待召回的云文件" :
        attributes.HasFlag(FileAttributes.ReparsePoint) ? "链接或其他重解析点" : "非普通文件";

    internal static bool IsLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || path[2] != '\\' || path.AsSpan(2).Contains(':') || path.Contains('"') || path.Contains('/') ||
            path.Any(c => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))
            return false;
        if (path[3..].Split('\\').Any(s => s.EndsWith(' ') || s.EndsWith('.'))) return false;
        return new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;
    }

    internal static string Normalize(string path)
    {
        if (!IsLocal(path)) throw new IOException("仅支持本机磁盘上的普通路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    internal static bool Covered(string path, IEnumerable<string> protectedPaths) =>
        protectedPaths.Any(prefix => path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.EndsInDirectorySeparator(prefix) ? prefix : prefix + "\\",
                               StringComparison.OrdinalIgnoreCase));

    internal static bool Expected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or NotSupportedException or System.Security.SecurityException;

    internal static string Reason(Exception ex) => ex switch
    {
        Win32Exception { NativeErrorCode: 32 or 33 } => "文件正在使用或被锁定",
        Win32Exception { NativeErrorCode: 2 or 3 } or FileNotFoundException or DirectoryNotFoundException => "文件或目录已不存在",
        Win32Exception { NativeErrorCode: 5 } or UnauthorizedAccessException => "没有访问权限",
        Win32Exception native => $"系统拒绝操作（{native.NativeErrorCode}）",
        BoundaryException b => b.Message,
        _ => "路径或文件信息无法核验"
    };

    internal sealed class BoundaryException(string message) : IOException(message);

    // Walk from the volume root. Keeping these handles open without FILE_SHARE_DELETE
    // holds each ancestor in place for the lifetime of the operation.
    internal sealed class DirectoryGuard : IDisposable
    {
        private readonly List<SafeFileHandle> handles = [];
        internal FileId Id { get; private set; }

        internal DirectoryGuard(string path, bool allowLocalCloudFolders = false)
        {
            path = Normalize(path);
            var current = path[..3];
            try
            {
                Add(current, allowLocalCloudFolders);
                foreach (var name in path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, name);
                    Add(current, allowLocalCloudFolders);
                }
                Id = Identity(handles[^1]);
            }
            catch { Dispose(); throw; }
        }

        private void Add(string path, bool allowLocalCloudFolders)
        {
            var handle = Open(path, true);
            handles.Add(handle);
            var info = Basic(handle);
            if (!info.Attributes.HasFlag(FileAttributes.Directory) || IsCloud(info.Attributes) ||
                (info.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                 !(allowLocalCloudFolders && PopulatedCloudDirectory(handle))))
                throw new BoundaryException($"目录已跳过（{UnsafeKind(info.Attributes)}）");
            VerifyName(handle, path);
        }

        public void Dispose()
        {
            foreach (var h in handles) h.Dispose();
            handles.Clear();
        }
    }

    // Read-only analysis can enumerate an already populated Cloud Files directory.
    // Never relax DirectoryGuard for rule roots, settings, scan or execution.
    private static bool PopulatedCloudDirectory(SafeFileHandle handle)
    {
        if (!GetTag(handle, 9, out var info, (uint)Marshal.SizeOf<TagInfo>()) ||
            (info.Tag & 0x20000000) != 0 || IsCloud(info.Attributes)) return false;
        try
        {
            uint state = CfGetPlaceholderStateFromAttributeTag(info.Attributes, info.Tag);
            const uint PlaceholderOrRoot = 3, Partial = 0x10;
            return state != uint.MaxValue && (state & PlaceholderOrRoot) != 0 && (state & Partial) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    internal static SafeFileHandle OpenFile(string path)
    {
        var handle = Open(path, false);
        try
        {
            VerifyName(handle, path);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static SafeFileHandle Open(string path, bool directory)
    {
        const uint ReadAttributes = 0x80, OpenExisting = 3;
        const uint OpenReparse = 0x00200000, BackupSemantics = 0x02000000, OpenNoRecall = 0x00100000;
        var handle = CreateFileW(@"\\?\" + path, ReadAttributes,
            directory ? 3u : 7u, IntPtr.Zero, OpenExisting,
            OpenReparse | OpenNoRecall | (directory ? BackupSemantics : 0), IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        handle.Dispose();
        throw error;
    }

    internal static void VerifyName(SafeFileHandle handle, string expected)
    {
        var buffer = new StringBuilder(expected.Length + 32);
        var size = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (size == 0) throw new Win32Exception();
        var actual = buffer.ToString();
        if (size >= buffer.Capacity || !actual.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            !string.Equals(Path.TrimEndingDirectorySeparator(actual[4..]), expected, StringComparison.OrdinalIgnoreCase))
            throw new BoundaryException("实际路径与所选路径不一致");
    }

    internal static Stamp Read(SafeFileHandle handle)
    {
        var info = Basic(handle);
        if ((info.Attributes & (Indirect | FileAttributes.Directory | FileAttributes.Device)) != 0)
            throw new BoundaryException(UnsafeKind(info.Attributes));
        if (!GetStandard(handle, 1, out var standard, (uint)Marshal.SizeOf<StandardInfo>()))
            throw new Win32Exception();
        if (standard.DeletePending != 0 || standard.Directory != 0 || standard.EndOfFile < 0 ||
            info.WriteTime < 0 || info.WriteTime > DateTime.MaxValue.ToFileTimeUtc())
            throw new BoundaryException("文件状态异常");
        var allocated = standard.AllocationSize;
        if ((info.Attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) != 0)
        {
            if (!GetCompression(handle, 8, out var data, (uint)Marshal.SizeOf<CompressionInfo>()))
                throw new Win32Exception();
            allocated = data.CompressedFileSize;
        }
        if (allocated < 0) throw new BoundaryException("无法核实分配空间");
        return new Stamp(Identity(handle), standard.EndOfFile, info.WriteTime, info.ChangeTime,
                         info.CreationTime, info.Attributes, standard.Links, allocated, ReadUpdateSequence(handle));
    }

    // A same-length rewrite can restore LastWriteTime and land in the same filesystem
    // clock tick. Compare the per-file USN when the volume has an active change journal.
    // This request has no volume-wide access and does not enable or modify the journal.
    private static long? ReadUpdateSequence(SafeFileHandle handle)
    {
        const uint ReadFileUsnData = 0x000900EB;
        var buffer = new byte[1024];
        uint supportedVersions = (3u << 16) | 2u;
        if (!DeviceIoControl(handle, ReadFileUsnData, ref supportedVersions, 4, buffer, (uint)buffer.Length,
            out var size, IntPtr.Zero) || size < 32) return null;
        int offset = BitConverter.ToUInt16(buffer, 4) switch { 2 => 24, 3 => 40, _ => -1 };
        if (offset < 0 || size < offset + 8 || BitConverter.ToUInt32(buffer, 0) < offset + 8) return null;
        long sequence = BitConverter.ToInt64(buffer, offset);
        return sequence > 0 ? sequence : null;
    }

    // Some NTFS volumes do not maintain a USN journal. Never offer a snapshot from
    // the current timestamp tick. Only freshly touched, otherwise eligible files need
    // a second metadata read; a whole directory usually settles in one such interval.
    internal static bool Stable(SafeFileHandle handle, Stamp stamp, CancellationToken token)
    {
        if (stamp.UpdateSequence != null) return true;
        if (stamp.Changed <= 0) return false;
        const long window = 100 * TimeSpan.TicksPerMillisecond;
        // The kernel may wake a wait one timer tick early. Observe the timestamp
        // again after each wake and bound retries in case the clock moves backwards.
        for (int attempt = 0; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            long age = DateTime.UtcNow.ToFileTimeUtc() - stamp.Changed;
            if (age >= window) return attempt == 0 || Read(handle) == stamp;
            if (age < -window || attempt == 3) return false;
            int remaining = (int)Math.Ceiling((double)(window - age) / TimeSpan.TicksPerMillisecond);
            if (token.WaitHandle.WaitOne(remaining + 16)) token.ThrowIfCancellationRequested();
        }
        return false;
    }

    internal static FileAttributes Attributes(SafeFileHandle handle) => Basic(handle).Attributes;

    private static BasicInfo Basic(SafeFileHandle handle)
    {
        if (!GetBasic(handle, 0, out var info, (uint)Marshal.SizeOf<BasicInfo>())) throw new Win32Exception();
        return info;
    }

    private static FileId Identity(SafeFileHandle handle)
    {
        if (!GetId(handle, 18, out var info, (uint)Marshal.SizeOf<IdInfo>())) throw new Win32Exception();
        if (info.Low == 0 && info.High == 0) throw new BoundaryException("无法验证文件标识");
        return new FileId(info.Volume, info.Low, info.High);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo { internal long CreationTime, AccessTime, WriteTime, ChangeTime; internal FileAttributes Attributes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo { internal long AllocationSize, EndOfFile; internal uint Links; internal byte DeletePending, Directory; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CompressionInfo { internal long CompressedFileSize; internal ushort Format; internal byte Unit, Chunk, Cluster, Reserved1, Reserved2, Reserved3; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TagInfo { internal FileAttributes Attributes; internal uint Tag; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IdInfo { internal ulong Volume, Low, High; }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder name, uint length, uint flags);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetBasic(SafeFileHandle handle, int kind, out BasicInfo data, uint size);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetStandard(SafeFileHandle handle, int kind, out StandardInfo data, uint size);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetCompression(SafeFileHandle handle, int kind, out CompressionInfo data, uint size);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetTag(SafeFileHandle handle, int kind, out TagInfo data, uint size);
    [DllImport("cldapi.dll", ExactSpelling = true)]
    private static extern uint CfGetPlaceholderStateFromAttributeTag(FileAttributes attributes, uint tag);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetId(SafeFileHandle handle, int kind, out IdInfo data, uint size);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, ref uint input, uint inputBytes,
        [Out] byte[] output, uint outputBytes, out uint returned, IntPtr overlapped);
}
