param(
    [string]$OutputDir = "D:\Apps\OnryoJidoChoseiKun"
)

$ErrorActionPreference = "Stop"

$RootDir = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$ProjectFile = Join-Path $RootDir "OnryoJidoChoseiKun.csproj"
$StagingDir = Join-Path $RootDir "build\windows"
$ReleaseDir = Join-Path $RootDir "build\release"
$ZipPath = Join-Path $ReleaseDir "OnryoJidoChoseiKun-Windows.zip"
$ReadmePath = Join-Path $RootDir "docs\README_Windows.txt"

Write-Host "=== [1/3] Windows向けReleaseビルド（publish） ===" -ForegroundColor Cyan
if (Test-Path $StagingDir) {
    Remove-Item -Recurse -Force $StagingDir
}
New-Item -ItemType Directory -Force -Path $StagingDir | Out-Null

dotnet publish $ProjectFile `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $StagingDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (Test-Path $ReadmePath) {
    Copy-Item -Force $ReadmePath (Join-Path $StagingDir "README_Windows.txt")
}

Write-Host "=== [2/3] $OutputDir へ配置 ===" -ForegroundColor Cyan
if (-not [string]::IsNullOrWhiteSpace($OutputDir)) {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    Copy-Item -Force -Recurse (Join-Path $StagingDir "*") $OutputDir
}

Write-Host "=== [3/3] 配布用ZIPの生成 ===" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null
if (Test-Path $ZipPath) {
    Remove-Item -Force $ZipPath
}
Compress-Archive -Path (Join-Path $StagingDir "*") -DestinationPath $ZipPath -Force

Write-Host "完了: $OutputDir" -ForegroundColor Green
Write-Host "ZIP: $ZipPath" -ForegroundColor Green
