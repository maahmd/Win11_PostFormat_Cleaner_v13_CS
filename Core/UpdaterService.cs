using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class UpdaterService
{
    private static readonly HttpClient FastHttp = CreateFastClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadClient();

    private static HttpClient CreateFastClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(25),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"WinMax/{App.AppVersion}");
        return c;
    }

    private static HttpClient CreateDownloadClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
            KeepAlivePingDelay = TimeSpan.FromSeconds(20),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(15),
            EnableMultipleHttp2Connections = false,
            MaxConnectionsPerServer = 8
        };
        var c = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan // Never abort slow connections for total duration
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"WinMax/{App.AppVersion}");
        return c;
    }

    private static async Task<string> GetStringWithRetryAsync(string url, int maxAttempts, CancellationToken ct)
    {
        Exception? lastEx = null;
        for (int attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                using var resp = await FastHttp.SendAsync(req, ct);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                lastEx = ex;
                if (attempt >= maxAttempts) break;
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, 2 * attempt)), ct);
            }
        }
        throw lastEx ?? new IOException($"Failed to fetch {url}");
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
                string remoteDb = await GetStringWithRetryAsync(rawUrl, 3, CancellationToken.None);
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
            string json = await GetStringWithRetryAsync(apiUrl, 3, CancellationToken.None);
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
                    if (aName.Equals("Win11Cleaner.exe", StringComparison.OrdinalIgnoreCase) ||
                        (aName.Contains("Portable", StringComparison.OrdinalIgnoreCase) && aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        res.ExeDownloadUrl = dl;
                    else if (aName.Equals("Setup_Win11Cleaner.exe", StringComparison.OrdinalIgnoreCase)
                             || (aName.Contains("Setup", StringComparison.OrdinalIgnoreCase) && aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        res.SetupDownloadUrl = dl;
                    else if (aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !aName.Contains("Setup", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(fallbackExe))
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

    private const int DefaultSegmentCount = 4;
    private const long MinSegmentedBytes = 4L * 1024 * 1024; // 4 MB

    private static void CleanupOldPartialUpdates(string filePrefix, string keepPartFile)
    {
        try
        {
            string tempDir = Path.GetTempPath();
            string keepPrefix = keepPartFile + ".";
            foreach (string old in Directory.EnumerateFiles(tempDir, $"{filePrefix}_v*.exe.part*"))
            {
                if (!old.Equals(keepPartFile, StringComparison.OrdinalIgnoreCase) &&
                    !old.StartsWith(keepPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(old); } catch { }
                }
            }
        }
        catch { }
    }

    private static void DeleteSegmentFiles(string partFile, int segmentCount = DefaultSegmentCount)
    {
        try { if (File.Exists(partFile + ".meta")) File.Delete(partFile + ".meta"); } catch { }
        for (int i = 0; i < segmentCount; i++)
        {
            string seg = $"{partFile}.s{i}";
            try { if (File.Exists(seg)) File.Delete(seg); } catch { }
        }
        try
        {
            string? dir = Path.GetDirectoryName(partFile);
            string name = Path.GetFileName(partFile);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                foreach (string extra in Directory.EnumerateFiles(dir, $"{name}.s*"))
                {
                    try { File.Delete(extra); } catch { }
                }
            }
        }
        catch { }
    }

    private static async Task<(bool SupportsRange, long TotalLength)> ProbeRangeSupportAsync(string url, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 4 && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                req.Headers.Range = new RangeHeaderValue(0, 0);

                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(25));

                using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, probeCts.Token);
                if (resp.StatusCode == HttpStatusCode.PartialContent)
                {
                    long? totalLen = resp.Content.Headers.ContentRange?.Length;
                    if (totalLen is >= MinSegmentedBytes)
                        return (true, totalLen.Value);
                    return (false, totalLen ?? 0);
                }

                if (resp.StatusCode == HttpStatusCode.OK)
                    return (false, resp.Content.Headers.ContentLength ?? 0);

                if (resp.StatusCode == HttpStatusCode.NotFound && attempt >= 3)
                    return (false, 0);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                if (attempt >= 4) break;
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(8, 2 * attempt)), ct);
            }
        }
        return (false, 0);
    }

    /// <summary>
    /// Downloads a file in parallel HTTP/1.1 Range segments (IDM-style) with independent infinite resume per segment.
    /// Merges segments sequentially into partFile once every byte is persisted to disk.
    /// </summary>
    private static async Task<long> DownloadSegmentedInfiniteResumeAsync(
        string downloadUrl,
        string partFile,
        long totalBytes,
        int segmentCount,
        string versionLabel,
        Action<string>? log,
        Action<int, string, string?>? progress,
        CancellationToken ct)
    {
        string metaPath = partFile + ".meta";
        string expectedMeta = $"{totalBytes}|{segmentCount}";

        var segStarts = new long[segmentCount];
        var segEnds = new long[segmentCount];
        var segExpected = new long[segmentCount];
        var segPaths = new string[segmentCount];
        long baseSize = totalBytes / segmentCount;

        for (int i = 0; i < segmentCount; i++)
        {
            segStarts[i] = i * baseSize;
            segEnds[i] = (i == segmentCount - 1) ? totalBytes - 1 : ((i + 1) * baseSize - 1);
            segExpected[i] = segEnds[i] - segStarts[i] + 1;
            segPaths[i] = $"{partFile}.s{i}";
        }

        bool resetSegments = true;
        if (File.Exists(metaPath))
        {
            try
            {
                string existingMeta = (await File.ReadAllTextAsync(metaPath, Encoding.UTF8, ct)).Trim();
                if (existingMeta == expectedMeta)
                {
                    resetSegments = false;
                    for (int i = 0; i < segmentCount; i++)
                    {
                        if (File.Exists(segPaths[i]) && new FileInfo(segPaths[i]).Length > segExpected[i])
                        {
                            resetSegments = true;
                            break;
                        }
                    }
                }
            }
            catch
            {
                resetSegments = true;
            }
        }

        if (resetSegments)
        {
            DeleteSegmentFiles(partFile, segmentCount);
            await File.WriteAllTextAsync(metaPath, expectedMeta, new UTF8Encoding(false), ct);
        }

        var segDone = new long[segmentCount];
        for (int i = 0; i < segmentCount; i++)
        {
            segDone[i] = File.Exists(segPaths[i]) ? new FileInfo(segPaths[i]).Length : 0;
        }

        long sessionStartBytes = 0;
        for (int i = 0; i < segmentCount; i++) sessionStartBytes += segDone[i];

        if (sessionStartBytes > 0)
        {
            log?.Invoke(L.T(
                $"[استكمال مجزّأ {segmentCount}×] وُجد جزء محمّل مسبقاً للإصدار v{versionLabel} (\u2066{sessionStartBytes / 1048576.0:F2} / {totalBytes / 1048576.0:F2} MB\u2069) — جارٍ الاستكمال بـ {segmentCount} مسارات متوازية!",
                $"[Segmented Resume {segmentCount}×] Found partial segments for v{versionLabel} ({sessionStartBytes / 1048576.0:F2} / {totalBytes / 1048576.0:F2} MB) — resuming with {segmentCount} parallel connections!"));
        }
        else
        {
            log?.Invoke(L.T(
                $"[تنزيل مجزّأ {segmentCount}×] تم تفعيل التحميل السريع المتوازي بـ {segmentCount} أجزاء (\u2066{totalBytes / 1048576.0:F2} MB\u2069) مع استكمال تلقائي لا محدود لكل جزء.",
                $"[Segmented {segmentCount}×] Starting parallel {segmentCount}-segment download ({totalBytes / 1048576.0:F2} MB) with per-segment infinite resume."));
        }

        var totalSw = Stopwatch.StartNew();
        var sampleSw = Stopwatch.StartNew();
        object progressLock = new();
        long windowBytes = 0;
        double smoothBytesPerSec = 0;
        int lastReportedPct = -1;

        long SumDone()
        {
            long sum = 0;
            for (int k = 0; k < segmentCount; k++) sum += Interlocked.Read(ref segDone[k]);
            return sum;
        }

        void EmitCombinedProgress(bool force)
        {
            int rawPct;
            string statusMsg;
            string speedStr;
            lock (progressLock)
            {
                long doneNow = SumDone();
                double elapsedMs = sampleSw.Elapsed.TotalMilliseconds;
                rawPct = (int)Math.Clamp((doneNow * 100L) / totalBytes, 0, 100);
                if (!force && elapsedMs < 250 && !(rawPct != lastReportedPct && elapsedMs >= 90) && doneNow < totalBytes)
                    return;

                if (elapsedMs >= 50)
                {
                    long wb = Interlocked.Exchange(ref windowBytes, 0);
                    double instantSpeed = wb / (elapsedMs / 1000.0);
                    if (instantSpeed > 0 || force)
                    {
                        smoothBytesPerSec = smoothBytesPerSec <= 0
                            ? instantSpeed
                            : (smoothBytesPerSec * 0.65) + (instantSpeed * 0.35);
                    }
                    sampleSw.Restart();
                }

                double sessionBytes = Math.Max(0, doneNow - sessionStartBytes);
                double effectiveSpeed = smoothBytesPerSec > 0
                    ? smoothBytesPerSec
                    : (totalSw.Elapsed.TotalSeconds > 0.05 ? sessionBytes / totalSw.Elapsed.TotalSeconds : 0);

                lastReportedPct = rawPct;
                speedStr = FormatTransferSpeed(effectiveSpeed);
                double mbDone = doneNow / 1048576.0;
                double mbTotal = totalBytes / 1048576.0;
                string etaStr = effectiveSpeed > 1024 && doneNow < totalBytes
                    ? FormatEta((totalBytes - doneNow) / effectiveSpeed)
                    : "";
                string etaPart = string.IsNullOrEmpty(etaStr) ? "" : $"  •  {etaStr}";

                statusMsg = L.T(
                    $"⬇️ تنزيل مجزّأ ({segmentCount}×): \u2066{mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)\u2069  •  السرعة: \u2066{speedStr}\u2069{etaPart}",
                    $"⬇️ Segmented ({segmentCount}×): {mbDone:F1} / {mbTotal:F1} MB ({rawPct}%)  •  Speed: {speedStr}{etaPart}");
            }
            progress?.Invoke(rawPct, statusMsg, speedStr);
        }

        EmitCombinedProgress(force: true);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken workerCt = linkedCts.Token;

        async Task RunSegmentWorkerAsync(int segIdx)
        {
            long start = segStarts[segIdx];
            long end = segEnds[segIdx];
            long expected = segExpected[segIdx];
            string path = segPaths[segIdx];
            int retryCount = 0;
            int notFoundCount = 0;

            while (!workerCt.IsCancellationRequested)
            {
                long done = Interlocked.Read(ref segDone[segIdx]);
                if (done >= expected) return;

                long bytesThisAttempt = 0;
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl)
                    {
                        Version = HttpVersion.Version11,
                        VersionPolicy = HttpVersionPolicy.RequestVersionExact
                    };
                    req.Headers.Range = new RangeHeaderValue(start + done, end);

                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(workerCt);
                    headerCts.CancelAfter(TimeSpan.FromSeconds(45));

                    using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);

                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        notFoundCount++;
                        if (notFoundCount >= 4)
                            throw new InvalidOperationException($"HTTP 404 Not Found on segment {segIdx + 1}");
                        await Task.Delay(TimeSpan.FromSeconds(4), workerCt);
                        continue;
                    }

                    if (resp.StatusCode == HttpStatusCode.OK)
                    {
                        // Server stopped honoring Range requests mid-download — trigger clean single-stream fallback
                        throw new NotSupportedException($"Server returned 200 OK instead of 206 Partial Content for segment {segIdx + 1}");
                    }

                    if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        if (done >= expected) return;
                        throw new IOException($"HTTP 416 on segment {segIdx + 1} at {done}/{expected}");
                    }

                    if (resp.StatusCode != HttpStatusCode.PartialContent)
                        throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase} (segment {segIdx + 1})");

                    await using var netStream = await resp.Content.ReadAsStreamAsync(headerCts.Token);
                    await using var fileStream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 65536, useAsync: true);
                    if (done > 0)
                        fileStream.Seek(done, SeekOrigin.Begin);

                    byte[] buffer = new byte[65536];
                    long bytesSinceFlush = 0;

                    try
                    {
                        while (!workerCt.IsCancellationRequested && done < expected)
                        {
                            using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(workerCt);
                            stallCts.CancelAfter(TimeSpan.FromSeconds(45));

                            int read = await netStream.ReadAsync(buffer.AsMemory(), stallCts.Token);
                            if (read == 0)
                            {
                                await fileStream.FlushAsync(workerCt);
                                if (done < expected)
                                    throw new IOException($"Segment {segIdx + 1} ended prematurely at {done}/{expected} bytes");
                                break;
                            }

                            int toWrite = (int)Math.Min(read, expected - done);
                            await fileStream.WriteAsync(buffer.AsMemory(0, toWrite), workerCt);
                            done += toWrite;
                            Interlocked.Add(ref segDone[segIdx], toWrite);
                            Interlocked.Add(ref windowBytes, toWrite);
                            bytesThisAttempt += toWrite;
                            bytesSinceFlush += toWrite;

                            if (bytesSinceFlush >= 262144) // Flush every 256 KB
                            {
                                await fileStream.FlushAsync(workerCt);
                                bytesSinceFlush = 0;
                            }

                            if (bytesThisAttempt >= 65536)
                            {
                                retryCount = 0;
                                notFoundCount = 0;
                            }

                            EmitCombinedProgress(force: false);
                        }
                    }
                    finally
                    {
                        try { await fileStream.FlushAsync(CancellationToken.None); } catch { }
                    }

                    if (done >= expected)
                    {
                        EmitCombinedProgress(force: true);
                        return;
                    }
                }
                catch (OperationCanceledException) when (workerCt.IsCancellationRequested)
                {
                    throw;
                }
                catch (InvalidOperationException)
                {
                    linkedCts.Cancel();
                    throw;
                }
                catch (NotSupportedException)
                {
                    linkedCts.Cancel();
                    throw;
                }
                catch (Exception ex) when (!workerCt.IsCancellationRequested)
                {
                    retryCount++;
                    int waitSec = bytesThisAttempt > 0
                        ? 2
                        : Math.Min(15, 2 + Math.Min(retryCount, 6) * 2);

                    if (retryCount <= 2 || retryCount % 5 == 0)
                    {
                        log?.Invoke(L.T(
                            $"[جزء {segIdx + 1}/{segmentCount} — إعادة اتصال #{retryCount}] تعثّر مؤقت عند \u2066{done / 1048576.0:F1}/{expected / 1048576.0:F1} MB\u2069 ({ex.Message}) — الاستكمال خلال {waitSec}ث (بقية الأجزاء مستمرة)...",
                            $"[Segment {segIdx + 1}/{segmentCount} — Retry #{retryCount}] Temporary drop at {done / 1048576.0:F1}/{expected / 1048576.0:F1} MB ({ex.Message}) — resuming in {waitSec}s (other segments continue)..."));
                    }

                    await Task.Delay(TimeSpan.FromSeconds(waitSec), workerCt);
                }
            }
        }

        var workers = new Task[segmentCount];
        for (int i = 0; i < segmentCount; i++)
        {
            int idx = i;
            workers[i] = Task.Run(() => RunSegmentWorkerAsync(idx), workerCt);
        }

        await Task.WhenAll(workers);

        // Merge segments sequentially into partFile
        progress?.Invoke(100, L.T("اكتمل تحميل الأجزاء الأربعة — جارٍ الدمج السريع...", "All 4 segments finished — merging sequentially..."), null);
        log?.Invoke(L.T(
            $"[دمج الأجزاء] جارٍ دمج {segmentCount} أجزاء في ملف التحديث...",
            $"[Merge] Merging {segmentCount} segments into update package..."));

        byte[] mergeBuf = new byte[131072];
        await using (var dest = new FileStream(partFile, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
        {
            for (int i = 0; i < segmentCount; i++)
            {
                if (!File.Exists(segPaths[i]) || new FileInfo(segPaths[i]).Length != segExpected[i])
                    throw new IOException($"Segment {i + 1} size mismatch before merge");

                await using var src = new FileStream(segPaths[i], FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
                int r;
                while ((r = await src.ReadAsync(mergeBuf.AsMemory(), ct)) > 0)
                {
                    await dest.WriteAsync(mergeBuf.AsMemory(0, r), ct);
                }
            }
            await dest.FlushAsync(ct);
        }

        long mergedLen = new FileInfo(partFile).Length;
        if (mergedLen != totalBytes)
            throw new IOException($"Merged file size mismatch: got {mergedLen}, expected {totalBytes}");

        totalSw.Stop();
        double sessionDownloaded = Math.Max(0, totalBytes - sessionStartBytes);
        double avgSpeed = totalSw.Elapsed.TotalSeconds > 0.05 ? sessionDownloaded / totalSw.Elapsed.TotalSeconds : 0;
        log?.Invoke(L.T(
            $"[تم التنزيل المجزّأ {segmentCount}×] اكتمل \u2066{totalBytes / 1048576.0:F2} MB\u2069 في \u2066{totalSw.Elapsed.TotalSeconds:F1}s\u2069 — متوسط السرعة: \u2066{FormatTransferSpeed(avgSpeed)}\u2069.",
            $"[Segmented Download {segmentCount}×] Completed {totalBytes / 1048576.0:F2} MB in {totalSw.Elapsed.TotalSeconds:F1}s — avg speed: {FormatTransferSpeed(avgSpeed)}."));
        return mergedLen;
    }

    /// <summary>
    /// Downloads a file with infinite patience using HTTP/1.1 Range requests.
    /// Automatically preserves partial bytes on disk, reconnects endlessly after EOF/drops/stalls,
    /// and never times out due to slow total download duration.
    /// </summary>
    private static async Task<long> DownloadWithInfiniteResumeAsync(
        string downloadUrl,
        string partFile,
        string versionLabel,
        Action<string>? log,
        Action<int, string, string?>? progress,
        CancellationToken ct)
    {
        long downloaded = File.Exists(partFile) ? new FileInfo(partFile).Length : 0;
        long? totalBytes = null;
        int retryCount = 0;
        int notFoundCount = 0;
        var totalSw = Stopwatch.StartNew();
        long sessionStartBytes = downloaded;

        if (downloaded > 0)
        {
            log?.Invoke(L.T(
                $"[استكمال تنزيل] وُجد جزء محمّل مسبقاً للإصدار v{versionLabel} (\u2066{downloaded / 1048576.0:F2} MB\u2069) — سيتم الاستكمال من حيث توقف!",
                $"[Resume] Found existing partial download for v{versionLabel} ({downloaded / 1048576.0:F2} MB) — resuming from where it stopped!"));
        }

        while (!ct.IsCancellationRequested)
        {
            long bytesThisAttempt = 0;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                if (downloaded > 0)
                    req.Headers.Range = new RangeHeaderValue(downloaded, null);

                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                headerCts.CancelAfter(TimeSpan.FromSeconds(45));

                using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);

                if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    long? remoteLen = resp.Content.Headers.ContentRange?.Length;
                    if (remoteLen is > 0 && downloaded == remoteLen.Value)
                    {
                        totalBytes = remoteLen.Value;
                        break;
                    }

                    log?.Invoke(L.T(
                        "[استكمال تنزيل] الملف المؤقت غير متطابق مع حجم السيرفر — سيتم البدء من الصفر بنظافة.",
                        "[Resume] Partial file size mismatch — restarting download cleanly from 0."));
                    try { if (File.Exists(partFile)) File.Delete(partFile); } catch { }
                    downloaded = 0;
                    sessionStartBytes = 0;
                    totalBytes = null;
                    continue;
                }

                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    notFoundCount++;
                    if (notFoundCount >= 3)
                        throw new InvalidOperationException("HTTP 404 Not Found — release asset is missing on GitHub.");
                    await Task.Delay(TimeSpan.FromSeconds(4), ct);
                    continue;
                }

                FileMode fileMode;
                if (resp.StatusCode == HttpStatusCode.PartialContent)
                {
                    totalBytes = resp.Content.Headers.ContentRange?.Length
                                 ?? (resp.Content.Headers.ContentLength.HasValue ? downloaded + resp.Content.Headers.ContentLength.Value : totalBytes);
                    fileMode = FileMode.OpenOrCreate;
                }
                else if (resp.StatusCode == HttpStatusCode.OK)
                {
                    if (downloaded > 0)
                    {
                        log?.Invoke(L.T(
                            "[تنبيه] السيرفر بدأ الإرسال من البداية — جارٍ التحميل الكامل...",
                            "[Notice] Server restarted stream from byte 0 — downloading full file..."));
                    }
                    totalBytes = resp.Content.Headers.ContentLength;
                    downloaded = 0;
                    sessionStartBytes = 0;
                    fileMode = FileMode.Create;
                }
                else
                {
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                }

                await using var netStream = await resp.Content.ReadAsStreamAsync(headerCts.Token);
                await using var fileStream = new FileStream(partFile, fileMode, FileAccess.Write, FileShare.None, 65536, useAsync: true);
                if (fileMode == FileMode.OpenOrCreate && downloaded > 0)
                    fileStream.Seek(downloaded, SeekOrigin.Begin);

                byte[] buffer = new byte[65536];
                long windowBytes = 0;
                long bytesSinceFlush = 0;
                double smoothBytesPerSec = 0;
                var sampleSw = Stopwatch.StartNew();
                int lastReportedPct = -1;

                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        stallCts.CancelAfter(TimeSpan.FromSeconds(45));

                        int read = await netStream.ReadAsync(buffer.AsMemory(), stallCts.Token);
                        if (read == 0)
                        {
                            await fileStream.FlushAsync(ct);
                            if (totalBytes is > 0 && downloaded < totalBytes.Value)
                                throw new IOException($"Stream ended prematurely at {downloaded}/{totalBytes.Value} bytes");
                            break;
                        }

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                        downloaded += read;
                        bytesThisAttempt += read;
                        windowBytes += read;
                        bytesSinceFlush += read;

                        if (bytesSinceFlush >= 524288) // Flush every 512 KB to disk so EOF never loses progress
                        {
                            await fileStream.FlushAsync(ct);
                            bytesSinceFlush = 0;
                        }

                        if (bytesThisAttempt >= 65536)
                        {
                            retryCount = 0;
                            notFoundCount = 0;
                        }

                        double elapsedMs = sampleSw.Elapsed.TotalMilliseconds;
                        int rawPct = totalBytes is > 0
                            ? (int)Math.Clamp((downloaded * 100L) / totalBytes.Value, 0, 100)
                            : -1;

                        bool shouldEmit = elapsedMs >= 250 || (rawPct >= 0 && rawPct != lastReportedPct && elapsedMs >= 90) || (totalBytes is > 0 && downloaded >= totalBytes.Value);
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

                        double sessionBytes = Math.Max(0, downloaded - sessionStartBytes);
                        double effectiveSpeed = smoothBytesPerSec > 0
                            ? smoothBytesPerSec
                            : (totalSw.Elapsed.TotalSeconds > 0.05 ? sessionBytes / totalSw.Elapsed.TotalSeconds : 0);

                        string speedStr = FormatTransferSpeed(effectiveSpeed);
                        double mbDone = downloaded / 1048576.0;

                        if (totalBytes is > 0)
                        {
                            lastReportedPct = rawPct;
                            double mbTotal = totalBytes.Value / 1048576.0;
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
                }
                finally
                {
                    try { await fileStream.FlushAsync(CancellationToken.None); } catch { }
                }

                // Reached here without throwing -> download is complete!
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                retryCount++;
                int waitSec = bytesThisAttempt > 0
                    ? 3
                    : Math.Min(15, 2 + Math.Min(retryCount, 6) * 2);

                int pct = totalBytes is > 0 ? (int)Math.Clamp((downloaded * 100L) / totalBytes.Value, 0, 100) : 0;
                string doneMb = $"{downloaded / 1048576.0:F1}";
                string totPart = totalBytes is > 0 ? $" / {totalBytes.Value / 1048576.0:F1} MB ({pct}%)" : " MB";

                progress?.Invoke(
                    pct,
                    L.T(
                        $"🔄 انقطع الاتصال عند \u2066{doneMb}{totPart}\u2069 — الاستكمال تلقائياً خلال {waitSec}ث (محاولة #{retryCount})...",
                        $"🔄 Connection dropped at {doneMb}{totPart} — resuming in {waitSec}s (retry #{retryCount})..."),
                    L.T("إعادة اتصال...", "Reconnecting..."));

                if (retryCount <= 3 || retryCount == 5 || retryCount % 10 == 0)
                {
                    log?.Invoke(L.T(
                        $"[إعادة اتصال #{retryCount}] تعثّر الاتصال مؤقتاً عند \u2066{doneMb}{totPart}\u2069 ({ex.Message}) — جارٍ الاستكمال تلقائياً خلال {waitSec}ث...",
                        $"[Reconnect #{retryCount}] Temporary drop at {doneMb}{totPart} ({ex.Message}) — auto-resuming in {waitSec}s..."));
                }

                await Task.Delay(TimeSpan.FromSeconds(waitSec), ct);
            }
        }

        totalSw.Stop();
        double sessionDownloaded = Math.Max(0, downloaded - sessionStartBytes);
        double avgSpeed = totalSw.Elapsed.TotalSeconds > 0.05 ? sessionDownloaded / totalSw.Elapsed.TotalSeconds : 0;
        log?.Invoke(L.T(
            $"[تم التنزيل] اكتمل تحميل \u2066{downloaded / 1048576.0:F2} MB\u2069 في \u2066{totalSw.Elapsed.TotalSeconds:F1}s\u2069 — متوسط السرعة: \u2066{FormatTransferSpeed(avgSpeed)}\u2069.",
            $"[Downloaded] Finished {downloaded / 1048576.0:F2} MB in {totalSw.Elapsed.TotalSeconds:F1}s — avg speed: {FormatTransferSpeed(avgSpeed)}."));
        return downloaded;
    }

    public static async Task<bool> DownloadAndApplySelfUpdateAsync(
        UpdateCheckResult info,
        Action<string>? log,
        Action<int, string, string?>? progress = null,
        CancellationToken ct = default)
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

        string filePrefix = useSetup ? "WinMax_Setup" : "WinMax_Portable";
        string partFile = Path.Combine(Path.GetTempPath(), $"{filePrefix}_v{info.RemoteVersion}.exe.part");
        string tempFile = Path.Combine(Path.GetTempPath(), $"{filePrefix}_v{info.RemoteVersion}.exe");
        CleanupOldPartialUpdates(filePrefix, partFile);

        try
        {
            log?.Invoke(useSetup
                ? L.T($"جارٍ تنزيل مثبّت التحديث v{info.RemoteVersion} (WinMax_Setup_v{info.RemoteVersion}.exe) مع التجزئة السريعة (4×) والاستكمال التلقائي...", $"Downloading installer update v{info.RemoteVersion} (WinMax_Setup_v{info.RemoteVersion}.exe) with 4× segmented fast resume...")
                : L.T($"جارٍ تنزيل الإصدار v{info.RemoteVersion} (WinMax_Portable_v{info.RemoteVersion}.exe) مع التجزئة السريعة (4×) والاستكمال التلقائي...", $"Downloading v{info.RemoteVersion} (WinMax_Portable_v{info.RemoteVersion}.exe) with 4× segmented fast resume..."));
            progress?.Invoke(0, L.T($"بدء تنزيل الإصدار v{info.RemoteVersion}...", $"Starting download of v{info.RemoteVersion}..."), "0 KB/s");

            bool hashVerified = string.IsNullOrWhiteSpace(info.Sha256DownloadUrl);
            for (int integrityTry = 1; integrityTry <= 2; integrityTry++)
            {
                bool hasLegacyPart = !File.Exists(partFile + ".meta") && File.Exists(partFile) && new FileInfo(partFile).Length > 0;
                bool usedSegmented = false;

                if (!hasLegacyPart)
                {
                    var (supportsRange, totalLen) = await ProbeRangeSupportAsync(downloadUrl, ct);
                    if (supportsRange && totalLen >= MinSegmentedBytes)
                    {
                        try
                        {
                            await DownloadSegmentedInfiniteResumeAsync(downloadUrl, partFile, totalLen, DefaultSegmentCount, info.RemoteVersion, log, progress, ct);
                            usedSegmented = true;
                        }
                        catch (NotSupportedException)
                        {
                            log?.Invoke(L.T(
                                "[تنبيه] السيرفر أوقف دعم التجزئة مؤقتاً — التحويل التلقائي للاستكمال الفردي الآمن...",
                                "[Notice] Server stopped honoring byte ranges — falling back to single-stream resumable download..."));
                            DeleteSegmentFiles(partFile, DefaultSegmentCount);
                        }
                    }
                }

                if (!usedSegmented)
                {
                    await DownloadWithInfiniteResumeAsync(downloadUrl, partFile, info.RemoteVersion, log, progress, ct);
                }

                if (string.IsNullOrWhiteSpace(info.Sha256DownloadUrl))
                {
                    DeleteSegmentFiles(partFile, DefaultSegmentCount);
                    hashVerified = true;
                    break;
                }

                progress?.Invoke(100, L.T("اكتمل التنزيل (100%) — جارٍ التحقق من البصمة الأمنية SHA-256...", "Download 100% — Verifying SHA-256 checksum..."), null);
                log?.Invoke(L.T("جارٍ التحقق من بصمة SHA-256 للملف المحمّل...", "Verifying SHA-256 checksum of downloaded file..."));
                string sums = await GetStringWithRetryAsync(info.Sha256DownloadUrl, 8, ct);
                string actualSha = ComputeSha256Lower(partFile);
                if (sums.Contains(actualSha, StringComparison.OrdinalIgnoreCase))
                {
                    DeleteSegmentFiles(partFile, DefaultSegmentCount);
                    hashVerified = true;
                    log?.Invoke(L.T($"[تم] تطابقت بصمة SHA-256 بنجاح ({actualSha[..12]}...).", $"[OK] SHA-256 verified ({actualSha[..12]}...)."));
                    break;
                }

                DeleteSegmentFiles(partFile, DefaultSegmentCount);
                try { if (File.Exists(partFile)) File.Delete(partFile); } catch { }
                if (integrityTry == 1)
                {
                    log?.Invoke(L.T(
                        "[تنبيه] عدم تطابق بصمة الملف المستكمَل — جارٍ إعادة تنزيل نسخة نظيفة تلقائياً...",
                        "[Notice] Resumed file checksum mismatch — automatically retrying a clean download from 0..."));
                    continue;
                }

                log?.Invoke(L.T("[خطأ أمني] فشل التحقق من بصمة SHA-256! تم إلغاء التحديث وحذف الملف.", "[Security Error] SHA-256 verification failed! Update canceled and file deleted."));
                return false;
            }

            if (!hashVerified) return false;

            File.Move(partFile, tempFile, overwrite: true);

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
        catch (OperationCanceledException)
        {
            log?.Invoke(L.T(
                "[إيقاف مؤقت] تم إيقاف التنزيل مع حفظ الجزء المحمّل — سيُستكمل تلقائياً عند المحاولة القادمة!",
                "[Paused] Download paused — partial progress is saved and will resume automatically next time!"));
            return false;
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T(
                $"[خطأ] تعذّر إكمال التحديث ({ex.Message}) — الجزء المحمّل محفوظ للاستكمال عند المحاولة القادمة.",
                $"[Error] Update download interrupted ({ex.Message}) — partial file saved for resume."));
            return false;
        }
    }
}
