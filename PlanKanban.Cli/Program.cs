using System.Text;
using System.Text.Json;
using PlanKanban.Models;

namespace PlanKanban.Cli;

internal static class Program
{
    public static int Main(string[] rawArgs)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }

        bool json = false;
        int timeoutMs = 15000;
        string? originOverride = null;
        var args = new List<string>();

        foreach (var a in rawArgs)
        {
            if (a == "--json") json = true;
            else if (a.StartsWith("--origin=", StringComparison.Ordinal)) originOverride = a["--origin=".Length..];
            else if (a.StartsWith("--timeout=", StringComparison.Ordinal)
                     && int.TryParse(a["--timeout=".Length..], out var t) && t > 0) timeoutMs = t;
            else args.Add(a);
        }

        if (args.Count == 0)
        {
            Console.Out.WriteLine(Help.ShortText);
            return 2;
        }

        var cmd = args[0].Trim().ToLowerInvariant();
        switch (cmd)
        {
            case "help": case "-h": case "--help":
                Console.Out.WriteLine(json ? Help.SchemaJson() : Help.Text);
                return 0;
            case "schema": case "--schema":
                Console.Out.WriteLine(Help.SchemaJson());
                return 0;
            case "version": case "-v": case "--version":
                Console.Out.WriteLine("plankanban " + Help.Version);
                return 0;
            case "--install-cli": case "--uninstall-cli":
                Console.Out.WriteLine("命令行工具的安装/卸载由主程序负责：PlanKanban → 托盘右键 → 设置 → “生成命令行工具 plankanban 并加入 PATH”。");
                return 0;
        }

        var rest = args.Skip(1).ToList();
        var origin = string.IsNullOrWhiteSpace(originOverride) ? ParentProcess.Name() : originOverride.Trim();
        var caller = ParentProcess.Name();

        var req = new IpcRequest { Origin = origin, Caller = caller };
        switch (cmd)
        {
            case "list": case "ls":
                req.Op = "list";
                break;
            case "add": case "append":
                req.Op = "add";
                req.Title = Join(rest, 0);
                if (string.IsNullOrEmpty(req.Title)) return Usage("缺少标题", json);
                break;
            case "insert": case "prepend": case "add-top":
                req.Op = "insert";
                req.Title = Join(rest, 0);
                if (string.IsNullOrEmpty(req.Title)) return Usage("缺少标题", json);
                break;
            case "done": case "undone": case "toggle":
                req.Op = cmd;
                req.Id = rest.ElementAtOrDefault(0);
                if (string.IsNullOrWhiteSpace(req.Id)) return Usage("缺少 id", json);
                break;
            case "pin": case "top":
                req.Op = "pin";
                req.Id = rest.ElementAtOrDefault(0);
                if (string.IsNullOrWhiteSpace(req.Id)) return Usage("缺少 id", json);
                break;
            case "edit": case "rename":
                req.Op = "edit";
                req.Id = rest.ElementAtOrDefault(0);
                req.Title = Join(rest, 1);
                if (string.IsNullOrWhiteSpace(req.Id)) return Usage("缺少 id", json);
                if (string.IsNullOrEmpty(req.Title)) return Usage("缺少新标题", json);
                break;
            case "delete": case "rm":
                req.Op = "delete";
                req.Id = rest.ElementAtOrDefault(0);
                if (string.IsNullOrWhiteSpace(req.Id)) return Usage("缺少 id", json);
                break;
            case "archive": case "clear-done":
                req.Op = "archive";
                break;
            case "restore":
                req.Op = "restore";
                req.Id = rest.ElementAtOrDefault(0);
                if (string.IsNullOrWhiteSpace(req.Id)) return Usage("缺少 id", json);
                break;
            case "history": case "hist":
                req.Op = "history";
                break;
            case "archive-list": case "archived":
                req.Op = "archive-list";
                break;
            case "clear-history":
                req.Op = "clear-history";
                break;
            case "clear-archive":
                req.Op = "clear-archive";
                break;
            default:
                return Usage($"未知命令：{cmd}\n\n执行 plankanban --help 或 plankanban schema 查看用法。", json);
        }

        var result = IpcClient.Send(req, timeoutMs);

        if (result.Error != null)
        {
            if (json) Console.Out.WriteLine(JsonSerializer.Serialize(new ErrorDoc(false, result.Error), CliJsonContext.Default.ErrorDoc));
            else Console.Error.WriteLine("x " + result.Error);
            return result.ExitCode;
        }

        if (json)
        {
            Console.Out.WriteLine(result.RawJson);
            return result.ExitCode;
        }

        PrintHuman(cmd, result.Response!);
        return result.ExitCode;
    }

    private static string Join(List<string> list, int from) =>
        string.Join(' ', list.Skip(from)).Trim();

    private static int Usage(string message, bool json)
    {
        if (json) Console.Out.WriteLine(JsonSerializer.Serialize(new ErrorDoc(false, message), CliJsonContext.Default.ErrorDoc));
        else Console.Error.WriteLine("[plankanban] " + message);
        return 2;
    }

    private static void PrintHuman(string cmd, IpcResponse resp)
    {
        if (resp.Denied)
        {
            Console.Out.WriteLine("x 已拒绝：" + (resp.Error ?? "用户拒绝"));
            return;
        }
        if (!resp.Ok)
        {
            Console.Error.WriteLine("x " + (resp.Error ?? "失败"));
            return;
        }

        if (resp.Result is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            if (el.GetArrayLength() == 0)
            {
                Console.Out.WriteLine("(空)");
                return;
            }
            foreach (var it in el.EnumerateArray())
            {
                var done = it.TryGetProperty("isDone", out var d) && d.ValueKind == JsonValueKind.True;
                var current = it.TryGetProperty("isCurrent", out var c) && c.ValueKind == JsonValueKind.True;
                var id = it.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                var title = it.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                var shortId = id.Length > 8 ? id[..8] : id;
                var archivedAt = it.TryGetProperty("archivedAt", out var a) && a.ValueKind == JsonValueKind.String
                    ? "  " + a.GetString() : "";
                Console.Out.WriteLine($"{(done ? "[x]" : "[ ]")} {shortId,-8} {title}{(current ? " ★" : "")}{archivedAt}");
            }
            return;
        }

        var resultId = resp.Result is JsonElement obj && obj.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
            ? idEl.GetString()
            : null;
        var extra = resultId is { Length: > 8 } ? $"（{resultId[..8]}）" : "";
        Console.Out.WriteLine($"✓ {cmd} 完成{extra}");
    }
}

