# Plan Kanban —— Your TODO List

一个极简边缘呼出式 Windows 桌面小工具：平时只贴在屏幕边缘一条极窄的触发条，鼠标一碰边缘/按下快捷键就展开面板，随手管理当前目标清单。主程序同时内置一个命令行辅助工具，让本机任何 AI 都能通过 `plankanban schema` 自学用法、像人一样增删改查。

- 单文件 exe，双击即用，无需安装、无需额外运行时
- 自动隐藏 + 全局快捷键呼出
- 目标增删改、勾选完成、置顶"当前目标"、归档/历史
- 浅色/深色主题/跟随系统
- 系统托盘常驻、开机自启动
- 数据本地持久化
- **命令行辅助**：设置里一键生成 `plankanban`，AI 可自学（`plankanban schema`）并自主操作

---

## 一、快速使用

1. 双击 `PlanKanban.exe` 启动。
2. 默认贴靠 **右边缘**，屏幕右侧会出现一条 4px 灰色细条，鼠标移上去即展开面板，防误触模式下需单击触发条呼出。
3. 支持快捷键全局呼出/收起。
4. 关闭面板：点击面板右上角的"收起"图标，或把鼠标移开面板后自动收回。
5. 程序始终在系统托盘运行，右键托盘图标可"显示/隐藏""打开设置""开机自启动""退出"。

### 基本操作

| 操作 | 方式 |
|---|---|
| 新增目标 | 在输入框输入文字，**回车**追加到列表末尾 |
| 插入到顶部 | **Shift+回车**，或点"插入到顶部"按钮 |
| 删除目标 | 鼠标悬停某行 → 右侧 ✕（移入历史，可恢复） |
| 重命名 | 鼠标悬停某行 → ✏，回车提交 / Esc 取消 |
| 勾选完成 | 行首勾选框 |
| 设为当前目标 | **双击**该行即置顶为“当前目标” |
| 调整顺序 | 鼠标悬停某行 → ↑ / ↓ |
| 归档已完成 | 面板底部"归档已完成"按钮（固化完成时间，可恢复/清空） |

"当前目标"由列表顺序与完成状态自动派生：列表中**最靠近顶端且未完成**的那一项即为当前目标，会在面板顶部以高亮卡片显示（字号更大、带主题强调色边框）。要更换当前目标，请通过 ↑/↓ 调整顺序，或**双击**某行将其置顶。把当前目标勾选完成后，它会原地变灰保留，下一个未完成的项自动顶上来成为新的"当前目标"，无需手动切换。

---

## 二、设置说明

托盘菜单 → "设置..."，可调整：

**贴靠边缘**：左 / 右 / 上三选一。任意时刻改动即时生效。

**全局快捷键**：在输入框聚焦状态下直接按下你要的组合键即可。默认 `Alt+Q`。
- 至少要含一个修饰键（Ctrl/Alt/Shift/Win）
- 例如 `Ctrl+J`、`Alt+Space`、`Win+K`
- 不建议单用 Win 键或与系统已占用快捷键冲突
- 注意：这是**系统级**热键，注册后其它程序（浏览器/编辑器的 Ctrl+Tab 等）收不到该组合键

**触发延迟**：鼠标接近边缘多久后开始呼出（0~800 ms）。默认 80 ms。

**自动收回延迟**：鼠标离开面板后多久自动收起（400~6000 ms）。默认 1500 ms。

**面板宽度**：260~460 px 可调。

**防误触**：勾选后，鼠标贴边只高亮触发条、不自动呼出，需再单击触发条才展开看板；全局快捷键不受影响。

**主题**：跟随系统 / 浅色 / 深色。

**触发显示器**：多屏环境下可指定面板挂在哪块屏幕边缘，或选"跟随鼠标屏幕"（默认）。

**生成命令行工具**：勾选后主程序把内置的命令行 exe 解压到
`%LOCALAPPDATA%\PlanKanban\cli\<版本>-<内容指纹>\plankanban.exe`，并把该目录加进用户 PATH。
取消勾选会删除工具、移出 PATH。目录带内容指纹，升级时不会覆盖正在运行的旧命令行进程。

**信任本机 AI**：打开后本机命令行/AI 的写操作不再逐次弹窗，直接生效并记入操作日志；
关闭时每种操作首次执行会弹窗确认（本次运行内记住该来源 + 该操作）。

**打开操作日志**：查看本机 AI / 命令行对看板做过的写操作。

**开机自启动**：勾选即写入注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\PlanKanban`。若程序被移动，下次启动会自动更新 Run 键里的路径。

所有设置改动后点"应用"立即保存；点"关闭"会同时保存。

---

## 三、数据存储

- `%AppData%\PlanKanban\data.json`：所有目标、历史、归档与设置。
  写入采用防抖：每次改动后约 0.8 秒静止时统一写盘。想备份/迁移：复制该文件；想重置：退出程序后删除。
- `%AppData%\PlanKanban\install.json`：记录主程序路径与命令行目录，供命令行在主程序未运行时拉起它。
- `%AppData%\PlanKanban\ipc.json`：主程序运行期间才有，保存本地端口、一次性 token、进程号与版本；正常退出即删除。
- `%AppData%\PlanKanban\audit.log`：本机 AI / 命令行写操作日志（超过 1MB 轮转一次）。
- `%LOCALAPPDATA%\PlanKanban\cli\`：由主程序解压出的命令行工具。

---

## 四、命令行与 AI 接入

### 设计：一主一辅，只有一个写者

- **主程序**（`PlanKanban.exe`）是唯一读写 `data.json` 的进程，界面里执行所有操作。
- **命令行**（`plankanban.exe`）只是传话筒：读 `ipc.json` 里的端口 + token，把命令 POST 给主程序，拿回结果。
- 所以两者不会争同一份数据：一个写者，一个客户端。多个 AI 同时调用时，请求按顺序排队进主程序界面线程执行。

### 安装 / 卸载

打开 托盘 → 设置 → 勾选 **"生成命令行工具 plankanban 并加入 PATH"** 即可。新开的终端可直接使用：

```powershell
plankanban --help
plankanban schema
```

命令行本身不修改 PATH、不安装自己；卸载由主程序完成（取消勾选）。命令行工具已内嵌在主 exe 内，所以 `publish\` 目录里只有 `PlanKanban.exe` 一个文件。

### 让 AI 自学

AI 不需要被教。让它先执行：

```powershell
plankanban schema
```

输出是一份机器可读 JSON：全部命令、参数、返回字段、退出码、行为约定与示例。`--help` 则是人读的中文版。

### 命令

| 命令 | 别名 | 作用 |
|---|---|---|
| `list` | `ls` | 列出当前目标（含完成状态、是否当前目标） |
| `add <title>` | `append` | 在底部追加 |
| `insert <title>` | `prepend`, `add-top` | 在顶部插入 |
| `done <id>` / `undone <id>` / `toggle <id>` | | 完成状态 |
| `pin <id>` | `top` | 置顶为当前目标 |
| `edit <id> <title>` | `rename` | 改标题 |
| `delete <id>` | `rm` | 删除（移入历史，可恢复） |
| `archive` | `clear-done` | 归档所有已完成目标 |
| `restore <id>` | | 从历史或归档恢复 |
| `history` / `archive-list` | | 列出历史 / 归档 |
| `clear-history` / `clear-archive` | | 清空历史 / 归档 |

全局参数：`--json`（所有输出 JSON）、`--origin=<名>`（展示用来源名）、`--timeout=<毫秒>`。

`id` 是 32 位 GUID，可用前 8 位前缀匹配。

退出码：`0` 成功、`1` 服务端失败、`2` 用法错误、`3` 连不上主程序、`130` 用户拒绝。

### 权限与日志

- 登录/运行期间，主程序始终在 `127.0.0.1` 的随机端口上提供本地 IPC；token 写在 `ipc.json`（同机同用户可读，这是本机信任模型）。
- 默认：每种写操作对每个来源首次执行时弹窗确认，本次运行内记住；**信任本机 AI** 打开后不再弹窗。
- 所有写操作（含被拒绝的）写入 `audit.log`，记录操作、结果、来源声明、**真实父进程名**（由命令行自行探测，`--origin` 无法覆盖它）与模式（`auto` / `popup` / `session`）。
- 真实来源仍然只是"本机某个进程"，不是强身份认证；这是有意取舍：为"任何本机 AI 都能用"让步。

### 冲突与异常处理

| 情况 | 行为 |
|---|---|
| 主程序未运行 | 命令行读 `install.json` 找到主程序并拉起它，然后重试（最多等 `--timeout`，默认 15s） |
| 主程序崩溃留下过期 `ipc.json` | 命令行发现端口连不通且记录的进程已不在，删掉过期文件再拉起主程序 |
| 同时开两个主程序 | 单实例互斥锁，第二个直接退出 |
| 多个 AI 同时调用 | 请求排队，由主程序界面线程顺序执行；只有一个写者 |
| 升级命令行 | 新版本解压进新的指纹目录并更新 PATH，旧目录清理；正在运行的旧进程不受影响 |
| 主程序换位置 | PATH 指向固定 cli 目录，不受影响；`install.json` 由主程序下次启动自愈 |

---

## 五、如何设置开机自启动

有两种等价方式：

1. **图形界面**：托盘菜单 → "开机自启动"勾选；或在 设置 → "开机自启动"勾选。
2. **手动**：按 `Win+R` → `shell:startup` → 在打开的文件夹中放一个 `PlanKanban.exe` 的快捷方式。

取消时取消勾选或删除该快捷方式即可。若程序被移动到其它位置，下次启动会自动把 Run 键里的路径更新为当前 exe 路径。

---

## 六、构建说明（开发者）

### 环境
- .NET 8 SDK（`winget install Microsoft.DotNet.SDK.8`）
- **MSVC Build Tools**（Native AOT 编译命令行 exe 需要；否则无法生成内嵌的命令行）

### 一键构建

```powershell
.\build.ps1                       # 输出到 publish\PlanKanban.exe
.\build.ps1 -OutDir .\candidate   # 输出到候选目录，便于先试再换
```

构建流程（`build.ps1` 会自动做一致性校验）：

1. 以 Native AOT 发布 `PlanKanban.Cli`（约 5.9MB，Console 子系统，无运行时依赖）；
2. gzip 压缩（约 2.9MB）后作为资源内嵌进主程序；
3. 发布 `PlanKanban.exe`（GUI 子系统，约 65.8MB）；
4. 校验：命令行 exe 必须是 Console 子系统（3），主程序必须是 GUI 子系统（2）。

> 为什么必须校验子系统：如果主程序被编译成 Console 子系统，双击会弹黑框；如果命令行被编译成 GUI 子系统，AI 在终端里根本拿不到输出，`plankanban schema` 会"看起来没反应"。

直接 `dotnet build` 主项目会要求先存在 `artifacts\cli\plankanban.exe.gz`（防止产物与源码静默脱节）；只检查编译时可加 `-p:SkipCliBundleCheck=true`。

---

## 七、验收指标对照

| 指标 | 实测 | 说明 |
|---|---|---|
| 单文件 exe | ✅ | `publish\PlanKanban.exe`，约 65.8MB（含内嵌命令行） |
| 免预装运行时 | ✅ | 主程序 self-contained；命令行 Native AOT，同样无运行时依赖 |
| 双击即用 | ✅ | 无安装步骤；主程序为 GUI 子系统，不弹黑框 |
| 空闲内存 | ~80–150MB（私有） | WPF + 运行时的固有开销 |
| CPU 空闲 | ≈0% | 收起态面板已 `Collapsed`，无持续渲染 |
| 鼠标贴边响应 | ≈80ms | 默认触发延迟 80ms |
| 重启后恢复 | ✅ | 数据持久化于 `%AppData%\PlanKanban\data.json` |
| 浅/深色 | ✅ | 跟随系统主题（监听 `UserPreferenceChanged`） |
| AI 自学 | ✅ | `plankanban schema` 输出机器可读用法 |
| 命令行可用性 | ✅ | Console 子系统；`--json`、退出码、自动拉起主程序 |
| 免弹窗自动化 | ✅ | “信任本机 AI”开关 + `audit.log` 留痕 |

---

## 八、架构简述

### 1. 模块划分

```
PlanKanban/
├── Models/
│   ├── AppSettings.cs          # 设置实体（含 AddToPath / AllowLocalAi）
│   ├── GoalItem.cs             # 目标实体（INotifyPropertyChanged）
│   └── AgentIpc.cs             # IPC DTO（主程序与命令行共享同一份源码）
├── Services/
│   ├── JsonDataStore.cs        # JSON 持久化
│   ├── AppData.cs              # 数据容器（Goals / History / Archive / Settings）
│   ├── DebouncedSaver.cs       # 防抖写盘
│   ├── EdgeDetector.cs         # 边缘悬停检测
│   ├── GlobalHotKeyService.cs  # RegisterHotKey + 隐藏窗口 WndProc
│   ├── AutoStartService.cs     # 注册表 Run 键
│   ├── AgentIpcServer.cs       # 本地 HTTP IPC 服务端（唯一写者）
│   ├── PermissionPolicy.cs     # 会话级权限缓存
│   ├── AuditLogger.cs          # 写操作日志
│   ├── CliInstaller.cs         # 解压命令行 exe、PATH、install.json、旧目录清理
│   └── PathService.cs          # 用户 PATH 增删
├── ViewModels/                 # MainViewModel（含 Ipc* 方法）
├── Views/                      # MainWindow / SettingsWindow / AgentPermissionWindow
├── Themes/ Styles.xaml         # 主题与控件样式
├── App.xaml.cs                 # 单实例、托盘、生命周期、热键、IPC、CliInstaller
└── PlanKanban.Cli/             # 独立命令行项目（Native AOT，内嵌进主 exe）
```

### 2. 边缘检测 / 热键 / 主题

- `EdgeDetector` 用 `DispatcherTimer`（16ms）轮询光标是否落在屏幕边缘 4px 带内；命中持续 `EdgeTriggerDelayMs` 才展开。
- `GlobalHotKeyService` 用 `RegisterHotKey` + `WndProc` 拦截 `WM_HOTKEY`，`MOD_NOREPEAT` 防重复。
- `ThemeTracker` 监听系统主题切换，`App.ApplyTheme` 重切资源字典。

### 3. IPC 主程序侧

`AgentIpcServer` 启动时占用一个空闲端口、生成一次性 token，写 `ipc.json`；`HttpListener` 只监听 `127.0.0.1`。
读命令（`list` / `history` / `archive-list`）直接执行；写命令先过 `AllowLocalAi` / 权限缓存 / 弹窗，再经 `Dispatcher.Invoke` 在界面线程执行，最后写 `audit.log`。

### 4. 命令行侧

`PlanKanban.Cli` 用 Native AOT 编译（启动快、无运行时依赖、体积小）。它：
1. 读 `ipc.json` 拿端口 + token；
2. POST 命令，解析响应；
3. 失败时清理过期 `ipc.json`，并按 `install.json` 拉起主程序重试；
4. 以 `--json` / 人类可读两种形式输出；写操作附真实父进程名。

JSON 全部走源生成（`CliJsonContext`），因为 Native AOT 下反射式 `System.Text.Json` 会被禁用。

### 5. 资源占用优化

- 收起态面板 `Collapsed`：WPF 跳过 measure/arrange/render。
- 写盘防抖 0.8s；删除目标时主动解绑 `PropertyChanged`。
- `EmptyWorkingSet`：收起后让 OS 回收物理页。
- 单例 Mutex 防多开；托盘 = 唯一常驻 UI；关闭主窗口不退出进程。

---

## 九、已知约束 / 取舍

- **体积约 65.8MB**：self-contained .NET 8 + 内嵌命令行，已在选型阶段明确用体积换"免装 .NET"。
- **构建需要 MSVC**：命令行用 Native AOT，构建机需要 MSVC Build Tools；没有时可 `-SkipAot` 退化为自包含单文件，但内嵌后主程序会明显变大，不推荐。
- **首次启动稍慢 ~1s**：单文件 exe 首次解压运行时到临时目录缓存后即快。
- **热键是系统级的**：注册后其它程序收不到该组合键，选 `Ctrl+Tab` 之类常见组合要谨慎。
- **IPC 是本机信任模型**：token 同机同用户可读，来源名可自报；真实父进程名只用于日志，不是强身份认证。默认有权限弹窗兜底，打开"信任本机 AI"后由日志追溯。
- **拖拽排序**：以"↑/↓"按钮代替。

---

## 十、许可证

本项目采用 [Apache License 2.0](LICENSE)，Copyright 2026 hzy。

---

## 十一、给 AI Agent 的说明

仓库根目录的 [AGENTS.md](AGENTS.md) 用几句话告诉本机 AI：先执行 `plankanban schema` 自学，再通过命令行操作看板，不要直接改 `data.json`。
