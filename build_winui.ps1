[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'winui_frontend\SuzuEmojy.WinUI.csproj'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw 'Visual Studio Installer (vswhere.exe) was not found. Install Visual Studio 2022 Build Tools with MSBuild.'
}

$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' |
    Select-Object -First 1
if (-not $msbuild) {
    $fallback = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
    if (Test-Path -LiteralPath $fallback) { $msbuild = $fallback }
}
if (-not $msbuild) {
    throw 'MSBuild was not found. Install the "MSBuild" and Windows App SDK C# tools components in Visual Studio Installer.'
}

$arguments = @(
    $project,
    '-restore',
    '-m',
    '-nologo',
    '-v:minimal',
    "-p:Configuration=$Configuration",
    '-p:Platform=x64'
)

# Windows App SDK's WinUI XAML compiler asks the C++ tools directory for a
# version even for pure C# projects. Build Tools installations without the C++
# workload can pass existing Windows SDK tool paths through these properties.
$installRoot = & $vswhere -latest -products * -property installationPath | Select-Object -First 1
if ($installRoot -and -not (Test-Path -LiteralPath (Join-Path $installRoot 'VC\Tools\MSVC'))) {
    $kitsBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $sdkTools = Get-ChildItem -LiteralPath $kitsBin -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64' } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if ($sdkTools) {
        $arguments += "-p:VCInstallPath32=$sdkTools"
        $arguments += "-p:VCInstallPath64=$sdkTools"
    }
}

& $msbuild @arguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $root "dist\winui-frontend\x64\$Configuration\net8.0-windows10.0.19041.0\SuzuEmojy.WinUI.exe"
Write-Host "Built: $exe"
