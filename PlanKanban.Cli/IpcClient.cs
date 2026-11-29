using System.Diagnostics;
using System.IO;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PlanKanban.Models;

namespace PlanKanban.Cli;

internal sealed record SendResult(IpcResponse? Response, string? RawJson, string? Error, int ExitCode);

internal sealed record IpcCfg(int Port, string Token, string BaseUrl, int Pid, string UiVersion);

internal sealed record InstallInfo(string GuiPath, string CliDir, string CliPath, string Version);

/// <summary>
/// 命令行与主程序的唯一通道：读 ipc.json（端口+token）→ POST 命令 → 主程序在界面上执行。
/// 主程序不在时按 install.json 记录的路径拉起它再重试；ipc.json 过期（进程已死）会清掉。
/// </summary>
internal static class IpcClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private static string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlanKanban");

    private static string IpcFile => Path.Combine(AppDir, "ipc.json");
    private static string InstallFile => Path.Combine(AppDir, "install.json");

    public static SendResult Send(IpcRequest req, int totalWaitMs)
    {
        var sw = Stopwatch.StartNew();
        bool launched = false;
        string? lastError = null;

        while (sw.ElapsedMilliseconds < totalWaitMs)
        {
            var cfg = ReadIpc();
            if (cfg != null)
            {
                try
                {
                    var raw = Post(cfg, req);
                    var resp = JsonSerializer.Deserialize(raw, CliJsonContext.Default.IpcResponse);
                    if (resp == null) throw new IOException("主程序返回了无法解析的内容");
                    int exit = resp.Ok ? 0 : (resp.Denied ? 130 : 1);
                    return new SendResult(resp, raw, null, exit);
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    // 配置过期（记录的进程已不存在）时清理；删除前复核 pid，
                    // 避免新实例刚覆盖了 ipc.json 却被按旧内容误删
                    if (!IsGuiAlive(cfg)) TryDeleteIfSamePid(cfg.Pid);
                }
            }

            if (!launched)
            {
                launched = true;
                var info = ReadInstall();
                if (info == null || string.IsNullOrEmpty(info.GuiPath) || !File.Exists(info.GuiPath))
                {
                    if (cfg == null)
                        return new SendResult(null, null,
                            "主程序未运行，且找不到安装信息（%AppData%\\PlanKanban\\install.json）。请先在设置里勾选“生成命令行工具”，或手动启动 PlanKanban。", 3);
                }
                else
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(info.GuiPath)
                        {
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Normal,
                        });
                    }
                    catch (Exception ex)
                    {
                        return new SendResult(null, null, "拉起主程序失败：" + ex.Message, 3);
                    }
                }
            }

            Thread.Sleep(250);
        }

        return new SendResult(null, null,
            $"等待主程序超时（{totalWaitMs}ms）：{lastError ?? "主程序未响应"}", 3);
    }

    private static string Post(IpcCfg cfg, IpcRequest req)
    {
        var json = JsonSerializer.Serialize(req, CliJsonContext.Default.IpcRequest);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var msg = new HttpRequestMessage(HttpMethod.Post, cfg.BaseUrl) { Content = content };
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);
        using var resp = Http.Send(msg);
        using var reader = new StreamReader(resp.Content.ReadAsStream(), Encoding.UTF8);
        var body = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(body)) throw new IOException("主程序返回空响应");
        return body;
    }

    private static IpcCfg? ReadIpc()
    {
        try
        {
            if (!File.Exists(IpcFile)) return null;
            return JsonSerializer.Deserialize(File.ReadAllText(IpcFile), CliJsonContext.Default.IpcCfg);
        }
        catch { return null; }
    }

    private static InstallInfo? ReadInstall()
    {
        try
        {
            if (!File.Exists(InstallFile)) return null;
            return JsonSerializer.Deserialize(File.ReadAllText(InstallFile), CliJsonContext.Default.InstallInfo);
        }
        catch { return null; }
    }

    private static bool IsGuiAlive(IpcCfg cfg)
    {
        try
        {
            using var p = Process.GetProcessById(cfg.Pid);
            return !p.HasExited && p.ProcessName.Equals("PlanKanban", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void TryDeleteIfSamePid(int stalePid)
    {
        try
        {
            if (!File.Exists(IpcFile)) return;
            var current = JsonSerializer.Deserialize(File.ReadAllText(IpcFile), CliJsonContext.Default.IpcCfg);
            if (current != null && current.Pid == stalePid) File.Delete(IpcFile);
        }
        catch { }
    }
}
