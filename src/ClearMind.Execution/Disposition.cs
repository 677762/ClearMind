using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ClearMind.Core;

namespace ClearMind.Execution;

internal sealed partial class Executor
{
    // Only this assembly can request DELETE. Attributes and disposition use this very same handle.
    private static SafeFileHandle OpenExclusive(string path)
    {
        const uint ReadAttributes = 0x80, Delete = 0x10000, OpenExisting = 3;
        const uint OpenReparse = 0x00200000, OpenNoRecall = 0x00100000;
        var handle = CreateFileW(@"\\?\" + path, ReadAttributes | Delete, 0, IntPtr.Zero, OpenExisting,
                                 OpenReparse | OpenNoRecall, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        handle.Dispose();
        throw error;
    }

    private static string? ProcessOne(string root, LocalContext context, Entry item, ScanResult scan)
    {
        var path = LocalFiles.Normalize(item.Path);
        if (!string.Equals(item.Path, path, StringComparison.Ordinal) ||
            (scan.IsTemp ? !TempPolicy.Contains(root, path) : Catalog.Match(root, path) != item.Rule))
            return "位置或文件类型已变化";
        using var temp = scan.IsTemp ? new LocalFiles.DirectoryGuard(TempPolicy.Folder(root)) : null;
        if (temp != null && temp.Id != scan.TempRoot) return "Temp 根目录已变化";
        var parent = Path.GetDirectoryName(path)!;
        using var directories = new LocalFiles.DirectoryGuard(parent);
        if (directories.Id != item.Parent) return "目录已变化";

        using var handle = OpenExclusive(path);
        var attributes = LocalFiles.Attributes(handle);
        if ((attributes & LocalFiles.Indirect) != 0) return LocalFiles.UnsafeKind(attributes);
        LocalFiles.VerifyName(handle, path);
        var live = LocalFiles.Read(handle);
        if (live.Id.Volume != directories.Id.Volume || live.Id != item.Metadata.Id) return "文件已被替换或卷已变化";
        if (live.Links != 1) return "存在其他硬链接";
        if (live.Length != item.Metadata.Length || live.Written != item.Metadata.Written) return "文件大小或最后修改时间已变化";
        var now = context.Clock.GetUtcNow().UtcDateTime;
        var at = now < scan.Started ? now : scan.Started;
        var exclusions = context.Protections();
        if (scan.IsTemp)
        {
            var rule = TempPolicy.AncestorBlock(root, parent, exclusions) ?? TempPolicy.Classify(root, path, live, at, exclusions);
            if (rule.Level == Risk.Blocked) return rule.Impact;
            if (rule != item.Rule) return "文件类别或风险等级已变化";
        }
        else
        {
            var result = Catalog.Explain(root, path, live, at, exclusions);
            if (!result.Eligible) return result.Reason ?? "受保护";
        }
        if (live != item.Metadata) return "文件属性、分配空间或更改时间已变化";

        // The ancestor handles remain open. No retry by path or elevation if Windows refuses.
        if (LocalFiles.Read(handle) != live) return "复核期间文件已变化";
        const int FileDispositionInfo = 4;
        byte delete = 1;
        if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref delete, 1))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new DispositionException($"Windows 未能标记删除（{error.NativeErrorCode}）{error.Message}");
        }
        return null;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref byte info, uint size);
}
