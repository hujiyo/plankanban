using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlanKanban.Cli;

/// <summary>
/// 取真实父进程（多半就是调用它的终端或 AI 宿主进程），作为操作来源写进日志/权限弹窗，
/// 不让调用方用 --origin 随意冒充。取不到时退回 "cli"。
/// </summary>
internal static class ParentProcess
{
    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    public static string Name()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            int myPid = self.Id;
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero) return "cli";
            try
            {
                var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                if (!Process32FirstW(snap, ref entry)) return "cli";

                uint parentPid = 0;
                do
                {
                    if (entry.th32ProcessID == (uint)myPid)
                    {
                        parentPid = entry.th32ParentProcessID;
                        break;
                    }
                } while (Process32NextW(snap, ref entry));

                if (parentPid == 0) return "cli";
                entry.dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>();
                if (!Process32FirstW(snap, ref entry)) return "cli";
                do
                {
                    if (entry.th32ProcessID == parentPid)
                        return string.IsNullOrEmpty(entry.szExeFile) ? "cli" : entry.szExeFile;
                } while (Process32NextW(snap, ref entry));
            }
            finally { CloseHandle(snap); }
        }
        catch { }
        return "cli";
    }
}
