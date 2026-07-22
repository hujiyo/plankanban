using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using PlanKanban.Models;

namespace PlanKanban.Services;

/// <summary>plankanban 以 CLI 模式被调用时执行：读 %AppData%\PlanKanban\ipc.json 拿到 GUI 监听地址 + token，
/// 通过 HTTP POST 把命令转发给 GUI 主进程，由 GUI 实际操作数据。
/// 若 ipc.json 不存在（GUI 未运行），会拉起 GUI 然后重试。</summary>
public static class AgentCliClient
{
    private static readonly HttpClient _http = new();

    private static string IpcFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PlanKanban", "ipc.json");

    private sealed record IpcCfg(int Port, string Token, string BaseUrl);

    public static int Run(string[] args)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        Trace($"Run: args=[{string.Join("|", args)}]");
        try
        {
            if (ParseHelp(args, out var helpText))
            {
                Console.Out.WriteLine(helpText);
                return 0;
            }

            if (args.Length > 0 && (args[0] == "-v" || args[0] == "--version"))
            {
                var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";
                Console.Out.WriteLine($"plankanban {ver}");
                return 0;
            }

            if (TryParseInstallCli(args, out var install))
            {
                if (install) PathService.Install();
                else PathService.Uninstall();
                Console.Out.WriteLine(install
                    ? "Added 'plankanban' to user PATH. Restart your terminal to use it."
                    : "Removed 'plankanban' from user PATH.");
                return 0;
            }

            if (args.Length == 0) return 2;

            var req = Parse(args);
            if (req == null) return 2;

            var resp = Send(req);
            Trace($"Send returned: ok={resp?.Ok}, denied={resp?.Denied}, err={resp?.Error}");
            Print(resp);
            return resp?.Ok == true ? 0 : (resp?.Denied == true ? 130 : 1);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[plankanban] " + ex.Message);
            return 1;
        }
    }

    public const string HelpText = """
        Plan Kanban —— 终端控制台

        用法:
            plankanban <command> [args...]

        命令:
            list, ls                          列出当前目标（含是否完成/是否当前）
            add, append <title...>            在底部追加目标
            insert, prepend, add-top <title>  在顶部插入目标
            done <id>                         标记完成
            undone <id>                       取消完成
            toggle <id>                       切换完成状态
            pin, top <id>                     置顶为当前目标
            edit, rename <id> <title...>      改标题
            delete, rm <id>                   删除目标（进入历史）

        环境管理:
            --install-cli                     把 plankanban 加入用户 PATH
            --uninstall-cli                   从用户 PATH 移除
            --help, -h                        显示此帮助
            --version, -v                     显示版本

        说明:
            - 写操作会触发 GUI 弹窗让你确认权限（"仅此一次"/"本次会话"/"拒绝"），
              "本次会话"授权后同一来源同一命令本会话内不再弹窗。
            - GUI 必须在运行。若未运行，CLI 会自动拉起 GUI 后再发送请求。
            - id 取自 list 命令输出的 id 字段（完整 GUID 或前 8 位短串均可匹配）。

        示例:
            plankanban add "写完周报"
            plankanban list
            plankanban done 3f9a2c1d
            plankanban edit 3f9a2c1d "写完周报与下周规划"
    """;

    private static bool ParseHelp(string[] args, out string text)
    {
        text = HelpText;
        if (args.Length == 0) return false;
        var a = args[0];
        return a is "-h" or "--help";
    }

    private static bool TryParseInstallCli(string[] args, out bool install)
    {
        install = false;
        if (args.Length == 0) return false;
        switch (args[0])
        {
            case "--install-cli": install = true; return true;
            case "--uninstall-cli": install = false; return true;
            default: return false;
        }
    }

    private static IpcRequest? Parse(string[] args)
    {
        var op = args[0].Trim().ToLowerInvariant();
        var rest = args.Length > 1 ? args.Skip(1).ToArray() : Array.Empty<string>();

        string JoinTitle(string[] a, int from)
        {
            var parts = a.Skip(from).Where(s => !string.IsNullOrWhiteSpace(s));
            return string.Join(' ', parts).Trim();
        }

        string? origin = null;
        var flags = rest.Where(s => s.StartsWith("--origin=", StringComparison.Ordinal)).ToArray();
        if (flags.Length > 0) origin = flags[0].Substring("--origin=".Length);
        var restArgs = rest.Where(s => !s.StartsWith("--origin=", StringComparison.Ordinal)).ToArray();

        var req = new IpcRequest { Origin = origin };
        switch (op)
        {
            case "list": case "ls":
                req.Op = "list";
                return req;
            case "add": case "append":
                req.Op = "add";
                req.Title = JoinTitle(restArgs, 0);
                return string.IsNullOrEmpty(req.Title) ? FailCmd("missing title") : req;
            case "insert": case "prepend": case "add-top":
                req.Op = "insert";
                req.Title = JoinTitle(restArgs, 0);
                return string.IsNullOrEmpty(req.Title) ? FailCmd("missing title") : req;
            case "done":
                req.Op = "done";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                return req;
            case "undone":
                req.Op = "undone";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                return req;
            case "toggle":
                req.Op = "toggle";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                return req;
            case "pin": case "top":
                req.Op = "pin";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                return req;
            case "edit": case "rename":
                req.Op = "edit";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                req.Title = JoinTitle(restArgs, 1);
                return string.IsNullOrEmpty(req.Title) ? FailCmd("missing title") : req;
            case "delete": case "rm":
                req.Op = "delete";
                if (restArgs.Length < 1) return FailCmd("missing id");
                req.Id = restArgs[0];
                return req;
            default:
                return FailCmd("unknown command: " + op + "\n\nRun with --help for usage.");
        }
    }

    private static IpcRequest? FailCmd(string msg)
    {
        Console.Error.WriteLine("[plankanban] " + msg);
        return null;
    }

    private static IpcResponse? Send(IpcRequest req)
    {
        const int totalWaitMs = 15000;
        const int stepMs = 300;
        var sw = Stopwatch.StartNew();
        bool triedLaunch = false;

        while (sw.ElapsedMilliseconds < totalWaitMs)
        {
            var cfg = ReadCfg();
            Trace($"ReadCfg: cfg={(cfg == null ? "null" : cfg.BaseUrl)}");
            if (cfg != null)
            {
                try
                {
                    var resp = HttpPost(cfg, req);
                    Trace($"HttpPost success at {sw.ElapsedMilliseconds}ms");
                    return resp;
                }
                catch (Exception ex)
                {
                    Trace($"HttpPost failed: " + ex.Message);
                }
            }

            if (!triedLaunch)
            {
                triedLaunch = true;
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                {
                    try
                    {
                        var psi = new ProcessStartInfo(exe) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Normal };
                        Process.Start(psi);
                        Trace("Launched GUI");
                    }
                    catch (Exception ex) { Console.Error.WriteLine("[plankanban] failed to launch GUI: " + ex.Message); }
                }
            }
            Thread.Sleep(stepMs);
        }

        Console.Error.WriteLine("[plankanban] timeout: GUI did not respond in time. Is PlanKanban running?");
        return null;
    }

    private static IpcCfg? ReadCfg()
    {
        try
        {
            if (!File.Exists(IpcFile)) return null;
            var json = File.ReadAllText(IpcFile);
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            return JsonSerializer.Deserialize<IpcCfg>(json, opts);
        }
        catch (Exception ex) { Trace("ReadCfg failed: " + ex.Message); return null; }
    }

    private static IpcResponse HttpPost(IpcCfg cfg, IpcRequest req)
    {
        _http.Timeout = TimeSpan.FromSeconds(8);
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var json = JsonSerializer.Serialize(req, opts);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var msg = new HttpRequestMessage(HttpMethod.Post, cfg.BaseUrl);
        msg.Content = content;
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);
        using var resp = _http.Send(msg);
        using var bodyStream = resp.Content.ReadAsStream();
        using var bodyReader = new StreamReader(bodyStream, Encoding.UTF8);
        var body = bodyReader.ReadToEnd();
        Trace($"HTTP status={resp.StatusCode}, body={body}");
        if (string.IsNullOrWhiteSpace(body)) throw new IOException("empty response");
        return JsonSerializer.Deserialize<IpcResponse>(body, opts)
               ?? throw new IOException("bad response json");
    }

    private static void Print(IpcResponse? resp)
    {
        if (resp == null) return;
        if (resp.Denied)
        {
            Console.Out.WriteLine($"x 已拒绝：{resp.Error}");
            return;
        }
        if (!resp.Ok)
        {
            Console.Error.WriteLine("x " + resp.Error);
            return;
        }

        if (resp.Result is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            Console.Out.WriteLine("┌─ 目标清单 ─────────────────────");
            int idx = 0;
            foreach (var it in el.EnumerateArray())
            {
                var done = it.TryGetProperty("isDone", out var d) && d.GetBoolean();
                var current = it.TryGetProperty("isCurrent", out var c) && c.GetBoolean();
                var id = it.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                var title = it.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                var mark = done ? "[x]" : "[ ]";
                var star = current ? " ★" : "";
                Console.Out.WriteLine($"{mark} {id,-10} {title}{star}");
                idx++;
            }
            if (idx == 0) Console.Out.WriteLine("(no goals)");
        }
        else
        {
            Console.Out.WriteLine("✓ " + (resp.Result is JsonElement e2 ? e2.GetRawText() : "done"));
        }
    }

    private static string TracePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PlanKanban", "cli.log");
    private static void Trace(string s)
    {
        try
        {
            var dir = Path.GetDirectoryName(TracePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(TracePath, $"[{DateTime.Now:HH:mm:ss.fff}] {s}{Environment.NewLine}");
        }
        catch { }
    }
}