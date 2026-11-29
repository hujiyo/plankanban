# 构建 Plan Kanban：主 exe（GUI）+ 内嵌的命令行辅助 exe
# 需求：.NET 8 SDK + MSVC Build Tools（Native AOT 编译命令行 exe 用）
#
# 用法：
#   .\build.ps1                     # 输出到 publish\PlanKanban.exe（覆盖旧版）
#   .\build.ps1 -OutDir .\candidate # 输出到候选目录，便于先试再换
#   .\build.ps1 -SkipAot            # 不发 AOT（命令行会退化成 35MB 自包含单文件，不推荐内嵌）

param(
    [string]$OutDir = "",
    [switch]$SkipAot
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$art = Join-Path $root 'artifacts\cli'
$cliProj = Join-Path $root 'PlanKanban.Cli\PlanKanban.Cli.csproj'
$guiProj = Join-Path $root 'PlanKanban.csproj'

function Get-PeSubsystem([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $opt = [BitConverter]::ToInt32($bytes, 0x3C) + 24
    return [BitConverter]::ToUInt16($bytes, $opt + 68)
}

if (Test-Path $art) { Remove-Item $art -Recurse -Force }

Write-Host '==> 1/3 构建命令行辅助 exe ...' -ForegroundColor Cyan
if ($SkipAot) {
    dotnet publish $cliProj -c Release -o $art --nologo
} else {
    # PublishAot 与 PublishSingleFile 不能同时开，这里覆盖项目里的默认值
    dotnet publish $cliProj -c Release -r win-x64 `
        -p:PublishAot=true -p:PublishSingleFile=false -p:StripSymbols=true `
        -o $art --nologo
}
if ($LASTEXITCODE -ne 0) { throw '命令行辅助 exe 构建失败' }

$cliExe = Join-Path $art 'plankanban.exe'
if (-not (Test-Path $cliExe)) { throw "未生成 $cliExe" }
if ((Get-PeSubsystem $cliExe) -ne 3) { throw '命令行 exe 必须是 Console 子系统（3），否则终端看不到输出' }

# 压缩后内嵌：AOT 版约 5.7MB，gzip 后约 3MB
$gz = $cliExe + '.gz'
$in = [System.IO.File]::OpenRead($cliExe)
$out = [System.IO.File]::Create($gz)
$gzs = New-Object System.IO.Compression.GZipStream($out, [System.IO.Compression.CompressionMode]::Compress)
$in.CopyTo($gzs)
$gzs.Dispose(); $out.Dispose(); $in.Dispose()

Write-Host ('    plankanban.exe {0:N1} MB -> gz {1:N1} MB' -f `
    ((Get-Item $cliExe).Length / 1MB), ((Get-Item $gz).Length / 1MB)) -ForegroundColor DarkGray

Write-Host '==> 2/3 构建主程序（内嵌命令行）...' -ForegroundColor Cyan
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root 'publish' }
dotnet publish $guiProj -c Release -o $OutDir --nologo
if ($LASTEXITCODE -ne 0) { throw '主程序构建失败' }

$guiExe = Join-Path $OutDir 'PlanKanban.exe'
if (-not (Test-Path $guiExe)) { throw "未生成 $guiExe" }
if ((Get-PeSubsystem $guiExe) -ne 2) { throw '主程序必须是 GUI 子系统（2），否则双击会弹黑框' }

Write-Host '==> 3/3 校验 ...' -ForegroundColor Cyan
$size = [math]::Round((Get-Item $guiExe).Length / 1MB, 2)
Write-Host ('    主程序：{0}（{1} MB，GUI 子系统）' -f $guiExe, $size) -ForegroundColor Green
Write-Host ('    命令行：{0}（Console 子系统，已内嵌）' -f $cliExe) -ForegroundColor Green
Write-Host ''
Write-Host '提示：命令行工具由主程序在“设置 → 生成命令行工具”里解压安装，不会单独发布到输出目录。' -ForegroundColor DarkGray
