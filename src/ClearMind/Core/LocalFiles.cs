using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ClearMind.Core;

internal readonly record struct FileId(ulong Volume, ulong Low, ulong High);
internal readonly record struct Stamp(FileId Id, long Length, long Written, long Changed,
                                       long Created, FileAttributes Attributes, uint Links)
{
    internal DateTime LastWrite => DateTime.FromFileTimeUtc(Written);
}

// Metadata only. The app never requests read access to the contents of a candidate.
internal static class LocalFiles
{
    internal const FileAttributes Indirect = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x40000 | (FileAttributes)0x400000; // RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS

    internal static bool IsLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || path[2] != '\\' || path.AsSpan(2).Contains(':') ||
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

        internal DirectoryGuard(string path)
        {
            path = Normalize(path);
            var current = path[..3];
            try
            {
                Add(current);
                foreach (var name in path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, name);
                    Add(current);
                }
                Id = Identity(handles[^1]);
            }
            catch { Dispose(); throw; }
        }

        private void Add(string path)
        {
            var handle = Open(path, true, false);
            handles.Add(handle);
            var info = Basic(handle);
            if ((info.Attributes & (Indirect | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new BoundaryException("目录是链接、云占位或类型异常，已跳过");
            VerifyName(handle, path);
        }

        public void Dispose()
        {
            foreach (var h in handles) h.Dispose();
            handles.Clear();
        }
    }

    internal static SafeFileHandle OpenFile(string path, bool exclusive = false)
    {
        var handle = Open(path, false, exclusive);
        try
        {
            VerifyName(handle, path);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static SafeFileHandle Open(string path, bool directory, bool exclusive)
    {
        const uint ReadAttributes = 0x80, Delete = 0x10000, OpenExisting = 3;
        const uint OpenReparse = 0x00200000, BackupSemantics = 0x02000000, OpenNoRecall = 0x00100000;
        var handle = CreateFileW(@"\\?\" + path, ReadAttributes | (exclusive ? Delete : 0),
            exclusive ? 0 : directory ? 3u : 7u, IntPtr.Zero, OpenExisting,
            OpenReparse | OpenNoRecall | (directory ? BackupSemantics : 0), IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        handle.Dispose();
        throw error;
    }

    private static void VerifyName(SafeFileHandle handle, string expected)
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
            throw new BoundaryException("链接、云占位或非普通文件，已跳过");
        if (!GetStandard(handle, 1, out var standard, (uint)Marshal.SizeOf<StandardInfo>()))
            throw new Win32Exception();
        if (standard.DeletePending != 0 || standard.Directory != 0 || standard.EndOfFile < 0 ||
            info.WriteTime < 0 || info.WriteTime > DateTime.MaxValue.ToFileTimeUtc())
            throw new BoundaryException("文件状态异常");
        return new Stamp(Identity(handle), standard.EndOfFile, info.WriteTime, info.ChangeTime,
                         info.CreationTime, info.Attributes, standard.Links);
    }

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
    private static extern bool GetId(SafeFileHandle handle, int kind, out IdInfo data, uint size);
}
