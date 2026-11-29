using System.Diagnostics;
using System.IO;

namespace PlanKanban.Services;

/// <summary>本机 AI / 命令行对本工具的所有写操作留痕（%AppData%\PlanKanban\audit.log）。</summary>
public static class AuditLogger
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlanKanban");

    public static string LogPath => Path.Combine(Dir, "audit.log");

    public static void Write(string op, string? origin, string? caller, string detail, string result)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            Rotate();
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] op={op} result={result} origin={origin ?? "-"} caller={caller ?? "-"} detail={detail}{Environment.NewLine}";
            File.AppendAllText(LogPath, line);
        }
        catch { }
    }

    private static void Rotate()
    {
        try
        {
            var fi = new FileInfo(LogPath);
            if (!fi.Exists || fi.Length < 1024 * 1024) return;
            var bak = Path.Combine(Dir, "audit.1.log");
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(LogPath, bak);
        }
        catch { }
    }

    public static void Open()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(LogPath)) File.WriteAllText(LogPath, "");
            Process.Start(new ProcessStartInfo(LogPath) { UseShellExecute = true });
        }
        catch (Exception ex) { Views.MainWindow.Log("AuditLogger.Open: " + ex.Message); }
    }
}
