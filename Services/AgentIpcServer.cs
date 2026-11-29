using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Windows.Threading;
using PlanKanban.Models;
using PlanKanban.Services;
using PlanKanban.ViewModels;
using PlanKanban.Views;

namespace PlanKanban.Services;

/// <summary>
/// 本地 HTTP IPC 服务端：监听 127.0.0.1:&lt;随机端口&gt;/agent，
/// 把命令调度到 UI 线程的 MainViewModel 上执行。所有数据读写都发生在主程序里，
/// 命令行只是客户端，因此不存在两个进程同时写 data.json 的问题。
/// 端口 + token + 进程信息写入 %AppData%\PlanKanban\ipc.json 供命令行读取。
/// </summary>
public sealed class AgentIpcServer : IDisposable
{
    private readonly MainViewModel _vm;
    private readonly Dispatcher _dispatcher;
    private readonly PermissionPolicy _perms;
    private readonly AppSettings _settings;
    private readonly object _permLock = new();
    private HttpListener? _listener;
    private CancellationTokenSource _cts = new();
    private Thread? _thread;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public string BaseUrl { get; private set; } = "";
    public string Token { get; private set; } = "";

    public AgentIpcServer(MainViewModel vm, Dispatcher dispatcher, PermissionPolicy perms, AppSettings settings)
    {
        _vm = vm;
        _dispatcher = dispatcher;
        _perms = perms;
        _settings = settings;
    }

    public void Start()
    {
        Token = Guid.NewGuid().ToString("N");
        var port = TcpPortLease.LeaseFreePort();
        BaseUrl = $"http://127.0.0.1:{port}/agent/";
        WriteIpcFile(port);

        _listener = new HttpListener();
        _listener.Prefixes.Add(BaseUrl);
        _listener.Start();

        _thread = new Thread(ServerLoop) { IsBackground = true, Name = "AgentIpcServer" };
        _thread.Start();
        Views.MainWindow.Log("AgentIpcServer started at " + BaseUrl);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        try { if (_thread != null && _thread.IsAlive) _thread.Join(500); } catch { }
        try { _cts.Dispose(); } catch { }
        try { if (File.Exists(IpcFilePath)) File.Delete(IpcFilePath); } catch { }
    }

    internal static string IpcFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PlanKanban", "ipc.json");

    private void WriteIpcFile(int port)
    {
        try
        {
            var dir = Path.GetDirectoryName(IpcFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var uiVersion = typeof(AgentIpcServer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            var doc = new
            {
                port,
                token = Token,
                baseUrl = BaseUrl,
                pid = Environment.ProcessId,
                uiVersion,
                startedAt = DateTime.Now,
            };
            var tmp = IpcFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(doc));
            if (File.Exists(IpcFilePath)) File.Delete(IpcFilePath);
            File.Move(tmp, IpcFilePath);
        }
        catch (Exception ex) { Views.MainWindow.Log("AgentIpcServer.WriteIpcFile failed: " + ex.Message); }
    }

    private void ServerLoop()
    {
        while (!_cts.IsCancellationRequested && _listener != null && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = _listener.GetContext(); }
            catch (HttpListenerException) when (_cts.IsCancellationRequested) { break; }
            catch (Exception) when (_cts.IsCancellationRequested) { break; }
            catch (Exception)
            {
                Thread.Sleep(100);
                continue;
            }

            ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        try
        {
            ctx.Response.Headers["Server"] = "PlanKanban/1.0";

            if (ctx.Request.HttpMethod != "POST")
            {
                Send(ctx, 405, IpcResponse.Fail("only POST supported"));
                return;
            }

            var auth = ctx.Request.Headers["Authorization"] ?? "";
            var tok = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth.Substring(7) : auth;
            if (!string.Equals(tok, Token, StringComparison.Ordinal))
            {
                Send(ctx, 401, IpcResponse.Fail("invalid token"));
                return;
            }

            using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
            var buf = new char[64 * 1024];
            var len = sr.Read(buf, 0, buf.Length);
            if (len == buf.Length && sr.Peek() >= 0)
            {
                Send(ctx, 413, IpcResponse.Fail("request too large (max 64KB)"));
                return;
            }
            var line = new string(buf, 0, len);
            if (string.IsNullOrWhiteSpace(line)) { Send(ctx, 400, IpcResponse.Fail("empty body")); return; }

            IpcRequest req;
            try { req = JsonSerializer.Deserialize<IpcRequest>(line, JsonOpts) ?? new(); }
            catch (Exception ex) { Send(ctx, 400, IpcResponse.Fail("bad json: " + ex.Message)); return; }

            var resp = Dispatch(req);
            Send(ctx, resp.Denied ? 403 : 200, resp);
        }
        catch (Exception ex)
        {
            Views.MainWindow.Log("IPC Handle failed: " + ex.Message);
            try { Send(ctx, 500, IpcResponse.Fail("server: " + ex.Message)); } catch { }
        }
        finally
        {
            try { ctx.Response.Close(); } catch { }
        }
    }

    private void Send(HttpListenerContext ctx, int status, IpcResponse resp)
    {
        try
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            var json = JsonSerializer.Serialize(resp, JsonOpts);
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        catch { }
    }

    private IpcResponse Dispatch(IpcRequest req)
    {
        var op = (req.Op ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(op)) return IpcResponse.Fail("missing op");

        // 读操作不弹窗、不记写日志
        switch (op)
        {
            case "list":
            case "ls":
                return RunOnUi(() => _vm.IpcList());
            case "history":
                return RunOnUi(() => _vm.IpcHistory());
            case "archive-list":
                return RunOnUi(() => _vm.IpcArchiveList());
        }

        var (perm, mode) = CheckPermission(req, op);
        if (perm == PermissionDecision.Deny)
        {
            AuditLogger.Write(op, req.Origin, req.Caller, Describe(req, op) + $" mode={mode}", "denied");
            return IpcResponse.Deny();
        }

        var resp = op switch
        {
            "add" or "append"                  => RunOnUi(() => _vm.IpcAdd(req.Title, insertTop: false)),
            "insert" or "prepend" or "add-top" => RunOnUi(() => _vm.IpcAdd(req.Title, insertTop: true)),
            "done"                             => RunOnUi(() => _vm.IpcSetDone(req.Id, done: true)),
            "undone"                           => RunOnUi(() => _vm.IpcSetDone(req.Id, done: false)),
            "toggle"                           => RunOnUi(() => _vm.IpcToggleDone(req.Id)),
            "pin" or "top"                     => RunOnUi(() => _vm.IpcPin(req.Id)),
            "edit" or "rename"                 => RunOnUi(() => _vm.IpcEdit(req.Id, req.Title)),
            "delete" or "rm"                   => RunOnUi(() => _vm.IpcDelete(req.Id)),
            "archive" or "clear-done"          => RunOnUi(() => _vm.IpcArchiveCompleted()),
            "restore"                          => RunOnUi(() => _vm.IpcRestore(req.Id)),
            "clear-history"                    => RunOnUi(() => _vm.IpcClearHistory()),
            "clear-archive"                    => RunOnUi(() => _vm.IpcClearArchive()),
            _                                  => IpcResponse.Fail("unknown op: " + op)
        };

        var result = resp.Ok ? "ok" : (resp.Denied ? "denied" : "fail");
        AuditLogger.Write(op, req.Origin, req.Caller, Describe(req, op) + $" mode={mode}", result + (resp.Error is { } e ? ":" + e : ""));
        return resp;
    }

    private (PermissionDecision Decision, string Mode) CheckPermission(IpcRequest req, string op)
    {
        var origin = string.IsNullOrWhiteSpace(req.Origin) ? "unknown" : req.Origin.Trim();

        // 用户在设置里打开了“信任本机 AI”：不弹窗，全部写日志
        if (_settings.AllowLocalAi)
            return (PermissionDecision.AllowSession, "auto");

        if (_perms.IsAllowed(origin, op))
            return (PermissionDecision.AllowSession, "session");

        lock (_permLock)
        {
            if (_perms.IsAllowed(origin, op)) return (PermissionDecision.AllowSession, "session");

            var decision = _dispatcher.Invoke(() =>
            {
                var win = new AgentPermissionWindow
                {
                    Origin = origin,
                    Caller = req.Caller ?? "",
                    Op = op,
                    Description = Describe(req, op),
                };
                win.ShowDialog();
                if (win.Decision == PermissionDecision.AllowSession)
                    _perms.Grant(origin, op);
                return win.Decision;
            });
            return (decision, "popup");
        }
    }

    internal static string Describe(IpcRequest req, string op) => op switch
    {
        "add" or "append"                  => $"新增目标：{req.Title ?? ""}",
        "insert" or "prepend" or "add-top" => $"插入目标到顶部：{req.Title ?? ""}",
        "done"                             => $"标记完成：{req.Id ?? ""}",
        "undone"                           => $"取消完成：{req.Id ?? ""}",
        "toggle"                           => $"切换完成状态：{req.Id ?? ""}",
        "pin" or "top"                     => $"置顶：{req.Id ?? ""}",
        "edit" or "rename"                 => $"修改标题 #{req.Id ?? ""} → {req.Title ?? ""}",
        "delete" or "rm"                   => $"删除目标 #{req.Id ?? ""}",
        "archive" or "clear-done"          => "归档所有已完成目标",
        "restore"                          => $"恢复目标 #{req.Id ?? ""}",
        "clear-history"                    => "清空历史",
        "clear-archive"                    => "清空归档",
        _                                  => op
    };

    private IpcResponse RunOnUi(Func<IpcResponse> fn)
    {
        try { return _dispatcher.Invoke(fn); }
        catch (Exception ex) { return IpcResponse.Fail("server: " + ex.Message); }
    }
}

/// <summary>找一个空闲 TCP 端口（绑定后立即释放给 HttpListener 用，冲突概率很低）。</summary>
internal static class TcpPortLease
{
    public static int LeaseFreePort()
    {
        using var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
