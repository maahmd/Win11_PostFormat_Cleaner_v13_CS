# build_local.ps1 - 1-Command Local Build inside VS Code Terminal (~30s)
param(
    [switch]$RunOnly
)

$ErrorActionPreference = "Stop"
if ($RunOnly) {
    Write-Host "Running Debug build (dotnet run)..." -ForegroundColor Cyan
    dotnet run --project Win11Cleaner.csproj
    exit $LASTEXITCODE
}

Write-Host "[1/3] Restoring NuGet packages (WPF-UI)..." -ForegroundColor Cyan
dotnet restore Win11Cleaner.csproj

Write-Host "[2/3] Publishing Self-Contained Single-File Win11Cleaner.exe..." -ForegroundColor Cyan
dotnet publish Win11Cleaner.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o publish_out

$exe = Join-Path $PSScriptRoot "publish_out\Win11Cleaner.exe"
$hash = (Get-FileHash -Path $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeMb = [Math]::Round((Get-Item $exe).Length / 1MB, 2)

Write-Host "[3/3] DONE! Built: $exe ($sizeMb MB)" -ForegroundColor Green
Write-Host "      SHA-256: $hash" -ForegroundColor Yellow
