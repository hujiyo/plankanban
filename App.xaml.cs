using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using PlanKanban.Models;
using PlanKanban.Services;
using PlanKanban.ViewModels;
using PlanKanban.Views;
using FontStyle = System.Drawing.FontStyle;

namespace PlanKanban;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    private static readonly Mutex SingleMutex = new(false, "Global\\PlanKanban_SingleInstance_Mutex");

    private JsonDataStore _store = null!;
    private DebouncedSaver _saver = null!;
    private AppData _data = null!;
    private MainViewModel _vm = null!;
    private MainWindow _main = null!;
    private GlobalHotKeyService _hotKey = null!;
    private EdgeDetector _edge = null!;
    private Forms.NotifyIcon? _tray;
    private bool _exiting;
    private AgentIpcServer? _ipc;
    private PermissionPolicy _perms = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 捕获所有未处理异常，避免静默崩溃退出
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Views.MainWindow.Log("UNHANDLED Domain: " + args.ExceptionObject);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.UnhandledException += (_, args) =>
        {
            Views.MainWindow.Log("UNHANDLED Dispatcher: " + args.Exception);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            Views.MainWindow.Log("UNHANDLED Task: " + args.Exception);

        // CLI 模式：当带参数启动时，仅作 IPC 客户端把命令转发给 GUI，然后退出，
        // 不加载任何 UI。这样 `plankanban add "xxx"` 即可在终端调用。
        // 注意：必须用 Environment.Exit 立即终止进程，不能 Shutdown ——
        //  Shutdown 会走 WPF 优雅退出，Dispatcher/线程池/HttpListener 等后台
        //  对象未必立刻退出，导致 PowerShell 等父控制台命令无法返回提示符。
        if (e.Args.Length > 0 && IsCliArg(e.Args[0]))
        {
            var code = AgentCliClient.Run(e.Args);
            System.Environment.Exit(code);
        }

        // Console 子系统进程（GUI 模式）：FreeConsole 立即销毁控制台窗口（无闪烁）。
        // 从终端（PowerShell/cmd）启动时子进程附着在父控制台上，FreeConsole 仅分离子进程，
        // 父终端不受影响。
        FreeConsole();

        if (!SingleMutex.WaitOne(0, false))
        {
            Shutdown();
            return;
        }

        _store = new JsonDataStore();
        _data = _store.Load();
        foreach (var g in _data.Goals) g.IsEditing = false;
        _saver = new DebouncedSaver(_store);

        _perms = new PermissionPolicy();
        _vm = new MainViewModel(_data, _saver);

        // 开机自启路径自愈：设置已开启但注册表记录的旧路径已失效（exe 被移动），
        // 纠正为当前 exe 路径，保证登录时仍能拉起。
        if (_data.Settings.AutoStart)
        {
            try
            {
                var current = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(current))
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: false);
                    var existing = (key?.GetValue(AutoStartService.ValueName) as string)?.Trim('"');
                    if (!string.Equals(existing, current, StringComparison.OrdinalIgnoreCase))
                    {
                        AutoStartService.Set(true);
                        Views.MainWindow.Log($"AutoStart self-heal: updated to \"{current}\"");
                    }
                }
            }
            catch (Exception ex) { Views.MainWindow.Log("AutoStart self-heal failed: " + ex.Message); }
        }

        _hotKey = new GlobalHotKeyService();
        _hotKey.HotKeyPressed += OnHotKey;

        _main = new MainWindow { DataContext = _vm, Settings = _data.Settings };
        _main.Loaded += (_, _) => ApplyTheme();
        // HwndReady 在 OnSourceInitialized 中触发，Show() 内部即触发，
        // 因此必须在 Show() 之前订阅，否则会错过事件导致热键不注册。
        _main.HwndReady += hwnd =>
        {
            _hotKey.Initialize(hwnd);
            var ok = _hotKey.Register(_data.Settings.HotKey);
            Views.MainWindow.Log($"HotKey registered: ok={ok}, key={_data.Settings.HotKey}, err={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
        };
        _main.Show();

        _edge = new EdgeDetector { Settings = _data.Settings };
        _edge.EdgeHit += () => Dispatcher.Invoke(() =>
        {
            if (_data.Settings.RequireClickToExpand) _main.PrimeTriggerBar();
            else _main.Expand();
        });
        _edge.Start();

        _main.Closed += (_, _) => { if (!_exiting) ShutdownImpl(quit: false); };

        ThemeTracker.Start(() => Dispatcher.Invoke(ApplyTheme));
        BuildTray();

        // 启动本地 Agent IPC 服务端（命名管道），供 plankanban CLI 转发命令。
        // 即使用户没勾选"开启 Agent 接入"，服务端也启动；弹窗权限才是用户唯一的"开关"。
        try
        {
            _ipc = new AgentIpcServer(_vm, Dispatcher, _perms);
            _ipc.Start();
            Views.MainWindow.Log("AgentIpcServer started at " + _ipc.BaseUrl);
        }
        catch (Exception ex) { Views.MainWindow.Log("AgentIpcServer start failed: " + ex.Message); }

        // PATH 自愈：若已勾选加入 PATH 但 shim 里的 exe 路径已失效，更新。
        try
        {
            if (_data.Settings.AddToPath) PathService.SelfHeal();
        }
        catch (Exception ex) { Views.MainWindow.Log("PathService.SelfHeal failed: " + ex.Message); }
    }

    // CLI 模式判定：第一个参数是非命令词时不算 CLI（避免误吞 GUI 异常启动逻辑）
    private static bool IsCliArg(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (s.StartsWith("-")) return true; // --help / -h / --version / --install-cli 等
        var cliOps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "list","ls","add","append","insert","prepend","add-top",
            "done","undone","toggle","pin","top","edit","rename","delete","rm"
        };
        return cliOps.Contains(s);
    }

    private void OnHotKey() => Dispatcher.Invoke(() => _main.Toggle());

    private void BuildTray()
    {
        _tray = new Forms.NotifyIcon
        {
            Icon = BuildAppIcon(),
            Text = "Plan Kanban",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu(),
        };
        _tray.MouseClick += (_, me) =>
        {
            if (me.Button == Forms.MouseButtons.Left)
                Dispatcher.Invoke(() => _main.Toggle());
        };
    }

    private Forms.ContextMenuStrip BuildTrayMenu()
    {
        var menu = new Forms.ContextMenuStrip { RenderMode = Forms.ToolStripRenderMode.System };
        menu.Items.Add("显示/隐藏", null, (_, _) => Dispatcher.Invoke(() => _main.Toggle()));
        menu.Items.Add("设置...", null, (_, _) => Dispatcher.Invoke(OpenSettings));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var auto = new Forms.ToolStripMenuItem("开机自启动") { Checked = AutoStartService.IsEnabled(), CheckOnClick = true };
        auto.CheckedChanged += (_, _) =>
        {
            AutoStartService.Set(auto.Checked);
            _data.Settings.AutoStart = auto.Checked;
            _saver.Schedule(_data);
        };
        menu.Items.Add(auto);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(() => ShutdownImpl(quit: true)));
        return menu;
    }

    public void OpenSettings()
    {
        Views.MainWindow.Log($"OpenSettings: before, expanded={_main.IsExpanded}");
        _edge.Stop();   // 设置窗打开期间暂停边缘检测，避免与异步 Visibility 切换产生 race
        var win = new SettingsWindow
        {
            Owner = _main,
            DataContext = _vm,
            Settings = _data.Settings,
        };
        win.SettingsApplied += () =>
        {
            _edge.Settings = _data.Settings;
            _hotKey.Unregister();
            _hotKey.Register(_data.Settings.HotKey);
            ApplyTheme();
            _main.OnSettingsChanged();
            _saver.Schedule(_data);
        };
        // 设置窗关闭后做一次强制复位，避免因模态消息循环导致动画/可见性状态错乱
        win.Closed += (_, _) =>
        {
            Views.MainWindow.Log($"OpenSettings: closed, expanded={_main.IsExpanded}");
            _main.ResetStateAfterModal();
            _edge.Start();   // 重新启用边缘检测
        };
        win.ShowDialog();
    }

    private void ApplyTheme()
    {
        var mode = _data.Settings.Theme;
        bool dark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => ThemeTracker.SystemIsDark(),
        };
        var themeDict = new System.Windows.ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml")
        };
        // 始终保留 Styles.xaml，仅替换主题字典
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(themeDict);
        Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Styles.xaml")
        });
        _main?.ApplyTheme(dark);
    }

    private void ShutdownImpl(bool quit)
    {
        if (_exiting) return;
        _exiting = true;
        try { _saver.Flush(); } catch { }
        try { _edge?.Dispose(); } catch { }
        try { _hotKey?.Dispose(); } catch { }
        try { _ipc?.Dispose(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; } } catch { }
        try { ThemeTracker.Stop(); } catch { }
        if (quit)
        {
            _main?.ForceClose();
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ShutdownImpl(quit: true);
        base.OnExit(e);
    }

    // 生成 32x32 透明图标：圆角方块 + "K"
    private static Icon BuildAppIcon()
    {
        var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.Transparent);
            using var path = new GraphicsPath();
            var rect = new Rectangle(3, 3, 26, 26);
            int r = 8;
            path.AddArc(rect.X, rect.Y, r, r, 180, 90);
            path.AddArc(rect.Right - r, rect.Y, r, r, 270, 90);
            path.AddArc(rect.Right - r, rect.Bottom - r, r, r, 0, 90);
            path.AddArc(rect.X, rect.Bottom - r, r, r, 90, 90);
            path.CloseFigure();
            using var bg = new LinearGradientBrush(rect, Color.FromArgb(74, 124, 240), Color.FromArgb(50, 92, 220), 90f);
            g.FillPath(bg, path);
            g.DrawPath(new Pen(Color.FromArgb(110, 140, 255), 1.2f), path);
            using var font = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("K", font, Brushes.White, new RectangleF(0, 0, 32, 32), sf);
        }
        var h = bmp.GetHicon();
        var icon = Icon.FromHandle(h);
        return icon;
    }
}