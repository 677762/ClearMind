using System.Text.Json;

namespace ClearMind.Core;

internal sealed record Settings(bool KeepHistory, string[] ProtectedPaths)
{
    internal static Settings Default => new(true, []);
}

internal sealed record Summary(DateTimeOffset Time, string Rules, int Selected, int Succeeded,
    int Skipped, int Failed, int Pending, long Deleted, long? FreeChange);

internal interface IRecordStore
{
    Settings Load();
    void Save(Settings settings);
    List<Summary> List();
    void Append(Summary summary);
    void ClearHistory();
}

internal sealed class Storage(string local) : IRecordStore
{
    private const string Options = "settings.json", History = "history.json";
    private readonly string directory = Path.Combine(local, "ClearMind");

    public Settings Load()
    {
        var settings = Read<Settings>(Options) ?? Settings.Default;
        if (settings.ProtectedPaths == null || settings.ProtectedPaths.Any(p =>
            string.IsNullOrWhiteSpace(p) || !LocalFiles.Normalize(p).Equals(p, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("保护路径无效");
        return settings;
    }

    public void Save(Settings settings) => Write(Options, settings);
    public List<Summary> List()
    {
        var rows = Read<List<Summary>>(History) ?? [];
        if (rows.Count > 200 || rows.Any(row => row is null || row.Rules is null))
            throw new InvalidDataException("清理记录无效");
        return rows;
    }
    public void Append(Summary summary)
    {
        if (!Load().KeepHistory) return;
        var all = List();
        all.Insert(0, summary);
        Write(History, all.Take(200).ToArray());
    }

    public void ClearHistory() => Write(History, Array.Empty<Summary>());

    private T? Read<T>(string name) where T : class
    {
        try
        {
            using var guard = new LocalFiles.DirectoryGuard(directory);
            var path = Path.Combine(directory, name);
            using var handle = LocalFiles.OpenFile(path);
            var stamp = LocalFiles.Read(handle);
            if (stamp.Links != 1 || stamp.Length > 2 * 1024 * 1024) throw new InvalidDataException("本地记录无效");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (LocalFiles.Read(stream.SafeFileHandle).Id != stamp.Id) throw new InvalidDataException("记录已变化");
            return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException("本地记录为空");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 } or FileNotFoundException or DirectoryNotFoundException)
        { return null; }
    }

    private void Write<T>(string name, T data)
    {
        using var root = new LocalFiles.DirectoryGuard(Path.GetDirectoryName(directory)!);
        Directory.CreateDirectory(directory);
        using var guard = new LocalFiles.DirectoryGuard(directory);
        string target = Path.Combine(directory, name);
        string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".new");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data);
            stream.Flush(true);
        }
        File.Move(temp, target, true);
    }
}
