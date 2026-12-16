using System.Runtime.InteropServices;
using ClearMind.Core;

namespace ClearMind.Tests;

internal static partial class Program
{
    // Only run on a disposable hosted Windows runner, never against a user's sync provider.
    private static void CloudFiles()
    {
        Check(Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted");
        var s = new Samples();
        var dir = Directory.CreateDirectory(Path.Combine(s.Root, "cloud-fixture")).FullName;
        var registration = new SyncRegistration
        {
            Size = (uint)Marshal.SizeOf<SyncRegistration>(), Provider = "ClearMind test fixture", Version = "1",
            Id = new Guid("29a93edb-af9c-4c5b-b04f-efdb3148f551")
        };
        // Full hydration on data access; all directory entries already present.
        var policy = new SyncPolicies { Size = (uint)Marshal.SizeOf<SyncPolicies>(), Hydration = 2, Population = 3 };
        Marshal.ThrowExceptionForHR(CfRegisterSyncRoot(dir, ref registration, ref policy, 0));
        try
        {
            var local = Path.Combine(dir, "local.txt");
            File.WriteAllText(local, "ordinary");
            var t = DateTime.UtcNow.ToFileTimeUtc();
            var id = Guid.NewGuid().ToByteArray();
            var pin = GCHandle.Alloc(id, GCHandleType.Pinned);
            try
            {
                var placeholder = new Placeholder
                {
                    Name = "online.bin", File = new Metadata { Creation = t, Access = t, Write = t, Change = t,
                    Attributes = FileAttributes.Normal, Size = 1024 * 1024 }, Identity = pin.AddrOfPinnedObject(),
                    IdentityLength = (uint)id.Length, Flags = 2
                };
                Marshal.ThrowExceptionForHR(CfCreatePlaceholders(dir, ref placeholder, 1, 0, out uint processed));
                Marshal.ThrowExceptionForHR(placeholder.Result);
                Check(processed == 1);
            }
            finally { pin.Free(); }

            var path = Path.Combine(dir, "online.bin");
            uint State()
            {
                // FILE_FLAG_OPEN_REPARSE_POINT and FILE_FLAG_OPEN_NO_RECALL. No file data access.
                using var handle = LocalFiles.OpenFile(path);
                Check(GetTag(handle, 9, out var info, 8));
                uint state = CfGetPlaceholderStateFromAttributeTag(info.Attributes, info.Tag);
                Console.WriteLine($"Cloud placeholder flags 0x{(uint)info.Attributes:X}, state 0x{state:X}.");
                // Windows may virtualize the reparse tag for non-provider processes. Ask
                // the Cloud Files API directly for the authoritative on-disk byte count.
                var buffer = new byte[8192];
                Marshal.ThrowExceptionForHR(CfGetPlaceholderInfo(handle, 1, buffer, (uint)buffer.Length, out var written));
                long present = BitConverter.ToInt64(buffer);
                Console.WriteLine($"Cloud Files reports {present} local bytes of 1048576.");
                Check(written >= 8 && present == 0 && LocalFiles.IsCloud(info.Attributes));
                return (uint)info.Attributes;
            }
            uint before = State();
            var result = Analyzer.Walk(dir, default);
            Check(result.Reasons.Online == 1 && result.Skipped == 1 && result.Count == 1 &&
                  result.Top.Single().Path == local && result.Bytes == 8,
                  $"Online={result.Reasons.Online}, local={result.Count}; {string.Join(" ",result.Issues)}");
            Check(State() == before && File.ReadAllText(local) == "ordinary");
        }
        finally { Marshal.ThrowExceptionForHR(CfUnregisterSyncRoot(dir)); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SyncRegistration
    {
        internal uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] internal string Provider;
        [MarshalAs(UnmanagedType.LPWStr)] internal string Version;
        internal IntPtr RootIdentity;
        internal uint RootLength;
        internal IntPtr FileIdentity;
        internal uint FileLength;
        internal Guid Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SyncPolicies { internal uint Size, Hydration, Population, InSync, Hardlinks, Management; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Metadata
    {
        internal long Creation, Access, Write, Change;
        internal FileAttributes Attributes;
        internal long Size;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Placeholder
    {
        [MarshalAs(UnmanagedType.LPWStr)] internal string Name;
        internal Metadata File;
        internal IntPtr Identity;
        internal uint IdentityLength, Flags;
        internal int Result;
        internal long CreateUsn;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { internal FileAttributes Attributes; internal uint Tag; }

    [DllImport("cldapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CfRegisterSyncRoot(string dir, ref SyncRegistration registration, ref SyncPolicies policy, uint flags);
    [DllImport("cldapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CfCreatePlaceholders(string dir, ref Placeholder placeholder, uint count, uint flags, out uint processed);
    [DllImport("cldapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CfUnregisterSyncRoot(string dir);
    [DllImport("cldapi.dll", ExactSpelling = true)]
    private static extern int CfGetPlaceholderInfo(Microsoft.Win32.SafeHandles.SafeFileHandle file, int kind,
        [Out] byte[] info, uint capacity, out uint written);
    [DllImport("cldapi.dll", ExactSpelling = true)]
    private static extern uint CfGetPlaceholderStateFromAttributeTag(FileAttributes attributes, uint tag);
    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetTag(Microsoft.Win32.SafeHandles.SafeFileHandle handle, int kind, out AttributeTag data, uint size);
}
