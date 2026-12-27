# Install_Online.ps1 - Online Launcher for Win11Cleaner v13.10.0 (C# Self-Contained EXE)
# Author: Mohamad Saad (maahmd@gmail.com)
# Usage after fresh Windows install:
#   irm "https://raw.githubusercontent.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/main/Install_Online.ps1" | iex

$Repo = "maahmd/Win11_PostFormat_Cleaner_v13_CS"

Write-Host ""
Write-Host "==============================================================" -ForegroundColor Cyan
Write-Host "  Win11 Post-Format Cleaner - Online Launcher (by Mohamad Saad)" -ForegroundColor Cyan
Write-Host "==============================================================" -ForegroundColor Cyan
Write-Host "  [1] Official Installer (Setup_Win11Cleaner.exe)" -ForegroundColor Green
Write-Host "      Recommended - Arabic / English, installs to Program Files" -ForegroundColor Gray
Write-Host "  [2] Portable Mode (Win11Cleaner.exe)" -ForegroundColor Yellow
Write-Host "      Desktop folder, no install required" -ForegroundColor Gray
Write-Host ""

$choice = ""
try {
    do {
        $raw = Read-Host "Choose [1] or [2] (Press Enter for 1)"
        if ($null -eq $raw) {
            $choice = "1"
            break
        }
        $choice = $raw.Trim()
        if ($choice -eq "") {
            $choice = "1"
        }
        if ($choice -ne "1" -and $choice -ne "2") {
            Write-Host "Invalid choice. Please enter 1 or 2." -ForegroundColor Yellow
        }
    } while ($choice -ne "1" -and $choice -ne "2")
} catch {
    $choice = "1"
    Write-Host "Non-interactive session detected. Defaulting to [1] Official Installer." -ForegroundColor Yellow
}

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'
$headers = @{ "User-Agent" = "Win11Cleaner-Bootstrap/13.10.0" }

Write-Host ""
Write-Host "Fetching latest GitHub Release from $Repo..." -ForegroundColor Cyan
$rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -ErrorAction Stop

if ($choice -eq "1") {
    $assetName = "Setup_Win11Cleaner.exe"
    $destExe   = Join-Path $env:TEMP "Setup_Win11Cleaner_$($rel.tag_name).exe"
} else {
    $assetName  = "Win11Cleaner.exe"
    $InstallDir = Join-Path $env:USERPROFILE "Desktop\Win11_PostFormat_Suite"
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    $destExe    = Join-Path $InstallDir "Win11Cleaner.exe"
}

$targetAsset = $rel.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1
$shaAsset    = $rel.assets | Where-Object { $_.name -eq "SHA256SUMS.txt" } | Select-Object -First 1
if (-not $targetAsset) {
    throw "$assetName was not found in release $($rel.tag_name)!"
}

Write-Host "Downloading $assetName ($($rel.tag_name))..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $targetAsset.browser_download_url -OutFile $destExe -UseBasicParsing -ErrorAction Stop

if ($shaAsset) {
    $shaResp = Invoke-WebRequest -Uri $shaAsset.browser_download_url -UseBasicParsing -ErrorAction Stop
    $sums = if ($shaResp.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($shaResp.Content) } else { [string]$shaResp.Content }
    $actual = (Get-FileHash -LiteralPath $destExe -Algorithm SHA256).Hash.ToLowerInvariant()

    $expected = $null
    $escapedName = [regex]::Escape($assetName)
    foreach ($line in ($sums -split "`r?`n")) {
        if ($line -match "^\s*([0-9a-fA-F]{64})\s+\*?$escapedName\s*$") {
            $expected = $matches[1].ToLowerInvariant()
            break
        }
    }

    $hashOk = if ($expected) { $actual -eq $expected } else { $sums -match $actual }
    if (-not $hashOk) {
        Remove-Item -LiteralPath $destExe -Force -ErrorAction SilentlyContinue
        throw "SHA-256 verification FAILED for $assetName! File removed for safety."
    }
    Write-Host "[OK] SHA-256 Verified: $($actual.Substring(0,16))..." -ForegroundColor Green
}

Unblock-File -LiteralPath $destExe -ErrorAction SilentlyContinue
Write-Host "Launching $assetName as Administrator..." -ForegroundColor Green
Start-Process -FilePath $destExe -Verb RunAs