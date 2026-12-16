using System.IO;
using System.Runtime.InteropServices;
using Alias = System.IO.Directory;

// Negative compile fixture only. Never executed or referenced in a product build.
internal static class Forbidden
{
    [DllImport("kernel32", EntryPoint = "DeleteFileW")]
    internal static extern bool Native(string file);
    internal static void Probe(string path)
    {
        File.Delete(path);
        Alias.Delete(path, true);
        new FileInfo(path).Delete();
        new DirectoryInfo(path).Delete(true);
        System.Action<string> viaDelegate = File.Delete;
        _ = FileOptions.DeleteOnClose;
    }
}
