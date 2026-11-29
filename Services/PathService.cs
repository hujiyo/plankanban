using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlanKanban.Services;

/// <summary>
/// 用户 PATH 的增删（HKCU\Environment\Path）。只管一个目录，不再根据 exe 位置做推断；
/// 具体目录由 CliInstaller 决定（%LOCALAPPDATA%\PlanKanban\cli\版本-指纹）。
/// </summary>
public static class PathService
{
    private const string EnvironmentKey = "Environment";

    public static List<string> GetUserPathEntries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(EnvironmentKey, writable: false);
        if (key == null) return new();
        var raw = (key.GetValue("Path") as string) ?? "";
        return raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
                  .Select(p => p.Trim().TrimEnd('\\'))
                  .Where(p => p.Length > 0)
                  .ToList();
    }

    public static bool Contains(string dir)
    {
        var norm = dir.TrimEnd('\\');
        return GetUserPathEntries().Any(e => string.Equals(e, norm, StringComparison.OrdinalIgnoreCase));
    }

    public static void Add(string dir)
    {
        var norm = dir.TrimEnd('\\');
        var entries = GetUserPathEntries();
        if (entries.Any(e => string.Equals(e, norm, StringComparison.OrdinalIgnoreCase))) return;
        entries.Add(norm);
        SetUserPath(entries);
    }

    public static void Remove(string dir)
    {
        var norm = dir.TrimEnd('\\');
        var entries = GetUserPathEntries();
        var filtered = entries.Where(e => !string.Equals(e, norm, StringComparison.OrdinalIgnoreCase)).ToList();
        if (filtered.Count == entries.Count) return;
        SetUserPath(filtered);
    }

    /// <summary>移除所有指向本工具命令行目录的条目（目录被换版本/清理时用）。</summary>
    public static void RemoveAllUnder(string cliRoot)
    {
        var root = cliRoot.TrimEnd('\\') + "\\";
        var entries = GetUserPathEntries();
        var filtered = entries.Where(e => !e.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
        if (filtered.Count == entries.Count) return;
        SetUserPath(filtered);
    }

    private static void SetUserPath(List<string> entries)
    {
        using var key = Registry.CurrentUser.CreateSubKey(EnvironmentKey, writable: true);
        if (key == null) return;
        var value = string.Join(';', entries);
        try { key.SetValue("Path", value, RegistryValueKind.ExpandString); }
        catch { key.SetValue("Path", value); }
        BroadcastSettingChange();
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    private static void BroadcastSettingChange()
    {
        try
        {
            const uint WM_SETTINGCHANGE = 0x001A;
            const uint SMTO_ABORTIFHUNG = 0x0002;
            SendMessageTimeout(new IntPtr(0xFFFF), WM_SETTINGCHANGE, IntPtr.Zero, "Environment",
                SMTO_ABORTIFHUNG, 1000, out _);
        }
        catch { }
    }
}
