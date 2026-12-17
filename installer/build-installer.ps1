# 编译 YCBox 安装版：build-installer.ps1 -Version 1.2.3 -SourceDir <程序目录> -OutDir <输出目录>
# 要用 Inno Setup 7（简体中文是它自带的官方语言）。本机没有就从官方 GitHub 发布页下载固定的 7.1.1，校验 SHA-256 后静默安装。
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true)][string]$OutDir
)
$ErrorActionPreference = 'Stop'

$InnoUrl = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
$InnoSha256 = '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'

# 带简体中文的 Inno Setup 7
function Find-Iscc {
    foreach ($d in @("${env:ProgramFiles}\Inno Setup 7", "${env:ProgramFiles(x86)}\Inno Setup 7", "$env:RUNNER_TEMP\InnoSetup7")) {
        if ($d -and (Test-Path "$d\ISCC.exe") -and (Test-Path "$d\Languages\ChineseSimplified.isl")) { return "$d\ISCC.exe" }
    }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    $tmp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
    $setup = Join-Path $tmp 'innosetup-7.1.1-x64.exe'
    Invoke-WebRequest $InnoUrl -OutFile $setup
    $hash = (Get-FileHash $setup -Algorithm SHA256).Hash
    if ($hash -ne $InnoSha256) { throw "Inno Setup 安装包的 SHA-256 不对：$hash" }
    $dir = Join-Path $tmp 'InnoSetup7'
    $p = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=`"$dir`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "安装 Inno Setup 失败：$($p.ExitCode)" }
    $iscc = Join-Path $dir 'ISCC.exe'
    if (-not (Test-Path $iscc)) { throw "装完没找到 $iscc" }
}
Write-Host "Inno Setup: $iscc"
$isl = Join-Path (Split-Path $iscc) 'Languages\ChineseSimplified.isl'
Write-Host "Language: $isl"

$source = (Resolve-Path $SourceDir).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = (Resolve-Path $OutDir).Path
$script = Join-Path $PSScriptRoot 'YCBox.iss'

& $iscc "/DAppVersion=$Version" "/DSourceDir=$source" "/DChineseIsl=$isl" "/O$out" $script
if ($LASTEXITCODE -ne 0) { throw "ISCC 失败：$LASTEXITCODE" }
Get-ChildItem $out -Filter 'YCBox-Setup-*.exe'
