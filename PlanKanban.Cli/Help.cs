using System.Text;
using System.Text.Json;

namespace PlanKanban.Cli;

/// <summary>人类可读帮助 + 供 AI 自学的机器可读 schema。</summary>
internal static class Help
{
    public static string Version =>
        typeof(Help).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public const string ShortText = """
        Plan Kanban 命令行（由主程序生成的辅助工具）

        常用：
            plankanban list                  列出目标
            plankanban add "写周报"           追加目标
            plankanban done <id>              标记完成
            plankanban --help                 完整用法
            plankanban schema                 机器可读用法（建议 AI 先执行这个）

        要安装/卸载命令行工具：打开 PlanKanban → 托盘 → 设置 → “生成命令行工具 plankanban 并加入 PATH”。
    """;

    public static string Text => """
        Plan Kanban · 命令行控制台

        用法：
            plankanban <command> [args...] [--json] [--origin=<名>] [--timeout=<毫秒>]

        读写命令：
            list, ls                          列出当前目标（含完成状态 / 是否当前目标）
            add, append <title...>            在底部追加目标
            insert, prepend, add-top <title>  在顶部插入目标
            done <id>                         标记完成
            undone <id>                       取消完成
            toggle <id>                       切换完成状态
            pin, top <id>                     置顶为当前目标
            edit, rename <id> <title...>      改标题
            delete, rm <id>                   删除目标（移入历史，可恢复）
            archive                           归档所有已完成目标（固化完成时间）
            restore <id>                      从历史或归档恢复到列表
            history                           列出已删除（历史）项
            archive-list                      列出已归档项
            clear-history                     清空历史
            clear-archive                     清空归档

        环境 / 自学：
            schema                             输出机器可读的完整用法（JSON），供 AI 直接学习
            --help, -h                         本帮助
            --version, -v                      版本
            --json                             所有命令输出 JSON（成功和失败都是）

        说明：
            - id 取自 list 的 id 字段，完整 32 位或前 8 位前缀都可用。
            - 主程序必须运行；未运行时命令行会自动拉起它（最多等 15 秒，可用 --timeout 调整）。
            - 写操作是否弹窗确认，取决于主程序设置里的“信任本机 AI”开关：
              打开 → 不再弹窗，全部写进操作日志（%AppData%\PlanKanban\audit.log）；
              关闭 → 每种操作首次执行时弹窗，本次运行内记住。
            - 命令行工具的安装/卸载在主程序设置页完成，命令行本身不修改 PATH。
            - --origin 只是给自己起个展示名；真实来源取父进程名，无法冒充。

        示例：
            plankanban list --json
            plankanban add "写完周报" --origin=claude-code
            plankanban done 3f9a2c1d
            plankanban edit 3f9a2c1d "写完周报与下周规划"
            plankanban schema
    """;

    public static string SchemaJson()
    {
        var doc = new SchemaDoc(
            Name: "plankanban",
            Version: Version,
            Description: "Plan Kanban 的本地命令行辅助工具。主程序负责所有数据读写，命令行只做转发。",
            Discovery: "AI 的第一步：执行 `plankanban schema`（或 --help）读取本 JSON，即可完整掌握用法。",
            GlobalFlags: new[]
            {
                new FlagDoc("--json", "所有输出改为 JSON（成功与失败都是）", null),
                new FlagDoc("--origin=<名>", "给本次调用起一个展示用来源名，默认取父进程名", "--origin=claude-code"),
                new FlagDoc("--timeout=<毫秒>", "等待主程序响应的上限，默认 15000", null),
            },
            Commands: new[]
            {
                new CommandDoc("list", new[] { "ls" }, "无", "read", "目标数组，元素含 id/title/isDone/isCurrent/tag/note/dueDate"),
                new CommandDoc("add", new[] { "append" }, "title", "write", "id、title"),
                new CommandDoc("insert", new[] { "prepend", "add-top" }, "title", "write", "id、title"),
                new CommandDoc("done", Array.Empty<string>(), "id", "write", "id、done"),
                new CommandDoc("undone", Array.Empty<string>(), "id", "write", "id、done"),
                new CommandDoc("toggle", Array.Empty<string>(), "id", "write", "id、done"),
                new CommandDoc("pin", new[] { "top" }, "id", "write", "id"),
                new CommandDoc("edit", new[] { "rename" }, "id title", "write", "id、title"),
                new CommandDoc("delete", new[] { "rm" }, "id", "write", "id、movedToHistory"),
                new CommandDoc("archive", Array.Empty<string>(), "无", "write", "archived 数量"),
                new CommandDoc("restore", Array.Empty<string>(), "id", "write", "id、from(history/archive)"),
                new CommandDoc("history", Array.Empty<string>(), "无", "read", "历史项数组"),
                new CommandDoc("archive-list", Array.Empty<string>(), "无", "read", "归档项数组（含 archivedAt）"),
                new CommandDoc("clear-history", Array.Empty<string>(), "无", "write", "cleared 数量"),
                new CommandDoc("clear-archive", Array.Empty<string>(), "无", "write", "cleared 数量"),
                new CommandDoc("schema", Array.Empty<string>(), "无", "none", "本 JSON"),
            },
            IdFormat: "32 位十六进制 GUID；可用前 8 位前缀匹配。来自 list/history/archive-list 的 id 字段。",
            ExitCodes: new Dictionary<string, string>
            {
                ["0"] = "成功",
                ["1"] = "服务端返回失败（例如 id 不存在）",
                ["2"] = "命令或参数用法错误",
                ["3"] = "无法连接主程序（未运行、启动失败或超时）",
                ["130"] = "用户在权限弹窗中拒绝",
            },
            Behavior: new[]
            {
                "主程序未运行时，命令行会按 %AppData%\\PlanKanban\\install.json 记录的路径自动拉起主程序，然后重试。",
                "所有数据只有主程序写入；命令行不直接读写 data.json，因此不会出现两个进程互相覆盖。",
                "同一时刻多个调用会排队进入主程序界面线程顺序执行。",
                "写操作日志：%AppData%\\PlanKanban\\audit.log；设置页的“信任本机 AI”打开时不再弹窗。",
            },
            Examples: new[]
            {
                "plankanban list --json",
                "plankanban add \"写完周报\"",
                "plankanban done 3f9a2c1d",
                "plankanban archive",
                "plankanban schema",
            });

        return JsonSerializer.Serialize(doc, CliJsonContext.Default.SchemaDoc);
    }
}
