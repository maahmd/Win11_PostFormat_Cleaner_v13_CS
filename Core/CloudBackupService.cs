using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// Dated Local &amp; Cloud Backup + Direct Cloud Restore Service (NO Gmail / Email!).
/// Supports 3 independent channels simultaneously (all credentials encrypted locally via Windows DPAPI):
///   1. Google Drive Direct REST API v3 (OAuth 2.0 PKCE loopback, narrow drive.file scope — no Drive Desktop required)
///   2. GitHub Private Gist Vault (free, secret, never expires, auto-discovers vault after Windows format)
///   3. Local Dated Snapshots (Backups\Snapshots\) + optional Custom Mirror Folder (secondary drive / USB / synced folder)
/// </summary>
public static class CloudBackupService
{
    public const string BackupTaskFolder = @"\Win11Cleaner\";
    public const string BackupTaskName = "ScheduledCloudBackup";
    public const string BackupFullTaskName = BackupTaskFolder + BackupTaskName;
    public const string BackupCliArgument = "--scheduled-backup";

    private const string DriveBackupFolderName = "Win11Cleaner_Backups";
    private const string GistIndexFileName = "win11cleaner_vault_index.json";
    private const string GistLatestUbundleName = "latest_apps.ubundle";
    private const string GistLatestProfileName = "latest_profile.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    static CloudBackupService()
    {
        Http.DefaultRequestHeaders.UserAgent.Clear();
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinMax/{App.AppVersion}");
    }

    // ==================== ARCHIVE CREATION & READING ====================

    public static async Task<(string ZipPath, CloudBackupManifest Manifest, UbundleDocument Ubundle)> CreateBackupArchiveAsync(
        AppSettings settings,
        UserProfileModel profile,
        IReadOnlyList<ManagedPackageItem>? preScannedPackages,
        Action<string>? log)
    {
        Directory.CreateDirectory(RuntimePaths.SnapshotsDir);

        var packages = preScannedPackages?.ToList();
        if (packages == null || packages.Count == 0)
            packages = await PackageManagerService.ScanInstalledAndUpdatesAsync(log, saveLatestUbundle: true);

        var ignoredIds = PackageManagerService.LoadLocalIgnoredIds();
        var ubundle = PackageManagerService.BuildUbundleFromInstalled(packages, ignoredIds);
        PackageManagerService.SaveUbundleToFile(RuntimePaths.LatestUbundlePath, ubundle);

        var now = DateTime.Now;
        var manifest = new CloudBackupManifest
        {
            BackupId = Guid.NewGuid().ToString("N"),
            SchemaVersion = "14.0",
            AppVersion = App.AppVersion,
            CreatedAtUtc = DateTime.UtcNow.ToString("O"),
            CreatedAtLocal = now.ToString("yyyy-MM-dd HH:mm:ss"),
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            OsVersion = Environment.OSVersion.VersionString,
            PackagesCount = ubundle.packages.Count,
            TweaksCount = profile.SystemTweaks?.Count ?? 0,
            AppxRemovedCount = profile.RemoveAppxIds?.Count ?? 0,
            PinnedCount = ignoredIds.Count
        };

        string safePc = SanitizeFileName(Environment.MachineName);
        string zipName = $"WinMax_Backup_{now:yyyy-MM-dd_HH-mm-ss}_{safePc}.zip";
        string zipPath = Path.Combine(RuntimePaths.SnapshotsDir, zipName);

        // Build clean portable settings snapshot (zero secrets exist in AppSettings; clear machine-local Drive folder cache ID)
        var portableJson = JsonSerializer.Serialize(settings, JsonOpts);
        var portableSettings = JsonSerializer.Deserialize<AppSettings>(portableJson, JsonOpts) ?? new AppSettings();
        if (portableSettings.CloudBackup != null)
            portableSettings.CloudBackup.GoogleDriveFolderId = "";

        // Build official WinGet JSON alongside UniGetUI .ubundle
        string tempWgJson = Path.Combine(Path.GetTempPath(), $"w11c_wg_{Guid.NewGuid():N}.json");
        PackageManagerService.ExportBundleFile(tempWgJson, packages, ignoredIds);
        string wingetExportContent = await File.ReadAllTextAsync(tempWgJson, Encoding.UTF8);
        try { File.Delete(tempWgJson); } catch { }

        using (var fs = File.Create(zipPath))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(zip, "backup_manifest.json", JsonSerializer.Serialize(manifest, JsonOpts));
            WriteZipEntry(zip, "apps.ubundle", JsonSerializer.Serialize(ubundle, JsonOpts));
            WriteZipEntry(zip, "winget_export.json", wingetExportContent);
            WriteZipEntry(zip, "pinned_ignored_apps.json", JsonSerializer.Serialize(ignoredIds.OrderBy(x => x).ToList(), JsonOpts));
            WriteZipEntry(zip, "profile.json", JsonSerializer.Serialize(profile, JsonOpts));
            WriteZipEntry(zip, "settings_portable.json", JsonSerializer.Serialize(portableSettings, JsonOpts));
        }

        int maxKeep = Math.Clamp(settings.CloudBackup?.MaxBackupsToKeep ?? 10, 3, 50);
        PruneLocalSnapshotsForMachine(RuntimePaths.SnapshotsDir, safePc, maxKeep);

        // Mirror to per-device subfolder inside custom local folder (secondary drive / USB / Drive Desktop) if enabled
        if (settings.CloudBackup?.EnableCustomLocalMirror == true &&
            !string.IsNullOrWhiteSpace(settings.CloudBackup.CustomLocalMirrorDir))
        {
            try
            {
                string pcMirrorDir = Path.Combine(settings.CloudBackup.CustomLocalMirrorDir, safePc);
                Directory.CreateDirectory(pcMirrorDir);
                string mirrorZip = Path.Combine(pcMirrorDir, zipName);
                File.Copy(zipPath, mirrorZip, overwrite: true);
                File.Copy(RuntimePaths.LatestUbundlePath, Path.Combine(pcMirrorDir, "latest_apps.ubundle"), overwrite: true);
                PruneLocalSnapshotsForMachine(pcMirrorDir, safePc, maxKeep);
                log?.Invoke(L.T($"[نسخة محلية مخصصة] تم الحفظ في مجلد الجهاز: {mirrorZip}", $"[Custom Mirror] Saved to device folder: {mirrorZip}"));
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T($"[تنبيه] تعذّر النسخ إلى المجلد المخصص: {ex.Message}", $"[Notice] Custom mirror copy failed: {ex.Message}"));
            }
        }

        log?.Invoke(L.T(
            $"[تم] تم إنشاء حزمة النسخة الاحتياطية المؤرّخة: {zipName} ({manifest.PackagesCount} برنامج، {manifest.TweaksCount} تعديل).",
            $"[Done] Created dated backup archive: {zipName} ({manifest.PackagesCount} apps, {manifest.TweaksCount} tweaks)."));
        return (zipPath, manifest, ubundle);
    }

    public static BackupArchivePayload? ReadBackupArchive(string zipPath)
    {
        if (!File.Exists(zipPath)) return null;
        try
        {
            // Also accept raw .ubundle files dropped into restore!
            if (zipPath.EndsWith(".ubundle", StringComparison.OrdinalIgnoreCase))
            {
                var doc = PackageManagerService.ImportBundleFile(zipPath);
                return new BackupArchivePayload
                {
                    Manifest = new CloudBackupManifest
                    {
                        CreatedAtLocal = File.GetLastWriteTime(zipPath).ToString("yyyy-MM-dd HH:mm:ss"),
                        MachineName = "UBundle File",
                        PackagesCount = doc.packages.Count
                    },
                    Ubundle = doc
                };
            }

            using var zip = ZipFile.OpenRead(zipPath);
            var payload = new BackupArchivePayload();

            string? mJson = ReadZipEntry(zip, "backup_manifest.json");
            if (!string.IsNullOrWhiteSpace(mJson))
                payload.Manifest = JsonSerializer.Deserialize<CloudBackupManifest>(mJson, JsonOpts) ?? new();

            string? uJson = ReadZipEntry(zip, "apps.ubundle");
            if (!string.IsNullOrWhiteSpace(uJson))
                payload.Ubundle = PackageManagerService.ImportBundleJson(uJson);

            string? pinJson = ReadZipEntry(zip, "pinned_ignored_apps.json");
            if (!string.IsNullOrWhiteSpace(pinJson))
                payload.PinnedOrIgnoredIds = JsonSerializer.Deserialize<List<string>>(pinJson, JsonOpts) ?? new();

            string? profJson = ReadZipEntry(zip, "profile.json");
            if (!string.IsNullOrWhiteSpace(profJson))
                payload.Profile = JsonSerializer.Deserialize<UserProfileModel>(profJson, JsonOpts) ?? new();

            string? setJson = ReadZipEntry(zip, "settings_portable.json");
            if (!string.IsNullOrWhiteSpace(setJson))
                payload.PortableSettings = JsonSerializer.Deserialize<AppSettings>(setJson, JsonOpts) ?? new();

            return payload;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteZipEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        sw.Write(content);
    }

    private static string? ReadZipEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry == null) return null;
        using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static bool IsBackupZipName(string fileName) =>
        fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
        (fileName.StartsWith("WinMax_Backup_", StringComparison.OrdinalIgnoreCase) ||
         fileName.StartsWith("Win11Cleaner_Backup_", StringComparison.OrdinalIgnoreCase));

    private static void PruneLocalSnapshotsForMachine(string dir, string safePc, int maxKeep)
    {
        try
        {
            string suffix = $"_{safePc}.zip";
            var files = Directory.GetFiles(dir, "*.zip")
                .Select(p => new FileInfo(p))
                .Where(f => IsBackupZipName(f.Name) && f.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(maxKeep)
                .ToList();
            foreach (var f in files)
            {
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }

    // ==================== CHANNEL 1: GOOGLE DRIVE DIRECT API (drive.file PKCE) ====================

    public static bool IsGoogleDriveConnected(CloudBackupSettings s) =>
        DpapiSecretStore.HasSecret(DpapiSecretStore.KeyGoogleClientId) &&
        DpapiSecretStore.HasSecret(DpapiSecretStore.KeyGoogleRefreshToken);

    public static async Task<(bool Ok, string Email, string Error)> ConnectGoogleDriveInteractiveAsync(
        string clientId,
        string clientSecret,
        Action<string>? log,
        CancellationToken ct = default)
    {
        clientId = (clientId ?? "").Trim();
        clientSecret = (clientSecret ?? "").Trim();

        if (string.IsNullOrWhiteSpace(clientId))
            return (false, "", L.T("أدخل Client ID الخاص بك أولاً (راجع دليل الإعداد).", "Enter your Google OAuth Client ID first (see Setup Guide)."));

        DpapiSecretStore.SetSecret(DpapiSecretStore.KeyGoogleClientId, clientId);
        if (!string.IsNullOrWhiteSpace(clientSecret))
            DpapiSecretStore.SetSecret(DpapiSecretStore.KeyGoogleClientSecret, clientSecret);

        string savedSecret = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGoogleClientSecret);

        // PKCE verifier + S256 challenge
        string codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        string codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        string state = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

        // TcpListener avoids HttpListener URLACL issues on Windows!
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string redirectUri = $"http://127.0.0.1:{port}/";

        try
        {
            string scope = Uri.EscapeDataString("https://www.googleapis.com/auth/drive.file openid email");
            string authUrl =
                "https://accounts.google.com/o/oauth2/v2/auth" +
                $"?client_id={Uri.EscapeDataString(clientId)}" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                "&response_type=code" +
                $"&scope={scope}" +
                "&access_type=offline&prompt=consent" +
                $"&code_challenge={codeChallenge}&code_challenge_method=S256" +
                $"&state={state}";

            log?.Invoke(L.T("تم فتح المتصفح لتسجيل الدخول إلى حساب Google Drive (صلاحية drive.file الآمنة فقط)...",
                            "Opening browser to authorize Google Drive (narrow drive.file scope only)..."));
            ProcessHelper.LaunchDetached(authUrl);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

            Dictionary<string, string> qMap = new(StringComparer.OrdinalIgnoreCase);
            bool valid = false;
            string? code = null;

            while (!timeoutCts.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(timeoutCts.Token);
                using var stream = client.GetStream();
                byte[] reqBuf = new byte[4096];
                int bytesRead = await stream.ReadAsync(reqBuf, 0, reqBuf.Length, timeoutCts.Token);
                if (bytesRead <= 0) continue; // Ignore empty browser TCP preconnect socket

                string requestLine = Encoding.ASCII.GetString(reqBuf, 0, bytesRead).Split('\n').FirstOrDefault() ?? "";
                var parts = requestLine.Split(' ');
                string rawTarget = parts.Length >= 2 ? parts[1] : "";
                if (rawTarget.StartsWith("/favicon.ico", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] favResp = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(favResp, 0, favResp.Length, timeoutCts.Token);
                    continue;
                }

                int qIdx = rawTarget.IndexOf('?');
                string query = qIdx >= 0 ? rawTarget[(qIdx + 1)..] : "";
                qMap = ParseQueryString(query);
                if (!qMap.ContainsKey("code") && !qMap.ContainsKey("error"))
                    continue;

                valid = qMap.TryGetValue("code", out code) &&
                        !string.IsNullOrWhiteSpace(code) &&
                        qMap.TryGetValue("state", out string? retState) &&
                        retState == state;

                string html = valid
                    ? "<!doctype html><html><head><meta charset='utf-8'><title>Win11Cleaner</title></head><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px;background:#0f172a;color:#f8fafc;'><h2>✅ تم ربط Google Drive بنجاح!</h2><p>Google Drive connected successfully. You can close this tab and return to Win11Cleaner.</p></body></html>"
                    : "<!doctype html><html><head><meta charset='utf-8'><title>Win11Cleaner</title></head><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px;background:#0f172a;color:#fca5a5;'><h2>⚠️ تعذّر إكمال الربط</h2><p>Authorization cancelled or failed. Please return to Win11Cleaner and retry.</p></body></html>";
                byte[] htmlBytes = Encoding.UTF8.GetBytes(html);
                string httpResp = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {htmlBytes.Length}\r\nConnection: close\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(httpResp);
                await stream.WriteAsync(headerBytes, 0, headerBytes.Length, timeoutCts.Token);
                await stream.WriteAsync(htmlBytes, 0, htmlBytes.Length, timeoutCts.Token);
                break;
            }

            if (!valid)
                return (false, "", L.T("تم إلغاء تسجيل الدخول أو رفضه.", "Sign-in was cancelled or denied."));

            // Exchange code for access + refresh tokens
            var form = new Dictionary<string, string>
            {
                ["code"] = code!,
                ["client_id"] = clientId,
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = codeVerifier
            };
            if (!string.IsNullOrWhiteSpace(savedSecret))
                form["client_secret"] = savedSecret;

            using var tokResp = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), timeoutCts.Token);
            string tokBody = await tokResp.Content.ReadAsStringAsync(timeoutCts.Token);
            if (!tokResp.IsSuccessStatusCode)
                return (false, "", $"Token error ({(int)tokResp.StatusCode}): {tokBody}");

            var tokJson = JsonNode.Parse(tokBody);
            string accessToken = tokJson?["access_token"]?.ToString() ?? "";
            string refreshToken = tokJson?["refresh_token"]?.ToString() ?? "";

            if (!string.IsNullOrWhiteSpace(refreshToken))
                DpapiSecretStore.SetSecret(DpapiSecretStore.KeyGoogleRefreshToken, refreshToken);

            string email = "";
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                try
                {
                    using var uiReq = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
                    uiReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    using var uiResp = await Http.SendAsync(uiReq, timeoutCts.Token);
                    if (uiResp.IsSuccessStatusCode)
                    {
                        var uiNode = JsonNode.Parse(await uiResp.Content.ReadAsStringAsync(timeoutCts.Token));
                        email = uiNode?["email"]?.ToString() ?? "";
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(refreshToken))
                return (false, email, L.T("لم يُرجع جوجل refresh_token — جرّب إزالة صلاحية التطبيق من حسابك وإعادة الربط.",
                                          "Google did not return a refresh_token — revoke prior consent and try again."));

            log?.Invoke(L.T($"[Google Drive] تم الربط بنجاح مع: {(string.IsNullOrEmpty(email) ? "حسابك" : email)} (مشفّر محلياً بـ DPAPI).",
                            $"[Google Drive] Connected to {(string.IsNullOrEmpty(email) ? "your account" : email)} (stored with DPAPI)."));
            return (true, email, "");
        }
        catch (OperationCanceledException)
        {
            return (false, "", L.T("انتهت مهلة انتظار تسجيل الدخول في المتصفح.", "Timed out waiting for browser authorization."));
        }
        catch (Exception ex)
        {
            return (false, "", ex.Message);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string?> GetGoogleAccessTokenAsync(Action<string>? log)
    {
        string clientId = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGoogleClientId);
        string clientSecret = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGoogleClientSecret);
        string refreshToken = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGoogleRefreshToken);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(refreshToken))
            return null;

        try
        {
            var form = new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["refresh_token"] = refreshToken,
                ["grant_type"] = "refresh_token"
            };
            if (!string.IsNullOrWhiteSpace(clientSecret))
                form["client_secret"] = clientSecret;

            using var resp = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form));
            string body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                log?.Invoke(L.T($"[Google Drive] انتهت صلاحية الجلسة أو يلزم إعادة الربط: {(int)resp.StatusCode}",
                                $"[Google Drive] Token refresh failed ({(int)resp.StatusCode}) — please reconnect."));
                return null;
            }
            return JsonNode.Parse(body)?["access_token"]?.ToString();
        }
        catch (Exception ex)
        {
            log?.Invoke($"[Google Drive] {ex.Message}");
            return null;
        }
    }

    private static async Task<string?> EnsureDriveFolderAsync(string accessToken, CloudBackupSettings settings)
    {
        // Search for existing Win11Cleaner_Backups folder (works after format too!)
        string q = Uri.EscapeDataString($"mimeType='application/vnd.google-apps.folder' and name='{DriveBackupFolderName}' and trashed=false");
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files?q={q}&fields=files(id,name)&pageSize=5"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var resp = await Http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var arr = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["files"] as JsonArray;
                string? existingId = arr?.FirstOrDefault()?["id"]?.ToString();
                if (!string.IsNullOrWhiteSpace(existingId))
                {
                    settings.GoogleDriveFolderId = existingId;
                    return existingId;
                }
            }
        }

        // Create folder
        var meta = new JsonObject
        {
            ["name"] = DriveBackupFolderName,
            ["mimeType"] = "application/vnd.google-apps.folder"
        };
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files")
        {
            Content = new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json")
        };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var createResp = await Http.SendAsync(createReq);
        if (!createResp.IsSuccessStatusCode) return null;
        string? newId = JsonNode.Parse(await createResp.Content.ReadAsStringAsync())?["id"]?.ToString();
        if (!string.IsNullOrWhiteSpace(newId))
            settings.GoogleDriveFolderId = newId;
        return newId;
    }

    private static async Task<string?> EnsureDriveChildFolderAsync(string accessToken, string parentFolderId, string folderName)
    {
        string safeName = folderName.Replace("'", "\'");
        string q = Uri.EscapeDataString($"mimeType='application/vnd.google-apps.folder' and name='{safeName}' and '{parentFolderId}' in parents and trashed=false");
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files?q={q}&fields=files(id,name)&pageSize=5"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var resp = await Http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var arr = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["files"] as JsonArray;
                string? existingId = arr?.FirstOrDefault()?["id"]?.ToString();
                if (!string.IsNullOrWhiteSpace(existingId))
                    return existingId;
            }
        }

        var meta = new JsonObject
        {
            ["name"] = folderName,
            ["mimeType"] = "application/vnd.google-apps.folder",
            ["parents"] = new JsonArray(parentFolderId)
        };
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files")
        {
            Content = new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json")
        };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var createResp = await Http.SendAsync(createReq);
        if (!createResp.IsSuccessStatusCode) return null;
        return JsonNode.Parse(await createResp.Content.ReadAsStringAsync())?["id"]?.ToString();
    }

    public static async Task<bool> UploadToGoogleDriveAsync(
        string zipPath,
        CloudBackupManifest manifest,
        CloudBackupSettings settings,
        Action<string>? log)
    {
        string? token = await GetGoogleAccessTokenAsync(log);
        if (string.IsNullOrWhiteSpace(token)) return false;

        string? rootFolderId = await EnsureDriveFolderAsync(token, settings);
        if (string.IsNullOrWhiteSpace(rootFolderId))
        {
            log?.Invoke(L.T("[Google Drive] تعذّر إنشاء/الوصول إلى مجلد النسخ الاحتياطي.", "[Google Drive] Could not access backup folder."));
            return false;
        }

        string safePc = SanitizeFileName(manifest.MachineName);
        string? deviceFolderId = await EnsureDriveChildFolderAsync(token, rootFolderId, safePc) ?? rootFolderId;

        string fileName = Path.GetFileName(zipPath);
        byte[] zipBytes = await File.ReadAllBytesAsync(zipPath);

        var metadata = new JsonObject
        {
            ["name"] = fileName,
            ["parents"] = new JsonArray(deviceFolderId),
            ["appProperties"] = new JsonObject
            {
                ["machineName"] = manifest.MachineName,
                ["createdAtLocal"] = manifest.CreatedAtLocal,
                ["packagesCount"] = manifest.PackagesCount.ToString(),
                ["tweaksCount"] = manifest.TweaksCount.ToString(),
                ["appVersion"] = manifest.AppVersion
            }
        };

        using var multi = new MultipartContent("related");
        var metaPart = new StringContent(metadata.ToJsonString(), Encoding.UTF8, "application/json");
        var filePart = new ByteArrayContent(zipBytes);
        filePart.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        multi.Add(metaPart);
        multi.Add(filePart);

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart")
        {
            Content = multi
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            log?.Invoke(L.T($"[Google Drive] فشل الرفع ({(int)resp.StatusCode}).", $"[Google Drive] Upload failed ({(int)resp.StatusCode})."));
            return false;
        }

        // Rotate excess old snapshots strictly for THIS device only (other PCs are never touched!)
        int maxKeep = Math.Clamp(settings.MaxBackupsToKeep, 3, 50);
        try
        {
            var deviceFiles = await ListGoogleDriveFolderFilesAsync(token, deviceFolderId, manifest.MachineName);
            var thisMachineFiles = deviceFiles
                .Where(x => x.MachineName.Equals(manifest.MachineName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAtSortKey)
                .Skip(maxKeep)
                .ToList();
            foreach (var old in thisMachineFiles)
            {
                using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"https://www.googleapis.com/drive/v3/files/{old.Id}");
                delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                await Http.SendAsync(delReq);
            }
        }
        catch { }

        log?.Invoke(L.T($"[Google Drive] تم رفع النسخة المؤرّخة داخل مجلد الجهاز ({DriveBackupFolderName}/{safePc}): {fileName}",
                        $"[Google Drive] Uploaded dated backup to device folder ({DriveBackupFolderName}/{safePc}): {fileName}"));
        return true;
    }

    private static async Task<List<CloudSnapshotEntry>> ListGoogleDriveFolderFilesAsync(
        string token,
        string folderId,
        string fallbackMachineName)
    {
        var list = new List<CloudSnapshotEntry>();
        string q = Uri.EscapeDataString($"'{folderId}' in parents and trashed=false and mimeType!='application/vnd.google-apps.folder'");
        string url = $"https://www.googleapis.com/drive/v3/files?q={q}&orderBy=createdTime%20desc&pageSize=100&fields=files(id,name,size,createdTime,appProperties)";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return list;

        var files = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["files"] as JsonArray;
        if (files == null) return list;

        foreach (var f in files)
        {
            string id = f?["id"]?.ToString() ?? "";
            string name = f?["name"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !IsBackupZipName(name)) continue;

            var props = f?["appProperties"] as JsonObject;
            DateTimeOffset.TryParse(f?["createdTime"]?.ToString(), out var createdDto);
            long.TryParse(f?["size"]?.ToString(), out long sz);
            int.TryParse(props?["packagesCount"]?.ToString(), out int pkgCnt);
            int.TryParse(props?["tweaksCount"]?.ToString(), out int twCnt);

            list.Add(new CloudSnapshotEntry
            {
                Id = id,
                Provider = "GoogleDrive",
                FileName = name,
                CreatedAtLocal = props?["createdAtLocal"]?.ToString() ?? createdDto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                CreatedAtSortKey = createdDto == default ? DateTimeOffset.MinValue : createdDto,
                MachineName = props?["machineName"]?.ToString() ?? fallbackMachineName,
                PackagesCount = pkgCnt,
                TweaksCount = twCnt,
                SizeBytes = sz
            });
        }
        return list;
    }

    public static async Task<List<CloudSnapshotEntry>> ListGoogleDriveBackupsAsync(
        CloudBackupSettings settings,
        Action<string>? log)
    {
        var all = new List<CloudSnapshotEntry>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? token = await GetGoogleAccessTokenAsync(log);
        if (string.IsNullOrWhiteSpace(token)) return all;

        string? rootFolderId = await EnsureDriveFolderAsync(token, settings);
        if (string.IsNullOrWhiteSpace(rootFolderId)) return all;

        // 1. Scan all per-device subfolders inside Win11Cleaner_Backups
        try
        {
            string fq = Uri.EscapeDataString($"'{rootFolderId}' in parents and mimeType='application/vnd.google-apps.folder' and trashed=false");
            string fUrl = $"https://www.googleapis.com/drive/v3/files?q={fq}&pageSize=50&fields=files(id,name)";
            using var fReq = new HttpRequestMessage(HttpMethod.Get, fUrl);
            fReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var fResp = await Http.SendAsync(fReq);
            if (fResp.IsSuccessStatusCode)
            {
                var subFolders = JsonNode.Parse(await fResp.Content.ReadAsStringAsync())?["files"] as JsonArray;
                if (subFolders != null)
                {
                    foreach (var sf in subFolders)
                    {
                        string sfId = sf?["id"]?.ToString() ?? "";
                        string sfName = sf?["name"]?.ToString() ?? "PC";
                        if (string.IsNullOrWhiteSpace(sfId)) continue;
                        foreach (var item in await ListGoogleDriveFolderFilesAsync(token, sfId, sfName))
                        {
                            if (seenIds.Add(item.Id)) all.Add(item);
                        }
                    }
                }
            }
        }
        catch { }

        // 2. Also include any legacy root-level backup ZIPs saved by older versions
        try
        {
            foreach (var item in await ListGoogleDriveFolderFilesAsync(token, rootFolderId, "PC"))
            {
                if (seenIds.Add(item.Id)) all.Add(item);
            }
        }
        catch { }

        return all.OrderByDescending(x => x.CreatedAtSortKey).ToList();
    }

    public static async Task<bool> DownloadGoogleDriveBackupAsync(string fileId, string destZipPath, Action<string>? log)
    {
        string? token = await GetGoogleAccessTokenAsync(log);
        if (string.IsNullOrWhiteSpace(token)) return false;

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files/{fileId}?alt=media");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return false;

        Directory.CreateDirectory(Path.GetDirectoryName(destZipPath)!);
        await File.WriteAllBytesAsync(destZipPath, await resp.Content.ReadAsByteArrayAsync());
        return true;
    }

    // ==================== CHANNEL 2: GITHUB PRIVATE GIST VAULT ====================

    public static bool IsGitHubGistConnected(CloudBackupSettings s) =>
        DpapiSecretStore.HasSecret(DpapiSecretStore.KeyGitHubGistPat);

    public static async Task<(bool Ok, string Username, string FoundGistId, string Error)> ConnectGitHubGistAsync(
        string patToken,
        Action<string>? log)
    {
        patToken = (patToken ?? "").Trim();
        if (string.IsNullOrWhiteSpace(patToken))
            return (false, "", "", L.T("أدخل GitHub Token (صلاحية gist فقط).", "Enter a GitHub Token (gist scope only)."));

        try
        {
            using var uReq = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            uReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", patToken);
            using var uResp = await Http.SendAsync(uReq);
            if (!uResp.IsSuccessStatusCode)
                return (false, "", "", $"GitHub auth failed ({(int)uResp.StatusCode})");

            string login = JsonNode.Parse(await uResp.Content.ReadAsStringAsync())?["login"]?.ToString() ?? "";
            DpapiSecretStore.SetSecret(DpapiSecretStore.KeyGitHubGistPat, patToken);

            // Auto-discover existing private vault gist (seamless post-format recovery!)
            string foundGistId = "";
            using var gReq = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/gists?per_page=100");
            gReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", patToken);
            using var gResp = await Http.SendAsync(gReq);
            if (gResp.IsSuccessStatusCode)
            {
                var arr = JsonNode.Parse(await gResp.Content.ReadAsStringAsync()) as JsonArray;
                if (arr != null)
                {
                    foreach (var g in arr)
                    {
                        if (g?["files"] is JsonObject files && files.ContainsKey(GistIndexFileName))
                        {
                            foundGistId = g["id"]?.ToString() ?? "";
                            break;
                        }
                    }
                }
            }

            log?.Invoke(string.IsNullOrEmpty(foundGistId)
                ? L.T($"[GitHub Gist] تم الربط مع @{login} — سيتم إنشاء خزنة خاصة سرية عند أول نسخة احتياطية.",
                      $"[GitHub Gist] Connected as @{login} — a private vault Gist will be created on first backup.")
                : L.T($"[GitHub Gist] تم الربط مع @{login} واكتشاف خزنة النسخ السابقة تلقائياً!",
                      $"[GitHub Gist] Connected as @{login} and auto-discovered your existing private vault!"));
            return (true, login, foundGistId, "");
        }
        catch (Exception ex)
        {
            return (false, "", "", ex.Message);
        }
    }

    public static async Task<bool> UploadToGitHubGistAsync(
        string zipPath,
        CloudBackupManifest manifest,
        UbundleDocument ubundle,
        UserProfileModel profile,
        CloudBackupSettings settings,
        Action<string>? log)
    {
        string pat = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGitHubGistPat);
        if (string.IsNullOrWhiteSpace(pat)) return false;

        int maxKeep = Math.Clamp(settings.MaxBackupsToKeep, 3, 15);
        string safePc = SanitizeFileName(manifest.MachineName);
        string zipName = Path.GetFileName(zipPath);
        string b64Name = zipName + ".b64";
        string pcLatestUbundle = $"latest_apps_{safePc}.ubundle";
        string pcLatestProfile = $"latest_profile_{safePc}.json";
        string b64Content = Convert.ToBase64String(await File.ReadAllBytesAsync(zipPath));

        var indexList = await ListGitHubGistBackupsAsync(settings, null);
        indexList.RemoveAll(e => e.Id.Equals(b64Name, StringComparison.OrdinalIgnoreCase));
        indexList.Insert(0, new CloudSnapshotEntry
        {
            Id = b64Name,
            Provider = "GitHubGist",
            FileName = zipName,
            CreatedAtLocal = manifest.CreatedAtLocal,
            CreatedAtSortKey = DateTimeOffset.TryParse(manifest.CreatedAtUtc, out var dto) ? dto : DateTimeOffset.UtcNow,
            MachineName = manifest.MachineName,
            PackagesCount = manifest.PackagesCount,
            TweaksCount = manifest.TweaksCount,
            SizeBytes = new FileInfo(zipPath).Length
        });

        // Per-device rotation: prune ONLY excess snapshots belonging to THIS machine so other PCs stay completely intact!
        var toDelete = new List<string>();
        var keptIndex = new List<CloudSnapshotEntry>();
        foreach (var group in indexList.GroupBy(e => string.IsNullOrWhiteSpace(e.MachineName) ? "PC" : e.MachineName, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderByDescending(e => e.CreatedAtSortKey).ToList();
            bool isCurrentPc = group.Key.Equals(manifest.MachineName, StringComparison.OrdinalIgnoreCase);
            if (isCurrentPc)
            {
                keptIndex.AddRange(ordered.Take(maxKeep));
                toDelete.AddRange(ordered.Skip(maxKeep).Select(x => x.Id));
            }
            else
            {
                keptIndex.AddRange(ordered);
            }
        }
        indexList = keptIndex.OrderByDescending(e => e.CreatedAtSortKey).ToList();

        var filesObj = new JsonObject
        {
            [GistIndexFileName] = new JsonObject { ["content"] = JsonSerializer.Serialize(indexList, JsonOpts) },
            [pcLatestUbundle] = new JsonObject { ["content"] = JsonSerializer.Serialize(ubundle, JsonOpts) },
            [pcLatestProfile] = new JsonObject { ["content"] = JsonSerializer.Serialize(profile, JsonOpts) },
            [GistLatestUbundleName] = null,
            [GistLatestProfileName] = null,
            [b64Name] = new JsonObject { ["content"] = b64Content }
        };

        foreach (string oldKey in toDelete)
            filesObj[oldKey] = null;

        await EnsureVaultGistIdAsync(pat, settings);
        bool isUpdate = !string.IsNullOrWhiteSpace(settings.GitHubVaultGistId);
        var bodyObj = new JsonObject
        {
            ["description"] = "WinMax — Private Multi-PC Cloud Backup Vault (DPAPI-safe, zero secrets)",
            ["files"] = filesObj
        };
        if (!isUpdate) bodyObj["public"] = false;

        string url = isUpdate
            ? $"https://api.github.com/gists/{settings.GitHubVaultGistId}"
            : "https://api.github.com/gists";

        using var req = new HttpRequestMessage(isUpdate ? HttpMethod.Patch : HttpMethod.Post, url)
        {
            Content = new StringContent(bodyObj.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);

        HttpResponseMessage resp = await Http.SendAsync(req);
        try
        {
            if (isUpdate && resp.StatusCode == HttpStatusCode.NotFound)
            {
                resp.Dispose();
                settings.GitHubVaultGistId = "";
                var cleanFiles = new JsonObject
                {
                    [GistIndexFileName] = new JsonObject { ["content"] = JsonSerializer.Serialize(indexList, JsonOpts) },
                    [pcLatestUbundle] = new JsonObject { ["content"] = JsonSerializer.Serialize(ubundle, JsonOpts) },
                    [pcLatestProfile] = new JsonObject { ["content"] = JsonSerializer.Serialize(profile, JsonOpts) },
                    [b64Name] = new JsonObject { ["content"] = b64Content }
                };
                var recreateObj = new JsonObject
                {
                    ["description"] = "WinMax — Private Multi-PC Cloud Backup Vault (DPAPI-safe, zero secrets)",
                    ["public"] = false,
                    ["files"] = cleanFiles
                };
                using var postReq = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/gists")
                {
                    Content = new StringContent(recreateObj.ToJsonString(), Encoding.UTF8, "application/json")
                };
                postReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
                resp = await Http.SendAsync(postReq);
            }

            if (!resp.IsSuccessStatusCode)
            {
                log?.Invoke(L.T($"[GitHub Gist] فشل الرفع ({(int)resp.StatusCode}).", $"[GitHub Gist] Upload failed ({(int)resp.StatusCode})."));
                return false;
            }

            string? gid = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["id"]?.ToString();
            if (!string.IsNullOrWhiteSpace(gid))
                settings.GitHubVaultGistId = gid;
        }
        finally
        {
            resp.Dispose();
        }

        log?.Invoke(L.T($"[GitHub Gist] تم حفظ النسخة المؤرّخة في خزنتك السرية: {zipName}",
                        $"[GitHub Gist] Uploaded dated backup to Private Gist vault: {zipName}"));
        return true;
    }

    private static async Task EnsureVaultGistIdAsync(string pat, CloudBackupSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.GitHubVaultGistId) || string.IsNullOrWhiteSpace(pat))
            return;
        try
        {
            using var gReq = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/gists?per_page=100");
            gReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
            using var gResp = await Http.SendAsync(gReq);
            if (!gResp.IsSuccessStatusCode) return;

            var arr = JsonNode.Parse(await gResp.Content.ReadAsStringAsync()) as JsonArray;
            if (arr == null) return;
            foreach (var g in arr)
            {
                if (g?["files"] is JsonObject files && files.ContainsKey(GistIndexFileName))
                {
                    settings.GitHubVaultGistId = g["id"]?.ToString() ?? "";
                    break;
                }
            }
        }
        catch { }
    }

    public static async Task<List<CloudSnapshotEntry>> ListGitHubGistBackupsAsync(
        CloudBackupSettings settings,
        Action<string>? log)
    {
        var list = new List<CloudSnapshotEntry>();
        string pat = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGitHubGistPat);
        if (string.IsNullOrWhiteSpace(pat))
            return list;

        await EnsureVaultGistIdAsync(pat, settings);
        if (string.IsNullOrWhiteSpace(settings.GitHubVaultGistId))
            return list;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/gists/{settings.GitHubVaultGistId}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return list;

            var files = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["files"] as JsonObject;
            string? idxContent = files?[GistIndexFileName]?["content"]?.ToString();
            if (!string.IsNullOrWhiteSpace(idxContent))
            {
                var parsed = JsonSerializer.Deserialize<List<CloudSnapshotEntry>>(idxContent, JsonOpts);
                if (parsed != null)
                    return parsed.OrderByDescending(e => e.CreatedAtSortKey).ToList();
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[GitHub Gist] {ex.Message}");
        }
        return list;
    }

    public static async Task<bool> DownloadGitHubGistBackupAsync(
        CloudBackupSettings settings,
        string gistFileKey,
        string destZipPath,
        Action<string>? log)
    {
        string pat = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGitHubGistPat);
        if (string.IsNullOrWhiteSpace(pat) || string.IsNullOrWhiteSpace(settings.GitHubVaultGistId))
            return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/gists/{settings.GitHubVaultGistId}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return false;

            var fileNode = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["files"]?[gistFileKey];
            if (fileNode == null) return false;

            string b64 = fileNode["content"]?.ToString() ?? "";
            bool truncated = fileNode["truncated"]?.GetValue<bool>() ?? false;
            if (truncated || string.IsNullOrWhiteSpace(b64))
            {
                string rawUrl = fileNode["raw_url"]?.ToString() ?? "";
                if (!string.IsNullOrWhiteSpace(rawUrl))
                {
                    using var rawReq = new HttpRequestMessage(HttpMethod.Get, rawUrl);
                    rawReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
                    using var rawResp = await Http.SendAsync(rawReq);
                    if (rawResp.IsSuccessStatusCode)
                        b64 = await rawResp.Content.ReadAsStringAsync();
                }
            }

            if (string.IsNullOrWhiteSpace(b64)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(destZipPath)!);
            await File.WriteAllBytesAsync(destZipPath, Convert.FromBase64String(b64.Trim()));
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[GitHub Gist] {ex.Message}");
            return false;
        }
    }

    // ==================== UNIFIED BACKUP, DISCOVERY & SCHEDULER ====================

    public static async Task<(bool AnyCloudOk, string ZipPath, CloudBackupManifest Manifest)> RunFullBackupNowAsync(
        AppSettings settings,
        UserProfileModel currentProfile,
        IReadOnlyList<ManagedPackageItem>? preScannedPackages,
        Action<string>? log)
    {
        var (zipPath, manifest, ubundle) = await CreateBackupArchiveAsync(settings, currentProfile, preScannedPackages, log);
        var targets = new List<string> { L.T("محلي", "Local") };
        bool anyCloudOk = false;

        if (settings.CloudBackup.EnableGoogleDriveApi && IsGoogleDriveConnected(settings.CloudBackup))
        {
            if (await UploadToGoogleDriveAsync(zipPath, manifest, settings.CloudBackup, log))
            {
                targets.Add("Google Drive");
                anyCloudOk = true;
            }
        }

        if (settings.CloudBackup.EnableGitHubGist && IsGitHubGistConnected(settings.CloudBackup))
        {
            if (await UploadToGitHubGistAsync(zipPath, manifest, ubundle, currentProfile, settings.CloudBackup, log))
            {
                targets.Add("GitHub Gist");
                anyCloudOk = true;
            }
        }

        settings.CloudBackup.LastBackupAt = manifest.CreatedAtLocal;
        settings.CloudBackup.LastBackupSummary =
            $"{manifest.CreatedAtLocal} • {string.Join(" + ", targets)} • {manifest.PackagesCount} apps • {manifest.TweaksCount} tweaks";
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, settings);

        return (anyCloudOk, zipPath, manifest);
    }

    public static async Task<List<CloudSnapshotEntry>> FetchAvailableCloudAndLocalSnapshotsAsync(
        AppSettings settings,
        Action<string>? log)
    {
        var all = new List<CloudSnapshotEntry>();

        if (IsGoogleDriveConnected(settings.CloudBackup))
        {
            try { all.AddRange(await ListGoogleDriveBackupsAsync(settings.CloudBackup, log)); } catch { }
        }

        if (IsGitHubGistConnected(settings.CloudBackup))
        {
            try { all.AddRange(await ListGitHubGistBackupsAsync(settings.CloudBackup, log)); } catch { }
        }

        var localDirs = new List<string> { RuntimePaths.SnapshotsDir };
        if (!string.IsNullOrWhiteSpace(settings.CloudBackup.CustomLocalMirrorDir) &&
            Directory.Exists(settings.CloudBackup.CustomLocalMirrorDir))
            localDirs.Add(settings.CloudBackup.CustomLocalMirrorDir);

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var searchDirs = new List<string>();
        foreach (string baseDir in localDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(baseDir)) continue;
            searchDirs.Add(baseDir);
            try { searchDirs.AddRange(Directory.GetDirectories(baseDir)); } catch { }
        }

        foreach (string dir in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, "*.zip"))
            {
                if (!IsBackupZipName(Path.GetFileName(file))) continue;
                if (!seenPaths.Add(file)) continue;
                try
                {
                    var fi = new FileInfo(file);
                    var payload = ReadBackupArchive(file);
                    var m = payload?.Manifest;
                    DateTimeOffset sortKey = m != null && DateTimeOffset.TryParse(m.CreatedAtUtc, out var dto)
                        ? dto
                        : new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero);

                    all.Add(new CloudSnapshotEntry
                    {
                        Id = file,
                        Provider = "Local",
                        FileName = fi.Name,
                        CreatedAtLocal = m?.CreatedAtLocal ?? fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"),
                        CreatedAtSortKey = sortKey,
                        MachineName = m?.MachineName ?? Environment.MachineName,
                        PackagesCount = m?.PackagesCount ?? payload?.Ubundle.packages.Count ?? 0,
                        TweaksCount = m?.TweaksCount ?? payload?.Profile.SystemTweaks?.Count ?? 0,
                        SizeBytes = fi.Length
                    });
                }
                catch { }
            }
        }

        return all.OrderByDescending(e => e.CreatedAtSortKey).ToList();
    }

    public static async Task<string?> MaterializeSnapshotToLocalZipAsync(
        CloudSnapshotEntry entry,
        CloudBackupSettings settings,
        Action<string>? log)
    {
        if (entry.Provider == "Local")
            return File.Exists(entry.Id) ? entry.Id : null;

        string dest = Path.Combine(Path.GetTempPath(), $"w11c_restore_{SanitizeFileName(entry.FileName)}");
        if (!dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) dest += ".zip";

        bool ok = entry.Provider switch
        {
            "GoogleDrive" => await DownloadGoogleDriveBackupAsync(entry.Id, dest, log),
            "GitHubGist" => await DownloadGitHubGistBackupAsync(settings, entry.Id, dest, log),
            _ => false
        };
        return ok && File.Exists(dest) ? dest : null;
    }

    // ==================== SCHEDULED PERIODIC BACKUP (TASK SCHEDULER) ====================

    public static async Task<bool> RegisterScheduledBackupAsync(CloudBackupSettings s, Action<string>? log)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
        {
            log?.Invoke(L.T("[تنبيه] جدولة النسخ الاحتياطي تتطلب التشغيل من ملف Win11Cleaner.exe.",
                            "[Notice] Scheduled backup requires running from Win11Cleaner.exe."));
            return false;
        }

        string userSid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        if (string.IsNullOrEmpty(userSid)) return false;

        int hour = Math.Clamp(s.Hour, 0, 23);
        int minute = Math.Clamp(s.Minute, 0, 59);
        DateTime startDt = DateTime.Today.AddHours(hour).AddMinutes(minute);
        if (startDt <= DateTime.Now.AddMinutes(1)) startDt = startDt.AddDays(1);
        string start = startDt.ToString("yyyy-MM-ddTHH:mm:ss");

        string schedXml = s.Frequency switch
        {
            "Daily" => "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>",
            "Monthly" => $"<ScheduleByMonth><DaysOfMonth><Day>{Math.Clamp(s.DayOfMonth, 1, 28)}</Day></DaysOfMonth><Months><January/><February/><March/><April/><May/><June/><July/><August/><September/><October/><November/><December/></Months></ScheduleByMonth>",
            _ => $"<ScheduleByWeek><DaysOfWeek><{ScheduledCleanupService.DayNamesEn[Math.Clamp(s.DayOfWeek, 0, 6)]}/></DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek>"
        };

        string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{SecurityElement.Escape(App.AuthorName)} (Win11Cleaner)</Author>
    <Description>Periodic Dated Local &amp; Cloud Backup (Google Drive / GitHub Private Gist).</Description>
    <URI>{BackupFullTaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    <CalendarTrigger><StartBoundary>{start}</StartBoundary><Enabled>true</Enabled>{schedXml}</CalendarTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{userSid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>{(s.AllowOnBattery ? "false" : "true")}</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>{(s.RunMissed ? "true" : "false")}</StartWhenAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>{BackupCliArgument}</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tmpXml = Path.Combine(Path.GetTempPath(), $"w11c_bkp_task_{Guid.NewGuid():N}.xml");
        try
        {
            await File.WriteAllTextAsync(tmpXml, xml, Encoding.Unicode);
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{BackupFullTaskName}\" /XML \"{tmpXml}\" /F", 20_000);
            if (r.ExitCode == 0)
            {
                log?.Invoke(L.T("[تم] تم تفعيل جدولة النسخ الاحتياطي السحابي والمحلي التلقائي.",
                                "[Done] Periodic local & cloud backup schedule enabled."));
                return true;
            }
            log?.Invoke(L.T($"[خطأ] تعذّر إنشاء مهمة النسخ الاحتياطي: {r.StdErr}",
                            $"[Error] Failed to register backup task: {r.StdErr}"));
            return false;
        }
        finally
        {
            try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
        }
    }

    public static async Task<bool> UnregisterScheduledBackupAsync(Action<string>? log)
    {
        var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{BackupFullTaskName}\" /F", 15_000);
        log?.Invoke(L.T("[تم] تم إيقاف وحذف جدولة النسخ الاحتياطي.", "[Done] Periodic backup schedule removed."));
        return r.ExitCode == 0;
    }

    public static Task<ScheduledTaskStatus> GetScheduledBackupStatusAsync() =>
        PackageManagerService.QueryTaskStatusAsync(BackupFullTaskName);

    public static async Task RunScheduledBackupCliAsync(Action<string> log)
    {
        log("=== WinMax Scheduled Dated Local & Cloud Backup ===");
        var settings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
        var profile = BackupAndProfileService.ImportProfile(RuntimePaths.DefaultProfilePath) ?? new UserProfileModel();
        await RunFullBackupNowAsync(settings, profile, null, log);
        log("=== Scheduled Backup Finished ===");
    }

    // ==================== HELPERS ====================

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Dictionary<string, string> ParseQueryString(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0)
                map[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return map;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((name ?? "PC").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "PC" : (clean.Length > 36 ? clean[..36] : clean);
    }
}
