using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace PlanKanban.Services;

/// <summary>
/// 命令行辅助 exe 的生成与安装。
/// 主 exe 内嵌压缩后的 plankanban.exe；勾选设置时解压到
/// %LOCALAPPDATA%\PlanKanban\cli\&lt;版本&gt;-&lt;内容指纹&gt;\plankanban.exe，并把该目录加进用户 PATH。
/// 目录带内容指纹：换版本会进新目录，不会覆盖正在运行的旧命令行进程；旧目录下次启动清理。
/// 同时写 install.json 告知命令行"主程序在哪"（命令行据此自动拉起主程序）。
/// </summary>
public static class CliInstaller
{
    private const string ResourceName = "plankanban.cli.exe.gz";

    public static string CliRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlanKanban", "cli");

    private static string InstallFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlanKanban", "install.json");

    public static string Version =>
        typeof(CliInstaller).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>解压 + 写 PATH + 写 install.json。已是最新则只做校验，幂等。</summary>
    public static void Install()
    {
        byte[] exe;
        using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
        {
            if (res == null)
                throw new InvalidOperationException(
                    $"主程序里没有内嵌命令行工具（缺少资源 {ResourceName}）。请用 build.ps1 重新构建后再试。");
            using var gz = new GZipStream(res, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            exe = ms.ToArray();
        }

        var hash = Convert.ToHexString(SHA256.HashData(exe))[..8].ToLowerInvariant();
        var dir = Path.Combine(CliRoot, $"{Version}-{hash}");
        var cliPath = Path.Combine(dir, "plankanban.exe");

        Directory.CreateDirectory(dir);
        if (!File.Exists(cliPath))
        {
            var tmp = cliPath + ".tmp";
            File.WriteAllBytes(tmp, exe);
            if (File.Exists(cliPath)) File.Delete(cliPath);
            File.Move(tmp, cliPath);
        }

        PathService.RemoveAllUnder(CliRoot);   // 清掉旧版本留下的 PATH 条目
        RemoveLegacyGuiDirEntry();             // 旧方案是把主 exe 所在目录加进 PATH，迁移时一并清掉
        PathService.Add(dir);
        WriteInstallInfo(cliPath, dir);
        PurgeOldDirs(dir);
    }

    public static void Uninstall()
    {
        PathService.RemoveAllUnder(CliRoot);
        try
        {
            if (Directory.Exists(CliRoot))
            {
                foreach (var d in Directory.GetDirectories(CliRoot))
                    TryDeleteDir(d);
                TryDeleteDir(CliRoot);
            }
        }
        catch (Exception ex) { Views.MainWindow.Log("CliInstaller.Uninstall dirs: " + ex.Message); }
        try { if (File.Exists(InstallFile)) File.Delete(InstallFile); } catch { }
    }

    public static bool IsInstalled()
    {
        try
        {
            var info = ReadInstallInfo();
            return info != null
                   && File.Exists(info.CliPath)
                   && PathService.Contains(info.CliDir);
        }
        catch { return false; }
    }

    /// <summary>主程序启动时调用：设置里勾着就确保文件与 PATH 都是最新的。</summary>
    public static void SelfHeal()
    {
        try { Install(); }
        catch (Exception ex) { Views.MainWindow.Log("CliInstaller.SelfHeal failed: " + ex.Message); }
    }

    private sealed record InstallInfo(string GuiPath, string CliDir, string CliPath, string Version, DateTime InstalledAt);

    private static InstallInfo? ReadInstallInfo()
    {
        try
        {
            if (!File.Exists(InstallFile)) return null;
            return JsonSerializer.Deserialize<InstallInfo>(
                File.ReadAllText(InstallFile),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch { return null; }
    }

    /// <summary>移除旧版遗留：以前 PATH 指向主 exe 所在目录（如 publish\），现在改为固定 cli 目录。
    /// 只删除“目录里确实存在 PlanKanban.exe”的条目，避免误伤无关 PATH。</summary>
    private static void RemoveLegacyGuiDirEntry()
    {
        try
        {
            var cliRoot = CliRoot.TrimEnd('\\') + "\\";
            foreach (var entry in PathService.GetUserPathEntries())
            {
                if (entry.StartsWith(cliRoot, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (File.Exists(Path.Combine(entry, "PlanKanban.exe")))
                        PathService.Remove(entry);
                }
                catch { }
            }
        }
        catch (Exception ex) { Views.MainWindow.Log("CliInstaller.RemoveLegacyGuiDirEntry: " + ex.Message); }
    }

    private static void WriteInstallInfo(string cliPath, string dir)
    {
        var guiPath = Environment.ProcessPath ?? "";
        var json = JsonSerializer.Serialize(new InstallInfo(guiPath, dir, cliPath, Version, DateTime.Now));
        Directory.CreateDirectory(Path.GetDirectoryName(InstallFile)!);
        var tmp = InstallFile + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(InstallFile)) File.Delete(InstallFile);
        File.Move(tmp, InstallFile);
    }

    private static void PurgeOldDirs(string current)
    {
        try
        {
            if (!Directory.Exists(CliRoot)) return;
            foreach (var d in Directory.GetDirectories(CliRoot))
            {
                if (string.Equals(d, current, StringComparison.OrdinalIgnoreCase)) continue;
                TryDeleteDir(d);   // 正在运行的旧命令行会锁住文件，失败就留给下次启动
            }
        }
        catch (Exception ex) { Views.MainWindow.Log("CliInstaller.PurgeOldDirs: " + ex.Message); }
    }

    private static void TryDeleteDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}
