using System.Text.Json.Serialization;
using PlanKanban.Models;

namespace PlanKanban.Cli;

/// <summary>Native AOT 下不能用反射式 STJ，所有 JSON 走这里的源生成元数据。</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(IpcRequest))]
[JsonSerializable(typeof(IpcResponse))]
[JsonSerializable(typeof(IpcCfg))]
[JsonSerializable(typeof(InstallInfo))]
[JsonSerializable(typeof(ErrorDoc))]
[JsonSerializable(typeof(SchemaDoc))]
internal partial class CliJsonContext : JsonSerializerContext
{
}

internal sealed record ErrorDoc(bool Ok, string Error);

internal sealed record FlagDoc(string Name, string Description, string? Example);

internal sealed record CommandDoc(string Name, string[] Aliases, string Args, string Permission, string Output);

internal sealed record SchemaDoc(
    string Name,
    string Version,
    string Description,
    string Discovery,
    FlagDoc[] GlobalFlags,
    CommandDoc[] Commands,
    string IdFormat,
    Dictionary<string, string> ExitCodes,
    string[] Behavior,
    string[] Examples);
