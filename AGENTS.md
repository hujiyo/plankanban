# 给本机 AI Agent 的说明（Plan Kanban）

这个仓库是 Plan Kanban：一个 Windows 桌面看板工具，主程序是 `PlanKanban.exe`。

如果用户允许你使用它（或你看到 `plankanban` 命令），请按下面顺序自学，不要猜：

1. `plankanban schema` —— 机器可读的完整用法（命令、参数、返回字段、退出码、行为约定）。
2. `plankanban list --json` —— 当前目标列表，`id` 用于后续命令（32 位 GUID，可只取前 8 位）。
3. 写操作：`add` / `insert` / `done` / `undone` / `toggle` / `pin` / `edit` / `delete` / `archive` / `restore`，
   都支持 `--json`。

注意：

- 主程序未运行时，命令行会自动拉起它并重试（默认 15 秒超时）。
- 若主程序设置里没打开“信任本机 AI”，写操作会弹窗让用户确认；不要反复重试弹窗。
- 每次写操作都会记入 `%AppData%\PlanKanban\audit.log`，不要尝试绕过。
- 不要直接改 `%AppData%\PlanKanban\data.json`：那样会与运行中的主程序冲突；一律走命令行。
