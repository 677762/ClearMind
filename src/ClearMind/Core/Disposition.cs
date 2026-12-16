using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClearMind.Core;

internal sealed partial class Cleaner
{
    internal void Discard(Batch batch)
    {
        lock (gate) if (ReferenceEquals(prepared, batch)) prepared = null;
    }

    // Re-open only the exact scanned item. No fallback to path-based deletion.
    private string? ProcessOne(Entry item, DateTime started)
    {
        var path = LocalFiles.Normalize(item.Path);
        if (!string.Equals(item.Path, path, StringComparison.Ordinal) ||
            Catalog.Match(Root, path) != item.Rule) return "目录或文件类型不匹配";
        var parent = Path.Combine(Root, item.Rule.Folder);
        using var directories = new LocalFiles.DirectoryGuard(parent);
        if (directories.Id != item.Parent) return "原目录已更换";

        using var handle = LocalFiles.OpenFile(path, exclusive: true);
        var live = LocalFiles.Read(handle);
        if (live.Id.Volume != directories.Id.Volume || live.Id != item.Metadata.Id) return "卷或文件标识已变化";
        if (live.Links != 1) return "硬链接数量已变化";
        if (live.Length != item.Metadata.Length) return "文件大小已变化";
        if (live.Written != item.Metadata.Written) return "最后修改时间已变化";
        if (live != item.Metadata) return "文件属性或更改时间已变化";
        var now = clock.GetUtcNow().UtcDateTime;
        var result = Catalog.Explain(Root, path, live, now < started ? now : started, protections());
        if (!result.Eligible) return result.Decision;

        // Re-query after reading user preferences, then mark this same handle for deletion on close.
        if (LocalFiles.Read(handle) != live) return "复核期间文件已变化";
        const int FileDispositionInfo = 4;
        byte delete = 1;
        if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref delete, 1))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            if (error.NativeErrorCode is 5 or 32 or 33 or 1224) return "文件正在使用或权限不足";
            throw new DispositionException($"系统未能删除（{error.NativeErrorCode}）");
        }
        return null;
    }

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref byte info, uint size);
}
