using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using ClearMind.Core;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static void PackageChecks(string[] args)
    {
        if (args.Contains("--cloud")) Test("11 | native Cloud Files placeholder stays dehydrated", CloudFiles);
        var coreIndex = Array.IndexOf(args, "--core");
        if (coreIndex >= 0)
            Test("13 | product assembly uses Windows known folder under the current token", () =>
                ProductScope(args[coreIndex + 1], args.Contains("--administrator")));
        int index = Array.IndexOf(args, "--portable");
        if (index < 0) return;
        string exe = Path.GetFullPath(args[index + 1]);
        if (args.Contains("--journey")) Test("14 | extracted production app, complete UI journey", () => PortableJourney(exe));
        Test("13 | packaged asInvoker manifest, DPI, long paths", () => Manifest(exe));
        Test("12,14 | launch self-contained package twice, restore first window, no external runtime", () => Pair(exe));
    }

    private static void ProductScope(string core, bool requireAdmin)
    {
        using var user = WindowsIdentity.GetCurrent();
        var admin = new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        Console.WriteLine($"Windows {Environment.OSVersion.Version}, {RuntimeInformation.OSArchitecture}, elevated={admin}.");
        if (requireAdmin) Check(admin, "Administrator test needs the hosted admin token");
        var asm = Assembly.LoadFrom(Path.GetFullPath(core));
        var type = asm.GetType("ClearMind.Core.LocalContext", true)!;
        const BindingFlags member = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Check(type.GetConstructors(member).Single().GetParameters().Length == 0);
        var expected = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var temp = Environment.GetEnvironmentVariable("TEMP");
        var tmp = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TEMP", Artifacts);
            Environment.SetEnvironmentVariable("TMP", Artifacts);
            var context = Activator.CreateInstance(type, true)!;
            Check((string)type.GetProperty("Root", member)!.GetValue(context)! == expected);
            Check((string)type.GetMethod("ExecutionRoot", member)!.Invoke(context, null)! == expected);
            var rules = (System.Collections.IEnumerable)asm.GetType("ClearMind.Core.Catalog", true)!
                .GetField("Rules", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            var scope = rules.Cast<object>().Select(rule =>
            {
                object Read(string prop) => rule.GetType().GetProperty(prop, member)!.GetValue(rule)!;
                return $"{Read("Folder")}/*{Read("Extension")} {Read("Days")}";
            }).ToArray();
            Check(scope.SequenceEqual(["Temp/*.tmp 14", "CrashDumps/*.dmp 30"]));
            Console.WriteLine("Known folder only, TEMP/TMP ignored: " + string.Join(", ", scope));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", temp);
            Environment.SetEnvironmentVariable("TMP", tmp);
        }
    }

    private static void Manifest(string exe)
    {
        var module = LoadLibraryExW(exe, IntPtr.Zero, 0x22);
        Check(module != IntPtr.Zero);
        try
        {
            IntPtr res = FindResourceW(module, 1, 24);
            Check(res != IntPtr.Zero, "Manifest missing");
            var bytes = new byte[SizeofResource(module, res)];
            Marshal.Copy(LockResource(LoadResource(module, res)), bytes, 0, bytes.Length);
            using var stream = new MemoryStream(bytes);
            var manifest = XDocument.Load(stream);
            XElement Get(string name) => manifest.Descendants().Single(e => e.Name.LocalName == name);
            Check(Get("requestedExecutionLevel").Attribute("level")?.Value == "asInvoker");
            Check(Get("longPathAware").Value == "true" && Get("dpiAwareness").Value.StartsWith("PerMonitorV2"));
        }
        finally { FreeLibrary(module); }
    }

    private static void Pair(string exe)
    {
        // Restrict window interactions to the test's own child, never a pre-existing process.
        if (Mutex.TryOpenExisting(@"Local\ClearMind.677762.v01", out var existing))
        {
            existing.Dispose();
            throw new InvalidOperationException("Another instance is already open. Skipping activation probe.");
        }
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)!,
            WindowStyle = ProcessWindowStyle.Hidden };
        info.Environment["DOTNET_ROOT"] = Path.Combine(Artifacts, "absent-runtime");
        info.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(Artifacts, "bundle");
        info.Environment["PATH"] = Environment.SystemDirectory;
        using var first = Process.Start(info)!;
        try
        {
            Check(first.WaitForInputIdle(30000), "Startup timeout");
            Check(SpinWait.SpinUntil(() => { first.Refresh(); return first.HasExited || first.MainWindowHandle != 0; }, 20000));
            Check(!first.HasExited && first.MainWindowTitle == "净空 ClearMind" && first.Responding, "First launch failed");
            var handle = first.MainWindowHandle;
            var modules = first.Modules.Cast<ProcessModule>().ToArray();
            var bundle = info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"]! + Path.DirectorySeparatorChar;
            Check(modules.Any(m => m.ModuleName.StartsWith("wpfgfx", StringComparison.OrdinalIgnoreCase)
                && m.FileName.StartsWith(bundle, StringComparison.OrdinalIgnoreCase)), "WPF did not use its bundled native library");
            Check(!modules.Any(m => m.ModuleName.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase)
                && !m.FileName.StartsWith(bundle, StringComparison.OrdinalIgnoreCase)), "External runtime used");
            ShowWindowAsync(handle, 6);
            Check(SpinWait.SpinUntil(() => IsIconic(handle), 5000), "Minimize failed");
            using var second = Process.Start(info)!;
            try
            {
                Check(second.WaitForExit(20000) && second.ExitCode == 0, "Second instance did not exit");
                Check(SpinWait.SpinUntil(() => !IsIconic(handle), 6000), "First window was not restored");
                first.Refresh();
                Check(!first.HasExited && first.MainWindowHandle == handle && first.Responding);
                bool active = SpinWait.SpinUntil(() => GetForegroundWindow() == handle, 1200);
                Console.WriteLine($"Second process exited. First window restored. Foreground observed={active}.");
            }
            finally { CloseChild(second); }
        }
        finally { CloseChild(first); }
    }

    private static void CloseChild(Process child)
    {
        if (child.HasExited) return;
        if (!child.CloseMainWindow() || !child.WaitForExit(6000)) child.Kill();
        child.WaitForExit(6000);
    }

    [DllImport("user32")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr FindResourceW(IntPtr module, int name, int type);
    [DllImport("kernel32")] private static extern uint SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32")] private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32")] private static extern IntPtr LockResource(IntPtr resource);
    [DllImport("kernel32")] private static extern bool FreeLibrary(IntPtr module);
}
