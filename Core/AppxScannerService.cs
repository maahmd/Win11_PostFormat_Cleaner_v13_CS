using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class AppxScannerService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class DbEntry
    {
        public string Risk { get; set; } = "UNKNOWN";
        public string RiskAr { get; set; } = "غير معروف";
        public string Friendly { get; set; } = "";
        public string FriendlyEn { get; set; } = "";
        public string Note { get; set; } = "";
        public string NoteEn { get; set; } = "";
    }

    private sealed class RawAppxDto
    {
        public string? Name { get; set; }
        public bool IsFramework { get; set; }
        public bool NonRemovable { get; set; }
        public string? InstallDate { get; set; }
    }

    private static DateTime? ParseAppxInstallDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTime.TryParseExact(raw.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt) &&
            dt.Year >= 2000 && dt.Year <= DateTime.Now.Year + 1)
            return dt;
        return null;
    }

    public static async Task<Dictionary<string, DateTime>> GetAppxInstallDateMapAsync()
    {
        var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        const string ps = @"
            $ProgressPreference = 'SilentlyContinue'
            $ErrorActionPreference = 'SilentlyContinue'
            $out = @(
                foreach ($p in @(Get-AppxPackage)) {
                    if ($p -and $p.Name -and $p.InstallLocation -and (Test-Path -LiteralPath $p.InstallLocation)) {
                        $dt = (Get-Item -LiteralPath $p.InstallLocation).CreationTime.ToString('yyyy-MM-dd')
                        [PSCustomObject]@{ Name = [string]$p.Name; InstallDate = $dt }
                    }
                }
            )
            if ($out.Count -eq 0) { '[]' } else { ConvertTo-Json -InputObject @($out) -Compress -Depth 2 }
        ";
        try
        {
            var r = await ProcessHelper.RunPowerShellAsync(ps, 35_000);
            string json = (r.StdOut ?? "").Trim();
            int idx = json.IndexOf('[');
            if (idx < 0) idx = json.IndexOf('{');
            if (idx > 0) json = json[idx..];
            if (json.StartsWith("["))
            {
                var list = JsonSerializer.Deserialize<List<RawAppxDto>>(json, JsonOpts);
                if (list != null)
                {
                    foreach (var it in list)
                    {
                        var dt = ParseAppxInstallDate(it.InstallDate);
                        if (!string.IsNullOrWhiteSpace(it.Name) && dt.HasValue)
                            map[it.Name] = dt.Value;
                    }
                }
            }
            else if (json.StartsWith("{"))
            {
                var single = JsonSerializer.Deserialize<RawAppxDto>(json, JsonOpts);
                var dt = ParseAppxInstallDate(single?.InstallDate);
                if (!string.IsNullOrWhiteSpace(single?.Name) && dt.HasValue)
                    map[single.Name] = dt.Value;
            }
        }
        catch { }
        return map;
    }

    private static (string Version, Dictionary<string, DbEntry> Map) LoadDatabase(string dbPath)
    {
        var map = new Dictionary<string, DbEntry>(StringComparer.OrdinalIgnoreCase);
        string ver = "2026.12.25";

        string? rawJson = null;
        try
        {
            if (File.Exists(dbPath) && new FileInfo(dbPath).Length > 10)
                rawJson = File.ReadAllText(dbPath, Encoding.UTF8);
        }
        catch { }

        // Fallback directly to embedded apps_db.json if file on disk is missing or unreadable
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            try
            {
                using var stream = RuntimePaths.OpenEmbeddedResource("apps_db.json");
                if (stream != null)
                {
                    using var sr = new StreamReader(stream, Encoding.UTF8);
                    rawJson = sr.ReadToEnd();
                }
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(rawJson)) return (ver, map);

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("db_version", out var vEl) && vEl.ValueKind == JsonValueKind.String)
                ver = vEl.GetString() ?? ver;

            if (root.TryGetProperty("apps", out var appsEl) && appsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in appsEl.EnumerateObject())
                {
                    var e = new DbEntry
                    {
                        Risk = prop.Value.TryGetProperty("Risk", out var r) ? r.GetString() ?? "UNKNOWN" : "UNKNOWN",
                        RiskAr = prop.Value.TryGetProperty("RiskAr", out var ra) ? ra.GetString() ?? "غير معروف" : "غير معروف",
                        Friendly = prop.Value.TryGetProperty("Friendly", out var f) ? f.GetString() ?? prop.Name : prop.Name,
                        FriendlyEn = prop.Value.TryGetProperty("FriendlyEn", out var fe) ? fe.GetString() ?? "" : "",
                        Note = prop.Value.TryGetProperty("Note", out var n) ? n.GetString() ?? "" : "",
                        NoteEn = prop.Value.TryGetProperty("NoteEn", out var ne) ? ne.GetString() ?? "" : ""
                    };
                    map[prop.Name] = e;
                }
            }
        }
        catch { }

        return (ver, map);
    }

    public static async Task<AppScanResult> ScanInstalledAppsAsync(string dbPath, Action<string>? log = null)
    {
        var (dbVer, kb) = LoadDatabase(dbPath);
        var res = new AppScanResult { DbVersion = dbVer };

        // Pure PowerShell 5.1 compatible script (no unquoted generic type syntax!)
        const string psQuery = @"
            $ProgressPreference = 'SilentlyContinue'
            $ErrorActionPreference = 'SilentlyContinue'
            $seen = @{}
            $items = @(
                foreach ($p in (@(Get-AppxPackage) + @(Get-AppxPackage -AllUsers))) {
                    if ($p -and $p.Name -and (-not $seen.ContainsKey($p.Name))) {
                        $seen[$p.Name] = $true
                        $idt = ''
                        if ($p.InstallLocation -and (Test-Path -LiteralPath $p.InstallLocation)) {
                            try { $idt = (Get-Item -LiteralPath $p.InstallLocation).CreationTime.ToString('yyyy-MM-dd') } catch {}
                        }
                        [PSCustomObject]@{
                            Name         = [string]$p.Name
                            IsFramework  = [bool]$p.IsFramework
                            NonRemovable = [bool]$p.NonRemovable
                            InstallDate  = [string]$idt
                        }
                    }
                }
            )
            if ($items.Count -eq 0) { '[]' } else { ConvertTo-Json -InputObject @($items) -Compress -Depth 3 }
        ";

        var run = await ProcessHelper.RunPowerShellAsync(psQuery, 90_000);
        if (string.IsNullOrWhiteSpace(run.StdOut))
        {
            if (!string.IsNullOrWhiteSpace(run.StdErr))
                log?.Invoke($"[AppX] {run.StdErr.Trim()}");
            return res;
        }

        string json = run.StdOut.Trim();
        int startIdx = json.IndexOf('[');
        if (startIdx < 0) startIdx = json.IndexOf('{');
        if (startIdx > 0) json = json[startIdx..];

        var rawList = new List<RawAppxDto>();
        try
        {
            if (json.StartsWith("["))
            {
                var parsed = JsonSerializer.Deserialize<List<RawAppxDto>>(json, JsonOpts);
                if (parsed != null) rawList.AddRange(parsed);
            }
            else if (json.StartsWith("{"))
            {
                var single = JsonSerializer.Deserialize<RawAppxDto>(json, JsonOpts);
                if (single != null) rawList.Add(single);
            }
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[تنبيه ماسح AppX] تعذّرت قراءة نتيجة الفحص: {ex.Message}", $"[AppX Scanner Warning] Could not parse scan output: {ex.Message}"));
            return res;
        }

        var prefixEntries = kb
            .Where(kv => kv.Key.EndsWith('*'))
            .Select(kv => (Prefix: kv.Key.TrimEnd('*'), Entry: kv.Value))
            .ToList();

        var list = new List<InstalledAppItem>();
        foreach (var p in rawList)
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            string name = p.Name;

            DbEntry? matchedEntry = null;
            if (kb.TryGetValue(name, out var exact))
            {
                matchedEntry = exact;
            }
            else
            {
                var pref = prefixEntries.FirstOrDefault(pe => name.StartsWith(pe.Prefix, StringComparison.OrdinalIgnoreCase));
                if (pref.Entry != null) matchedEntry = pref.Entry;
            }

            if (matchedEntry != null)
            {
                string noteAr = matchedEntry.Note;
                string noteEn = string.IsNullOrWhiteSpace(matchedEntry.NoteEn) ? matchedEntry.Note : matchedEntry.NoteEn;
                if (p.NonRemovable && matchedEntry.Risk != "DANGER")
                {
                    noteAr += " [مقفل من النظام]";
                    noteEn += " [System Protected]";
                }
                string fAr = matchedEntry.Friendly.Contains("Workloads") ? $"{matchedEntry.Friendly} ({name.Split('.').Last()})" : matchedEntry.Friendly;
                string fEnBase = string.IsNullOrWhiteSpace(matchedEntry.FriendlyEn) ? name : matchedEntry.FriendlyEn;
                string fEn = fEnBase.Contains("Workloads") ? $"{fEnBase} ({name.Split('.').Last()})" : fEnBase;

                list.Add(new InstalledAppItem
                {
                    Name = name,
                    FriendlyAr = fAr,
                    FriendlyEn = fEn,
                    RiskCode = matchedEntry.Risk,
                    RiskArStored = matchedEntry.RiskAr,
                    NoteAr = noteAr,
                    NoteEn = noteEn,
                    IsFramework = p.IsFramework,
                    NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else if (p.IsFramework || Regex.IsMatch(name, @"(VCLibs|UI\.Xaml|NET\.Native|WindowsAppRuntime|Services\.Store\.Engagement|WinJS|DirectX|WebView)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "DANGER", RiskArStored = "خطر",
                    NoteAr = "حرج: مكتبة تشغيل (Runtime/Framework) تعتمد عليها البرامج",
                    NoteEn = "CRITICAL: Runtime/Framework library required by apps",
                    IsFramework = true, NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else if (p.NonRemovable || Regex.IsMatch(name, @"^(Windows\.|MicrosoftWindows\.Client\.|Microsoft\.Windows\.(Shell|Start|Search|Cloud|Assigned|Apprep|Calling|Capture|OOBE|Pinning|Print|Secure|XGpu))", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "DANGER", RiskArStored = "خطر",
                    NoteAr = "حرج: مكوّن أساسي في ويندوز (محمي من النظام)",
                    NoteEn = "CRITICAL: Core Windows component (system protected)",
                    IsFramework = false, NonRemovable = true,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else if (Regex.IsMatch(name, @"(Extension|Codec|LanguageExperiencePack|LocalExperiencePack|Printer|Print)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "DANGER", RiskArStored = "خطر",
                    NoteAr = "كوديك وسائط أو حزمة لغة أو دعم طابعات للنظام",
                    NoteEn = "Media codec, language pack, or system print support",
                    IsFramework = false, NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else if (Regex.IsMatch(name, @"(Lenovo|E046963F\.|E0469640\.|NVIDIA|Intel|AMD|Realtek|Dolby|Nahimic|XRite|X-Rite|Synaptics|Killer|ASUS|B9ECED6F\.|HP\.|AD2F1837\.|Dell\.|DellInc\.|Acer|SAMSUNGELECTRONICS|9426MICRO-STAR|LGElectronics)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "CAUTION", RiskArStored = "حذر",
                    NoteAr = "أداة هاردوير أو تعريفات مصنّع — أبقِها إن كنت تستخدمها",
                    NoteEn = "OEM hardware or driver utility — keep if you use it",
                    IsFramework = false, NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else if (Regex.IsMatch(name, @"(Spotify|Disney|TikTok|Instagram|Facebook|PrimeVideo|Netflix|CandyCrush|LinkedIn|AdobeNotification|Clipchamp|Solitaire|Bing)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "SAFE", RiskArStored = "آمن",
                    NoteAr = "تطبيق ترويجي مثبّت مسبقاً — آمن للإزالة",
                    NoteEn = "Preinstalled promotional app — safe to remove",
                    IsFramework = false, NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
            else
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, FriendlyAr = name, FriendlyEn = name, RiskCode = "UNKNOWN", RiskArStored = "غير معروف",
                    NoteAr = "تطبيق متجر خارجي أو جديد — راجعه قبل الحذف",
                    NoteEn = "Third-party or new Store app — review before removing",
                    IsFramework = false, NonRemovable = p.NonRemovable,
                    InstallDate = ParseAppxInstallDate(p.InstallDate)
                });
            }
        }

        res.Apps = list
            .OrderByDescending(a => a.InstallDateSortKey)
            .ThenBy(a => a.Friendly, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return res;
    }

    public static async Task UninstallSingleAppxAsync(string packageName, string label, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(label)) label = packageName;
        string escaped = packageName.Replace("'", "''");
        string script = $@"
            $ProgressPreference = 'SilentlyContinue'
            $found = $false; $removed = $false; $err = $false
            foreach ($p in @(Get-AppxPackage -Name '{escaped}' -ErrorAction SilentlyContinue)) {{
                $found = $true
                try {{ Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop; $removed = $true }} catch {{ $err = $true }}
            }}
            foreach ($p in @(Get-AppxPackage -AllUsers -Name '{escaped}' -ErrorAction SilentlyContinue)) {{
                $found = $true
                try {{ Remove-AppxPackage -AllUsers -Package $p.PackageFullName -ErrorAction Stop; $removed = $true }} catch {{ $err = $true }}
            }}
            foreach ($pr in @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object {{ $_.DisplayName -eq '{escaped}' }})) {{
                $found = $true
                try {{ Remove-AppxProvisionedPackage -Online -PackageName $pr.PackageName -ErrorAction Stop | Out-Null; $removed = $true }} catch {{ $err = $true }}
            }}
            if (-not $found) {{ Write-Output 'NOT_FOUND' }}
            elseif ($removed -and -not $err) {{ Write-Output 'OK' }}
            elseif ($removed -and $err) {{ Write-Output 'PARTIAL' }}
            else {{ Write-Output 'LOCKED' }}
        ";

        var r = await ProcessHelper.RunPowerShellAsync(script, 90_000);
        string status = r.StdOut.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
        switch (status)
        {
            case "NOT_FOUND": log?.Invoke($"[معلومة] محذوف مسبقاً أو غير مثبّت: {label}"); break;
            case "OK": log?.Invoke($"[تم] أُزيل بنجاح: {label}"); break;
            case "PARTIAL": log?.Invoke($"[تم] أُزيل للمستخدم الحالي (تم تجاوز بقايا النظام المحمية): {label}"); break;
            default: log?.Invoke($"[تجاوز] محمي أو مقفل من ويندوز (مثل 0x80070490): {label}"); break;
        }
    }
}
