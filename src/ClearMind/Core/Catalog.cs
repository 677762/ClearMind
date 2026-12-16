namespace ClearMind.Core;

internal sealed record Rule(string Folder, string Extension, int Days, string Title, string Purpose, string Impact)
{
    internal string Location => $@"%LOCALAPPDATA%\{Folder}\*{Extension}";
}

internal sealed record Verdict(string Title, string Purpose, string Evidence, string Impact, string Decision, bool Eligible);

internal static class Catalog
{
    internal const string Version = "0.1.0";
    internal static readonly Rule Temp = new("Temp", ".tmp", 14, "旧临时文件",
        "可能是程序在安装、更新或编辑时留下的临时数据。",
        "正在安装或恢复工作时可能还会用到。不确定用途时请保留。");
    internal static readonly Rule Dump = new("CrashDumps", ".dmp", 30, "崩溃转储",
        "应用崩溃时保存的诊断记录，可用于分析闪退。",
        "删除后会失去这份排错依据。仍在排查闪退时请保留。");
    internal static readonly IReadOnlyList<Rule> Rules = Array.AsReadOnly(new[] { Temp, Dump });

    internal static Rule? Match(string root, string path) =>
        Rules.FirstOrDefault(rule => string.Equals(Path.GetDirectoryName(path), Path.Combine(root, rule.Folder), StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(path).Equals(rule.Extension, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileNameWithoutExtension(path).Length > 0);

    internal static Verdict Explain(string root, string path, Stamp stamp, DateTime utc, IEnumerable<string> exclusions)
    {
        var rule = Match(root, path);
        var protectedFile = LocalFiles.Covered(path, exclusions);
        if (rule == null)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var (title, use, loss) = ext switch
            {
                ".iso" or ".img" => ("光盘镜像", "通常用于保存安装介质、光盘或磁盘的完整副本。", "删除后可能无法再次挂载或离线安装。请先确认有可用副本。"),
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => ("压缩包", "可能是备份、下载资料或软件分发包。", "尚未解压的内容或唯一备份会丢失。建议保留。"),
                ".exe" or ".msi" or ".msix" => ("程序或安装包", "可能是应用程序、更新器或安装介质，仅凭扩展名无法判断安全性。", "可能导致程序无法启动或重新安装。建议保留。"),
                ".sys" or ".dll" => ("系统或应用组件", "程序或系统可能需要加载此组件。", "删除可能导致系统或程序异常。请保留。"),
                ".tmp" => ("临时文件", Temp.Purpose, Temp.Impact),
                ".dmp" => ("转储文件", Dump.Purpose, Dump.Impact),
                ".log" => ("日志文件", "程序用来记录运行过程与错误。", "删除可能影响故障排查。建议保留。"),
                ".vhd" or ".vhdx" or ".vmdk" => ("虚拟磁盘", "可能包含虚拟机、子系统或备份中的完整文件系统。", "删除可能丢失整个虚拟磁盘的数据。请保留。"),
                ".jpg" or ".png" or ".jpeg" or ".mp4" or ".mov" or ".mkv" => ("图片或视频", "可能是个人照片、视频或项目素材。", "可能丢失个人资料或破坏项目引用。请保留。"),
                _ => ("无法确定用途", "仅凭文件名、位置和属性无法判断该文件的来源。", "删除影响未知，请保留并向文件来源方确认。")
            };
            return new(title, use, (ext.Length == 0 ? "没有扩展名" : $"扩展名为 {ext}") + "，未匹配指定清理目录和类型。未读取文件内容。",
                loss, protectedFile ? "命中保护路径，请保留。" : "仅作说明，不进入清理清单。", false);
        }

        string? reason = protectedFile ? "命中保护路径"
            : stamp.Links != 1 ? "硬链接数量不是 1"
            : (stamp.Attributes & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReadOnly |
                                    FileAttributes.Encrypted | FileAttributes.Device | FileAttributes.Directory | LocalFiles.Indirect)) != 0
                ? "系统、隐藏、加密、只读或特殊属性"
            : stamp.Written <= 0 || stamp.Written > utc.ToFileTimeUtc() ? "修改时间异常或在未来"
            : stamp.Written > utc.AddDays(-rule.Days).ToFileTimeUtc() ? $"距最后修改不足 {rule.Days} 天"
            : null;
        var evidence = $@"位置与 {rule.Location} 相符，仅限第一层。保留期为 {rule.Days} 个完整的 24 小时。";
        return new(rule.Title, rule.Purpose, evidence, rule.Impact,
            reason == null ? "符合候选条件。请到磁盘清理页扫描并逐项核对。" : $"{reason}，请保留。", reason == null);
    }
}
