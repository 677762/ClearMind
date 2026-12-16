namespace ClearMind.Core;

internal enum Risk { Quick, Manual, Caution, Blocked }

// This policy belongs only to the user-initiated Temp inventory. Never add a wildcard to Catalog.Rules.
internal static class TempPolicy
{
    private const FileAttributes Restricted = FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReadOnly |
        FileAttributes.Encrypted | FileAttributes.Device | LocalFiles.Indirect;

    internal static string Folder(string root) => Path.Combine(root, "Temp");

    internal static bool Contains(string root, string path) =>
        path.StartsWith(Folder(root) + "\\", StringComparison.OrdinalIgnoreCase) &&
        LocalFiles.IsLocal(path) && string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal);

    private static Rule Group(Risk level, string title, string impact, string suggestion = "") =>
        new("Temp", "", 0, title, title, impact, suggestion) { Level = level };
    internal static Rule Block(string title, string why) => Group(Risk.Blocked, title, why, "净空不会删除此项。");
    internal static readonly Rule Unverified = Block("无法核验", "身份、权限或文件状态无法确认。");
    internal static readonly Rule Links = Block("链接和云占位文件", "不跟随链接，也不下载云文件。");
    internal static readonly Rule Special = Block("特殊属性", "系统、只读、隐藏、加密或其他特殊属性。");
    internal static readonly Rule Excluded = Block("保护路径", "位于已有保护设置指定的位置。");
    private static readonly Rule Projects = Block("源码、存档和开发环境", "可能包含项目修改、运行环境或游戏进度。");
    private static readonly Rule SystemFiles = Block("系统文件和驱动", "可能由系统或驱动管理。");
    private static readonly Rule Volumes = Block("虚拟磁盘", "可能包含整个系统或虚拟机的数据。");
    private static readonly Rule Databases = Block("数据库和事务文件", "单独移除可能破坏应用数据。");
    private static readonly Rule Secrets = Block("凭据与密钥", "可能包含账户认证或加密所需的资料。");
    private static readonly HashSet<string> Workspaces = new(StringComparer.OrdinalIgnoreCase) {
        ".net", ".git", ".hg", ".svn", ".venv", "venv", ".conda", "conda-meta", "virtualenv",
        ".virtualenvs", "node_modules", "site-packages", ".nuget", ".gradle", "vendor", "bower_components",
        "src", "source", "源码", "Saved Games", "SavedGames", "Saves", "SaveGames", "SaveData", "存档"
    };

    internal static Rule? DirectoryBlock(string path, FileAttributes attributes, string[] exclusions)
    {
        if (LocalFiles.Covered(path, exclusions)) return Excluded;
        if ((attributes & LocalFiles.Indirect) != 0) return Links;
        if ((attributes & Restricted) != 0 || !attributes.HasFlag(FileAttributes.Directory)) return Special;
        var name = Path.GetFileName(path);
        if (Workspaces.Contains(name)) return Projects;
        return name.ToLowerInvariant() switch
        {
            ".ssh" or ".aws" or ".gnupg" or ".azure" or ".kube" => Secrets,
            "windows" or "system32" or "winsxs" or "appdata" or "onedrive" or "$recycle.bin" => SystemFiles,
            _ => null
        };
    }

    // Caller holds DirectoryGuard for every ancestor. Recheck after selection, even for a nested file.
    internal static Rule? AncestorBlock(string root, string directory, string[] exclusions)
    {
        var temp = Folder(root);
        if (!directory.Equals(temp, StringComparison.OrdinalIgnoreCase) && !Contains(root, directory)) return Unverified;
        for (var parent = directory; parent != null; parent = Path.GetDirectoryName(parent))
        {
            if (DirectoryBlock(parent, File.GetAttributes(parent), exclusions) is { } blocked) return blocked;
            if (parent.Equals(temp, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return Unverified;
    }

    internal static Rule? ProtectedName(string path)
    {
        // Preserve protection through temporary, backup and repeated suffixes.
        for (int i = 0; i < 12; i++)
        {
            if (Catalog.ProtectedType(path) != null) return Projects;
            var name = Path.GetFileName(path).ToLowerInvariant();
            if (name is "pagefile.sys" or "swapfile.sys" or "hiberfil.sys" or "ntuser.dat" or "desktop.ini") return SystemFiles;
            if (name is ".env" or "credentials" or "id_rsa" or "id_ed25519" or "login data" or "cookies") return Secrets;
            switch (Path.GetExtension(name))
            {
                case ".tmp" or ".temp" or ".old" or ".bak" or ".part" or ".partial" or ".cache":
                    if (Path.GetFileNameWithoutExtension(path).Length == 0) return null;
                    path = Path.ChangeExtension(path, null);
                    continue;
                case ".vhd" or ".vhdx" or ".avhd" or ".avhdx" or ".vmdk" or ".vdi" or ".qcow2" or ".vhdset": return Volumes;
                case ".sys" or ".drv" or ".efi" or ".reg" or ".hiv": return SystemFiles;
                case ".lnk" or ".url" or ".website": return Links;
                case ".psm1" or ".psd1" or ".ps1xml" or ".cmd" or ".bat" or ".vbs" or ".mjs" or ".cjs" or ".ipynb": return Projects;
                case ".pfx" or ".p12" or ".pem" or ".key" or ".kdbx": return Secrets;
                case ".sqlite" or ".sqlite3" or ".db" or ".db3" or ".ldb" or ".mdb" or ".mdf" or ".ldf" or ".wal" or ".journal" or ".lock": return Databases;
                default: return name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal) || name.EndsWith("-journal", StringComparison.Ordinal) ? Databases : null;
            }
        }
        return Unverified;
    }

    internal static Rule Classify(string root, string path, Stamp stamp, DateTime at, string[] exclusions)
    {
        if (!Contains(root, path)) return Unverified;
        if (LocalFiles.Covered(path, exclusions)) return Excluded;
        if (stamp.Links != 1) return Block("多重硬链接", "同一份数据可能还有其他文件名。");
        if ((stamp.Attributes & LocalFiles.Indirect) != 0) return Links;
        if ((stamp.Attributes & (Restricted | FileAttributes.Directory)) != 0) return Special;
        if (stamp.Written <= 0 || stamp.Written > at.ToFileTimeUtc()) return Block("时间异常", "最后修改时间无效或在未来。");
        if (ProtectedName(path) is { } special) return special;

        var relative = path[(Folder(root).Length + 1)..];
        var end = relative.IndexOf('\\');
        var top = end > 0 ? relative[..end] : "";
        bool FirstFolder(string prefix) => top.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        bool Old(int days) => stamp.LastWrite <= at.AddDays(-days);
        Rule Optional(string name, string risk) => Group(Risk.Manual, name, risk, "确认相关任务已结束再选。");
        Rule Caution(string name, string risk) => Group(Risk.Caution, name, risk, "不建议删除。确认影响后可手动选择。");
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".tmp" or ".temp" or ".cache":
                if (Path.HasExtension(Path.GetFileNameWithoutExtension(path)))
                    return Caution("带原扩展名的临时副本", "可能是编辑副本、下载或恢复数据。");
                return Old(7) ? Optional("旧临时文件 · 满 7 天", "仍在使用时可能影响恢复或安装。")
                              : Caution("近期临时文件 · 不满 7 天", "可能仍在安装、下载或等待恢复。");
            case ".log" or ".log1" or ".log2" or ".trace" or ".etl":
                if (!Old(3)) return Caution("近期日志和跟踪 · 不满 3 天", "近期故障或性能问题的排查记录会丢失。");
                return Optional("旧日志和跟踪 · 满 3 天", "清理后无法再用这些记录排查问题。");
            case ".whl" when FirstFolder("pip-unpack-") && Old(1):
                return Optional("pip 解包目录 · 满 1 天", "确认 Python 安装已结束，重装时可能需重新下载。");
            case "" when FirstFolder("node-compile-cache") && Old(1):
                return Optional("Node 编译缓存 · 满 1 天", "退出相关开发工具后再选，下次可能需要重新编译。");
            case ".vsix": return Caution("扩展安装包 · VSIX", "安装、更新或离线修复可能需要这些包。");
            case ".msi" or ".msix" or ".msixbundle" or ".msu" or ".msp" or ".appx":
                return Caution("安装与更新包 · MSI 等", "可能中断安装、卸载或修复。确认另有安装来源。");
            case ".cab": return Caution("安装组件包 · CAB", "SDK 或系统组件安装可能仍需这些文件。");
            case ".opc": return Caution("打包数据 · OPC", "可能含有安装清单或其他应用数据。");
            case ".whl" or ".nupkg": return Caution("开发工具安装包", "安装可能仍在进行，或没有其他副本。");
            case ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".xz" or ".bz2":
                return Caution("压缩包", "可能是安装材料或唯一副本，请先确认已解压并备份。");
            case ".bin" or ".dat" or ".raw": return Caution("二进制数据 · BIN 等", "可能是传输中间数据、模型或用户资料，仅凭扩展名无法确认用途。");
            case ".exe" or ".com": return Caution("可执行程序", "可能中断应用、更新或安装。不要为核对而运行未知程序。");
            case ".dll" or ".pyd" or ".node" or ".so" or ".ocx" or ".qm" or ".lib":
                return Caution("应用组件 · DLL 等", "程序后续加载可能失败，确认软件已经退出且能恢复组件。");
            case ".part" or ".partial" or ".download" or ".crdownload":
                return Caution("未完成下载", "可能无法继续下载。");
            case ".dmp" or ".hdmp" or ".mdmp": return Caution("Temp 崩溃转储", "会丢失故障现场，仍需排查时请保留。");
            case ".txt" or ".md" or ".csv" or ".docx" or ".xlsx" or ".pptx" or ".pdf":
                return Caution("文本与文档", "可能是工作内容的唯一副本，请先检查备份。");
            case ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".mov" or ".mp4" or ".wav":
                return Caution("图片与影音", "可能是个人素材或剪辑项目引用的文件。");
            case ".bak" or ".old": return Caution("备份和旧版本", "可能失去恢复资料或回滚的机会。");
            case ".json" or ".xml" or ".yaml" or ".config": return Caution("配置与清单", "可能丢失应用设置或安装状态。");
            case "": return Caution("无扩展名文件", "用途未确认，可能包含应用会话或未保存资料。");
            default: return Caution("其他格式", "用途未确认，删除可能造成数据丢失。请逐项核对。");
        }
    }

    internal static Verdict Explain(Rule rule, string? reason = null)
    {
        bool allowed = rule.Level is Risk.Manual or Risk.Caution;
        string label = rule.Level switch { Risk.Manual => "可以手选", Risk.Caution => "不建议删除 · 需单独确认", _ => "禁止清理" };
        return new(rule.Title, rule.Purpose, label + " · " + rule.Impact, rule.Impact, rule.Suggestion,
            allowed, "Temp 分类", allowed ? null : reason ?? rule.Impact);
    }
}
