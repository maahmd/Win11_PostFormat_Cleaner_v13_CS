using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class UpdaterService
{
    private static readonly HttpClient FastHttp = CreateClient(TimeSpan.FromSeconds(18));
    private static readonly HttpClient DownloadHttp = CreateClient(TimeSpan.FromMinutes(12));

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Win11Cleaner/{App.AppVersion}");
        return c;
    }

    public static string ComputeSha256Lower(string filePath)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    private static string ComputeNormalizedTextSha256(string content)
    {
        string normalized = content.Replace("\r\n", "\n").Trim();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    public static async Task<UpdateCheckResult> CheckUpdatesAsync(
        string localVersion, string repo, string branch, bool syncAppsDb, string localAppsDbPath, Action<string>? log)
    {
        var res = new UpdateCheckResult();
        if (string.IsNullOrWhiteSpace(repo) || repo.Contains("YOUR_USERNAME", StringComparison.OrdinalIgnoreCase))
        {
            log?.Invoke(L.T(
                "[تحديث أونلاين] لم يتم ربط مستودع GitHub بعد — أدخل اسم مستودعك في صفحة «البروفايل وGitHub».",
                "[Updater] GitHub repository is not configured yet — set it in Profile & GitHub."));
            return res;
        }

        // 1. Sync Data/apps_db.json directly from GitHub raw branch (CRLF/LF normalized)
        if (syncAppsDb)
        {
            try
            {
                string rawUrl = $"https://raw.githubusercontent.com/{repo}/{branch}/Data/apps_db.json";
                string remoteDb = await FastHttp.GetStringAsync(rawUrl);
                using var doc = JsonDocument.Parse(remoteDb);
                if (doc.RootElement.TryGetProperty("apps", out _))
                {
                    string remoteHash = ComputeNormalizedTextSha256(remoteDb);
                    string localHash = File.Exists(localAppsDbPath)
                        ? ComputeNormalizedTextSha256(await File.ReadAllTextAsync(localAppsDbPath, Encoding.UTF8))
                        : "";

                    if (remoteHash != localHash)
                    {
                        await File.WriteAllTextAsync(localAppsDbPath, remoteDb, new UTF8Encoding(false));
                        res.DbUpdated = true;
                        log?.Invoke(L.T(
                            "[تحديث أونلاين] تم تحديث قاعدة التطبيقات (apps_db.json) بنجاح!",
                            "[Updater] Apps database (apps_db.json) updated successfully!"));
                    }
                }
            }
            catch { }
        }

        // 2. Check GitHub Releases API for newer compiled Win11Cleaner.exe
        try
        {
            string apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";
            string json = await FastHttp.GetStringAsync(apiUrl);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? "") : "";
            string cleanRemote = tag.TrimStart('v', 'V');
            res.RemoteVersion = cleanRemote;
            res.ReleasePageUrl = root.TryGetProperty("html_url", out var hEl) ? (hEl.GetString() ?? "") : "";
            string rawBody = root.TryGetProperty("body", out var bEl) ? (bEl.GetString() ?? "") : "";
            res.FullChangelog = rawBody.Trim();
            res.Changelog = rawBody
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(line => !line.StartsWith('#') && !line.StartsWith('|') && !line.StartsWith("---")) ?? "";

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                string fallbackExe = "";
                foreach (var a in assets.EnumerateArray())
                {
                    string aName = a.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    string dl = a.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? "") : "";
                    if (aName.Equals("Win11Cleaner.exe", StringComparison.OrdinalIgnoreCase))
                        res.ExeDownloadUrl = dl;
                    else if (aName.Equals("Setup_Win11Cleaner.exe", StringComparison.OrdinalIgnoreCase)
                             || (aName.Contains("Setup", StringComparison.OrdinalIgnoreCase) && aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        res.SetupDownloadUrl = dl;
                    else if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(fallbackExe))
                        fallbackExe = dl;

                    if (aName.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        res.Sha256DownloadUrl = dl;
                }
                if (string.IsNullOrEmpty(res.ExeDownloadUrl))
                    res.ExeDownloadUrl = fallbackExe;
            }

            if (Version.TryParse(cleanRemote, out var vRemote) && Version.TryParse(localVersion, out var vLocal) && vRemote > vLocal)
            {
                res.HasAppUpdate = true;
                log?.Invoke(L.T(
                    $"[تحديث أونلاين] يتوفر إصدار جديد: v{cleanRemote} (الحالي: v{localVersion}).",
                    $"[Updater] New version available: v{cleanRemote} (current: v{localVersion})."));
            }
            else
            {
                log?.Invoke(L.T(
                    $"[تحديث أونلاين] التطبيق محدث لآخر إصدار (v{localVersion}).",
                    $"[Updater] You are on the latest version (v{localVersion})."));
            }
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T(
                $"[تحديث أونلاين] لم يُعثر على إصدار منشور بعد أو تعذّر الاتصال بـ GitHub ({ex.Message}).",
                $"[Updater] Could not reach GitHub Releases ({ex.Message})."));
        }

        return res;
    }

    private static string FormatTransferSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0) return "—";
        double mbps = bytesPerSec / (1024.0 * 1024.0);
        if (mbps >= 1.0) return $"{mbps:F2} MB/s";
        double kbps = bytesPerSec / 1024.0;
        return $"{kbps:F0} KB/s";
    }

    private static string FormatEta(double remainingSeconds)
    {
        if (remainingSeconds <= 0 || double.IsNaN(remainingSeconds) || double.IsInfinity(remainingSeconds)) return "";
        if (remainingSeconds < 60)
            return L.T($"المتبقي ~{Math.Max(1, (int)Math.Ceiling(remainingSeconds))}ث", $"~{Math.Max(1, (int)Math.Ceiling(remainingSeconds))}s left");
        int mins = (int)(remainingSeconds / 60);
        int secs = (int)(remainingSeconds % 60);
        return L.T($"المتبقي ~{mins}د {secs}ث", $"~{mins}m {secs}s left");
    }

    public static async Task<bool> DownloadAndApplySelfUpdateAsync(
        UpdateCheckResult info,
        Action<string>? log,
        Action<int, string, string?>? progress = null)
    {
        bool useSetup = RuntimePaths.IsInstalledMode && !string.IsNullOrWhiteSpace(info.SetupDownloadUrl);
        string downloadUrl = useSetup ? info.SetupDownloadUrl : info.ExeDownloadUrl;

        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            log?.Invoke(L.T(
                "[تنبيه] لا يوجد ملف تحديث مرفق في الإصدار الأخير على GitHub.",
                "[Warning] No update asset was found in the latest GitHub Release."));
            return false;
        }

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            log?.Invoke(L.T(
                "[تنبيه] التحديث الذاتي متاح عند التشغيل من ملف Win11Cleaner.exe المجمّع.",
                "[Warning] Self-update is available when running from the compiled Win11Cleaner.exe."));
            return false;
        }

        string filePrefix = useSetup ? "Setup_Win11Cleaner" : "Win11Cleaner";
        string tempFile = Path.Combine(Path.GetTempPath(), $"{filePrefix}_v{info.RemoteVersion}_{Guid.NewGuid():N}.exe");
        try
        {
            log?.Invoke(useSetup
                ? L.T($"جارٍ تنزيل مثبّت التحديث v{info.RemoteVersion} (Setup_Win11Cleaner.exe) من GitHub Releases...", $"Downloading installer update v{info.RemoteVersion} (Setup_Win11Cleaner.exe)...")
                : L.T($"جارٍ تنزيل الإصدار v{info.RemoteVersion} من GitHub Releases...", $"Downloading v{info.RemoteVersion} from GitHub Releases..."));
            progress?.Invoke(0, L.T($"بدء تنزيل الإصدار v{info.RemoteVersion}...", $"Starting download of v{info.RemoteVersion}..."), "0 KB/s");

            var totalSw = Stopwatch.StartNew();
            long totalDownloaded = 0;

            using (var resp = await DownloadHttp.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long? totalBytes = resp.Content.Headers.ContentLength;
                await using var netStream = await resp.Content.ReadAsStreamAsync();
                await using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                byte[] buffer = new byte[81920];
                long downloaded = 0;
                long windowBytes = 0;
                double smoothBytesPerSec = 0;
                var sampleSw = Stopwatch.StartNew();
                int lastReportedPct = -1;
                int read;

                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read));
                    downloaded += read;
                    windowBytes += read;

                    double elapsedMs = sampleSw.Elapsed.TotalMilliseconds;
                    int rawPct = totalBytes is > 0
                        ? (int)Math.Clamp((downloaded * 100L) / totalBytes.Value, 0, 100)
                        : -1;

                    bool shouldEmit = elapsedMs >= 220 || (rawPct >= 0 && rawPct != lastReportedPct && elapsedMs >= 80) || (totalBytes is > 0 && downloaded >= totalBytes.Value);
                    if (!shouldEmit) continue;

                    if (elapsedMs >= 50)
                    {
                        double instantSpeed = windowBytes / (elapsedMs / 1000.0);
                        smoothBytesPerSec = smoothBytesPerSec <= 0
                            ? instantSpeed
                            : (smoothBytesPerSec * 0.65) + (instantSpeed * 0.35);
                        windowBytes = 0;
                        sampleSw.Restart();
                    }

                    double effectiveSpeed = smoothBytesPerSec > 0
                        ? smoothBytesPerSec
                        : (totalSw.Elapsed.TotalSeconds > 0.05 ? downloaded / totalSw.Elapsed.TotalSeconds : 0);

                    string speedStr = FormatTransferSpeed(effectiveSpeed);
                    double mbDone = downloaded / (1024.0 * 1024.0);

                    if (totalBytes is > 0)
                    {
                        lastReportedPct = rawPct;
                        double mbTotal = totalBytes.Value / (1024.0 * 1024.0);
                        string etaStr = effectiveSpeed > 1024 && downloaded < totalBytes.Value
                            ? FormatEta((totalBytes.Value - downloaded) / effectiveSpeed)
                            : "";
                        string etaPart = string.IsNullOrEmpty(etaStr) ? "" : $"  •  {etaStr}";
                        string metricsLtr = $"\u2066{mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)\u2069";
                        string speedLtr = $"\u2066{speedStr}\u2069";
                        string statusMsg = L.T(
                            $"⬇️ جارٍ التنزيل: {metricsLtr}  •  السرعة: {speedLtr}{etaPart}",
                            $"⬇️ Downloading: {mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)  •  Speed: {speedStr}{etaPart}");
                        progress?.Invoke(rawPct, statusMsg, speedStr);
                    }
                    else
                    {
                        string statusMsg = L.T(
                            $"⬇️ جارٍ التنزيل: \u2066{mbDone:F1} MB\u2069  •  السرعة: \u2066{speedStr}\u2069",
                            $"⬇️ Downloading: {mbDone:F1} MB  •  Speed: {speedStr}");
                        progress?.Invoke(50, statusMsg, speedStr);
                    }
                }
                totalDownloaded = downloaded;
            }

            totalSw.Stop();
            double avgSpeed = totalSw.Elapsed.TotalSeconds > 0.05 ? totalDownloaded / totalSw.Elapsed.TotalSeconds : 0;
            log?.Invoke(L.T(
                $"[تم التنزيل] اكتمل تحميل \u2066{totalDownloaded / (1024.0 * 1024.0):F2} MB\u2069 في \u2066{totalSw.Elapsed.TotalSeconds:F1}s\u2069 — متوسط السرعة: \u2066{FormatTransferSpeed(avgSpeed)}\u2069.",
                $"[Downloaded] Finished {totalDownloaded / (1024.0 * 1024.0):F2} MB in {totalSw.Elapsed.TotalSeconds:F1}s — avg speed: {FormatTransferSpeed(avgSpeed)}."));

            if (!string.IsNullOrWhiteSpace(info.Sha256DownloadUrl))
            {
                progress?.Invoke(100, L.T("اكتمل التنزيل (100%) — جارٍ التحقق من البصمة الأمنية SHA-256...", "Download 100% — Verifying SHA-256 checksum..."), null);
                log?.Invoke(L.T("جارٍ التحقق من بصمة SHA-256 للملف المحمّل...", "Verifying SHA-256 checksum of downloaded file..."));
                string sums = await FastHttp.GetStringAsync(info.Sha256DownloadUrl);
                string actualSha = ComputeSha256Lower(tempFile);
                if (!sums.Contains(actualSha, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(tempFile); } catch { }
                    log?.Invoke(L.T("[خطأ أمني] فشل التحقق من بصمة SHA-256! تم إلغاء التحديث وحذف الملف.", "[Security Error] SHA-256 verification failed! Update canceled and file deleted."));
                    return false;
                }
                log?.Invoke(L.T($"[تم] تطابقت بصمة SHA-256 بنجاح ({actualSha[..12]}...).", $"[OK] SHA-256 verified ({actualSha[..12]}...)."));
            }

            int pid = Environment.ProcessId;
            string escTemp = tempFile.Replace("'", "''");
            string escTarget = currentExe.Replace("'", "''");

            if (useSetup)
            {
                progress?.Invoke(100, L.T("اكتمل التنزيل والتحقق (100%)! جارٍ تشغيل المثبّت الصامت وإعادة التشغيل...", "Download & SHA-256 verified (100%)! Running silent installer..."), null);
                string runPs1 = Path.Combine(Path.GetTempPath(), $"Win11Cleaner_RunSetupUpdate_{pid}.ps1");
                string setupScript = $@"
$ErrorActionPreference = 'SilentlyContinue'
$setup = '{escTemp}'
$dst = '{escTarget}'
Wait-Process -Id {pid} -Timeout 30 -ErrorAction SilentlyContinue
Unblock-File -LiteralPath $setup -ErrorAction SilentlyContinue
Start-Process -FilePath $setup -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS' -Wait
Remove-Item -LiteralPath $setup -Force -ErrorAction SilentlyContinue
Start-Process -FilePath $dst
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
";
                await File.WriteAllTextAsync(runPs1, setupScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{runPs1}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                return true;
            }

            progress?.Invoke(100, L.T("اكتمل التنزيل والتحقق (100%)! جارٍ استبدال النسخة وإعادة التشغيل...", "Download & SHA-256 verified (100%)! Swapping binary and restarting..."), null);

            // UTF-8 (with BOM for PowerShell 5.1 Arabic path compatibility) cross-drive safe swapper
            string swapPs1 = Path.Combine(Path.GetTempPath(), $"Win11Cleaner_SwapUpdate_{pid}.ps1");

            string psScript = $@"
$ErrorActionPreference = 'SilentlyContinue'
$src = '{escTemp}'
$dst = '{escTarget}'
Wait-Process -Id {pid} -Timeout 30 -ErrorAction SilentlyContinue
Unblock-File -LiteralPath $src -ErrorAction SilentlyContinue
$copied = $false
for ($i = 0; $i -lt 20; $i++) {{
    try {{
        Copy-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop
        $copied = $true
        break
    }} catch {{
        Start-Sleep -Milliseconds 500
    }}
}}
if ($copied) {{
    Remove-Item -LiteralPath $src -Force -ErrorAction SilentlyContinue
    Unblock-File -LiteralPath $dst -ErrorAction SilentlyContinue
}}
Start-Process -FilePath $dst
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
";

            await File.WriteAllTextAsync(swapPs1, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{swapPs1}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            log?.Invoke($"[خطأ] فشل تنزيل التحديث: {ex.Message}");
            return false;
        }
    }
}
