using System.Text.Json.Serialization;

namespace PlanKanban.Models;

/// <summary>IPC 请求（一行 JSON，CLI → GUI）。</summary>
public sealed class IpcRequest
{
    [JsonPropertyName("op")] public string Op { get; set; } = "";
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("origin")] public string? Origin { get; set; }
}

/// <summary>IPC 响应（一行 JSON，GUI → CLI）。</summary>
public sealed class IpcResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("denied")] public bool Denied { get; set; }
    [JsonPropertyName("result")] public object? Result { get; set; }

    public static IpcResponse OkResult(object? result = null) => new() { Ok = true, Result = result };
    public static IpcResponse Fail(string err) => new() { Ok = false, Error = err };
    public static IpcResponse Deny(string reason = "用户拒绝") => new() { Ok = false, Denied = true, Error = reason };
}

/// <summary>对外暴露的简化 Goal 数据。</summary>
public sealed class GoalView
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("isDone")] public bool IsDone { get; set; }
    [JsonPropertyName("isCurrent")] public bool IsCurrent { get; set; }
    [JsonPropertyName("tag")] public string? Tag { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("dueDate")] public DateTime? DueDate { get; set; }
}

/// <summary>权限裁决的结果。</summary>
public enum PermissionDecision { Deny, AllowOnce, AllowSession }
