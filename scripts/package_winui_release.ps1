param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath (Join-Path $root "winui_frontend\SuzuEmojy.WinUI.csproj") -Raw
    $Version = @($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) | Select-Object -First 1
}

if (-not $SkipBuild) {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $root "build_winui.ps1") -Configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw "WinUI 构建失败（退出码 $LASTEXITCODE）。" }
}

$out = Join-Path $root "dist\winui-frontend\x64\$Configuration\net8.0-windows10.0.19041.0"
if (-not (Test-Path -LiteralPath (Join-Path $out "SuzuEmojy.WinUI.exe"))) {
    throw "未找到 Release 输出：$out"
}

$packageRoot = Join-Path $root "dist\winui-packages"
$name = "SuzuEmojy-WinUI-$Version-win-x64"
$stage = Join-Path $packageRoot $name
$zip = Join-Path $packageRoot "$name.zip"
$sha = Join-Path $packageRoot "$name.zip.sha256"

New-Item -ItemType Directory -Path $packageRoot -Force | Out-Null
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
if (Test-Path -LiteralPath $sha) { Remove-Item -LiteralPath $sha -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

# 排除个人图库、测试数据与调试符号；保留 sample-data、许可证与本地化原生资源。
$excludeTop = @("data", "demo-data")
Get-ChildItem -LiteralPath $out -Force | ForEach-Object {
    if ($_.PSIsContainer) {
        if ($excludeTop -contains $_.Name) { return }
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $stage $_.Name) -Recurse -Force
    }
    else {
        if ($_.Extension -in ".pdb", ".log") { return }
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $stage $_.Name) -Force
    }
}
Get-ChildItem -LiteralPath $stage -Recurse -File -Filter *.pdb | Remove-Item -Force

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# .NET Framework 的 ZipFile.CreateFromDirectory 会写入反斜杠路径，这里逐项写入规范的 "/" 分隔条目。
$zipStream = [System.IO.File]::Open($zip, [System.IO.FileMode]::CreateNew)
$archive = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $stagePrefix = $stage.TrimEnd('\') + '\'
    Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object {
        $entryName = $_.FullName.Substring($stagePrefix.Length).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $archive.Dispose()
    $zipStream.Dispose()
}

$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText($sha, "$hash  $name.zip`n", [System.Text.UTF8Encoding]::new($false))

$sizeMb = [math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
$files = (Get-ChildItem -LiteralPath $stage -Recurse -File).Count
Write-Output "Release packaged: $name ($files files, $sizeMb MB)"
Write-Output "Folder: $stage"
Write-Output "Zip:    $zip"
Write-Output "SHA256: $hash"