# Install_Online.ps1 - Online Launcher for Win11Cleaner v14.2.0 (C# Self-Contained EXE)
# Author: Mohamad Saad (maahmd@gmail.com)
# Usage after fresh Windows install:
#   irm "https://raw.githubusercontent.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/main/Install_Online.ps1" | iex

$Repo = "maahmd/Win11_PostFormat_Cleaner_v13_CS"

Write-Host ""
Write-Host "==============================================================" -ForegroundColor Cyan
Write-Host "  Win11 Post-Format Cleaner - Online Launcher (by Mohamad Saad)" -ForegroundColor Cyan
Write-Host "==============================================================" -ForegroundColor Cyan
Write-Host "  [1] Official Setup (Windows11_Cleaner_Setup_v*.exe)" -ForegroundColor Green
Write-Host "      Recommended - Arabic / English, installs to Program Files" -ForegroundColor Gray
Write-Host "  [2] Portable Edition (Windows11_Cleaner_Portable_v*.exe)" -ForegroundColor Yellow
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
$headers = @{ "User-Agent" = "Win11Cleaner-Bootstrap/14.2.0" }

function Invoke-WithRetry {
    param([scriptblock]$Action, [string]$Label, [int]$MaxAttempts = 10)
    for ($i = 1; $i -le $MaxAttempts; $i++) {
        try {
            return & $Action
        } catch {
            if ($i -ge $MaxAttempts) { throw }
            Write-Host "Temporary network error while $Label ($($_.Exception.Message)). Retrying ($i/$MaxAttempts) in 3s..." -ForegroundColor Yellow
            Start-Sleep -Seconds 3
        }
    }
}

Write-Host ""
Write-Host "Fetching latest GitHub Release from $Repo..." -ForegroundColor Cyan
$rel = Invoke-WithRetry -Label "fetching release metadata" -Action {
    Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -TimeoutSec 30 -ErrorAction Stop
}

if ($choice -eq "1") {
    $targetAsset = $rel.assets | Where-Object { $_.name -like "*Setup*.exe" } | Select-Object -First 1
    if (-not $targetAsset) {
        throw "Setup installer EXE was not found in release $($rel.tag_name)!"
    }
    $assetName = $targetAsset.name
    $destExe   = Join-Path $env:TEMP $assetName
} else {
    $targetAsset = $rel.assets | Where-Object { $_.name -like "*Portable*.exe" } | Select-Object -First 1
    if (-not $targetAsset) {
        $targetAsset = $rel.assets | Where-Object { $_.name -like "*.exe" -and $_.name -notlike "*Setup*" } | Select-Object -First 1
    }
    if (-not $targetAsset) {
        throw "Portable EXE was not found in release $($rel.tag_name)!"
    }
    $assetName  = $targetAsset.name
    $InstallDir = Join-Path $env:USERPROFILE "Desktop\Win11_PostFormat_Suite"
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    $destExe    = Join-Path $InstallDir "Win11Cleaner.exe"
}
$partExe = "$destExe.part"

$shaAsset = $rel.assets | Where-Object { $_.name -eq "SHA256SUMS.txt" } | Select-Object -First 1

$curlExe = Join-Path $env:SystemRoot "System32\curl.exe"
if (-not (Test-Path $curlExe)) {
    $curlCmd = Get-Command "curl.exe" -ErrorAction SilentlyContinue
    if ($curlCmd) { $curlExe = $curlCmd.Source }
}

$expectedSha = $null
if ($shaAsset) {
    $shaResp = Invoke-WithRetry -Label "fetching SHA256SUMS.txt" -Action {
        Invoke-WebRequest -Uri $shaAsset.browser_download_url -Headers $headers -TimeoutSec 30 -UseBasicParsing -ErrorAction Stop
    }
    $sums = if ($shaResp.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($shaResp.Content) } else { [string]$shaResp.Content }
    $escapedName = [regex]::Escape($assetName)
    foreach ($line in ($sums -split "`r?`n")) {
        if ($line -match "^\s*([0-9a-fA-F]{64})\s+\*?$escapedName\s*$") {
            $expectedSha = $matches[1].ToLowerInvariant()
            break
        }
    }
}

Write-Host "Downloading $assetName ($($rel.tag_name)) with automatic resume (never gives up on slow internet)..." -ForegroundColor Cyan
for ($integrityTry = 1; $integrityTry -le 2; $integrityTry++) {
    if (Test-Path $curlExe) {
        $attempt = 0
        while ($true) {
            $attempt++
            & $curlExe -L -C - --http1.1 --connect-timeout 30 --speed-limit 512 --speed-time 45 --progress-bar -A "Win11Cleaner-Bootstrap/14.2.0" -o $partExe $targetAsset.browser_download_url
            $code = $LASTEXITCODE
            if ($code -eq 0) { break }
            if ($code -eq 33) {
                Write-Host "Partial file reached end of server range; verifying checksum..." -ForegroundColor Cyan
                break
            }
            Write-Host "Connection dropped (code $code) - keeping downloaded progress and resuming in 4s (attempt #$attempt)..." -ForegroundColor Yellow
            Start-Sleep -Seconds 4
        }
    } else {
        $attempt = 0
        while ($true) {
            $attempt++
            try {
                Invoke-WebRequest -Uri $targetAsset.browser_download_url -Headers $headers -OutFile $partExe -UseBasicParsing -ErrorAction Stop
                break
            } catch {
                Write-Host "Connection dropped ($($_.Exception.Message)) - retrying in 4s (attempt #$attempt)..." -ForegroundColor Yellow
                Start-Sleep -Seconds 4
            }
        }
    }

    if ($expectedSha) {
        $actual = (Get-FileHash -LiteralPath $partExe -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -eq $expectedSha) {
            Write-Host "[OK] SHA-256 Verified: $($actual.Substring(0,16))..." -ForegroundColor Green
            break
        }
        Remove-Item -LiteralPath $partExe -Force -ErrorAction SilentlyContinue
        if ($integrityTry -eq 1) {
            Write-Host "Resumed file checksum mismatch - restarting a clean download automatically..." -ForegroundColor Yellow
            continue
        }
        throw "SHA-256 verification FAILED for $assetName! File removed for safety."
    }
    break
}

Move-Item -LiteralPath $partExe -Destination $destExe -Force
Unblock-File -LiteralPath $destExe -ErrorAction SilentlyContinue
Write-Host "Launching $assetName as Administrator..." -ForegroundColor Green
Start-Process -FilePath $destExe -Verb RunAs