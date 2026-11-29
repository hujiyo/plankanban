using System.Windows;
using PlanKanban.Models;

namespace PlanKanban.Views;

public partial class AgentPermissionWindow : Window
{
    /// <summary>调用方自报来源（如 opencode / claude-code / 手动）。</summary>
    public string Origin { get; set; } = "";
    /// <summary>命令行的真实父进程名（由命令行探测，调用方无法伪造）。</summary>
    public string Caller { get; set; } = "";
    /// <summary>操作名，如 add / done / delete。</summary>
    public string Op { get; set; } = "";
    /// <summary>人类可读的操作描述（具体目标 / 标题等）。</summary>
    public string Description { get; set; } = "";

    public PermissionDecision Decision { get; private set; } = PermissionDecision.Deny;

    public AgentPermissionWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            OpLine.Text = "操作：" + Op;
            var self = string.IsNullOrEmpty(Origin) ? "未声明" : Origin;
            OriginLine.Text = "来源：" + self + (string.IsNullOrEmpty(Caller) ? "" : $"（实际调用进程：{Caller}）");
            DescLine.Text = Description;
            // 强行获取前台焦点：因为 MainWindow 贴边且 Focusable=False，
            // 弹窗默认无法获取 Active 状态，必须主动 Activate + TopMost 触发 z-order。
            try
            {
                Topmost = false;
                Topmost = true;
                Activate();
                Focus();
                // 播系统提示音，让用户至少听到
                System.Media.SystemSounds.Asterisk.Play();
            }
            catch { }
        };
    }

    private void Deny_Click(object sender, RoutedEventArgs e)
    {
        Decision = PermissionDecision.Deny;
        Close();
    }

    private void AllowOnce_Click(object sender, RoutedEventArgs e)
    {
        Decision = PermissionDecision.AllowOnce;
        Close();
    }

    private void AllowSession_Click(object sender, RoutedEventArgs e)
    {
        Decision = PermissionDecision.AllowSession;
        Close();
    }
}
