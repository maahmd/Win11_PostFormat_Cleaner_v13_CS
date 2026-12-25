# Install_Online.ps1 - One-Liner Bootstrapper for Win11Cleaner v13.2.0 (C# Self-Contained EXE)
# Author: Mohamad Saad (maahmd@gmail.com)
# Usage after fresh Windows install:
#   irm "https://raw.githubusercontent.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/main/Install_Online.ps1" | iex

$Repo       = "maahmd/Win11_PostFormat_Cleaner_v13_CS"
$InstallDir = "$env:USERPROFILE\Desktop\Win11_PostFormat_Suite"

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'
$headers = @{ "User-Agent" = "Win11Cleaner-Bootstrap/13.2.0" }

Write-Host "Fetching latest GitHub Release from $Repo..." -ForegroundColor Cyan
$rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -ErrorAction Stop

$exeAsset = $rel.assets | Where-Object { $_.name -eq "Win11Cleaner.exe" } | Select-Object -First 1
$shaAsset = $rel.assets | Where-Object { $_.name -eq "SHA256SUMS.txt" } | Select-Object -First 1
if (-not $exeAsset) { throw "Win11Cleaner.exe was not found in release $($rel.tag_name)!" }

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
$destExe = Join-Path $InstallDir "Win11Cleaner.exe"

Write-Host "Downloading Win11Cleaner $($rel.tag_name)..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $exeAsset.browser_download_url -OutFile $destExe -UseBasicParsing -ErrorAction Stop

if ($shaAsset) {
    $shaResp = Invoke-WebRequest -Uri $shaAsset.browser_download_url -UseBasicParsing -ErrorAction Stop
    $sums = if ($shaResp.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($shaResp.Content) } else { [string]$shaResp.Content }
    $actual = (Get-FileHash -LiteralPath $destExe -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($sums -notmatch $actual) {
        Remove-Item -LiteralPath $destExe -Force -ErrorAction SilentlyContinue
        throw "SHA-256 verification FAILED! File removed for safety."
    }
    Write-Host "[OK] SHA-256 Verified: $($actual.Substring(0,16))..." -ForegroundColor Green
}

Unblock-File -LiteralPath $destExe -ErrorAction SilentlyContinue
Write-Host "Launching Win11Cleaner.exe..." -ForegroundColor Green
Start-Process -FilePath $destExe -Verb RunAs