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

$realCandidates = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$iscc = $realCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $iscc = (Get-Command "ISCC.exe" -ErrorAction SilentlyContinue).Source
}

if ($iscc) {
    [xml]$proj = Get-Content "Win11Cleaner.csproj"
    $appVer = ($proj.Project.PropertyGroup.Version | Select-Object -First 1)
    if (-not $appVer) { $appVer = "13.10.0" }
    $isccArgs = @("/DAppVersion=$appVer")
    $arabicCandidates = @(
        (Join-Path (Split-Path $iscc -Parent) "Languages\Arabic.isl"),
        "C:\Program Files (x86)\Inno Setup 6\Languages\Arabic.isl",
        "C:\Program Files\Inno Setup 6\Languages\Arabic.isl"
    )
    $arabicIsl = $arabicCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($arabicIsl) { $isccArgs += "/DUseArabic=1" }
    $isccArgs += "Installer\Win11Cleaner.iss"

    Write-Host "[+] Building Inno Setup installer (Setup_Win11Cleaner.exe)..." -ForegroundColor Cyan
    & $iscc @isccArgs
    $setupExe = Join-Path $PSScriptRoot "installer_out\Setup_Win11Cleaner.exe"
    if (Test-Path $setupExe) {
        $sHash = (Get-FileHash -Path $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
        $sMb = [Math]::Round((Get-Item $setupExe).Length / 1MB, 2)
        Write-Host "[OK] Built installer: $setupExe ($sMb MB)" -ForegroundColor Green
        Write-Host "     SHA-256: $sHash" -ForegroundColor Yellow
    }
}

