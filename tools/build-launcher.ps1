# 编译汉化启动器（.NET Framework 4.x，WPF，AnyCPU）。
# 只依赖 Windows 自带的 csc.exe 与 4.7.2/4.8 参考程序集，不需要装 Visual Studio。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File tools\build-launcher.ps1 `
#       -OutDir "D:\APP\Nvidiapro"

param(
    [string]$OutDir = "dist",
    [string]$Source = "$PSScriptRoot\..\src\Launcher.cs",
    [string]$Dictionary = "$PSScriptRoot\..\data\zh-CN.txt",
    [string]$Icon = "$PSScriptRoot\..\assets\app.ico",
    [string]$Name = "NvidiaProfileInspectorZh"
)

$ErrorActionPreference = "Stop"

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 csc.exe: $csc" }

$refCandidates = @(
    "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2",
    "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
)
$ref = $refCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $ref) { throw "找不到 .NET Framework 参考程序集（4.7.2 或 4.8）" }

New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = Join-Path $OutDir "$Name.exe"

$args = @(
    "/nologo", "/noconfig", "/target:winexe", "/platform:anycpu",
    "/optimize+", "/nostdlib+", "/codepage:65001", "/out:$out"
)
if (Test-Path -LiteralPath $Icon) { $args += "/win32icon:$Icon" }
$args += "/resource:$Dictionary,zh-CN.txt"
$args += @(
    "/r:$ref\mscorlib.dll", "/r:$ref\System.dll", "/r:$ref\System.Core.dll",
    "/r:$ref\System.Xaml.dll", "/r:$ref\WindowsBase.dll",
    "/r:$ref\PresentationCore.dll", "/r:$ref\PresentationFramework.dll"
)
$args += $Source

Write-Host "csc: $csc"
Write-Host "ref: $ref"
& $csc @args
if ($LASTEXITCODE -ne 0) { throw "编译失败 (exit=$LASTEXITCODE)" }

Copy-Item $Dictionary (Join-Path $OutDir "zh-CN.txt") -Force

$cfg = @'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <startup>
    <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8" />
  </startup>
</configuration>
'@
Set-Content -LiteralPath (Join-Path $OutDir "$Name.exe.config") -Value $cfg -Encoding UTF8

Write-Host ("完成: {0}" -f $out)
Write-Host "把中文字典 data\CustomSettingNames.zh.xml 复制成目标目录的 CustomSettingNames.xml 即可启用中文说明。"
