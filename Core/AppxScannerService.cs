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
        public string Note { get; set; } = "";
    }

    private sealed class RawAppxDto
    {
        public string? Name { get; set; }
        public bool IsFramework { get; set; }
        public bool NonRemovable { get; set; }
    }

    private static (string Version, Dictionary<string, DbEntry> Map) LoadDatabase(string dbPath)
    {
        var map = new Dictionary<string, DbEntry>(StringComparer.OrdinalIgnoreCase);
        string ver = "غير معروف";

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
                        Note = prop.Value.TryGetProperty("Note", out var n) ? n.GetString() ?? "" : ""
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
                        [PSCustomObject]@{
                            Name         = [string]$p.Name
                            IsFramework  = [bool]$p.IsFramework
                            NonRemovable = [bool]$p.NonRemovable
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
                log?.Invoke($"[تنبيه ماسح AppX] {run.StdErr.Trim()}");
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
            log?.Invoke($"[تنبيه ماسح AppX] تعذّرت قراءة نتيجة الفحص: {ex.Message}");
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
                string note = matchedEntry.Note;
                if (p.NonRemovable && matchedEntry.Risk != "DANGER") note += " [مقفل من النظام]";
                list.Add(new InstalledAppItem
                {
                    Name = name,
                    Friendly = matchedEntry.Friendly.Contains("Workloads") ? $"{matchedEntry.Friendly} ({name.Split('.').Last()})" : matchedEntry.Friendly,
                    RiskCode = matchedEntry.Risk,
                    RiskAr = matchedEntry.RiskAr,
                    Note = note,
                    IsFramework = p.IsFramework,
                    NonRemovable = p.NonRemovable
                });
            }
            else if (p.IsFramework || Regex.IsMatch(name, @"(VCLibs|UI\.Xaml|NET\.Native|WindowsAppRuntime|Services\.Store\.Engagement|WinJS|DirectX|WebView)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "DANGER", RiskAr = "خطر",
                    Note = "حرج: مكتبة تشغيل (Runtime/Framework) تعتمد عليها البرامج",
                    IsFramework = true, NonRemovable = p.NonRemovable
                });
            }
            else if (p.NonRemovable || Regex.IsMatch(name, @"^(Windows\.|MicrosoftWindows\.Client\.|Microsoft\.Windows\.(Shell|Start|Search|Cloud|Assigned|Apprep|Calling|Capture|OOBE|Pinning|Print|Secure|XGpu))", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "DANGER", RiskAr = "خطر",
                    Note = "حرج: مكوّن أساسي في ويندوز (محمي من النظام)",
                    IsFramework = false, NonRemovable = true
                });
            }
            else if (Regex.IsMatch(name, @"(Extension|Codec|LanguageExperiencePack|LocalExperiencePack|Printer|Print)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "DANGER", RiskAr = "خطر",
                    Note = "كوديك وسائط أو حزمة لغة أو دعم طابعات للنظام",
                    IsFramework = false, NonRemovable = p.NonRemovable
                });
            }
            else if (Regex.IsMatch(name, @"(Lenovo|E046963F\.|E0469640\.|NVIDIA|Intel|AMD|Realtek|Dolby|Nahimic|XRite|X-Rite|Synaptics|Killer|ASUS|B9ECED6F\.|HP\.|AD2F1837\.|Dell\.|DellInc\.|Acer|SAMSUNGELECTRONICS|9426MICRO-STAR|LGElectronics)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "CAUTION", RiskAr = "حذر",
                    Note = "أداة هاردوير أو تعريفات مصنّع — أبقِها إن كنت تستخدمها",
                    IsFramework = false, NonRemovable = p.NonRemovable
                });
            }
            else if (Regex.IsMatch(name, @"(Spotify|Disney|TikTok|Instagram|Facebook|PrimeVideo|Netflix|CandyCrush|LinkedIn|AdobeNotification|Clipchamp|Solitaire|Bing)", RegexOptions.IgnoreCase))
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "SAFE", RiskAr = "آمن",
                    Note = "تطبيق ترويجي مثبّت مسبقاً — آمن للإزالة",
                    IsFramework = false, NonRemovable = p.NonRemovable
                });
            }
            else
            {
                list.Add(new InstalledAppItem
                {
                    Name = name, Friendly = name, RiskCode = "UNKNOWN", RiskAr = "غير معروف",
                    Note = "تطبيق متجر خارجي أو جديد — راجعه قبل الحذف",
                    IsFramework = false, NonRemovable = p.NonRemovable
                });
            }
        }

        static int OrderRank(string code) => code switch { "SAFE" => 1, "CAUTION" => 2, "UNKNOWN" => 3, _ => 4 };
        res.Apps = list.OrderBy(a => OrderRank(a.RiskCode)).ThenBy(a => a.Friendly, StringComparer.CurrentCultureIgnoreCase).ToList();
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
