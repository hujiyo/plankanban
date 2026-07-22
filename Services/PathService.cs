using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlanKanban.Services;

/// <summary>把 plankanban CLI 加入用户 PATH：直接把当前 exe 所在目录追加到 HKCU\Environment\Path。
/// 不需要 shim、副本或 junction：
/// - 注册表 REG_EXPAND_STRING 用 UTF-16 存储，中文路径完整保留；
/// - powershell/cmd 解析 PATH 时用 wide char API 找文件，中文路径原生支持；
/// - 之前 .cmd shim 出问题是 cmd 用 console codepage 解析 shim 文件内容所致，
///   那是 shim 文件内容的解析问题，跟 PATH 解析无关。直接走 PATH 就绕开了。</summary>
public static class PathService
{
    private const string EnvironmentKey = "Environment";

    public static bool IsInstalled()
    {
        try
        {
            var src = Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return false;
            var dir = Path.GetDirectoryName(src);
            if (string.IsNullOrEmpty(dir)) return false;
            return GetUserPathEntries().Contains(dir);
        }
        catch { return false; }
    }

    public static void Install()
    {
        try
        {
            var src = Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return;
            var dir = Path.GetDirectoryName(src);
            if (string.IsNullOrEmpty(dir)) return;
            AddToUserPath(dir);
        }
        catch (Exception ex) { Views.MainWindow.Log("PathService.Install: " + ex.Message); }
    }

    public static void Uninstall()
    {
        try
        {
            var src = Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return;
            var dir = Path.GetDirectoryName(src);
            if (string.IsNullOrEmpty(dir)) return;
            RemoveFromUserPath(dir);
        }
        catch (Exception ex) { Views.MainWindow.Log("PathService.Uninstall: " + ex.Message); }
    }

    /// <summary>GUI 启动时调：若 exe 所在目录变了（exe 被移动），更新 PATH 条目。</summary>
    public static void SelfHeal()
    {
        try
        {
            var src = Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return;
            var dir = Path.GetDirectoryName(src);
            if (string.IsNullOrEmpty(dir)) return;

            var entries = GetUserPathEntries();
            // 找是否有指向 PlanKanban exe 的旧目录条目（启发式：路径含 PlanKanban 但不是当前 dir）
            var stale = entries.FirstOrDefault(e =>
                e.Contains("PlanKanban", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(e, dir, StringComparison.OrdinalIgnoreCase));
            if (stale != null)
            {
                RemoveFromUserPath(stale);
                AddToUserPath(dir);
                Views.MainWindow.Log("PathService.SelfHeal: replaced " + stale + " -> " + dir);
            }
        }
        catch (Exception ex) { Views.MainWindow.Log("PathService.SelfHeal: " + ex.Message); }
    }

    private static List<string> GetUserPathEntries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(EnvironmentKey, writable: false);
        if (key == null) return new();
        var raw = (key.GetValue("Path") as string) ?? "";
        return raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
                  .Select(p => p.Trim().TrimEnd('\\'))
                  .Where(p => p.Length > 0)
                  .ToList();
    }

    private static void AddToUserPath(string dir)
    {
        var norm = dir.TrimEnd('\\');
        var entries = GetUserPathEntries();
        if (entries.Any(e => string.Equals(e, norm, StringComparison.OrdinalIgnoreCase))) return;
        entries.Add(norm);
        SetUserPath(entries);
    }

    private static void RemoveFromUserPath(string dir)
    {
        var norm = dir.TrimEnd('\\');
        var entries = GetUserPathEntries();
        var filtered = entries.Where(e => !string.Equals(e, norm, StringComparison.OrdinalIgnoreCase)).ToList();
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
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    private static void BroadcastSettingChange()
    {
        try
        {
            var hwnd = new IntPtr(0xFFFF);
            const uint WM_SETTINGCHANGE = 0x001A;
            const uint SMTO_ABORTIFHUNG = 0x0002;
            SendMessageTimeout(hwnd, WM_SETTINGCHANGE, IntPtr.Zero, "Environment", SMTO_ABORTIFHUNG, 1000, out _);
        }
        catch { }
    }
}