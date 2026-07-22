using PlanKanban.Models;

namespace PlanKanban.Services;

/// <summary>会话级权限缓存：记录"本次 GUI 运行期间"已授权的 (origin, op) 对，
/// 避免每次写操作都弹窗。随 GUI 退出而失效。</summary>
public sealed class PermissionPolicy
{
    private readonly HashSet<string> _granted = new();
    private readonly object _lock = new();

    public bool IsAllowed(string origin, string op)
    {
        lock (_lock) { return _granted.Contains(Key(origin, op)); }
    }

    public void Grant(string origin, string op)
    {
        lock (_lock) { _granted.Add(Key(origin, op)); }
    }

    public void Revoke(string origin, string op)
    {
        lock (_lock) { _granted.Remove(Key(origin, op)); }
    }

    public void Clear()
    {
        lock (_lock) { _granted.Clear(); }
    }

    private static string Key(string origin, string op) => $"{origin}\u0001{op}";
}