# 从 NVIDIA Profile Inspector 的 exe 里导出内嵌的默认 CustomSettingNames.xml。
# 生成中文数据时要用它作为基准（上游新版发布后重跑这个，再跑 translate_csn.py）。
#
# 用法（PowerShell 默认禁止直接运行脚本时，用 -ExecutionPolicy Bypass 调用）：
#   powershell -ExecutionPolicy Bypass -File tools\Extract-Csn.ps1 `
#       -Exe "D:\APP\Nvidiapro\nvidiaProfileInspector.exe" -OutFile work\csn_embed.xml

param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutFile = "csn_embed.xml",
    [string]$ResourceName = "nvidiaProfileInspector.CustomSettingNames.xml"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $Exe)) { throw "找不到文件: $Exe" }

# 直接按字节装载，避免触发程序本身；只读清单资源，不执行任何代码
$bytes = [IO.File]::ReadAllBytes($Exe)
$asm = [Reflection.Assembly]::Load($bytes)

$names = $asm.GetManifestResourceNames()
if ($names -notcontains $ResourceName) {
    Write-Host "可用的清单资源:"
    $names | ForEach-Object { Write-Host "  $_" }
    throw "找不到资源 $ResourceName"
}

$stream = $asm.GetManifestResourceStream($ResourceName)
$ms = New-Object IO.MemoryStream
$stream.CopyTo($ms)
$data = $ms.ToArray()

$dir = Split-Path -Parent $OutFile
if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }

[IO.File]::WriteAllBytes((Resolve-Path -LiteralPath (Split-Path -Parent $OutFile) -ErrorAction SilentlyContinue).Path + "\" + (Split-Path -Leaf $OutFile), $data)

$xml = [Text.Encoding]::UTF8.GetString($data)
$count = ([regex]::Matches($xml, "<CustomSetting>")).Count
Write-Host ("已导出 {0}（{1:N0} 字节，{2} 个设置项）" -f $OutFile, $data.Length, $count)
