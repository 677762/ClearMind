using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace ClearMind.Tests;

internal static partial class Program
{
    // Run only on a disposable GitHub-hosted desktop. Operate the exact published EXE
    // through its public controls; no test switch, alternate root or deletion CLI in it.
    private static void PortableJourney(string exe)
    {
        Check(Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
              Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "Disposable hosted runner required.");
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var temp = Directory.CreateDirectory(Path.Combine(root, "Temp")).FullName;
        var name = "ClearMind-" + Guid.NewGuid().ToString("N");
        var file = Path.Combine(temp, name + ".tmp");
        var keep = Path.Combine(temp, name + ".sav.tmp");
        foreach (var path in new[] { file, keep })
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) stream.Write(new byte[9001]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-20));
        }
        var keepHash = Samples.Hash(keep);
        var info = new ProcessStartInfo(Path.GetFullPath(exe))
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe))!,
            UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden
        };
        info.Environment["DOTNET_ROOT"] = Path.Combine(Artifacts, "no-runtime");
        info.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        info.Environment["PATH"] = Environment.SystemDirectory;
        info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(Artifacts, "fresh-profile");
        using var child = Process.Start(info)!;
        try
        {
            Check(child.WaitForInputIdle(30000));
            Check(SpinWait.SpinUntil(() => { child.Refresh(); return child.MainWindowHandle != 0; }, 20000));
            var handle = child.MainWindowHandle;
            var window = AutomationElement.FromHandle(handle);
            Check(window.Current.ProcessId == child.Id);
            AutomationElement Find(AutomationElement parent, string label, ControlType type, bool id = false)
            {
                AutomationElement? item = null;
                var filter = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, type),
                    new PropertyCondition(id ? AutomationElement.AutomationIdProperty : AutomationElement.NameProperty, label));
                Check(SpinWait.SpinUntil(() => (item = parent.FindFirst(TreeScope.Descendants, filter)) != null, 15000),
                      "Missing control " + (label.StartsWith("ClearMind-") ? "synthetic file" : label));
                Check(item!.Current.ProcessId == child.Id);
                return item!;
            }
            void Invoke(AutomationElement button)
            {
                Check(button.Current.IsEnabled);
                ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }

            Invoke(Find(window, "开始扫描", ControlType.Button));
            var group = Find(window, "Candidates-Temp", ControlType.Group, true);
            var review = Find(window, "核对并清理", ControlType.Button);
            Check(!review.Current.IsEnabled && File.Exists(file));
            ((ExpandCollapsePattern)group.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            var target = Find(group, Path.GetFileName(file), ControlType.CheckBox);
            var toggle = (TogglePattern)target.GetCurrentPattern(TogglePattern.Pattern);
            Check(toggle.Current.ToggleState == ToggleState.Off);
            toggle.Toggle();
            Check(SpinWait.SpinUntil(() => review.Current.IsEnabled && toggle.Current.ToggleState == ToggleState.On, 3000));
            Invoke(review);
            IntPtr popup = IntPtr.Zero;
            Check(SpinWait.SpinUntil(() => (popup = GetLastActivePopup(handle)) != handle && popup != 0, 8000));
            var modal = AutomationElement.FromHandle(popup);
            Check(modal.Current.ProcessId == child.Id && modal.Current.Name == "核对清理清单");
            Check(File.Exists(file) && Samples.Hash(keep) == keepHash);
            // Refuse any batch not explicitly limited to this one synthetic entry.
            Invoke(Find(modal, "永久删除 1 项", ControlType.Button));
            Find(window, "复制报告", ControlType.Button);
            Check(!File.Exists(file) && Samples.Hash(keep) == keepHash);
            Console.WriteLine("Portable UI: scan -> exact unchecked fixture -> review 1 -> permanent delete -> report. Protected SHA-256 unchanged.");
        }
        finally { CloseChild(child); }
    }

    [DllImport("user32")] private static extern IntPtr GetLastActivePopup(IntPtr window);
}
