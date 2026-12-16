using System.Text.Json;

namespace ClearMind.Core;

internal sealed record Rule(string Folder, string Extension, int Days, string Title, string Purpose,
                            string Impact, string Suggestion)
{
    internal Risk Level { get; init; } = Risk.Quick;
    internal string Location => $@"%LOCALAPPDATA%\{Folder}\*{Extension}";
}

internal sealed record Verdict(string Title, string Purpose, string Evidence, string Impact,
    string Decision, bool Eligible, string Kind = "未命中规则", string? Reason = null);

internal static class Catalog
{
    private sealed record Pattern(string Title, string Purpose, string Impact, string Suggestion,
        string[]? Extensions, string[]? Names, string[]? Folders);
    private sealed record Definition(string Version, Rule[] Cleanup, Pattern[] Protection, Pattern[] Explanation);

    private static readonly Definition Data = Load();
    internal static string Version => Data.Version;
    internal static readonly IReadOnlyList<Rule> Rules = Array.AsReadOnly(Data.Cleanup);
    internal static Rule Temp => Rules[0];
    internal static Rule Dump => Rules[1];

    private static Definition Load()
    {
        using var stream = typeof(Catalog).Assembly.GetManifestResourceStream("ClearMind.Rules.json")
                           ?? throw new InvalidDataException("规则缺失");
        var rules = JsonSerializer.Deserialize<Definition>(stream);
        // A bad package must never broaden scope or shorten either retention period.
        if (rules?.Cleanup is not [{ Folder: "Temp", Extension: ".tmp", Days: 14 },
                                    { Folder: "CrashDumps", Extension: ".dmp", Days: 30 }] ||
            rules.Cleanup.Any(r => r.Level != Risk.Quick) || rules.Protection is not { Length: >= 3 } || rules.Explanation is not { Length: >= 7 } ||
            !System.Version.TryParse(rules.Version, out _)) throw new InvalidDataException("规则无效");
        return rules;
    }

    internal static Rule? Match(string root, string path) =>
        Rules.FirstOrDefault(rule => string.Equals(Path.GetDirectoryName(path), Path.Combine(root, rule.Folder), StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(path).Equals(rule.Extension, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileNameWithoutExtension(path).Length > 0);

    private static Verdict? Describe(string path, bool candidateType)
    {
        var name = Path.GetFileName(path);
        var baseName = candidateType ? Path.GetFileNameWithoutExtension(name) : name;
        var parents = Path.GetDirectoryName(path)?.Split('\\') ?? [];
        var comparer = StringComparer.OrdinalIgnoreCase;
        var ext = Path.GetExtension(baseName);
        // Exact names and the closest recognized folder carry more context than a generic
        // extension (for example a .js file under node_modules). Neither kind is eligible.
        Verdict DescribeMatch(Pattern pattern, string evidence)
        {
            string kind = Data.Protection.Contains(pattern) ? "保护规则" : "解释规则";
            return new(pattern.Title, pattern.Purpose, evidence + "。此类文件不纳入清理。", pattern.Impact,
                pattern.Suggestion, false, kind, $"{kind} · {pattern.Title}");
        }
        var patterns = Data.Protection.Concat(Data.Explanation);
        if (patterns.FirstOrDefault(p => p.Names?.Contains(baseName, comparer) == true) is { } byName)
            return DescribeMatch(byName, $"文件名匹配 {baseName}");
        var byExtension = patterns.FirstOrDefault(p => p.Extensions?.Contains(ext, comparer) == true);
        if (byExtension?.Title != "快捷方式")
        {
            for (int i = parents.Length - 1; i >= 0; i--)
            {
                if (patterns.FirstOrDefault(p => p.Folders?.Contains(parents[i], comparer) == true) is { } byFolder)
                    return DescribeMatch(byFolder, $"位于 {parents[i]} 目录中");
            }
        }
        return byExtension == null ? null : DescribeMatch(byExtension, candidateType
            ? $"临时副本的原扩展名为 {ext}" : $"扩展名为 {ext}");
    }

    internal static string? ProtectedType(string path) =>
        Describe(path, false) is { Kind: "保护规则" } match ? match.Title : null;

    internal static Verdict Explain(string root, string path, Stamp stamp, DateTime utc, IEnumerable<string> exclusions)
    {
        var rule = Match(root, path);
        if (LocalFiles.Covered(path, exclusions))
            return new("已有保护路径", "此项目受旧版设置保护。", "路径与已有保护设置相符。", "移除可能丢失重要数据。",
                       "请保留。", false, "保护规则", "受已有设置保护");
        if (Describe(path, rule != null) is { } known) return known;
        if (rule == null)
            return new("无法判断用途，建议保留", "仅凭文件名、位置和属性无法判断来源。",
                "未匹配已知规则，未读取文件内容。", "删除影响未知。", "请保留并向文件来源方确认。", false,
                Reason: "不符合指定目录和扩展名，无法判断用途，建议保留");

        if (TempPolicy.ProtectedName(path) is { } protection) return TempPolicy.Explain(protection);
        string? reason = stamp.Links != 1 ? "存在其他硬链接或链接数异常"
            : (stamp.Attributes & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReadOnly |
                                    FileAttributes.Encrypted | FileAttributes.Device | FileAttributes.Directory | LocalFiles.Indirect)) != 0
              ? "只读、系统、隐藏、加密或特殊属性"
            : stamp.Written <= 0 || stamp.Written > utc.ToFileTimeUtc() ? "修改时间异常或在未来"
            : stamp.Written > utc.AddDays(-rule.Days).ToFileTimeUtc() ? $"距最后修改不足 {rule.Days} 天"
            : null;
        var evidence = $@"位于 {rule.Location} 的第一层，保留期为 {rule.Days} 个完整的 24 小时。";
        return new(rule.Title, rule.Purpose, evidence + (reason == null ? "已满保留期，文件属性符合条件。" : reason + "。"),
            rule.Impact, reason == null ? rule.Suggestion + "如需清理，请到磁盘清理页重新核对。" : "请保留。", reason == null, "清理规则", reason);
    }

    internal static Verdict Unavailable(string path, string reason)
    {
        // Even if Windows locks pagefile.sys, its name is useful evidence. Never infer eligibility.
        if (Describe(path, false) is { } description)
            return description with { Evidence = description.Evidence + reason + "。", Reason = reason };
        return new("无法鉴定", "仅支持可访问的本机普通文件。", reason,
            "无法判断删除影响。", "建议保留。", false, "未核验", reason);
    }
}
