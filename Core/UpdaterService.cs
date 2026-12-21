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
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Win11Cleaner/13.0");
        return c;
    }

    public static string ComputeSha256Lower(string filePath)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    public static async Task<UpdateCheckResult> CheckUpdatesAsync(
        string localVersion, string repo, string branch, bool syncAppsDb, string localAppsDbPath, Action<string>? log)
    {
        var res = new UpdateCheckResult();
        if (string.IsNullOrWhiteSpace(repo) || repo.Contains("YOUR_USERNAME", StringComparison.OrdinalIgnoreCase))
        {
            log?.Invoke("[تحديث أونلاين] لم يتم ربط مستودع GitHub بعد — أدخل اسم مستودعك في صفحة «البروفايل وGitHub».");
            return res;
        }

        // 1. Sync Data/apps_db.json directly from GitHub raw branch
        if (syncAppsDb)
        {
            try
            {
                string rawUrl = $"https://raw.githubusercontent.com/{repo}/{branch}/Data/apps_db.json";
                string remoteDb = await Http.GetStringAsync(rawUrl);
                using var doc = JsonDocument.Parse(remoteDb);
                if (doc.RootElement.TryGetProperty("apps", out _))
                {
                    string remoteHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(remoteDb))).ToLowerInvariant();
                    string localHash = File.Exists(localAppsDbPath) ? ComputeSha256Lower(localAppsDbPath) : "";
                    if (remoteHash != localHash)
                    {
                        File.WriteAllText(localAppsDbPath, remoteDb, new UTF8Encoding(false));
                        res.DbUpdated = true;
                        log?.Invoke("[تحديث أونلاين] تم تحديث قاعدة التطبيقات (apps_db.json) بنجاح!");
                    }
                }
            }
            catch { }
        }

        // 2. Check GitHub Releases API for newer compiled Win11Cleaner.exe
        try
        {
            string apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";
            string json = await Http.GetStringAsync(apiUrl);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? "") : "";
            string cleanRemote = tag.TrimStart('v', 'V');
            res.RemoteVersion = cleanRemote;
            res.ReleasePageUrl = root.TryGetProperty("html_url", out var hEl) ? (hEl.GetString() ?? "") : "";
            res.Changelog = root.TryGetProperty("body", out var bEl) ? (bEl.GetString() ?? "").Split('\n').FirstOrDefault()?.Trim() ?? "" : "";

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    string aName = a.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    string dl = a.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? "") : "";
                    if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) res.ExeDownloadUrl = dl;
                    if (aName.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) res.Sha256DownloadUrl = dl;
                }
            }

            if (Version.TryParse(cleanRemote, out var vRemote) && Version.TryParse(localVersion, out var vLocal) && vRemote > vLocal)
            {
                res.HasAppUpdate = true;
                log?.Invoke($"[تحديث أونلاين] يتوفر إصدار جديد: v{cleanRemote} (الحالي: v{localVersion}).");
            }
            else
            {
                log?.Invoke($"[تحديث أونلاين] التطبيق محدث لآخر إصدار (v{localVersion}).");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[تحديث أونلاين] لم يُعثر على إصدار منشور بعد أو تعذّر الاتصال بـ GitHub ({ex.Message}).");
        }

        return res;
    }

    public static async Task<bool> DownloadAndApplySelfUpdateAsync(UpdateCheckResult info, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(info.ExeDownloadUrl))
        {
            log?.Invoke("[تنبيه] لا يوجد ملف Win11Cleaner.exe مرفق في الإصدار الأخير على GitHub.");
            return false;
        }

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            log?.Invoke("[تنبيه] التحديث الذاتي متاح عند التشغيل من ملف Win11Cleaner.exe المجمّع.");
            return false;
        }

        string tempExe = Path.Combine(Path.GetTempPath(), $"Win11Cleaner_v{info.RemoteVersion}.exe");
        try
        {
            log?.Invoke($"جارٍ تنزيل الإصدار v{info.RemoteVersion} من GitHub Releases...");
            byte[] exeBytes = await Http.GetByteArrayAsync(info.ExeDownloadUrl);
            await File.WriteAllBytesAsync(tempExe, exeBytes);

            if (!string.IsNullOrWhiteSpace(info.Sha256DownloadUrl))
            {
                log?.Invoke("جارٍ التحقق من بصمة SHA-256 للملف المحمّل...");
                string sums = await Http.GetStringAsync(info.Sha256DownloadUrl);
                string actualSha = ComputeSha256Lower(tempExe);
                if (!sums.Contains(actualSha, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tempExe);
                    log?.Invoke("[خطأ أمني] فشل التحقق من بصمة SHA-256! تم إلغاء التحديث وحذف الملف.");
                    return false;
                }
                log?.Invoke($"[تم] تطابقت بصمة SHA-256 بنجاح ({actualSha[..12]}...).");
            }

            // Create self-replacing cmd script that waits for current PID to exit, swaps exe, and relaunches
            string swapBat = Path.Combine(Path.GetTempPath(), "Win11Cleaner_SwapUpdate.bat");
            int pid = Environment.ProcessId;
            string script =
                "@echo off\r\n" +
                ":waitloop\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>NUL | find /I \"{pid}\" >NUL\r\n" +
                "if %ERRORLEVEL%==0 (timeout /t 1 /nobreak >NUL & goto waitloop)\r\n" +
                $"move /Y \"{tempExe}\" \"{currentExe}\" >NUL\r\n" +
                $"start \"\" \"{currentExe}\"\r\n" +
                "del \"%~f0\"\r\n";

            File.WriteAllText(swapBat, script, Encoding.ASCII);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{swapBat}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[خطأ] فشل تنزيل التحديث: {ex.Message}");
            return false;
        }
    }
}
