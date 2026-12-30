using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Win11Cleaner.Models;
using Win11Cleaner.UI;

namespace Win11Cleaner.Core;

/// <summary>
/// Native WinGet + Microsoft Store Package Manager &amp; UniGetUI .ubundle Engine.
/// Includes elevated %TEMP% redirection, non-elevated retry for 0x8A15007D per-user packages,
/// Arabic/English locale-safe table parsing with right-to-left token anchoring,
/// WinGet structured export JSON, Pin/Ignore support, WinGet repair, Starter Packs,
/// and scheduled updates via Task Scheduler.
/// </summary>
public static class PackageManagerService
{
    public const string UpdatesTaskFolder = @"\Win11Cleaner\";
    public const string UpdatesTaskName = "ScheduledAppUpdates";
    public const string UpdatesFullTaskName = UpdatesTaskFolder + UpdatesTaskName;
    public const string UpdatesCliArgument = "--scheduled-updates";

    private const int ErrorPerUserElevatedNotSupported = unchecked((int)0x8A15007D);
    private const int ErrorNoApplicableUpgrade = unchecked((int)0x8A15002B);
    private const int ErrorRebootRequired = unchecked((int)0x8A150109);
    private const int ErrorNoAppsFound = unchecked((int)0x8A150014);
    private const int ErrorUserCanceled = unchecked((int)0x800704C7);

    private static readonly HttpClient StoreHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int RegQueryInfoKey(
        Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey,
        StringBuilder? lpClass,
        ref uint lpcchClass,
        IntPtr lpReserved,
        out uint lpcSubKeys,
        out uint lpcbMaxSubKeyLen,
        out uint lpcbMaxClassLen,
        out uint lpcValues,
        out uint lpcbMaxValueNameLen,
        out uint lpcbMaxValueLen,
        out uint lpcbSecurityDescriptor,
        out long lpftLastWriteTime);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex ProgressPctRegex = new(@"(\d{1,3})\s*%", RegexOptions.Compiled);
    private static readonly Regex ProgressSizeRegex = new(@"(\d+(?:\.\d+)?)\s*(KB|MB|GB)\s*/\s*(\d+(?:\.\d+)?)\s*(KB|MB|GB)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WhitespaceSplitRegex = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly Regex AnsiEscapeRegex = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

    private static readonly HashSet<string> KnownSources = new(StringComparer.OrdinalIgnoreCase)
    {
        "winget", "msstore"
    };

    // NOTE: StringComparer.OrdinalIgnoreCase — NEVER add duplicate case-insensitive keys (e.g. "Id" and "ID").
    private static readonly Dictionary<string, string> HeaderKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Name
        { "Name", "Name" }, { "SearchName", "Name" }, { "الاسم", "Name" }, { "اسم", "Name" },
        // Id
        { "Id", "Id" }, { "SearchId", "Id" }, { "المعرف", "Id" }, { "المعرّف", "Id" },
        // Version
        { "Version", "Version" }, { "SearchVersion", "Version" }, { "الإصدار", "Version" }, { "الاصدار", "Version" },
        // Available
        { "Available", "Available" }, { "AvailableHeader", "Available" }, { "متوفر", "Available" }, { "المتوفر", "Available" }, { "الإصدار المتوفر", "Available" },
        // Match
        { "Match", "Match" }, { "SearchMatch", "Match" }, { "تطابق", "Match" }, { "التطابق", "Match" },
        // Source
        { "Source", "Source" }, { "SearchSource", "Source" }, { "المصدر", "Source" }
    };

    private sealed record OemStoreAppEntry(string Id, string Name, string Publisher, string DescAr, string DescEn, string Keywords);

    private static readonly OemStoreAppEntry[] VerifiedOemStoreApps =
    {
        new("9NZ98VNK5X1S", "Intel® Application Optimization", "INTEL CORP", "تحسين أداء ألعاب Intel Core من الجيل 14 وأجهزة Legion", "Optimize gaming performance on supported Intel Core CPUs", "intel apo application optimization 14700 gaming legion"),
        new("9P8K5G2MWW6Z", "Intel® Graphics Software", "Intel® Corporation", "لوحة تحكم كرت Intel المدمج وتحديثاته", "Intel integrated graphics control panel", "intel graphics software arc igpu"),
        new("9MZNG5HZWZ1T", "Intel® Rapid Storage Technology Application", "INTEL CORP", "إدارة أقراص NVMe و RAID من Intel", "Manage Intel NVMe / RST storage controllers", "intel rapid storage rst nvme"),
        new("9N6F0JV38PH1", "Thunderbolt™ Control Center", "INTEL CORP", "إدارة منافذ Thunderbolt الرسمية", "Manage Thunderbolt ports and docks", "intel thunderbolt control center"),
        new("9PCWJKS4JSN1", "Killer™ Intelligence Center", "INTEL CORP", "تحسين شبكة Wi-Fi/LAN لبطاقات Killer", "Network prioritization for Intel Killer adapters", "intel killer intelligence center wifi"),
        new("9NF8H0H7WMLT", "NVIDIA Control Panel", "NVIDIA Corp.", "لوحة تحكم كرت NVIDIA الرسمية", "Official NVIDIA GPU Control Panel", "nvidia control panel gpu rtx"),
        new("9P2B8MCSVPLN", "Realtek Audio Control", "Realtek Semiconductor Corp", "إعدادات الصوت والسماعات الرسمية لبطاقة Realtek", "Official Realtek HD Audio control app", "realtek audio control sound console"),
        new("9WZDNCRFJ4MV", "Lenovo Vantage", "LENOVO INC.", "إعدادات جهاز Lenovo والتحديثات الرسمية", "Official Lenovo Vantage utility", "lenovo vantage legion"),
        new("9PCMMNB260TX", "Lenovo Hotkeys", "LENOVO INC", "اختصارات لوحة مفاتيح Lenovo (Fn Keys)", "Lenovo Fn hotkey OSD utility", "lenovo hotkeys fn"),
        new("9N0866FS04W8", "Dolby Access", "Dolby Laboratories", "صوت Dolby Atmos المحيطي لأجهزة Legion", "Dolby Atmos spatial audio enhancer", "dolby access atmos audio"),
        new("9N7R5S6B0ZZH", "MyASUS", "ASUSTeK COMPUTER INC.", "تطبيق ASUS الرسمي لإدارة الجهاز", "Official ASUS system management app", "asus myasus"),
    };

    private static Version ParseAppInstallerDirVersion(string dirPath)
    {
        try
        {
            string name = Path.GetFileName(dirPath);
            var parts = name.Split('_');
            if (parts.Length >= 2 && Version.TryParse(parts[1], out var v))
                return v;
        }
        catch { }
        return new Version(0, 0, 0, 0);
    }

    public static string ResolveWinGetPath()
    {
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string aliasPath = Path.Combine(localApp, @"Microsoft\WindowsApps\winget.exe");
            if (File.Exists(aliasPath)) return aliasPath;

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string winApps = Path.Combine(pf, "WindowsApps");
            if (Directory.Exists(winApps))
            {
                var latest = Directory.GetDirectories(winApps, "Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe")
                    .OrderByDescending(ParseAppInstallerDirVersion)
                    .FirstOrDefault();
                if (latest != null)
                {
                    string exe = Path.Combine(latest, "winget.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch { }
        return "winget.exe";
    }

    private static string EnsureElevatedWinGetTempDir()
    {
        string temp = Path.Combine(Path.GetTempPath(), "Win11Cleaner_WinGet");
        try { Directory.CreateDirectory(temp); } catch { }
        return temp;
    }

    public static async Task<ProcessHelper.ProcessRunResult> RunWinGetStreamingAsync(
        string arguments,
        int timeoutMs = 300_000,
        Action<string>? onLine = null,
        Action<int, string?>? onProgress = null,
        bool overrideTemp = false)
    {
        string exe = ResolveWinGetPath();
        var stdOutSb = new StringBuilder();
        var stdErrSb = new StringBuilder();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (overrideTemp)
            {
                string wingetTemp = EnsureElevatedWinGetTempDir();
                psi.EnvironmentVariables["TEMP"] = wingetTemp;
                psi.EnvironmentVariables["TMP"] = wingetTemp;
            }

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            var readOutTask = Task.Run(async () =>
            {
                char[] buf = new char[512];
                var lineBuf = new StringBuilder();
                int read;
                DateTime lastEmit = DateTime.MinValue;
                double prevMb = -1;
                DateTime prevMbAt = DateTime.MinValue;
                double smoothMbPerSec = 0;
                while ((read = await proc.StandardOutput.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                    {
                        char ch = buf[i];
                        if (ch == '\n' || ch == '\r')
                        {
                            if (lineBuf.Length > 0)
                            {
                                string rawLine = lineBuf.ToString();
                                lineBuf.Clear();
                                stdOutSb.AppendLine(rawLine);
                                ParseProgressChunk(rawLine, onProgress, ref lastEmit, ref prevMb, ref prevMbAt, ref smoothMbPerSec);
                                if (!IsSpinnerOnlyLine(rawLine))
                                    onLine?.Invoke(rawLine.Trim());
                            }
                        }
                        else
                        {
                            lineBuf.Append(ch);
                        }
                    }
                    if (lineBuf.Length > 0)
                    {
                        string partial = lineBuf.ToString();
                        ParseProgressChunk(partial, onProgress, ref lastEmit, ref prevMb, ref prevMbAt, ref smoothMbPerSec);
                    }
                }
                if (lineBuf.Length > 0)
                {
                    string rem = lineBuf.ToString();
                    stdOutSb.AppendLine(rem);
                    if (!IsSpinnerOnlyLine(rem))
                        onLine?.Invoke(rem.Trim());
                }
            });

            var readErrTask = proc.StandardError.ReadToEndAsync();

            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new ProcessHelper.ProcessRunResult(-1, stdOutSb.ToString(), L.T("انتهت مهلة تنفيذ أمر WinGet.", "WinGet command timed out."));
            }

            await Task.WhenAll(readOutTask, readErrTask);
            stdErrSb.Append(await readErrTask);
            return new ProcessHelper.ProcessRunResult(proc.ExitCode, stdOutSb.ToString(), stdErrSb.ToString());
        }
        catch (Exception ex)
        {
            return new ProcessHelper.ProcessRunResult(-1, stdOutSb.ToString(), ex.Message);
        }
    }

    private static bool IsSpinnerOnlyLine(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed.Length <= 2 && "-\\|/█▓▒░".Contains(trimmed[0])) return true;
        return trimmed.All(c => c is '█' or '▓' or '▒' or '░' or ' ' or '-' or '\\' or '|' or '/');
    }

    private static void ParseProgressChunk(
        string chunk,
        Action<int, string?>? onProgress,
        ref DateTime lastEmit,
        ref double prevMb,
        ref DateTime prevMbAt,
        ref double smoothMbPerSec)
    {
        if (onProgress == null) return;
        var now = DateTime.UtcNow;
        if ((now - lastEmit).TotalMilliseconds < 120) return;

        var mSize = ProgressSizeRegex.Match(chunk);
        if (mSize.Success &&
            double.TryParse(mSize.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double cur) &&
            double.TryParse(mSize.Groups[3].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double total) &&
            total > 0)
        {
            double curMb = ToMegabytes(cur, mSize.Groups[2].Value);
            double totMb = ToMegabytes(total, mSize.Groups[4].Value);
            int pct = (int)Math.Clamp(Math.Round((curMb * 100.0) / totMb), 0, 100);

            if (prevMb >= 0 && curMb >= prevMb && (now - prevMbAt).TotalSeconds >= 0.08)
            {
                double inst = (curMb - prevMb) / (now - prevMbAt).TotalSeconds;
                if (inst > 0)
                    smoothMbPerSec = smoothMbPerSec <= 0 ? inst : (smoothMbPerSec * 0.65) + (inst * 0.35);
                prevMb = curMb;
                prevMbAt = now;
            }
            else if (prevMb < 0 || curMb < prevMb)
            {
                prevMb = curMb;
                prevMbAt = now;
                smoothMbPerSec = 0;
            }

            string spdPart = smoothMbPerSec >= 1.0
                ? $"{smoothMbPerSec:F2} MB/s • "
                : smoothMbPerSec > 0.01
                    ? $"{smoothMbPerSec * 1024.0:F0} KB/s • "
                    : "";

            lastEmit = now;
            onProgress(pct, $"{spdPart}{curMb:F1}/{totMb:F1} MB");
            return;
        }

        var mPct = ProgressPctRegex.Match(chunk);
        if (mPct.Success && int.TryParse(mPct.Groups[1].Value, out int p) && p is >= 0 and <= 100)
        {
            lastEmit = now;
            onProgress(p, null);
        }
    }

    private static double ToMegabytes(double value, string unit) => unit.ToUpperInvariant() switch
    {
        "GB" => value * 1024.0,
        "KB" => value / 1024.0,
        _ => value
    };

    /// <summary>
    /// Fallback for per-user packages returning 0x8A15007D when Win11Cleaner runs elevated.
    /// Executes winget once via a temporary LeastPrivilege scheduled task under the active interactive user.
    /// </summary>
    private static async Task<int> RunWinGetNonElevatedFallbackAsync(string wingetArgs, Action<string>? log)
    {
        const string tempTaskName = @"\Win11Cleaner\NonElevatedWingetOnce";
        string tempDir = EnsureElevatedWinGetTempDir();
        string stamp = Guid.NewGuid().ToString("N")[..8];
        string exitFile = Path.Combine(tempDir, $"exit_{stamp}.txt");
        string logFile = Path.Combine(tempDir, $"out_{stamp}.txt");
        string batFile = Path.Combine(tempDir, $"run_{stamp}.cmd");
        string xmlFile = Path.Combine(tempDir, $"task_{stamp}.xml");

        try
        {
            string exe = ResolveWinGetPath();
            string bat = $"@echo off\r\nchcp 65001 >nul\r\n\"{exe}\" {wingetArgs} > \"{logFile}\" 2>&1\r\necho %errorlevel% > \"{exitFile}\"\r\n";
            await File.WriteAllTextAsync(batFile, bat, new UTF8Encoding(false));

            string userSid = WindowsIdentity.GetCurrent().User?.Value ?? "";
            if (string.IsNullOrEmpty(userSid)) return -1;

            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><URI>{tempTaskName}</URI></RegistrationInfo>
  <Triggers/>
  <Principals>
    <Principal id=""User"">
      <UserId>{userSid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""User"">
    <Exec>
      <Command>cmd.exe</Command>
      <Arguments>/c ""{SecurityElement.Escape(batFile)}""</Arguments>
    </Exec>
  </Actions>
</Task>";
            await File.WriteAllTextAsync(xmlFile, xml, Encoding.Unicode);

            var create = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{tempTaskName}\" /XML \"{xmlFile}\" /F", 20_000);
            if (create.ExitCode != 0)
                return -1;

            await ProcessHelper.RunAsync("schtasks.exe", $"/Run /TN \"{tempTaskName}\"", 15_000);

            DateTime deadline = DateTime.UtcNow.AddMinutes(8);
            while (DateTime.UtcNow < deadline && !File.Exists(exitFile))
                await Task.Delay(1000);

            if (File.Exists(logFile))
            {
                foreach (string line in (await File.ReadAllLinesAsync(logFile, Encoding.UTF8)).TakeLast(20))
                {
                    if (!string.IsNullOrWhiteSpace(line) && !IsSpinnerOnlyLine(line))
                        log?.Invoke(line.Trim());
                }
            }

            if (File.Exists(exitFile) && int.TryParse((await File.ReadAllTextAsync(exitFile)).Trim(), out int code))
                return code;

            return -1;
        }
        catch
        {
            return -1;
        }
        finally
        {
            try { await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{tempTaskName}\" /F", 10_000); } catch { }
            foreach (string f in new[] { exitFile, logFile, batFile, xmlFile })
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            }
        }
    }

    // ==================== REGISTRY ARP DISCOVERY ====================

    public static List<ManagedPackageItem> ReadRegistryInstalledApps()
    {
        var results = new List<ManagedPackageItem>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        (RegistryKey Root, string Path, string HiveName)[] roots =
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM"),
            (Registry.CurrentUser,  @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKCU")
        };

        foreach (var (root, subPath, hiveName) in roots)
        {
            try
            {
                using var parent = root.OpenSubKey(subPath, writable: false);
                if (parent == null) continue;

                foreach (string keyName in parent.GetSubKeyNames())
                {
                    using var k = parent.OpenSubKey(keyName, writable: false);
                    if (k == null) continue;

                    string displayName = k.GetValue("DisplayName")?.ToString()?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(displayName)) continue;

                    object? sysComp = k.GetValue("SystemComponent");
                    if (sysComp is int sc && sc == 1) continue;

                    string parentKey = k.GetValue("ParentKeyName")?.ToString() ?? "";
                    if (!string.IsNullOrWhiteSpace(parentKey)) continue;

                    string releaseType = k.GetValue("ReleaseType")?.ToString() ?? "";
                    if (releaseType.Equals("Security Update", StringComparison.OrdinalIgnoreCase) ||
                        releaseType.Equals("Update", StringComparison.OrdinalIgnoreCase) ||
                        releaseType.Equals("Hotfix", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string version = k.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "";
                    string dedup = $"{displayName}|{version}".ToLowerInvariant();
                    if (!seenKeys.Add(dedup)) continue;

                    string publisher = k.GetValue("Publisher")?.ToString()?.Trim() ?? "";
                    string installLoc = k.GetValue("InstallLocation")?.ToString()?.Trim().Trim('"') ?? "";
                    string uninstallStr = k.GetValue("UninstallString")?.ToString()?.Trim() ?? "";
                    string quietUninstall = k.GetValue("QuietUninstallString")?.ToString()?.Trim() ?? "";
                    string displayIcon = k.GetValue("DisplayIcon")?.ToString()?.Trim() ?? "";
                    double? estMb = null;
                    if (k.GetValue("EstimatedSize") is int estKb && estKb > 0)
                        estMb = Math.Round(estKb / 1024.0, 1);

                    if (string.IsNullOrWhiteSpace(uninstallStr) && string.IsNullOrWhiteSpace(quietUninstall))
                        continue;

                    DateTime? installDate = ResolveInstallDate(k, installLoc);

                    results.Add(new ManagedPackageItem
                    {
                        Id = "",
                        Name = displayName,
                        InstalledVersion = version,
                        Source = "local",
                        Publisher = publisher,
                        InstallLocation = installLoc,
                        UninstallString = uninstallStr,
                        QuietUninstallString = quietUninstall,
                        UninstallRegistryKeyPath = $@"{hiveName}\{subPath}\{keyName}",
                        DisplayIconPath = displayIcon,
                        EstimatedSizeMB = estMb,
                        InstallDate = installDate
                    });
                }
            }
            catch { }
        }

        return results.OrderByDescending(a => a.InstallDateSortKey).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static DateTime? ResolveInstallDate(RegistryKey k, string installLoc)
    {
        try
        {
            string? raw = k.GetValue("InstallDate")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string[] fmts = { "yyyyMMdd", "yyyy-MM-dd", "yyyy/MM/dd", "MM/dd/yyyy", "dd/MM/yyyy" };
                if (DateTime.TryParseExact(raw, fmts, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed) &&
                    parsed.Year >= 2000 && parsed.Year <= DateTime.Now.Year + 1)
                    return parsed;
                if (DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedAny) &&
                    parsedAny.Year >= 2000 && parsedAny.Year <= DateTime.Now.Year + 1)
                    return parsedAny;
            }
        }
        catch { }

        try
        {
            if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
            {
                var dt = Directory.GetCreationTime(installLoc);
                if (dt.Year >= 2000 && dt.Year <= DateTime.Now.Year + 1)
                    return dt;
            }
        }
        catch { }

        try
        {
            uint classLen = 0;
            if (RegQueryInfoKey(k.Handle, null, ref classLen, IntPtr.Zero, out _, out _, out _, out _, out _, out _, out _, out long ft) == 0 && ft > 0)
            {
                var dt = DateTime.FromFileTime(ft);
                if (dt.Year >= 2000 && dt.Year <= DateTime.Now.Year + 1)
                    return dt;
            }
        }
        catch { }

        return null;
    }

    // ==================== PIN / IGNORE STORE ====================

    public static HashSet<string> LoadLocalIgnoredIds()
    {
        try
        {
            if (File.Exists(RuntimePaths.IgnoredPackagesPath))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RuntimePaths.IgnoredPackagesPath, Encoding.UTF8), JsonOpts);
                if (list != null)
                    return new HashSet<string>(list.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public static void SaveLocalIgnoredIds(IEnumerable<string> ids)
    {
        var sorted = ids.Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(RuntimePaths.IgnoredPackagesPath)!);
        File.WriteAllText(RuntimePaths.IgnoredPackagesPath, JsonSerializer.Serialize(sorted, JsonOpts), new UTF8Encoding(false));
    }

    public static async Task<HashSet<string>> LoadAllPinnedOrIgnoredIdsAsync()
    {
        var set = LoadLocalIgnoredIds();
        try
        {
            var r = await RunWinGetStreamingAsync("pin list --accept-source-agreements --disable-interactivity", 25_000);
            if (r.ExitCode == 0)
            {
                foreach (var row in ParseWinGetTable(r.StdOut, expectAvailableCol: false))
                {
                    if (!string.IsNullOrWhiteSpace(row.Id))
                        set.Add(row.Id);
                }
            }
        }
        catch { }
        return set;
    }

    public static async Task<bool> SetPackagePinnedOrIgnoredAsync(ManagedPackageItem pkg, bool pin, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(pkg.Id)) return false;

        var ignored = LoadLocalIgnoredIds();
        if (pin) ignored.Add(pkg.Id);
        else ignored.Remove(pkg.Id);
        SaveLocalIgnoredIds(ignored);

        string args = pin
            ? $"pin add --id \"{pkg.Id}\" --exact --blocking --accept-source-agreements --disable-interactivity"
            : $"pin remove --id \"{pkg.Id}\" --exact --accept-source-agreements --disable-interactivity";

        var r = await RunWinGetStreamingAsync(args, 30_000);
        pkg.IsPinnedOrIgnored = pin;
        log?.Invoke(pin
            ? L.T($"[تثبيت/تجاهل] تم تجاهل تحديثات {pkg.Name} ({pkg.Id}) بشكل دائم.", $"[Ignored] Permanently ignored updates for {pkg.Name} ({pkg.Id}).")
            : L.T($"[إلغاء التجاهل] تم إعادة تفعيل تحديثات {pkg.Name} ({pkg.Id}).", $"[Unignored] Re-enabled updates for {pkg.Name} ({pkg.Id})."));
        return r.ExitCode == 0 || pin;
    }

    private static async Task<string> RunWinGetUtf8FileFallbackAsync(string wingetArgs, int timeoutMs = 90_000)
    {
        string tempDir = EnsureElevatedWinGetTempDir();
        string stamp = Guid.NewGuid().ToString("N")[..8];
        string outFile = Path.Combine(tempDir, $"wg_utf8_{stamp}.txt");
        try
        {
            string exe = ResolveWinGetPath();
            string cmdArgs = $"/d /s /c \"chcp 65001 >nul & \"{exe}\" {wingetArgs} > \"{outFile}\" 2>&1\"";
            await ProcessHelper.RunAsync("cmd.exe", cmdArgs, timeoutMs);
            if (File.Exists(outFile))
                return await File.ReadAllTextAsync(outFile, Encoding.UTF8);
        }
        catch { }
        finally
        {
            try { if (File.Exists(outFile)) File.Delete(outFile); } catch { }
        }
        return "";
    }

    // ==================== FULL MERGED SCAN & UPDATES ====================

    public static async Task<List<ManagedPackageItem>> ScanInstalledAndUpdatesAsync(
        Action<string>? log,
        bool saveLatestUbundle = true,
        bool refreshSources = true)
    {
        log?.Invoke(L.T("جارٍ فحص البرامج المثبّتة والتحديثات المتاحة (WinGet + Microsoft Store + Registry + AppX)...",
                        "Scanning installed apps and available updates (WinGet + Microsoft Store + Registry + AppX)..."));

        var arpApps = ReadRegistryInstalledApps();
        var pinnedIds = await LoadAllPinnedOrIgnoredIdsAsync();
        var appxDatesTask = AppxScannerService.GetAppxInstallDateMapAsync();
        var byId = new Dictionary<string, ManagedPackageItem>(StringComparer.OrdinalIgnoreCase);

        // 0. Best-effort WinGet source index refresh so newly published updates appear immediately
        if (refreshSources)
        {
            try { await RunWinGetStreamingAsync("source update --accept-source-agreements --disable-interactivity", 25_000); } catch { }
        }

        // 1. Structured JSON via winget export (100% immune to Arabic/localized column widths and 120-col truncation)
        string exportPath = Path.Combine(EnsureElevatedWinGetTempDir(), $"export_{Guid.NewGuid():N}.json");
        try
        {
            var expRes = await RunWinGetStreamingAsync(
                $"export -o \"{exportPath}\" --include-versions --accept-source-agreements --disable-interactivity",
                90_000);
            if (File.Exists(exportPath))
            {
                var doc = ImportWinGetExportJson(await File.ReadAllTextAsync(exportPath, Encoding.UTF8));
                foreach (var p in doc.packages)
                {
                    if (string.IsNullOrWhiteSpace(p.Id)) continue;
                    byId[p.Id] = new ManagedPackageItem
                    {
                        Id = p.Id,
                        Name = string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name,
                        InstalledVersion = p.Version,
                        Source = NormalizeSource(p.Source),
                        IsStoreApp = p.Source.Equals("msstore", StringComparison.OrdinalIgnoreCase),
                        IsPinnedOrIgnored = pinnedIds.Contains(p.Id)
                    };
                }
            }
            else if (expRes.ExitCode != 0)
            {
                log?.Invoke(L.T("[تنبيه] استخدام القراءة المباشرة من winget list كاحتياط.", "[Notice] Falling back to direct winget list parsing."));
            }
        }
        catch { }
        finally
        {
            try { if (File.Exists(exportPath)) File.Delete(exportPath); } catch { }
        }

        // 2. winget list (adds friendly names & Store packages not returned by export)
        var listRes = await RunWinGetStreamingAsync("list --accept-source-agreements --disable-interactivity", 90_000);
        if (!string.IsNullOrWhiteSpace(listRes.StdOut))
        {
            foreach (var row in ParseWinGetTable(listRes.StdOut, expectAvailableCol: false))
            {
                string cleanId = TrimTruncationEllipsis(row.Id);
                if (string.IsNullOrWhiteSpace(cleanId)) continue;
                string src = NormalizeSource(row.Source);
                if (string.IsNullOrWhiteSpace(row.Source))
                {
                    if (!byId.ContainsKey(cleanId)) continue;
                    src = byId[cleanId].Source;
                }

                if (!byId.TryGetValue(cleanId, out var existing))
                {
                    existing = FindByTruncatedIdOrName(byId, row.Id, row.Name);
                }

                if (existing == null)
                {
                    byId[cleanId] = new ManagedPackageItem
                    {
                        Id = cleanId,
                        Name = string.IsNullOrWhiteSpace(row.Name) ? cleanId : TrimTruncationEllipsis(row.Name),
                        InstalledVersion = row.Version,
                        Source = src,
                        IsStoreApp = src == "msstore",
                        IsPinnedOrIgnored = pinnedIds.Contains(cleanId)
                    };
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(row.Name) && !row.Name.Equals(row.Id, StringComparison.OrdinalIgnoreCase))
                        existing.Name = TrimTruncationEllipsis(row.Name);
                    if (string.IsNullOrWhiteSpace(existing.InstalledVersion))
                        existing.InstalledVersion = row.Version;
                }
            }
        }

        // 3. Multi-source update detection with 120-col ellipsis resolution & UTF-8 cmd fallback
        int MergeUpgradeRows(string rawOutput)
        {
            int added = 0;
            if (string.IsNullOrWhiteSpace(rawOutput)) return 0;
            foreach (var row in ParseWinGetTable(rawOutput, expectAvailableCol: true))
            {
                string cleanId = TrimTruncationEllipsis(row.Id);
                if (string.IsNullOrWhiteSpace(cleanId) || string.IsNullOrWhiteSpace(row.Available)) continue;

                string src = NormalizeSource(row.Source);
                if (src == "local") src = GuessSourceFromId(cleanId);

                var item = byId.TryGetValue(cleanId, out var exact)
                    ? exact
                    : FindByTruncatedIdOrName(byId, row.Id, row.Name);

                if (item == null)
                {
                    item = new ManagedPackageItem
                    {
                        Id = cleanId,
                        Name = string.IsNullOrWhiteSpace(row.Name) ? cleanId : TrimTruncationEllipsis(row.Name),
                        InstalledVersion = row.Version,
                        Source = src,
                        IsStoreApp = src == "msstore",
                        IsPinnedOrIgnored = pinnedIds.Contains(cleanId)
                    };
                    byId[cleanId] = item;
                }
                else if (!string.IsNullOrWhiteSpace(row.Name) &&
                         (string.IsNullOrWhiteSpace(item.Name) || item.Name.Equals(item.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    item.Name = TrimTruncationEllipsis(row.Name);
                }

                bool wasUpdated = item.HasUpdate;
                item.AvailableVersion = row.Available;
                item.HasUpdate = true;
                if (pinnedIds.Contains(item.Id))
                    item.IsPinnedOrIgnored = true;
                if (!string.IsNullOrWhiteSpace(row.Version) && string.IsNullOrWhiteSpace(item.InstalledVersion))
                    item.InstalledVersion = row.Version;
                if (!wasUpdated) added++;
            }
            return added;
        }

        const string upgradeArgs = "upgrade --include-unknown --accept-source-agreements --disable-interactivity";
        var updRes = await RunWinGetStreamingAsync(upgradeArgs, 90_000);
        int foundFromUpgrade = MergeUpgradeRows(updRes.StdOut);

        var listUpdRes = await RunWinGetStreamingAsync("list --upgrade-available --include-unknown --accept-source-agreements --disable-interactivity", 90_000);
        int foundFromList = MergeUpgradeRows(listUpdRes.StdOut);

        // Fallback A: UTF-8 cmd.exe file redirect if direct pipe returned 0 updates while apps exist
        if (foundFromUpgrade == 0 && foundFromList == 0 && byId.Count > 0)
        {
            string fallbackOut = await RunWinGetUtf8FileFallbackAsync(upgradeArgs, 90_000);
            int fbCount = MergeUpgradeRows(fallbackOut);
            if (fbCount > 0)
            {
                log?.Invoke(L.T(
                    $"[WinGet] تم رصد {fbCount} تحديث متاح عبر القراءة الاحتياطية.",
                    $"[WinGet] Detected {fbCount} update(s) via UTF-8 fallback parser."));
            }
        }

        // Explicit probe for Microsoft.AppInstaller if not already flagged
        if (!byId.Values.Any(p => p.Id.Equals("Microsoft.AppInstaller", StringComparison.OrdinalIgnoreCase) && p.HasUpdate))
        {
            var appInstRes = await RunWinGetStreamingAsync(
                "list --id Microsoft.AppInstaller --exact --upgrade-available --include-unknown --accept-source-agreements --disable-interactivity",
                30_000);
            MergeUpgradeRows(appInstRes.StdOut);
        }

        int updatesCount = byId.Values.Count(p => p.HasUpdate && !p.IsPinnedOrIgnored);

        // 4. Enrich WinGet items with Registry ARP metadata (InstallLocation, Publisher, UninstallString, DisplayIcon, Size, InstallDate)
        var merged = byId.Values.ToList();
        var matchedArp = new HashSet<ManagedPackageItem>();
        foreach (var pkg in merged)
        {
            var match = FindBestArpMatch(pkg, arpApps, matchedArp);
            if (match != null)
            {
                matchedArp.Add(match);
                pkg.Publisher = match.Publisher;
                pkg.InstallLocation = match.InstallLocation;
                pkg.UninstallString = match.UninstallString;
                pkg.QuietUninstallString = match.QuietUninstallString;
                pkg.UninstallRegistryKeyPath = match.UninstallRegistryKeyPath;
                if (string.IsNullOrWhiteSpace(pkg.DisplayIconPath))
                    pkg.DisplayIconPath = match.DisplayIconPath;
                pkg.EstimatedSizeMB = match.EstimatedSizeMB;
                pkg.InstallDate ??= match.InstallDate;
                if (string.IsNullOrWhiteSpace(pkg.Name) || pkg.Name.Equals(pkg.Id, StringComparison.OrdinalIgnoreCase))
                    pkg.Name = match.Name;
                if (string.IsNullOrWhiteSpace(pkg.InstalledVersion))
                    pkg.InstalledVersion = match.InstalledVersion;
            }
        }

        // 5. Enrich Store/MSIX packages with AppX install folder dates
        try
        {
            var appxDates = await appxDatesTask;
            foreach (var pkg in merged)
            {
                if (pkg.InstallDate.HasValue) continue;
                if (!string.IsNullOrWhiteSpace(pkg.Id) && appxDates.TryGetValue(pkg.Id, out var d1))
                    pkg.InstallDate = d1;
                else if (!string.IsNullOrWhiteSpace(pkg.Name))
                {
                    var hit = appxDates.FirstOrDefault(kv =>
                        kv.Key.Equals(pkg.Name, StringComparison.OrdinalIgnoreCase) ||
                        (pkg.Id.Length >= 6 && kv.Key.Contains(pkg.Id, StringComparison.OrdinalIgnoreCase)) ||
                        (pkg.Name.Length >= 6 && kv.Key.Contains(pkg.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)));
                    if (hit.Value != default) pkg.InstallDate = hit.Value;
                }
            }
        }
        catch { }

        // 6. Append unmatched Win32 desktop apps so Deep Uninstaller sees EVERY installed app
        foreach (var arp in arpApps)
        {
            if (!matchedArp.Contains(arp))
                merged.Add(arp);
        }

        // 7. Resolve small frozen WPF app icon for EVERY row (runs fast via SHGetFileInfo + cache)
        foreach (var pkg in merged)
        {
            pkg.AppIcon = AppIconExtractor.ResolveIconForPackage(
                pkg.Id,
                pkg.DisplayIconPath,
                pkg.InstallLocation,
                pkg.UninstallString,
                pkg.Source);
        }

        // Default order: newest installed first, then alphabetical name
        var ordered = merged
            .OrderByDescending(p => p.InstallDateSortKey)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (saveLatestUbundle)
        {
            try
            {
                SaveUbundleToFile(RuntimePaths.LatestUbundlePath, BuildUbundleFromInstalled(ordered, pinnedIds));
            }
            catch { }
        }

        log?.Invoke(L.T(
            $"[تم] تم فحص {ordered.Count} برنامجاً ({byId.Count} عبر WinGet/Store) — التحديثات المتاحة: {updatesCount}.",
            $"[Done] Scanned {ordered.Count} app(s) ({byId.Count} via WinGet/Store) — Available updates: {updatesCount}."));
        return ordered;
    }

    private static string TrimTruncationEllipsis(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        string t = s.Trim();
        if (t.EndsWith('…')) t = t.TrimEnd('…').Trim();
        if (t.EndsWith("...", StringComparison.Ordinal)) t = t[..^3].Trim();
        return t;
    }

    private static ManagedPackageItem? FindByTruncatedIdOrName(
        Dictionary<string, ManagedPackageItem> byId,
        string rawId,
        string rawName)
    {
        bool idTruncated = rawId.EndsWith('…') || rawId.EndsWith("...", StringComparison.Ordinal);
        string cleanId = TrimTruncationEllipsis(rawId);
        if (cleanId.Length >= 8)
        {
            var matchByPrefix = byId.Values.FirstOrDefault(p =>
                p.Id.StartsWith(cleanId, StringComparison.OrdinalIgnoreCase));
            if (matchByPrefix != null && (idTruncated || cleanId.Length >= 18))
                return matchByPrefix;
        }

        string cleanName = TrimTruncationEllipsis(rawName);
        if (cleanName.Length >= 3)
        {
            var exactName = byId.Values.FirstOrDefault(p =>
                p.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase));
            if (exactName != null) return exactName;

            if (rawName.EndsWith('…') || rawName.EndsWith("...", StringComparison.Ordinal))
            {
                var prefName = byId.Values.FirstOrDefault(p =>
                    p.Name.StartsWith(cleanName, StringComparison.OrdinalIgnoreCase));
                if (prefName != null) return prefName;
            }
        }
        return null;
    }

    private static ManagedPackageItem? FindBestArpMatch(
        ManagedPackageItem pkg,
        List<ManagedPackageItem> arpApps,
        HashSet<ManagedPackageItem> used)
    {
        string nameLow = (pkg.Name ?? "").Trim().ToLowerInvariant();
        string pkgCore = DeepUninstallerService.CleanProductToken(pkg.Name ?? "").ToLowerInvariant();
        string idLast = (pkg.Id ?? "").Split('.').LastOrDefault()?.Trim().ToLowerInvariant() ?? "";

        foreach (var a in arpApps)
        {
            if (used.Contains(a)) continue;
            if (!string.IsNullOrEmpty(nameLow) && a.Name.Equals(pkg.Name, StringComparison.OrdinalIgnoreCase))
                return a;
        }

        if (pkgCore.Length >= 3)
        {
            foreach (var a in arpApps)
            {
                if (used.Contains(a)) continue;
                string arpCore = DeepUninstallerService.CleanProductToken(a.Name).ToLowerInvariant();
                if (arpCore.Equals(pkgCore, StringComparison.OrdinalIgnoreCase))
                    return a;
            }
        }

        if (pkgCore.Length >= 5)
        {
            foreach (var a in arpApps)
            {
                if (used.Contains(a)) continue;
                string arpCore = DeepUninstallerService.CleanProductToken(a.Name).ToLowerInvariant();
                if (arpCore.Length >= 5 &&
                    (arpCore.StartsWith(pkgCore + " ", StringComparison.OrdinalIgnoreCase) ||
                     pkgCore.StartsWith(arpCore + " ", StringComparison.OrdinalIgnoreCase)))
                {
                    return a;
                }
            }
        }

        if (idLast.Length >= 5)
        {
            foreach (var a in arpApps)
            {
                if (used.Contains(a)) continue;
                string arpCompact = DeepUninstallerService.CleanProductToken(a.Name).Replace(" ", "");
                if (arpCompact.Equals(idLast, StringComparison.OrdinalIgnoreCase))
                    return a;
            }
        }
        return null;
    }

    // ==================== SEARCH, INSTALL, UPDATE & REPAIR ====================

    public static async Task<List<ManagedPackageItem>> SearchCatalogAsync(string query, Action<string>? log)
    {
        string clean = (query ?? "").Trim().Replace("\"", "");
        if (clean.Length < 2) return new List<ManagedPackageItem>();

        log?.Invoke(L.T($"جارٍ البحث في WinGet ومتجر Microsoft عن: {clean} ...",
                        $"Searching WinGet + Microsoft Store for: {clean} ..."));

        var results = new List<ManagedPackageItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddUnique(ManagedPackageItem item)
        {
            if (string.IsNullOrWhiteSpace(item.Id)) return;
            if (!seen.Add(item.Id)) return;
            item.AppIcon ??= AppIconExtractor.GetDefaultIcon(item.Source);
            results.Add(item);
        }

        // 1. Direct Microsoft Store URL or Product ID lookup (handles hidden OEM HSA apps like 9NZ98VNK5X1S)
        string? directStoreId = ExtractStoreProductId(clean);
        var oemMatches = VerifiedOemStoreApps.Where(o =>
            o.Id.Equals(directStoreId ?? "", StringComparison.OrdinalIgnoreCase) ||
            o.Name.Contains(clean, StringComparison.OrdinalIgnoreCase) ||
            o.Keywords.Contains(clean, StringComparison.OrdinalIgnoreCase) ||
            clean.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                 .All(tok => tok.Length >= 2 && (o.Name.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                                                  o.Keywords.Contains(tok, StringComparison.OrdinalIgnoreCase))))
            .ToList();

        foreach (var oem in oemMatches)
        {
            AddUnique(new ManagedPackageItem
            {
                Id = oem.Id,
                Name = oem.Name,
                Publisher = oem.Publisher,
                Source = "msstore",
                IsStoreApp = true,
                InstalledVersion = L.T("متجر Microsoft (OEM)", "Microsoft Store (OEM)")
            });
        }

        // 2. Run WinGet search + Live Microsoft Store Web API search + optional PDP lookup in parallel
        var wingetTask = RunWinGetStreamingAsync(
            $"search --query \"{clean}\" --source winget --count 40 --accept-source-agreements --disable-interactivity",
            45_000);
        var storeApiTask = SearchMicrosoftStoreWebApiAsync(clean);
        var pdpTask = !string.IsNullOrWhiteSpace(directStoreId)
            ? FetchStorePdpItemAsync(directStoreId)
            : Task.FromResult<ManagedPackageItem?>(null);

        await Task.WhenAll(wingetTask, storeApiTask, pdpTask);

        if (pdpTask.Result != null)
            AddUnique(pdpTask.Result);

        foreach (var st in storeApiTask.Result)
            AddUnique(st);

        var r = wingetTask.Result;
        foreach (var x in ParseWinGetTable(r.StdOut, expectAvailableCol: false).Take(50))
        {
            string cleanId = TrimTruncationEllipsis(x.Id);
            if (string.IsNullOrWhiteSpace(cleanId)) continue;
            string src = NormalizeSource(x.Source);
            if (src == "local") src = GuessSourceFromId(cleanId);
            AddUnique(new ManagedPackageItem
            {
                Id = cleanId,
                Name = string.IsNullOrWhiteSpace(x.Name) ? cleanId : TrimTruncationEllipsis(x.Name),
                InstalledVersion = x.Version,
                Source = src,
                IsStoreApp = src == "msstore"
            });
        }

        // Fire background Store icon loads (non-blocking)
        foreach (var item in results.Where(i => !string.IsNullOrWhiteSpace(i.RemoteIconUrl)).Take(25))
            _ = AppIconExtractor.LoadRemoteIconAsync(item);

        log?.Invoke(L.T($"[نتائج البحث] تم العثور على {results.Count} نتيجة.", $"[Search] Found {results.Count} result(s)."));
        return results;
    }

    private static string? ExtractStoreProductId(string input)
    {
        var urlMatch = Regex.Match(input, @"apps\.microsoft\.com/(?:[a-z-]+/)?(?:detail|store/detail)/(?:[^/\s]+/)?([A-Za-z0-9]{12,14})", RegexOptions.IgnoreCase);
        if (urlMatch.Success) return urlMatch.Groups[1].Value.ToUpperInvariant();
        if (Regex.IsMatch(input.Trim(), @"^(?:9[A-Za-z0-9]{11}|XP[A-Za-z0-9]{12})$", RegexOptions.IgnoreCase))
            return input.Trim().ToUpperInvariant();
        return null;
    }

    private static async Task<List<ManagedPackageItem>> SearchMicrosoftStoreWebApiAsync(string query)
    {
        var list = new List<ManagedPackageItem>();
        try
        {
            string url = $"https://apps.microsoft.com/api/products/search?gl=US&hl=en-us&query={Uri.EscapeDataString(query)}&cursor=";
            using var resp = await StoreHttp.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return list;

            string json = await resp.Content.ReadAsStringAsync();
            var root = JsonNode.Parse(json);
            if (root?["productsList"] is not JsonArray products) return list;

            foreach (var p in products.Take(25))
            {
                if (p is not JsonObject obj) continue;
                string id = obj["productId"]?.ToString() ?? "";
                string title = obj["title"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) continue;

                string pub = obj["publisherName"]?.ToString() ?? "";
                string price = obj["displayPrice"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(price)) price = "MS Store";

                string iconUrl = "";
                if (obj["images"] is JsonArray imgs && imgs.Count > 0)
                    iconUrl = imgs[0]?["url"]?.ToString() ?? "";

                list.Add(new ManagedPackageItem
                {
                    Id = id,
                    Name = title,
                    Publisher = pub,
                    InstalledVersion = price,
                    Source = "msstore",
                    IsStoreApp = true,
                    RemoteIconUrl = iconUrl,
                    AppIcon = AppIconExtractor.GetDefaultIcon("msstore")
                });
            }
        }
        catch { }
        return list;
    }

    private static async Task<ManagedPackageItem?> FetchStorePdpItemAsync(string productId)
    {
        try
        {
            string url = $"https://apps.microsoft.com/api/pages/pdp?productId={Uri.EscapeDataString(productId)}&gl=US&hl=en-us";
            using var resp = await StoreHttp.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync();
            var root = JsonNode.Parse(json);
            var prod = root?["product"] ?? root;
            string title = prod?["title"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(title)) return null;

            string pub = prod?["publisherName"]?.ToString() ?? "";
            string iconUrl = prod?["iconUrl"]?.ToString() ?? "";
            return new ManagedPackageItem
            {
                Id = productId.ToUpperInvariant(),
                Name = title,
                Publisher = pub,
                InstalledVersion = L.T("متجر Microsoft", "Microsoft Store"),
                Source = "msstore",
                IsStoreApp = true,
                RemoteIconUrl = iconUrl,
                AppIcon = AppIconExtractor.GetDefaultIcon("msstore")
            };
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(bool Ok, bool NeedsReboot, int ExitCode)> InstallOrUpdatePackageAsync(
        ManagedPackageItem pkg,
        bool isUpgrade,
        bool interactive,
        Action<string>? log,
        Action<int, string?>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(pkg.Id))
            return (false, false, -1);

        string verb = isUpgrade ? "upgrade" : "install";
        bool looksLikeStoreId = pkg.Source.Equals("msstore", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(pkg.Id, @"^(?:9[A-Z0-9]{11}|XP[A-Z0-9]{12})$", RegexOptions.IgnoreCase);
        string srcArg = pkg.Source is "winget" or "msstore" ? $"--source {pkg.Source}" : (looksLikeStoreId ? "--source msstore" : "");
        string modeArg = interactive ? "--interactive" : "--silent --disable-interactivity";
        string args = $"{verb} --id \"{pkg.Id}\" --exact {srcArg} {modeArg} --accept-source-agreements --accept-package-agreements";

        log?.Invoke(L.T(
            $"[{verb.ToUpperInvariant()}] {pkg.Name} ({pkg.Id}) ...",
            $"[{verb.ToUpperInvariant()}] {pkg.Name} ({pkg.Id}) ..."));

        var res = await RunWinGetStreamingAsync(args, 420_000, onLine: log, onProgress: onProgress, overrideTemp: true);

        // Critical elevated-admin fix discovered in UniGetUI: retry per-user apps (0x8A15007D) or AppInstaller (0x800704C7) non-elevated
        if (res.ExitCode == ErrorPerUserElevatedNotSupported ||
            (pkg.Id.Equals("Microsoft.AppInstaller", StringComparison.OrdinalIgnoreCase) && res.ExitCode == ErrorUserCanceled))
        {
            log?.Invoke(L.T(
                $"[معالجة تلقائية] إعادة محاولة تثبيت/تحديث {pkg.Name} بصلاحية المستخدم العادي (0x{res.ExitCode:X8})...",
                $"[Auto-Fix] Retrying {pkg.Name} non-elevated (0x{res.ExitCode:X8})..."));
            int code = await RunWinGetNonElevatedFallbackAsync(args, log);
            if (code == 0 || code == ErrorNoApplicableUpgrade || code == ErrorRebootRequired)
                return (true, code == ErrorRebootRequired, code);

            // Final official Microsoft fallback for App Installer / WinGet self-update
            if (pkg.Id.Equals("Microsoft.AppInstaller", StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke(L.T(
                    "[معالجة App Installer] جارٍ التحديث المباشر من رابط مايكروسوفت الرسمي (https://aka.ms/getwinget)...",
                    "[App Installer Fix] Updating directly via official Microsoft link (https://aka.ms/getwinget)..."));
                var psFix = await ProcessHelper.RunPowerShellAsync(
                    "Add-AppxPackage -Path 'https://aka.ms/getwinget' -ForceApplicationShutdown -ErrorAction Stop",
                    180_000);
                if (psFix.ExitCode == 0)
                {
                    log?.Invoke(L.T("[تم] تم تحديث App Installer (WinGet) بنجاح من مايكروسوفت!", "[Done] App Installer (WinGet) updated from Microsoft!"));
                    return (true, false, 0);
                }
            }
            return (false, false, code);
        }

        if (res.ExitCode == ErrorRebootRequired)
        {
            log?.Invoke(L.T($"[نجح — يتطلب إعادة تشغيل] {pkg.Name}", $"[OK — Reboot Required] {pkg.Name}"));
            return (true, true, res.ExitCode);
        }

        if (res.ExitCode == 0 || res.ExitCode == ErrorNoApplicableUpgrade)
        {
            log?.Invoke(L.T($"[تم] اكتملت العملية بنجاح: {pkg.Name}", $"[Done] Succeeded: {pkg.Name}"));
            return (true, false, res.ExitCode);
        }

        // Hidden/hardware-gated OEM Microsoft Store apps (e.g. Intel® Application Optimization 9NZ98VNK5X1S)
        // return DataNotFound (0x8A150014) in WinGet CLI; launch native Microsoft Store mini-installer popup directly!
        if (!isUpgrade && looksLikeStoreId)
        {
            try
            {
                string storeUri = $"ms-windows-store://pdp/?ProductId={pkg.Id}&mode=mini";
                ProcessHelper.LaunchDetached(storeUri);
                log?.Invoke(L.T(
                    $"[متجر Microsoft] تم فتح نافذة التثبيت المباشر للتطبيق: {pkg.Name} ({pkg.Id}).",
                    $"[Microsoft Store] Opened direct Store mini-installer for: {pkg.Name} ({pkg.Id})."));
                return (true, false, 0);
            }
            catch { }
        }

        log?.Invoke(L.T($"[تنبيه] فشلت العملية لـ {pkg.Name} (رمز: 0x{res.ExitCode:X8}).",
                        $"[Notice] Operation failed for {pkg.Name} (code: 0x{res.ExitCode:X8})."));
        return (false, false, res.ExitCode);
    }

    public static async Task<bool> RepairWinGetAsync(Action<string>? log)
    {
        log?.Invoke(L.T("جارٍ إصلاح وتحديث محرك WinGet ومصادره...", "Repairing and resetting WinGet package manager & sources..."));

        try
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "WinGet");
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
        catch { }

        await ProcessHelper.RunAsync("taskkill.exe", "/IM WindowsPackageManagerServer.exe /F", 10_000);
        await ProcessHelper.RunAsync("taskkill.exe", "/IM winget.exe /F", 10_000);

        var reset = await RunWinGetStreamingAsync("source reset --force", 60_000, log);
        var ps = await ProcessHelper.RunPowerShellAsync(@"
            $ErrorActionPreference = 'SilentlyContinue'
            if (Get-Command Repair-WinGetPackageManager -ErrorAction SilentlyContinue) {
                Repair-WinGetPackageManager -Force -Latest
            }
            Get-AppxPackage -Name 'Microsoft.DesktopAppInstaller' | Reset-AppxPackage
        ", 120_000);
        var update = await RunWinGetStreamingAsync("source update", 60_000, log);

        bool ok = reset.ExitCode == 0 || update.ExitCode == 0 || ps.ExitCode == 0;
        log?.Invoke(ok
            ? L.T("[تم] تم إصلاح WinGet وتحديث المصادر بنجاح.", "[Done] WinGet repaired and sources refreshed.")
            : L.T("[تنبيه] اكتملت محاولة الإصلاح مع بعض التنبيهات — جرّب إعادة فحص البرامج.", "[Notice] Repair finished with notices — try rescanning."));
        return ok;
    }

    // ==================== ARABIC & ENGLISH MULTI-TABLE WINGET PARSER (UNIGETUI PARITY) ====================

    public sealed record ParsedWinGetRow(string Name, string Id, string Version, string Available, string Source);

    private static bool IsTableSeparatorLine(string line)
    {
        string t = line.TrimEnd();
        if (t.Length < 8) return false;
        int dashes = 0;
        foreach (char c in t)
        {
            if (c == '-') dashes++;
            else if (c != ' ') return false;
        }
        return dashes >= 8;
    }

    private static bool IsFooterOrNoticeLine(string row)
    {
        return row.Contains("have pins", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("explicit pin", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("upgrades available", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("upgrade available", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("require explicit targeting", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("version numbers that cannot be determined", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("--include-unknown", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("تحديثات متوفرة", StringComparison.OrdinalIgnoreCase) ||
               row.Contains("ترقيات متوفرة", StringComparison.OrdinalIgnoreCase);
    }

    public static List<ParsedWinGetRow> ParseWinGetTable(string rawOutput, bool expectAvailableCol)
    {
        var results = new List<ParsedWinGetRow>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawOutput)) return results;

        var lines = rawOutput
            .Split('\n')
            .Select(l => AnsiEscapeRegex.Replace(l.Contains('\r') ? l.Split('\r').Last() : l, "").TrimEnd('\r'))
            .ToList();

        List<(string Kind, int Start)>? activeCols = null;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            if (IsTableSeparatorLine(line))
            {
                // Multi-table support: every separator starts a fresh table (e.g. explicit-targeting table!)
                string header = i > 0 ? lines[i - 1] : "";
                activeCols = ParseHeaderColumns(header);
                continue;
            }

            if (activeCols == null) continue;

            if (string.IsNullOrWhiteSpace(line))
            {
                activeCols = null;
                continue;
            }

            if (!line.Contains(' ') && !line.Contains('\t'))
            {
                activeCols = null;
                continue;
            }

            if (IsFooterOrNoticeLine(line))
            {
                activeCols = null;
                continue;
            }

            // Skip a new header line immediately preceding a separator
            if (i + 1 < lines.Count && IsTableSeparatorLine(lines[i + 1]))
                continue;

            var parsed = ParseRowSafely(line, activeCols, expectAvailableCol);
            if (parsed != null && IsPlausiblePackageId(parsed.Id) && seenIds.Add(parsed.Id))
                results.Add(parsed);
        }

        return results;
    }

    private static List<(string Kind, int Start)> ParseHeaderColumns(string header)
    {
        var cols = new List<(string Kind, int Start)>();
        if (string.IsNullOrWhiteSpace(header)) return cols;

        // First match explicit known 2-word Arabic header phrase so it stays intact
        string masked = header;
        var multiMatch = Regex.Match(masked, @"الإصدار\s+المتوفر");
        if (multiMatch.Success)
        {
            cols.Add(("Available", multiMatch.Index));
            masked = masked.Remove(multiMatch.Index, multiMatch.Length).Insert(multiMatch.Index, new string(' ', multiMatch.Length));
        }

        // Then match every single word header independently (NEVER swallow "Available Source" together!)
        foreach (Match m in Regex.Matches(masked, @"\S+"))
        {
            string token = m.Value.Trim();
            if (HeaderKeywords.TryGetValue(token, out string? kind))
                cols.Add((kind, m.Index));
        }
        return cols.OrderBy(c => c.Start).ToList();
    }

    private static ParsedWinGetRow? ParseRowSafely(
        string row,
        List<(string Kind, int Start)> cols,
        bool expectAvailableCol)
    {
        // Strategy 1: Header column character slicing (handles single-space column gaps cleanly!)
        if (cols.Count >= 3)
        {
            string Slice(string kind)
            {
                int idx = cols.FindIndex(c => c.Kind == kind);
                if (idx < 0) return "";
                int start = cols[idx].Start;
                if (start >= row.Length) return "";
                int len = idx + 1 < cols.Count ? Math.Min(cols[idx + 1].Start, row.Length) - start : row.Length - start;
                return len > 0 ? row.Substring(start, len).Trim() : "";
            }

            string sName = Slice("Name");
            string sId = Slice("Id");
            string sVer = Slice("Version");
            string sAvail = Slice("Available");
            string sSrc = Slice("Source");

            if (IsPlausiblePackageId(sId) &&
                (!expectAvailableCol || !string.IsNullOrWhiteSpace(sAvail)))
            {
                // Clean any trailing whitespace collision between Available & Source when single-space shifted
                if (expectAvailableCol && string.IsNullOrWhiteSpace(sSrc))
                {
                    var avTokens = sAvail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (avTokens.Length >= 2 && KnownSources.Contains(avTokens[^1]))
                    {
                        sSrc = avTokens[^1];
                        sAvail = string.Join(" ", avTokens.Take(avTokens.Length - 1));
                    }
                }
                return new ParsedWinGetRow(sName, sId, sVer, sAvail, sSrc);
            }
        }

        // Strategy 2: Right-to-left single-whitespace token anchoring (handles Arabic UTF-8 display width shifts AND single-space gaps!)
        var tok = row.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tok.Length >= 3)
        {
            int end = tok.Length - 1;
            string source = "";
            if (KnownSources.Contains(tok[end]))
            {
                source = tok[end];
                end--;
            }

            string PopVersion(ref int idx)
            {
                if (idx < 0) return "";
                string v = tok[idx];
                idx--;
                // WinGet approximate versions like "< 1.29.0" or "> 2024.1"
                if (idx >= 0 && tok[idx] is "<" or ">")
                {
                    v = tok[idx] + " " + v;
                    idx--;
                }
                return v;
            }

            int cursor = end;
            string avail = expectAvailableCol ? PopVersion(ref cursor) : "";
            string ver = PopVersion(ref cursor);
            if (cursor >= 1 && IsPlausiblePackageId(tok[cursor]))
            {
                string id = tok[cursor];
                string name = string.Join(" ", tok.Take(cursor));
                if (!expectAvailableCol || !string.IsNullOrWhiteSpace(avail))
                    return new ParsedWinGetRow(name.Trim(), id.Trim(), ver.Trim(), avail.Trim(), source);
            }
        }

        // Strategy 3: Multi-space split fallback
        var parts = WhitespaceSplitRegex.Split(row.Trim()).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        if (parts.Length >= 3)
        {
            string source = "";
            int endIdx = parts.Length - 1;
            if (KnownSources.Contains(parts[endIdx]))
            {
                source = parts[endIdx];
                endIdx--;
            }
            if (expectAvailableCol && endIdx >= 3 && IsPlausiblePackageId(parts[endIdx - 2]))
                return new ParsedWinGetRow(string.Join(" ", parts.Take(endIdx - 2)).Trim(), parts[endIdx - 2].Trim(), parts[endIdx - 1].Trim(), parts[endIdx].Trim(), source);
            if (!expectAvailableCol && endIdx >= 2 && IsPlausiblePackageId(parts[endIdx - 1]))
                return new ParsedWinGetRow(string.Join(" ", parts.Take(endIdx - 1)).Trim(), parts[endIdx - 1].Trim(), parts[endIdx].Trim(), "", source);
        }

        return null;
    }

    private static bool IsPlausiblePackageId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length < 4 || id.Contains(' ')) return false;
        if (id.All(c => c is '-' or '=' or '.' or '_' or '…')) return false;
        string cleaned = TrimTruncationEllipsis(id);
        if (cleaned.Length < 4) return false;
        return cleaned.Contains('.') ||
               cleaned.Contains('-') ||
               cleaned.Contains('_') ||
               Regex.IsMatch(cleaned, @"^[A-Z0-9]{12,14}$", RegexOptions.IgnoreCase) ||
               (id.EndsWith('…') && cleaned.Length >= 8);
    }

    private static string NormalizeSource(string? src)
    {
        string s = (src ?? "").Trim().ToLowerInvariant();
        if (s.Contains("msstore") || s.Contains("store")) return "msstore";
        if (s.Contains("winget")) return "winget";
        return string.IsNullOrEmpty(s) ? "local" : s;
    }

    private static string GuessSourceFromId(string id) =>
        Regex.IsMatch(id ?? "", @"^(?:9[A-Z0-9]{11}|XP[A-Z0-9]{12})$", RegexOptions.IgnoreCase) ? "msstore" : "winget";

    // ==================== .UBUNDLE & WINGET JSON IMPORT / EXPORT ====================

    public static UbundleDocument BuildUbundleFromInstalled(
        IEnumerable<ManagedPackageItem> apps,
        HashSet<string>? ignoredIds = null)
    {
        ignoredIds ??= LoadLocalIgnoredIds();
        var doc = new UbundleDocument { export_version = 3.0 };

        foreach (var app in apps)
        {
            if (app.Source is "winget" or "msstore" && !string.IsNullOrWhiteSpace(app.Id))
            {
                bool ignored = app.IsPinnedOrIgnored || ignoredIds.Contains(app.Id);
                doc.packages.Add(new UbundlePackageEntry
                {
                    Id = app.Id,
                    Name = app.Name,
                    Version = app.InstalledVersion,
                    Source = app.Source,
                    ManagerName = app.Source == "msstore" ? "Microsoft Store" : "Winget",
                    InstallationOptions = new JsonObject
                    {
                        ["RunAsAdministrator"] = false,
                        ["SkipHashCheck"] = false,
                        ["InteractiveInstallation"] = false
                    },
                    Updates = new UbundleUpdateOptions
                    {
                        UpdatesIgnored = ignored,
                        IgnoredVersion = ignored ? "*" : ""
                    }
                });
            }
            else
            {
                doc.incompatible_packages.Add(new UbundleIncompatibleEntry
                {
                    Id = string.IsNullOrWhiteSpace(app.Id) ? app.Name : app.Id,
                    Name = app.Name,
                    Version = app.InstalledVersion,
                    Prompt = "Installed locally (non-WinGet source)"
                });
            }
        }
        return doc;
    }

    public static void SaveUbundleToFile(string filePath, UbundleDocument doc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        File.WriteAllText(filePath, JsonSerializer.Serialize(doc, JsonOpts), new UTF8Encoding(false));
    }

    public static void ExportBundleFile(string filePath, IEnumerable<ManagedPackageItem> apps, HashSet<string>? ignoredIds = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var wingetGroups = apps
                .Where(a => a.Source is "winget" or "msstore" && !string.IsNullOrWhiteSpace(a.Id))
                .GroupBy(a => a.Source)
                .Select(g => new
                {
                    SourceDetails = new
                    {
                        Argument = g.Key == "msstore" ? "https://storeedgefd.dsx.mp.microsoft.com/v9.0" : "https://cdn.winget.microsoft.com/cache",
                        Identifier = g.Key == "msstore" ? "StoreEdgeFD" : "Microsoft.Winget.Source_8wekyb3d8bbwe",
                        Name = g.Key,
                        Type = g.Key == "msstore" ? "Microsoft.Rest" : "Microsoft.PreIndexed.Package"
                    },
                    Packages = g.Select(p => new { PackageIdentifier = p.Id, Version = p.InstalledVersion }).ToList()
                }).ToList();

            var root = new Dictionary<string, object>
            {
                ["$schema"] = "https://aka.ms/winget-packages.schema.2.0.json",
                ["CreationDate"] = DateTime.Now.ToString("O"),
                ["Sources"] = wingetGroups,
                ["WinGetVersion"] = "1.9"
            };
            File.WriteAllText(filePath, JsonSerializer.Serialize(root, JsonOpts), new UTF8Encoding(false));
            return;
        }

        SaveUbundleToFile(filePath, BuildUbundleFromInstalled(apps, ignoredIds));
    }

    public static UbundleDocument ImportBundleFile(string filePath)
    {
        if (!File.Exists(filePath)) return new UbundleDocument();
        string json = File.ReadAllText(filePath, Encoding.UTF8);
        return ImportBundleJson(json);
    }

    public static UbundleDocument ImportBundleJson(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonObject obj) return new UbundleDocument();

            // Official winget export JSON schema
            if (obj.ContainsKey("Sources"))
                return ImportWinGetExportJson(json);

            // UniGetUI .ubundle v1/v2/v3 schema
            var doc = new UbundleDocument
            {
                export_version = obj["export_version"]?.GetValue<double>() ?? 3.0
            };

            if (obj["packages"] is JsonArray arr)
            {
                foreach (var n in arr)
                {
                    if (n is not JsonObject p) continue;
                    string id = p["Id"]?.ToString() ?? p["id"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    string mgr = p["ManagerName"]?.ToString() ?? p["managerName"]?.ToString() ?? "Winget";
                    string src = p["Source"]?.ToString() ?? p["source"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(src))
                        src = mgr.Contains("Store", StringComparison.OrdinalIgnoreCase) ? "msstore" : "winget";
                    src = NormalizeSource(src);
                    if (src is not ("winget" or "msstore")) continue; // Filter out Scoop/Choco/pip per v14 spec

                    bool ignored = false;
                    string ignoredVer = "";
                    if (p["Updates"] is JsonObject upd)
                    {
                        ignored = upd["UpdatesIgnored"]?.GetValue<bool>() ?? false;
                        ignoredVer = upd["IgnoredVersion"]?.ToString() ?? "";
                    }

                    doc.packages.Add(new UbundlePackageEntry
                    {
                        Id = id,
                        Name = p["Name"]?.ToString() ?? id,
                        Version = p["Version"]?.ToString() ?? "",
                        Source = src,
                        ManagerName = src == "msstore" ? "Microsoft Store" : "Winget",
                        Updates = new UbundleUpdateOptions { UpdatesIgnored = ignored, IgnoredVersion = ignoredVer }
                    });
                }
            }
            return doc;
        }
        catch
        {
            return new UbundleDocument();
        }
    }

    private static UbundleDocument ImportWinGetExportJson(string json)
    {
        var doc = new UbundleDocument { export_version = 3.0 };
        try
        {
            var node = JsonNode.Parse(json);
            if (node?["Sources"] is not JsonArray sources) return doc;
            foreach (var s in sources)
            {
                string srcName = NormalizeSource(s?["SourceDetails"]?["Name"]?.ToString());
                if (srcName is not ("winget" or "msstore")) srcName = "winget";
                if (s?["Packages"] is not JsonArray pkgs) continue;
                foreach (var p in pkgs)
                {
                    string id = p?["PackageIdentifier"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    string ver = p?["Version"]?.ToString() ?? "";
                    doc.packages.Add(new UbundlePackageEntry
                    {
                        Id = id,
                        Name = id,
                        Version = ver,
                        Source = srcName,
                        ManagerName = srcName == "msstore" ? "Microsoft Store" : "Winget"
                    });
                }
            }
        }
        catch { }
        return doc;
    }

    // ==================== CURATED POST-FORMAT STARTER PACKS ====================

    public static List<StarterPackAppItem> GetStarterPacksCatalog(IEnumerable<ManagedPackageItem>? installed = null)
    {
        var installedIds = new HashSet<string>(
            (installed ?? Enumerable.Empty<ManagedPackageItem>())
                .Where(p => !string.IsNullOrWhiteSpace(p.Id))
                .Select(p => p.Id),
            StringComparer.OrdinalIgnoreCase);

        StarterPackAppItem App(string id, string src, string name, string catAr, string catEn, string dAr, string dEn, bool rec = false) =>
            new()
            {
                Id = id,
                Source = src,
                Name = name,
                CategoryAr = catAr,
                CategoryEn = catEn,
                DescAr = dAr,
                DescEn = dEn,
                IsRecommended = rec,
                IsAlreadyInstalled = installedIds.Contains(id),
                Selected = rec && !installedIds.Contains(id)
            };

        return new List<StarterPackAppItem>
        {
            // 1. المتصفحات (Browsers)
            App("Brave.Brave", "winget", "Brave Browser", "المتصفحات", "Browsers", "متصفح سريع ومانع إعلانات مدمج", "Fast privacy browser with built-in ad blocker", true),
            App("Google.Chrome", "winget", "Google Chrome", "المتصفحات", "Browsers", "متصفح جوجل الرسمي", "Official Google Chrome browser"),
            App("Mozilla.Firefox", "winget", "Mozilla Firefox", "المتصفحات", "Browsers", "متصفح مفتوح المصدر ومستقل", "Open-source independent web browser"),
            App("LibreWolf.LibreWolf", "winget", "LibreWolf", "المتصفحات", "Browsers", "نسخة Firefox مركّزة على الخصوصية القصوى", "Privacy-hardened Firefox fork"),
            App("Vivaldi.Vivaldi", "winget", "Vivaldi", "المتصفحات", "Browsers", "متصفح غني بالتخصيص والتبويبات", "Highly customizable power-user browser"),
            App("TorProject.TorBrowser", "winget", "Tor Browser", "المتصفحات", "Browsers", "متصفح الخصوصية والشبكة المجهولة", "Anonymous privacy browser"),
            App("Microsoft.EdgeWebView2Runtime", "winget", "Edge WebView2 Runtime", "المتصفحات", "Browsers", "مكوّن أساسي لعرض واجهات تطبيقات ويندوز", "Essential web runtime for Windows apps"),

            // 2. الضغط والملفات (Compression & Files)
            App("7zip.7zip", "winget", "7-Zip", "الضغط والملفات", "Compression & Files", "أقوى أداة مجانية لفك وضغط الملفات", "Lightweight open-source file archiver", true),
            App("M2Team.NanaZip", "winget", "NanaZip", "الضغط والملفات", "Compression & Files", "7-Zip بواجهة ويندوز 11 الحديثة والقائمة الجديدة", "Modern Win11 fork of 7-Zip"),
            App("voidtools.Everything", "winget", "Everything Search", "الضغط والملفات", "Compression & Files", "بحث فوري بجزء من الثانية بملفات الكمبيوتر", "Instant filename search engine", true),
            App("AntibodySoftware.WizTree", "winget", "WizTree", "الضغط والملفات", "Compression & Files", "تحليل أسرع لمساحة القرص والمجلدات الكبيرة", "Ultra-fast disk space analyzer", true),
            App("CodeSector.TeraCopy", "winget", "TeraCopy", "الضغط والملفات", "Compression & Files", "نسخ ونقل ملفات أسرع مع تحقق من السلامة", "Faster verified file copy utility"),
            App("Rufus.Rufus", "winget", "Rufus", "الضغط والملفات", "Compression & Files", "حرق ملفات ISO على الفلاشة", "Bootable USB creator"),
            App("Ventoy.Ventoy", "winget", "Ventoy", "الضغط والملفات", "Compression & Files", "إنشاء فلاشة إقلاع متعددة الأنظمة", "Multi-boot ISO USB creator"),
            App("LocalSend.LocalSend", "winget", "LocalSend", "الضغط والملفات", "Compression & Files", "مشاركة ملفات سريعة بين الموبايل والكمبيوتر عبر Wi-Fi", "Open-source AirDrop alternative over LAN"),

            // 3. الميديا والصوت (Media & Audio)
            App("VideoLAN.VLC", "winget", "VLC Media Player", "الميديا والصوت", "Media & Audio", "مشغّل جميع صيغ الفيديو والصوت", "Universal media player", true),
            App("Daum.PotPlayer", "winget", "PotPlayer", "الميديا والصوت", "Media & Audio", "مشغل فيديو متقدم بدعم HDR وسلاسة عالية", "Feature-rich HDR video player"),
            App("clsid2.mpc-hc", "winget", "MPC-HC", "الميديا والصوت", "Media & Audio", "مشغل فيديو خفيف وداعم لـ HDR", "Lightweight HDR-ready video player"),
            App("HandBrake.HandBrake", "winget", "HandBrake", "الميديا والصوت", "Media & Audio", "تحويل وضغط ملفات الفيديو مجاناً", "Open-source video transcoder"),
            App("OBSProject.OBSStudio", "winget", "OBS Studio", "الميديا والصوت", "Media & Audio", "تسجيل الشاشة والبث المباشر", "Screen recording & streaming"),
            App("Audacity.Audacity", "winget", "Audacity", "الميديا والصوت", "Media & Audio", "محرر صوتيات مجاني ومفتوح المصدر", "Free open-source audio editor"),
            App("Spotify.Spotify", "winget", "Spotify", "الميديا والصوت", "Media & Audio", "تطبيق تشغيل الموسيقى", "Music streaming desktop app"),
            App("FxSound.FxSound", "winget", "FxSound", "الميديا والصوت", "Media & Audio", "تحسين ورفع جودة الصوت ومعادل EQ مجاني", "Free audio booster & equalizer"),
            App("CodecGuide.K-LiteCodecPack.Mega", "winget", "K-Lite Mega Codec Pack", "الميديا والصوت", "Media & Audio", "حزمة ترميز شاملة لكل صيغ الفيديو والصوت", "Complete audio/video codec pack"),
            App("ShareX.ShareX", "winget", "ShareX", "الميديا والصوت", "Media & Audio", "التقاط شاشة وتصوير احترافي بدون إعلانات", "Advanced screenshot & capture tool"),
            App("FastStone.Viewer", "winget", "FastStone Image Viewer", "الميديا والصوت", "Media & Audio", "مستعرض صور سريع وخفيف مع تعديل بسيط", "Fast lightweight image viewer"),

            // 4. المحادثة والتواصل (Communication)
            App("Discord.Discord", "winget", "Discord", "المحادثة والتواصل", "Communication", "تواصل صوتي وكتابي للألعاب", "Gaming voice & chat app"),
            App("Telegram.TelegramDesktop", "winget", "Telegram Desktop", "المحادثة والتواصل", "Communication", "تطبيق تيليغرام الرسمي لسطح المكتب", "Official Telegram desktop client"),
            App("9NKSQGP7F2NH", "msstore", "WhatsApp (MS Store)", "المحادثة والتواصل", "Communication", "تطبيق واتساب الرسمي من متجر مايكروسوفت", "Official WhatsApp from Microsoft Store"),
            App("Zoom.Zoom", "winget", "Zoom Workplace", "المحادثة والتواصل", "Communication", "اجتماعات الفيديو والعمل عن بُعد", "Video conferencing client"),
            App("Microsoft.Teams", "winget", "Microsoft Teams", "المحادثة والتواصل", "Communication", "تطبيق الاجتماعات والفرق من مايكروسوفت", "Microsoft Teams desktop app"),
            App("Element.Element", "winget", "Element", "المحادثة والتواصل", "Communication", "محادثة مشفّرة ومفتوحة المصدر (Matrix)", "Encrypted open-source Matrix client"),
            App("Mozilla.Thunderbird", "winget", "Mozilla Thunderbird", "المحادثة والتواصل", "Communication", "عميل بريد إلكتروني مجاني ومفتوح المصدر", "Free open-source email client"),

            // 5. الألعاب واللانشرات (Gaming & Launchers)
            App("Valve.Steam", "winget", "Steam", "الألعاب واللانشرات", "Gaming & Launchers", "منصة الألعاب الأولى", "Primary PC gaming launcher", true),
            App("EpicGames.EpicGamesLauncher", "winget", "Epic Games Launcher", "الألعاب واللانشرات", "Gaming & Launchers", "متجر وألعاب Epic", "Epic Games Store launcher"),
            App("ElectronicArts.EADesktop", "winget", "EA App", "الألعاب واللانشرات", "Gaming & Launchers", "منصة ألعاب Electronic Arts الرسمية", "Official EA PC gaming launcher"),
            App("Ubisoft.Connect", "winget", "Ubisoft Connect", "الألعاب واللانشرات", "Gaming & Launchers", "منصة ألعاب Ubisoft الرسمية", "Official Ubisoft PC launcher"),
            App("GOG.Galaxy", "winget", "GOG Galaxy", "الألعاب واللانشرات", "Gaming & Launchers", "منصة ألعاب بدون DRM وتجميع المكتبات", "DRM-free gaming launcher"),
            App("Blizzard.BattleNet", "winget", "Battle.net", "الألعاب واللانشرات", "Gaming & Launchers", "منصة ألعاب Blizzard و Call of Duty", "Official Blizzard launcher"),
            App("Playnite.Playnite", "winget", "Playnite", "الألعاب واللانشرات", "Gaming & Launchers", "مجمّع ألعاب موحّد مفتوح المصدر", "Unified open-source game library"),
            App("HeroicGamesLauncher.HeroicGamesLauncher", "winget", "Heroic Games Launcher", "الألعاب واللانشرات", "Gaming & Launchers", "لانشر خفيف مفتوح المصدر لـ Epic و GOG", "Open-source Epic/GOG launcher"),
            App("Guru3D.Afterburner", "winget", "MSI Afterburner", "الألعاب واللانشرات", "Gaming & Launchers", "مراقبة الأداء وضبط كرت الشاشة", "GPU monitoring & overclocking utility"),
            App("Guru3D.RTSS", "winget", "RivaTuner (RTSS)", "الألعاب واللانشرات", "Gaming & Launchers", "عداد FPS دقيق داخل الألعاب وتثبيت الإطارات", "In-game FPS limiter & OSD"),
            App("CXWorld.CapFrameX", "winget", "CapFrameX", "الألعاب واللانشرات", "Gaming & Launchers", "تحليل دقيق لإطارات الألعاب و 1% Low", "Accurate frame-time & 1% Low analyzer"),

            // 6. تطبيقات المتجر والشركات المصنّعة (Store & OEM Hardware)
            App("9NZ98VNK5X1S", "msstore", "Intel® Application Optimization", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "تحسين أداء ألعاب معالجات Intel الجيل 14 (APO)", "Intel APO gaming optimization (official Store)"),
            App("9P8K5G2MWW6Z", "msstore", "Intel® Graphics Software", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "لوحة تحكم كرت Intel المدمج الرسمية", "Official Intel integrated GPU software"),
            App("9NF8H0H7WMLT", "msstore", "NVIDIA Control Panel", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "لوحة تحكم كرت NVIDIA الرسمية", "Official NVIDIA GPU Control Panel"),
            App("9P2B8MCSVPLN", "msstore", "Realtek Audio Control", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "إعدادات الصوت والسماعات الرسمية لبطاقة Realtek", "Official Realtek Audio Console"),
            App("9WZDNCRFJ4MV", "msstore", "Lenovo Vantage", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "إعدادات جهاز Lenovo والتحديثات الرسمية", "Official Lenovo Vantage app"),
            App("9PCMMNB260TX", "msstore", "Lenovo Hotkeys", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "مؤشرات اختصارات لوحة مفاتيح Lenovo (Fn)", "Official Lenovo Fn hotkey OSD"),
            App("9N0866FS04W8", "msstore", "Dolby Access", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "صوت Dolby Atmos المحيطي لأجهزة Legion", "Official Dolby Atmos spatial audio"),
            App("9N6F0JV38PH1", "msstore", "Thunderbolt™ Control Center", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "إدارة منافذ Thunderbolt الرسمية", "Official Thunderbolt management app"),
            App("9MZNG5HZWZ1T", "msstore", "Intel® Rapid Storage Technology", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "إدارة أقراص NVMe و RAID من Intel", "Official Intel RST storage app"),
            App("BartoszCichecki.LenovoLegionToolkit", "winget", "Lenovo Legion Toolkit", "تطبيقات المتجر والعتاد", "Store & OEM Hardware", "بديل خفيف مفتوح المصدر لـ Lenovo Vantage", "Lightweight open-source Vantage alternative"),

            // 7. المكتب والإنتاجية (Office & Productivity)
            App("TheDocumentFoundation.LibreOffice", "winget", "LibreOffice", "المكتب والإنتاجية", "Office & Productivity", "حزمة أوفيس مجانية متكاملة", "Free open-source office suite"),
            App("ONLYOFFICE.DesktopEditors", "winget", "ONLYOFFICE Desktop", "المكتب والإنتاجية", "Office & Productivity", "بديل أوفيس متوافق تماماً مع ملفات Word و Excel", "MS Office-compatible free suite"),
            App("SumatraPDF.SumatraPDF", "winget", "SumatraPDF", "المكتب والإنتاجية", "Office & Productivity", "قارئ PDF خفيف وسريع جداً", "Ultra-lightweight fast PDF reader"),
            App("KDE.Okular", "winget", "Okular", "المكتب والإنتاجية", "Office & Productivity", "قارئ ومعلّق PDF مفتوح المصدر", "Open-source PDF reader & annotator"),
            App("Adobe.Acrobat.Reader.64-bit", "winget", "Adobe Acrobat Reader", "المكتب والإنتاجية", "Office & Productivity", "قارئ PDF الرسمي من Adobe", "Official Adobe PDF reader"),
            App("Obsidian.Obsidian", "winget", "Obsidian", "المكتب والإنتاجية", "Office & Productivity", "تدوين ملاحظات محلي بملفات Markdown", "Local-first Markdown knowledge base"),
            App("Notion.Notion", "winget", "Notion", "المكتب والإنتاجية", "Office & Productivity", "تنظيم المشاريع والملاحظات والمهام", "Workspace notes & project app"),
            App("Notepad++.Notepad++", "winget", "Notepad++", "المكتب والإنتاجية", "Office & Productivity", "محرر نصوص وأكواد سريع", "Fast text & code editor"),
            App("Microsoft.PowerToys", "winget", "Microsoft PowerToys", "المكتب والإنتاجية", "Office & Productivity", "حزمة أدوات مايكروسوفت الاحترافية", "Official Microsoft power-user utilities"),
            App("CharlesMilette.TranslucentTB", "winget", "TranslucentTB", "المكتب والإنتاجية", "Office & Productivity", "جعل شريط المهام شفافاً وأنيقاً", "Transparent Win11 taskbar utility"),
            App("QL-Win.QuickLook", "winget", "QuickLook", "المكتب والإنتاجية", "Office & Productivity", "معاينة فورية للملفات بالضغط على مسطرة Space", "Spacebar quick file preview"),

            // 8. الحزم البرمجية الضرورية (Runtimes & Essentials)
            App("Microsoft.VCRedist.2015+.x64", "winget", "VC++ 2015–2022 (x64)", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "مكتبات أساسية لتشغيل الألعاب والبرامج", "Essential 64-bit gaming & app runtime", true),
            App("Microsoft.VCRedist.2015+.x86", "winget", "VC++ 2015–2022 (x86)", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "مكتبات 32-بت للألعاب والبرامج", "Essential 32-bit gaming runtime", true),
            App("Microsoft.DotNet.DesktopRuntime.8", "winget", ".NET Desktop Runtime 8", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "بيئة تشغيل تطبيقات سطح المكتب الحديثة", ".NET 8 desktop runtime"),
            App("Microsoft.DotNet.DesktopRuntime.9", "winget", ".NET Desktop Runtime 9", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "أحدث بيئة تشغيل تطبيقات .NET", ".NET 9 desktop runtime"),
            App("Microsoft.DirectX", "winget", "DirectX End-User Runtime", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "مكتبات DirectX للألعاب الكلاسيكية والحديثة", "Legacy DirectX redistributables"),
            App("OpenAL.OpenAL", "winget", "OpenAL", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "مكتبة صوت ثلاثية الأبعاد للألعاب", "Open Audio Library runtime for games"),
            App("EclipseAdoptium.Temurin.21.JRE", "winget", "Java Temurin 21 (JRE)", "الحزم البرمجية الضرورية", "Runtimes & Essentials", "بيئة جافا الرسمية مفتوحة المصدر", "Free OpenJDK 21 runtime"),

            // 9. الأمان والشبكة (Security & Network)
            App("Bitwarden.Bitwarden", "winget", "Bitwarden", "الأمان والشبكة", "Security & Network", "مدير كلمات مرور مفتوح المصدر وآمن", "Open-source password manager"),
            App("KeePassXCTeam.KeePassXC", "winget", "KeePassXC", "الأمان والشبكة", "Security & Network", "خزنة كلمات مرور محلية 100% بدون سحابة", "Offline open-source password vault"),
            App("Proton.ProtonVPN", "winget", "Proton VPN", "الأمان والشبكة", "Security & Network", "VPN موثوق بخطة مجانية غير محدودة البيانات", "Trusted VPN with free unlimited tier"),
            App("Cloudflare.Warp", "winget", "Cloudflare WARP (1.1.1.1)", "الأمان والشبكة", "Security & Network", "تسريع وتشفير DNS واتصال الإنترنت مجاناً", "Fast private DNS & WARP client"),
            App("WireGuard.WireGuard", "winget", "WireGuard", "الأمان والشبكة", "Security & Network", "عميل VPN سريع وخفيف مفتوح المصدر", "Fast minimal open-source VPN client"),
            App("Malwarebytes.Malwarebytes", "winget", "Malwarebytes Free", "الأمان والشبكة", "Security & Network", "فحص وإزالة البرمجيات الخبيثة عند الطلب", "On-demand malware scanner"),
            App("GlassWire.GlassWire", "winget", "GlassWire", "الأمان والشبكة", "Security & Network", "مراقبة استهلاك الشبكة واتصالات البرامج", "Network usage monitor & firewall UI"),
            App("RustDesk.RustDesk", "winget", "RustDesk", "الأمان والشبكة", "Security & Network", "سطح مكتب بعيد مفتوح المصدر", "Open-source remote desktop"),

            // 10. التصميم والتطوير وفحص العتاد (Design, Dev & Hardware)
            App("GIMP.GIMP", "winget", "GIMP", "التصميم والتطوير", "Design & Dev", "محرر صور مجاني قوي (بديل Photoshop)", "Free open-source image editor"),
            App("dotPDN.PaintDotNet", "winget", "Paint.NET", "التصميم والتطوير", "Design & Dev", "محرر صور سريع وسهل الاستخدام", "Fast lightweight raster editor"),
            App("Inkscape.Inkscape", "winget", "Inkscape", "التصميم والتطوير", "Design & Dev", "تصميم رسوميات متجهة SVG (بديل Illustrator)", "Open-source vector graphics editor"),
            App("BlenderFoundation.Blender", "winget", "Blender", "التصميم والتطوير", "Design & Dev", "تصميم ثلاثي الأبعاد ومونتاج مجاني بالكامل", "Free 3D modeling & animation suite"),
            App("KDE.Krita", "winget", "Krita", "التصميم والتطوير", "Design & Dev", "رسم رقمي احترافي مفتوح المصدر", "Open-source digital painting app"),
            App("Microsoft.VisualStudioCode", "winget", "Visual Studio Code", "التصميم والتطوير", "Design & Dev", "محرر البرمجة الأشهر من مايكروسوفت", "Popular Microsoft code editor"),
            App("Git.Git", "winget", "Git for Windows", "التصميم والتطوير", "Design & Dev", "نظام إدارة النسخ البرمجية", "Git CLI & tools"),
            App("Python.Python.3.12", "winget", "Python 3.12", "التصميم والتطوير", "Design & Dev", "لغة بايثون الرسمية لسطح المكتب", "Official Python 3.12 runtime"),
            App("OpenJS.NodeJS.LTS", "winget", "Node.js LTS", "التصميم والتطوير", "Design & Dev", "بيئة تشغيل JavaScript المستقرة", "Node.js Long-Term Support runtime"),
            App("Microsoft.WindowsTerminal", "winget", "Windows Terminal", "التصميم والتطوير", "Design & Dev", "طرفية ويندوز الحديثة", "Modern tabbed Windows Terminal"),
            App("CPUID.CPU-Z", "winget", "CPU-Z", "التصميم والتطوير", "Design & Dev", "معلومات تفصيلية للمعالج واللوحة والرام", "Detailed CPU/Motherboard/RAM info"),
            App("TechPowerUp.GPU-Z", "winget", "GPU-Z", "التصميم والتطوير", "Design & Dev", "معلومات تفصيلية لكرت الشاشة", "Detailed GPU specs & sensors"),
            App("REALiX.HWiNFO", "winget", "HWiNFO64", "التصميم والتطوير", "Design & Dev", "أدق أداة مجانية لفحص الحساسات والحرارة", "Comprehensive hardware sensor monitor"),
            App("CrystalDewWorld.CrystalDiskInfo", "winget", "CrystalDiskInfo", "التصميم والتطوير", "Design & Dev", "فحص صحة وحرارة أقراص SSD/NVMe", "SSD/NVMe SMART health monitor"),
            App("CrystalDewWorld.CrystalDiskMark", "winget", "CrystalDiskMark", "التصميم والتطوير", "Design & Dev", "قياس سرعة القراءة والكتابة للأقراص", "SSD/NVMe speed benchmark"),
            App("namazso.PawnIO", "winget", "PawnIO Signed Driver", "التصميم والتطوير", "Design & Dev", "تعريف موقّع لقراءة حرارة المعالج والمراوح بأمان", "Signed Defender-safe CPU/fan telemetry driver")
        };
    }

    // ==================== SCHEDULED APP UPDATES (TASK SCHEDULER) ====================

    public static async Task<bool> RegisterScheduledUpdatesAsync(ScheduledUpdatesSettings s, Action<string>? log)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
        {
            log?.Invoke(L.T("[تنبيه] الجدولة متاحة عند التشغيل من Win11Cleaner.exe فقط.", "[Notice] Scheduling requires running from Win11Cleaner.exe."));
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
    <Description>Scheduled App Updates via WinGet/Microsoft Store (skips pinned and running apps).</Description>
    <URI>{UpdatesFullTaskName}</URI>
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
    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>{UpdatesCliArgument}</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tmpXml = Path.Combine(Path.GetTempPath(), $"w11c_upd_task_{Guid.NewGuid():N}.xml");
        try
        {
            await File.WriteAllTextAsync(tmpXml, xml, Encoding.Unicode);
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{UpdatesFullTaskName}\" /XML \"{tmpXml}\" /F", 20_000);
            if (r.ExitCode == 0)
            {
                log?.Invoke(L.T("[تم] تم تفعيل جدولة تحديث البرامج التلقائي بنجاح.", "[Done] Scheduled app updates task enabled."));
                return true;
            }
            log?.Invoke(L.T($"[خطأ] تعذّر إنشاء مهمة تحديث البرامج: {r.StdErr}", $"[Error] Failed to register updates task: {r.StdErr}"));
            return false;
        }
        finally
        {
            try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
        }
    }

    public static async Task<bool> UnregisterScheduledUpdatesAsync(Action<string>? log)
    {
        var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{UpdatesFullTaskName}\" /F", 15_000);
        log?.Invoke(L.T("[تم] تم إيقاف وحذف جدولة تحديث البرامج.", "[Done] Scheduled app updates task removed."));
        return r.ExitCode == 0;
    }

    public static Task<ScheduledTaskStatus> GetScheduledUpdatesStatusAsync() =>
        QueryTaskStatusAsync(UpdatesFullTaskName);

    public static async Task<ScheduledTaskStatus> QueryTaskStatusAsync(string fullTaskName)
    {
        var st = new ScheduledTaskStatus();
        try
        {
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Query /TN \"{fullTaskName}\" /FO CSV /V /NH", 12_000);
            if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
                return st;

            st.Exists = true;
            var cols = ParseSimpleCsvLine(r.StdOut.Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "");
            if (cols.Count > 2) st.NextRun = cols[2];
            if (cols.Count > 3) st.State = cols[3];
            if (cols.Count > 5) st.LastRun = cols[5];
            if (cols.Count > 6) st.LastResult = cols[6];
        }
        catch { }
        return st;
    }

    private static List<string> ParseSimpleCsvLine(string line)
    {
        var result = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in line.Trim())
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (c == ',' && !inQuotes) { result.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(c);
        }
        result.Add(cur.ToString());
        return result;
    }

    public static async Task RunScheduledUpdatesCliAsync(ScheduledUpdatesSettings s, Action<string> log)
    {
        log("=== Win11Cleaner Scheduled App Updates ===");
        var apps = await ScanInstalledAndUpdatesAsync(log, saveLatestUbundle: true);
        var targets = apps.Where(a => a.HasUpdate && !a.IsPinnedOrIgnored && (s.IncludeMsStore || a.Source != "msstore")).ToList();
        log($"Found {targets.Count} eligible update(s).");

        int ok = 0, skippedRunning = 0, failed = 0;
        foreach (var app in targets)
        {
            var running = RestartManagerHelper.FindRunningProcessesForApp(app.InstallLocation, null);
            if (running.Count > 0)
            {
                skippedRunning++;
                log($"[SKIP RUNNING] {app.Name} ({string.Join(", ", running.Select(r => r.ProcessName))})");
                continue;
            }
            var (success, _, _) = await InstallOrUpdatePackageAsync(app, isUpgrade: true, interactive: false, log);
            if (success) ok++;
            else failed++;
        }
        log($"=== Done: Updated={ok}, SkippedRunning={skippedRunning}, Failed={failed} ===");
    }
}
