<#
.SYNOPSIS
    Builds a release package of MobaDesk.

.DESCRIPTION
    Modes:
      (default)  Self-contained, slim payload. No prerequisites on the target machine.
      -Fx        Framework-dependent. Needs the .NET 10 Desktop Runtime installed on the
                 target machine; output is much smaller.
      -R2R       Adds ReadyToRun precompilation (faster startup, larger output).
      -Aot       Native AOT. Requires the MSVC linker (Visual Studio "Desktop development with
                 C++" workload). Experimental: the native web view backends are not
                 officially AOT-tested.

.EXAMPLE
    .\publish.ps1                 # self-contained slim build in publish\win-x64
    .\publish.ps1 -Fx -Out publish\win-x64-fx
#>
param(
    [switch]$Fx,
    [switch]$R2R,
    [switch]$Aot,
    [switch]$Force,
    [string]$Out,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\MobaDesk\MobaDesk.csproj'
if (-not (Test-Path $project)) {
    throw "Cannot find $project"
}

function Find-MsvcLinker {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $paths = & $vswhere -latest -products * `
            -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
            -find 'VC\Tools\MSVC\**\bin\Hostx64\x64\link.exe' 2>$null
        if ($paths) { return ($paths | Select-Object -First 1) }
    }

    $onPath = Get-Command link.exe -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }

    return $null
}

if ($Aot -and -not $Force) {
    $linker = Find-MsvcLinker
    if (-not $linker) {
        Write-Host ''
        Write-Host '无法进行 Native AOT 发布：找不到 MSVC 链接器 (link.exe)' -ForegroundColor Yellow
        Write-Host ''
        Write-Host 'ILC 需要「使用 C++ 的桌面开发」工作负载提供的链接器，安装方式任选其一：'
        Write-Host '  1) 安装 Visual Studio 生成工具（推荐）'
        Write-Host '     winget install --id Microsoft.VisualStudio.2022.BuildTools -e'
        Write-Host '     然后在安装器中勾选「使用 C++ 的桌面开发」'
        Write-Host '  2) 已安装 Visual Studio 时，追加该工作负载即可'
        Write-Host ''
        Write-Host '另外请注意：本应用通过 NativeWebView 托管系统 WebView2，原生 WebView 后端'
        Write-Host '官方未针对 Native AOT 做过完整验证，该模式仍属实验性质（可能出现运行时异常）。'
        Write-Host ''
        Write-Host '要跳过此检查并尝试链接，请加上 -Force。' -ForegroundColor Yellow
        Write-Host ''
        exit 1
    }

    Write-Host "MSVC linker: $linker" -ForegroundColor DarkGray

    # ILC's findvcvarsall.bat chain calls `vswhere.exe` unqualified; make sure it resolves.
    $vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if (Test-Path (Join-Path $vsInstaller 'vswhere.exe')) {
        $env:PATH = "$vsInstaller;$env:PATH"
    }
}

if (-not $Out) {
    $Out = if ($Fx) { 'publish\win-x64-fx' } elseif ($Aot) { 'publish\win-x64-aot' } else { 'publish\win-x64' }
}

$dotnetArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-f', 'net10.0-windows10.0.19041.0',
    '-r', 'win-x64',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-o', (Join-Path $PSScriptRoot $Out)
)

if ($Fx) {
    $dotnetArgs += @('--self-contained', 'false')
}
else {
    $dotnetArgs += @('--self-contained', 'true')
}

if ($R2R) { $dotnetArgs += '-p:MobaDeskReadyToRun=true' }
if ($Aot) { $dotnetArgs += '-p:MobaDeskNativeAot=true' }

Write-Host "publish: $($dotnetArgs -join ' ')" -ForegroundColor Cyan
& dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$target = Join-Path $PSScriptRoot $Out
$stat = Get-ChildItem $target -Recurse -File | Measure-Object -Property Length -Sum
Write-Host ("published {0} -> {1:N1} MB in {2} files" -f $Out, ($stat.Sum / 1MB), $stat.Count) -ForegroundColor Green

if ($Aot) {
    Write-Host ''
    Write-Host '注意：AOT 产物已链接成功，但原生 WebView 后端未经官方 AOT 验证，' -ForegroundColor Yellow
    Write-Host '请在目标机器上验证 SSH/RDP/文件浏览等 WebView 功能后再用于生产。' -ForegroundColor Yellow
    Write-Host '日常发布请使用默认模式。' -ForegroundColor Yellow
    Write-Host ''
}

