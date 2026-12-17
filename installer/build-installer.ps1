# 编译 YCBox 安装版：build-installer.ps1 -Version 1.2.3 -SourceDir <程序目录> -OutDir <输出目录>
# 找不到 Inno Setup 时用 Chocolatey 装一个（GitHub 的 Windows 机器上自带 Chocolatey）。
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true)][string]$OutDir
)
$ErrorActionPreference = 'Stop'

function Find-Iscc {
    $dirs = @(
        "${env:ProgramFiles}\Inno Setup 7", "${env:ProgramFiles(x86)}\Inno Setup 7",
        "${env:ProgramFiles(x86)}\Inno Setup 6", "${env:ProgramFiles}\Inno Setup 6"
    )
    foreach ($d in $dirs) {
        if ($d -and (Test-Path "$d\ISCC.exe")) { return "$d\ISCC.exe" }
    }
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    choco install innosetup -y --no-progress | Out-Host
    $iscc = Find-Iscc
}
if (-not $iscc) { throw "没找到 Inno Setup 的 ISCC.exe" }
Write-Host "Inno Setup: $iscc"

# 简体中文：Inno Setup 7 起是官方语言，6.x 放在 Unofficial 里
$innoDir = Split-Path $iscc
$isl = @("$innoDir\Languages\ChineseSimplified.isl", "$innoDir\Languages\Unofficial\ChineseSimplified.isl") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $isl) { throw "Inno Setup 里没有 ChineseSimplified.isl，请安装 Inno Setup 7" }
Write-Host "Language: $isl"

$source = (Resolve-Path $SourceDir).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = (Resolve-Path $OutDir).Path
$script = Join-Path $PSScriptRoot 'YCBox.iss'

& $iscc "/DAppVersion=$Version" "/DSourceDir=$source" "/DChineseIsl=$isl" "/O$out" $script
if ($LASTEXITCODE -ne 0) { throw "ISCC 失败：$LASTEXITCODE" }
Get-ChildItem $out -Filter 'YCBox-Setup-*.exe'
