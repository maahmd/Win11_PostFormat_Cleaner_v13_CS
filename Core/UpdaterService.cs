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

    public static async Task<bool> DownloadAndApplySelfUpdateAsync(
        UpdateCheckResult info,
        Action<string>? log,
        Action<int, string>? progress = null)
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
            progress?.Invoke(2, L.T($"بدء تنزيل الإصدار v{info.RemoteVersion}...", $"Starting download of v{info.RemoteVersion}..."));

            using (var resp = await DownloadHttp.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long? totalBytes = resp.Content.Headers.ContentLength;
                await using var netStream = await resp.Content.ReadAsStreamAsync();
                await using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int lastReportedPct = -1;
                int read;
                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read));
                    downloaded += read;

                    if (totalBytes is > 0)
                    {
                        int pct = (int)Math.Clamp((downloaded * 90L) / totalBytes.Value, 2, 92);
                        if (pct != lastReportedPct)
                        {
                            lastReportedPct = pct;
                            double mbDone = downloaded / (1024.0 * 1024.0);
                            double mbTotal = totalBytes.Value / (1024.0 * 1024.0);
                            int rawPct = (int)((downloaded * 100L) / totalBytes.Value);
                            progress?.Invoke(pct, L.T($"جارٍ التنزيل: {mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)", $"Downloading: {mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)"));
                        }
                    }
                    else
                    {
                        double mbDone = downloaded / (1024.0 * 1024.0);
                        progress?.Invoke(50, L.T($"جارٍ التنزيل: {mbDone:F1} MB...", $"Downloading: {mbDone:F1} MB..."));
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(info.Sha256DownloadUrl))
            {
                progress?.Invoke(95, L.T("جارٍ التحقق من البصمة الأمنية SHA-256...", "Verifying SHA-256 checksum..."));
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
                progress?.Invoke(100, L.T("اكتمل التنزيل! جارٍ تشغيل المثبّت الصامت وإعادة التشغيل...", "Download complete! Running silent installer and restarting..."));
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

            progress?.Invoke(100, L.T("اكتمل التنزيل! جارٍ استبدال النسخة وإعادة التشغيل...", "Download complete! Swapping binary and restarting..."));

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
