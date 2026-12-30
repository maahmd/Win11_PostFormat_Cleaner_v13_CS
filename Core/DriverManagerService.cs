using System.Globalization;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class DriverManagerService
{
    private static readonly HttpClient CatalogHttp = CreateCatalogClient();
    private static readonly Regex CatalogRowRegex = new(
        @"<tr\b[^>]*\bid\s*=\s*[""']([0-9a-fA-F\-]{36})_R\d+[""'][^>]*>(.*?)</tr>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TdRegex = new(
        @"<td\b[^>]*>(.*?)</td>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex CabUrlRegex = new(
        @"https?://[^'""\s<>\\]+\.cab",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex OemInfRegex = new(
        @"^oem\d+\.inf$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static HttpClient CreateCatalogClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            ConnectTimeout = TimeSpan.FromSeconds(25),
            PooledConnectionLifetime = TimeSpan.FromMinutes(3)
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(35) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/xml, text/html, */*;q=0.8");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        return c;
    }

    private static string SafeTrimDir(string path) => path.TrimEnd('\\', '/');

    private static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        string decoded = WebUtility.HtmlDecode(TagRegex.Replace(html, " "));
        return Regex.Replace(decoded, @"\s+", " ").Trim();
    }

    private static string ParseWmiDate(string? wmiDate)
    {
        if (string.IsNullOrWhiteSpace(wmiDate)) return "";
        try
        {
            if (wmiDate.Length >= 8 &&
                DateTime.TryParseExact(wmiDate[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return dt.ToString("yyyy-MM-dd");
            }
        }
        catch { }
        return wmiDate;
    }

    public static string FormatNvidiaVersion(string? rawWindowsVersion)
    {
        if (string.IsNullOrWhiteSpace(rawWindowsVersion)) return "";
        // Windows format e.g. 32.0.15.6636 -> last two octets combined = 566.36
        var parts = rawWindowsVersion.Trim().Split('.');
        if (parts.Length == 4 &&
            int.TryParse(parts[2], out _) &&
            parts[3].Length == 4)
        {
            string digits = (parts[2][^1..]) + parts[3];
            if (digits.Length == 5)
                return $"{digits[..3]}.{digits[3..]}";
        }
        string onlyDigits = new(rawWindowsVersion.Where(char.IsDigit).ToArray());
        if (onlyDigits.Length >= 5)
        {
            string last5 = onlyDigits[^5..];
            return $"{last5[..3]}.{last5[3..]}";
        }
        return rawWindowsVersion;
    }

    // ==================== 1. LOCAL HARDWARE & MISSING DRIVERS ====================
    public static Task<List<LocalHardwareDeviceItem>> ScanLocalHardwareAsync(Action<string>? log = null)
    {
        return Task.Run(() =>
        {
            var results = new List<LocalHardwareDeviceItem>();
            var signedById = new Dictionary<string, (string Class, string Provider, string Version, string Date, string Inf, string HwId, bool IsSigned, string Name, string Mfg)>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var signedSearcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, DeviceName, Description, DeviceClass, Manufacturer, DriverProviderName, DriverVersion, DriverDate, InfName, HardWareID, IsSigned FROM Win32_PnPSignedDriver");
                foreach (ManagementObject obj in signedSearcher.Get())
                {
                    using (obj)
                    {
                        string id = obj["DeviceID"]?.ToString() ?? "";
                        if (string.IsNullOrWhiteSpace(id)) continue;
                        string name = obj["DeviceName"]?.ToString() ?? obj["Description"]?.ToString() ?? "";
                        string cls = obj["DeviceClass"]?.ToString() ?? "";
                        string mfg = obj["Manufacturer"]?.ToString() ?? "";
                        string prov = obj["DriverProviderName"]?.ToString() ?? "";
                        string ver = obj["DriverVersion"]?.ToString() ?? "";
                        string date = ParseWmiDate(obj["DriverDate"]?.ToString());
                        string inf = obj["InfName"]?.ToString() ?? "";
                        string hwid = obj["HardWareID"]?.ToString() ?? "";
                        bool isSigned = obj["IsSigned"] is bool b && b;
                        signedById[id] = (cls, prov, ver, date, inf, hwid, isSigned, name, mfg);
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T($"[تنبيه] تعذّر مسح Win32_PnPSignedDriver: {ex.Message}", $"[Notice] Win32_PnPSignedDriver scan failed: {ex.Message}"));
            }

            try
            {
                using var entitySearcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, Name, PNPClass, Manufacturer, HardwareID, ConfigManagerErrorCode FROM Win32_PnPEntity");
                foreach (ManagementObject obj in entitySearcher.Get())
                {
                    using (obj)
                    {
                        string id = obj["DeviceID"]?.ToString() ?? "";
                        if (string.IsNullOrWhiteSpace(id)) continue;

                        int err = 0;
                        if (obj["ConfigManagerErrorCode"] != null)
                            int.TryParse(obj["ConfigManagerErrorCode"].ToString(), out err);

                        string name = obj["Name"]?.ToString() ?? "";
                        string cls = obj["PNPClass"]?.ToString() ?? "";
                        string mfg = obj["Manufacturer"]?.ToString() ?? "";
                        string hwid = "";
                        if (obj["HardwareID"] is string[] hwArr && hwArr.Length > 0)
                            hwid = hwArr[0] ?? "";

                        string prov = "";
                        string ver = "";
                        string date = "";
                        string inf = "";
                        bool isSigned = true;

                        if (signedById.TryGetValue(id, out var drv))
                        {
                            if (string.IsNullOrWhiteSpace(name)) name = drv.Name;
                            if (string.IsNullOrWhiteSpace(cls)) cls = drv.Class;
                            if (string.IsNullOrWhiteSpace(mfg)) mfg = drv.Mfg;
                            prov = drv.Provider;
                            ver = drv.Version;
                            date = drv.Date;
                            inf = drv.Inf;
                            if (string.IsNullOrWhiteSpace(hwid)) hwid = drv.HwId;
                            isSigned = drv.IsSigned;
                        }

                        if (string.IsNullOrWhiteSpace(name) && err == 0) continue;
                        if (string.IsNullOrWhiteSpace(name)) name = id;

                        string statusCode = err == 28 ? "MISSING" : (err != 0 ? "ERROR" : "OK");
                        results.Add(new LocalHardwareDeviceItem
                        {
                            Name = name,
                            DeviceClass = string.IsNullOrWhiteSpace(cls) ? "Unknown" : cls,
                            Manufacturer = mfg,
                            Provider = prov,
                            DriverVersion = ver,
                            DriverDate = date,
                            InfName = inf,
                            HardwareId = hwid,
                            StatusCode = statusCode,
                            ConfigManagerErrorCode = err,
                            IsSigned = isSigned
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T($"[تنبيه] تعذّر مسح Win32_PnPEntity: {ex.Message}", $"[Notice] Win32_PnPEntity scan failed: {ex.Message}"));
            }

            return results
                .OrderBy(d => d.StatusCode switch { "MISSING" => 0, "ERROR" => 1, _ => 2 })
                .ThenBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
    }

    // ==================== 2. GPU / CHIPSET / OEM HUB ====================
    public static async Task<GpuOemProfile> DetectGpuAndOemProfileAsync(Action<string>? log = null)
    {
        string csMfg = "";
        string csModel = "";
        string csProdName = "";
        string bbMfg = "";
        string bbProd = "";
        string biosVer = "";
        string biosDate = "";
        var gpus = new List<DetectedGpuDriverInfo>();

        await Task.Run(() =>
        {
            try
            {
                using var bio = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
                foreach (ManagementObject o in bio.Get())
                {
                    using (o)
                    {
                        biosVer = o["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "";
                        biosDate = ParseWmiDate(o["ReleaseDate"]?.ToString());
                    }
                    break;
                }
            }
            catch { }

            try
            {
                using var cs = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
                foreach (ManagementObject o in cs.Get())
                {
                    using (o)
                    {
                        csMfg = o["Manufacturer"]?.ToString()?.Trim() ?? "";
                        csModel = o["Model"]?.ToString()?.Trim() ?? "";
                    }
                    break;
                }
            }
            catch { }

            try
            {
                using var csp = new ManagementObjectSearcher("SELECT Name FROM Win32_ComputerSystemProduct");
                foreach (ManagementObject o in csp.Get())
                {
                    using (o)
                    {
                        csProdName = o["Name"]?.ToString()?.Trim() ?? "";
                    }
                    break;
                }
            }
            catch { }

            try
            {
                using var bb = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
                foreach (ManagementObject o in bb.Get())
                {
                    using (o)
                    {
                        bbMfg = o["Manufacturer"]?.ToString()?.Trim() ?? "";
                        bbProd = o["Product"]?.ToString()?.Trim() ?? "";
                    }
                    break;
                }
            }
            catch { }

            try
            {
                using var vc = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, DriverVersion, DriverDate FROM Win32_VideoController");
                foreach (ManagementObject o in vc.Get())
                {
                    using (o)
                    {
                        string name = o["Name"]?.ToString()?.Trim() ?? "";
                        string compat = o["AdapterCompatibility"]?.ToString()?.Trim() ?? "";
                        string ver = o["DriverVersion"]?.ToString()?.Trim() ?? "";
                        string date = ParseWmiDate(o["DriverDate"]?.ToString());
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        string vendor = "Other";
                        string pageUrl = "https://www.catalog.update.microsoft.com/";
                        string fmtVer = ver;
                        string combined = $"{name} {compat}";
                        if (combined.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                        {
                            vendor = "NVIDIA";
                            pageUrl = "https://www.nvidia.com/en-us/drivers/";
                            fmtVer = FormatNvidiaVersion(ver);
                        }
                        else if (combined.Contains("AMD", StringComparison.OrdinalIgnoreCase) || combined.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
                        {
                            vendor = "AMD";
                            pageUrl = "https://www.amd.com/en/support/download/drivers.html";
                        }
                        else if (combined.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                        {
                            vendor = "Intel";
                            pageUrl = "https://www.intel.com/content/www/us/en/support/detect.html";
                        }

                        gpus.Add(new DetectedGpuDriverInfo
                        {
                            Name = name,
                            Vendor = vendor,
                            InstalledVersion = ver,
                            FormattedVersion = fmtVer,
                            DriverDate = date,
                            OfficialPageUrl = pageUrl
                        });
                    }
                }
            }
            catch { }
        });

        string oemCombined = $"{csMfg} {bbMfg}".ToLowerInvariant();
        string lenovoMtm = "";
        if (oemCombined.Contains("lenovo"))
        {
            var m = Regex.Match(csModel, @"^([A-Za-z0-9]{4})\b");
            if (!m.Success) m = Regex.Match(csProdName, @"^([A-Za-z0-9]{4})\b");
            if (m.Success) lenovoMtm = m.Groups[1].Value.ToUpperInvariant();
        }

        string oemUrl = oemCombined switch
        {
            var s when s.Contains("lenovo") && !string.IsNullOrEmpty(lenovoMtm) =>
                $"https://pcsupport.lenovo.com/us/en/products/{lenovoMtm.ToLowerInvariant()}/downloads/driver-list",
            var s when s.Contains("lenovo") => "https://pcsupport.lenovo.com/",
            var s when s.Contains("asus") => "https://www.asus.com/support/download-center/",
            var s when s.Contains("dell") || s.Contains("alienware") => "https://www.dell.com/support/home/",
            var s when s.Contains("hp") || s.Contains("hewlett") => "https://support.hp.com/drivers",
            var s when s.Contains("msi") || s.Contains("micro-star") => "https://www.msi.com/support/download",
            var s when s.Contains("acer") => "https://www.acer.com/support/drivers-and-manuals",
            var s when s.Contains("gigabyte") => "https://www.gigabyte.com/Support",
            var s when s.Contains("asrock") => "https://www.asrock.com/support/index.asp",
            var s when s.Contains("samsung") => "https://www.samsung.com/support/download/",
            var s when s.Contains("razer") => "https://mysupport.razer.com/",
            var s when s.Contains("microsoft") => "https://support.microsoft.com/surface",
            _ => "https://www.catalog.update.microsoft.com/"
        };

        string chipsetUrl = gpus.Any(g => g.Vendor == "AMD") && !gpus.Any(g => g.Vendor == "Intel")
            ? "https://www.amd.com/en/support/download/drivers.html"
            : "https://www.intel.com/content/www/us/en/support/detect.html";

        // Live NVIDIA latest WHQL check (strictly best-effort, 10s timeout)
        var nvGpu = gpus.FirstOrDefault(g => g.Vendor == "NVIDIA");
        if (nvGpu != null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var req = new HttpRequestMessage(HttpMethod.Get,
                    "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=120&pfid=933&osID=135&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1")
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                using var resp = await CatalogHttp.SendAsync(req, cts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(cts.Token);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("IDS", out var ids) &&
                        ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0 &&
                        ids[0].TryGetProperty("downloadInfo", out var di))
                    {
                        string latestVer = di.TryGetProperty("Version", out var vEl) ? (vEl.GetString() ?? "") : "";
                        string dlUrl = di.TryGetProperty("DownloadURL", out var uEl) ? (uEl.GetString() ?? "") : "";
                        if (!string.IsNullOrWhiteSpace(latestVer))
                        {
                            nvGpu.LatestOfficialVersion = latestVer;
                            nvGpu.LatestOfficialUrl = string.IsNullOrWhiteSpace(dlUrl) ? nvGpu.OfficialPageUrl : dlUrl;
                            if (Version.TryParse(latestVer, out var vLat) && Version.TryParse(nvGpu.FormattedVersion, out var vCur))
                                nvGpu.HasUpdate = vLat > vCur;
                            else
                                nvGpu.HasUpdate = !string.Equals(latestVer, nvGpu.FormattedVersion, StringComparison.OrdinalIgnoreCase);

                            log?.Invoke(L.T(
                                $"[NVIDIA] المثبّت: {nvGpu.FormattedVersion} | الأحدث رسمياً (WHQL): {latestVer}.",
                                $"[NVIDIA] Installed: {nvGpu.FormattedVersion} | Latest WHQL: {latestVer}."));
                        }
                    }
                }
            }
            catch { }
        }

        return new GpuOemProfile
        {
            Manufacturer = csMfg,
            Model = csModel,
            BaseBoardManufacturer = bbMfg,
            BaseBoardProduct = bbProd,
            LenovoMachineType = lenovoMtm,
            CurrentBiosVersion = biosVer,
            CurrentBiosDate = biosDate,
            OemSupportUrl = oemUrl,
            ChipsetUrl = chipsetUrl,
            Gpus = gpus
        };
    }

    // ==================== 3. WINDOWS UPDATE AGENT (WUA) COM ====================
    public static Task<List<DriverUpdateItem>> ScanWuaDriverUpdatesAsync(Action<string>? log = null)
    {
        return Task.Run(() =>
        {
            var items = new List<DriverUpdateItem>();
            object? session = null;
            object? searcher = null;
            object? result = null;
            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType == null)
                {
                    log?.Invoke(L.T("[تنبيه] محرك Windows Update COM غير متاح على هذا النظام.", "[Notice] Windows Update COM engine is unavailable."));
                    return items;
                }

                session = Activator.CreateInstance(sessionType);
                if (session == null) return items;

                dynamic dynSession = session;
                searcher = dynSession.CreateUpdateSearcher();
                dynamic dynSearcher = searcher;
                dynSearcher.Online = true;
                try { dynSearcher.ServerSelection = 2; } catch { } // ssWindowsUpdate = 2

                log?.Invoke(L.T(
                    "[Windows Update] جارٍ فحص تعريفات مايكروسوفت الرسمية والاختيارية...",
                    "[Windows Update] Scanning official and optional Microsoft driver updates..."));

                result = dynSearcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                dynamic dynResult = result;
                dynamic updates = dynResult.Updates;
                int count = updates.Count;

                for (int i = 0; i < count; i++)
                {
                    dynamic u = updates.Item(i);
                    string title = Convert.ToString(u.Title) ?? "";
                    string cls = "";
                    try { cls = Convert.ToString(u.DriverClass) ?? ""; } catch { }
                    string hwid = "";
                    try { hwid = Convert.ToString(u.DriverHardwareID) ?? ""; } catch { }
                    string ver = "";
                    try { ver = Convert.ToString(u.DriverVerDate) ?? ""; } catch { }
                    bool autoSelect = false;
                    try { autoSelect = Convert.ToBoolean(u.AutoSelectOnWebSites); } catch { }
                    bool isMandatory = false;
                    try { isMandatory = Convert.ToBoolean(u.IsMandatory); } catch { }
                    string uid = "";
                    try { uid = Convert.ToString(u.Identity.UpdateID) ?? ""; } catch { }
                    string sizeText = "";
                    try
                    {
                        double maxBytes = Convert.ToDouble(u.MaxDownloadSize);
                        if (maxBytes >= 1048576) sizeText = $"{maxBytes / 1048576.0:F1} MB";
                        else if (maxBytes >= 1024) sizeText = $"{maxBytes / 1024.0:F0} KB";
                    }
                    catch { }

                    items.Add(new DriverUpdateItem
                    {
                        Id = string.IsNullOrWhiteSpace(uid) ? $"wua_{i}" : uid,
                        Title = title,
                        DeviceClass = string.IsNullOrWhiteSpace(cls) ? "Driver" : cls,
                        ReleaseDate = DateTime.TryParse(ver, out var dt) ? dt.ToString("yyyy-MM-dd") : ver,
                        Version = "",
                        SizeText = sizeText,
                        HardwareId = hwid,
                        Source = autoSelect ? DriverSourceType.WuaOfficial : DriverSourceType.WuaOptional,
                        IsMandatory = isMandatory,
                        IsWhql = true,
                        Selected = autoSelect || isMandatory,
                        WuaUpdateObject = (object)u
                    });
                }

                log?.Invoke(L.T(
                    $"[Windows Update] اكتمل الفحص — تم العثور على {items.Count} تحديث تعريف.",
                    $"[Windows Update] Scan complete — found {items.Count} driver update(s)."));
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T(
                    $"[Windows Update] تعذّر إكمال فحص التعريفات ({ex.Message}).",
                    $"[Windows Update] Driver scan failed ({ex.Message})."));
            }
            finally
            {
                TryReleaseCom(result);
                TryReleaseCom(searcher);
                TryReleaseCom(session);
            }
            return items;
        });
    }

    public static Task<DriverInstallSummary> InstallWuaDriverUpdatesAsync(
        IReadOnlyList<DriverUpdateItem> items,
        Action<string>? log = null,
        Action<int, string>? progress = null)
    {
        return Task.Run(() =>
        {
            var summary = new DriverInstallSummary();
            var wuaItems = items.Where(x => x.WuaUpdateObject != null).ToList();
            if (wuaItems.Count == 0) return summary;

            object? session = null;
            object? coll = null;
            object? downloader = null;
            object? installer = null;
            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                var collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                if (sessionType == null || collType == null)
                {
                    summary.Failed = wuaItems.Count;
                    summary.Details.Add("WUA COM unavailable.");
                    return summary;
                }

                session = Activator.CreateInstance(sessionType);
                coll = Activator.CreateInstance(collType);
                dynamic dynSession = session!;
                dynamic dynColl = coll!;

                foreach (var item in wuaItems)
                {
                    try
                    {
                        dynamic u = item.WuaUpdateObject!;
                        try
                        {
                            if (!Convert.ToBoolean(u.EulaAccepted))
                                u.AcceptEula();
                        }
                        catch { }
                        dynColl.Add(u);
                    }
                    catch { }
                }

                progress?.Invoke(20, L.T($"جارٍ تنزيل {wuaItems.Count} تعريف من Windows Update...", $"Downloading {wuaItems.Count} driver(s) from Windows Update..."));
                log?.Invoke(L.T($"[WUA] جارٍ تنزيل {wuaItems.Count} تعريف...", $"[WUA] Downloading {wuaItems.Count} driver(s)..."));
                downloader = dynSession.CreateUpdateDownloader();
                dynamic dynDownloader = downloader;
                dynDownloader.Updates = dynColl;
                dynamic dlRes = dynDownloader.Download();
                int dlCode = Convert.ToInt32(dlRes.ResultCode);
                if (dlCode is not 2 and not 3)
                {
                    log?.Invoke(L.T($"[WUA] انتهى التنزيل برمز نتيجة {dlCode}.", $"[WUA] Download finished with result code {dlCode}."));
                }

                progress?.Invoke(65, L.T($"جارٍ تثبيت {wuaItems.Count} تعريف...", $"Installing {wuaItems.Count} driver(s)..."));
                installer = dynSession.CreateUpdateInstaller();
                dynamic dynInstaller = installer;
                dynInstaller.Updates = dynColl;
                dynamic instRes = dynInstaller.Install();
                bool reboot = false;
                try { reboot = Convert.ToBoolean(instRes.RebootRequired); } catch { }
                summary.RebootRequired = reboot;

                for (int i = 0; i < wuaItems.Count; i++)
                {
                    try
                    {
                        dynamic per = instRes.GetUpdateResult(i);
                        int rc = Convert.ToInt32(per.ResultCode);
                        if (rc is 2 or 3)
                        {
                            summary.Succeeded++;
                            summary.Details.Add($"OK: {wuaItems[i].Title}");
                            log?.Invoke(L.T($"[تم] {wuaItems[i].Title}", $"[OK] {wuaItems[i].Title}"));
                        }
                        else
                        {
                            summary.Failed++;
                            summary.Details.Add($"FAIL ({rc}): {wuaItems[i].Title}");
                            log?.Invoke(L.T($"[تنبيه] فشل تثبيت: {wuaItems[i].Title} (code {rc})", $"[Warning] Failed: {wuaItems[i].Title} (code {rc})"));
                        }
                    }
                    catch
                    {
                        summary.Failed++;
                    }
                }
                progress?.Invoke(100, L.T("اكتمل تثبيت تعريفات Windows Update.", "Windows Update driver installation complete."));
            }
            catch (Exception ex)
            {
                summary.Failed += wuaItems.Count - summary.Succeeded;
                log?.Invoke(L.T($"[خطأ WUA] {ex.Message}", $"[WUA Error] {ex.Message}"));
            }
            finally
            {
                TryReleaseCom(installer);
                TryReleaseCom(downloader);
                TryReleaseCom(coll);
                TryReleaseCom(session);
            }

            return summary;
        });
    }

    private static void TryReleaseCom(object? obj)
    {
        if (obj == null) return;
        try
        {
            if (Marshal.IsComObject(obj))
                Marshal.FinalReleaseComObject(obj);
        }
        catch { }
    }

    // ==================== 4. MICROSOFT UPDATE CATALOG (WHQL VERIFIED) ====================
    public static async Task<List<DriverUpdateItem>> SearchMicrosoftCatalogAsync(string rawQuery, Action<string>? log = null)
    {
        string query = (rawQuery ?? "").Trim();
        if (string.IsNullOrEmpty(query)) return new List<DriverUpdateItem>();

        var results = await QueryCatalogOnceAsync(query, log);
        if (results.Count == 0 && query.Contains("&SUBSYS_", StringComparison.OrdinalIgnoreCase))
        {
            string trimmed = Regex.Replace(query, @"&SUBSYS_[0-9A-Za-z]+", "", RegexOptions.IgnoreCase);
            trimmed = Regex.Replace(trimmed, @"&REV_[0-9A-Za-z]+", "", RegexOptions.IgnoreCase);
            if (!string.Equals(trimmed, query, StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke(L.T(
                    $"[Catalog] لم تُعثر نتائج للمعرّف التفصيلي — جارٍ البحث العام عن: {trimmed}",
                    $"[Catalog] No exact subsystem match — retrying broader ID: {trimmed}"));
                results = await QueryCatalogOnceAsync(trimmed, log);
            }
        }
        return results;
    }

    private static async Task<List<DriverUpdateItem>> QueryCatalogOnceAsync(string query, Action<string>? log)
    {
        var items = new List<DriverUpdateItem>();
        try
        {
            string url = $"https://www.catalog.update.microsoft.com/Search.aspx?q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };
            using var resp = await CatalogHttp.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            string html = await resp.Content.ReadAsStringAsync();

            foreach (Match rowMatch in CatalogRowRegex.Matches(html))
            {
                string updateId = rowMatch.Groups[1].Value;
                string rowHtml = rowMatch.Groups[2].Value;
                var cells = TdRegex.Matches(rowHtml);
                if (cells.Count < 6) continue;

                string title = StripHtml(cells[1].Groups[1].Value);
                string products = StripHtml(cells[2].Groups[1].Value);
                string classification = StripHtml(cells[3].Groups[1].Value);
                string lastUpdated = StripHtml(cells[4].Groups[1].Value);
                string version = StripHtml(cells[5].Groups[1].Value);
                string size = cells.Count >= 7 ? StripHtml(cells[6].Groups[1].Value) : "";

                if (string.IsNullOrWhiteSpace(title)) continue;

                items.Add(new DriverUpdateItem
                {
                    Id = updateId,
                    CatalogUpdateId = updateId,
                    Title = title,
                    DeviceClass = !string.IsNullOrWhiteSpace(classification) ? classification : products,
                    ReleaseDate = lastUpdated,
                    Version = version,
                    SizeText = size,
                    HardwareId = query,
                    Source = DriverSourceType.MicrosoftCatalog,
                    IsWhql = true,
                    Selected = false
                });
            }

            items = items
                .OrderByDescending(i => DateTime.TryParse(i.ReleaseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : DateTime.MinValue)
                .Take(40)
                .ToList();

            log?.Invoke(L.T(
                $"[Microsoft Catalog] تم العثور على {items.Count} نتيجة لـ «{query}».",
                $"[Microsoft Catalog] Found {items.Count} result(s) for '{query}'."));
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T(
                $"[Microsoft Catalog] تعذّر البحث ({ex.Message}).",
                $"[Microsoft Catalog] Search failed ({ex.Message})."));
        }
        return items;
    }

    public static async Task<DriverInstallSummary> InstallCatalogDriverAsync(
        DriverUpdateItem item,
        Action<string>? log = null,
        Action<int, string>? progress = null)
    {
        var summary = new DriverInstallSummary();
        if (string.IsNullOrWhiteSpace(item.CatalogUpdateId))
        {
            summary.Failed = 1;
            return summary;
        }

        string shortId = item.CatalogUpdateId.Replace("-", "");
        if (shortId.Length > 8) shortId = shortId[..8];
        string workDir = Path.Combine(Path.GetTempPath(), $"Win11Cleaner_Drv_{shortId}");
        string cabPath = Path.Combine(workDir, "driver.cab");
        string extractDir = Path.Combine(workDir, "extracted");

        try
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
            Directory.CreateDirectory(extractDir);

            progress?.Invoke(10, L.T("جارٍ جلب رابط الحزمة الرسمية من Microsoft Update Catalog...", "Fetching official .cab URL from Microsoft Update Catalog..."));
            string payload = $"[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{item.CatalogUpdateId}\",\"updateID\":\"{item.CatalogUpdateId}\"}}]";
            using var postReq = new HttpRequestMessage(HttpMethod.Post, "https://www.catalog.update.microsoft.com/DownloadDialog.aspx")
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("updateIDs", payload) })
            };
            using var postResp = await CatalogHttp.SendAsync(postReq);
            postResp.EnsureSuccessStatusCode();
            string dialogHtml = (await postResp.Content.ReadAsStringAsync()).Replace(@"\/", "/");

            var cabMatch = CabUrlRegex.Match(dialogHtml);
            if (!cabMatch.Success)
            {
                summary.Failed = 1;
                log?.Invoke(L.T(
                    $"[Catalog] لم يُعثر على رابط ملف .cab مباشر لـ: {item.Title}",
                    $"[Catalog] Direct .cab download link not found for: {item.Title}"));
                return summary;
            }

            string cabUrl = cabMatch.Value;
            log?.Invoke(L.T($"[Catalog] جارٍ تنزيل الحزمة الرسمية: {item.Title}", $"[Catalog] Downloading official package: {item.Title}"));
            progress?.Invoke(25, L.T("جارٍ تنزيل ملف .cab من خوادم مايكروسوفت...", "Downloading .cab package from Microsoft servers..."));

            using (var dlReq = new HttpRequestMessage(HttpMethod.Get, cabUrl)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            })
            using (var dlResp = await CatalogHttp.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead))
            {
                dlResp.EnsureSuccessStatusCode();
                await using var netStream = await dlResp.Content.ReadAsStreamAsync();
                await using var fs = File.Create(cabPath);
                await netStream.CopyToAsync(fs);
            }

            progress?.Invoke(55, L.T("جارٍ فك ضغط ملف .cab...", "Extracting .cab package..."));
            var expRes = await ProcessHelper.RunAsync("expand.exe", $"-F:* \"{cabPath}\" \"{SafeTrimDir(extractDir)}\"", 180_000);
            if (expRes.ExitCode != 0)
            {
                summary.Failed = 1;
                log?.Invoke(L.T($"[Catalog] فشل فك ضغط الحزمة (exit {expRes.ExitCode}): {expRes.StdErr}", $"[Catalog] Failed to extract .cab (exit {expRes.ExitCode}): {expRes.StdErr}"));
                return summary;
            }

            // MANDATORY WHQL Authenticode .cat signature check before pnputil
            progress?.Invoke(72, L.T("التحقق الأمني الإلزامي من التوقيع الرقمي WHQL (.cat)...", "Verifying mandatory WHQL (.cat) Authenticode signature..."));
            string escExtract = SafeTrimDir(extractDir).Replace("'", "''");
            string sigScript = $@"
$cats = @(Get-ChildItem -LiteralPath '{escExtract}' -Recurse -Filter '*.cat' -File -ErrorAction SilentlyContinue)
if ($cats.Count -eq 0) {{ 'NOCAT'; exit 2 }}
$valid = 0; $bad = 0
foreach ($c in $cats) {{
    $sig = Get-AuthenticodeSignature -LiteralPath $c.FullName
    if ($sig.Status -eq 'Valid') {{ $valid++ }}
    elseif ($sig.Status -eq 'HashMismatch' -or $sig.Status -eq 'NotTrusted') {{ $bad++ }}
}}
Write-Output ""VALID=$valid;BAD=$bad;TOTAL=$($cats.Count)""
";
            var sigRes = await ProcessHelper.RunPowerShellAsync(sigScript, 60_000);
            string sigOut = (sigRes.StdOut ?? "").Trim();
            int validCats = 0, badCats = 0;
            var vm = Regex.Match(sigOut, @"VALID=(\d+);BAD=(\d+)");
            if (vm.Success)
            {
                int.TryParse(vm.Groups[1].Value, out validCats);
                int.TryParse(vm.Groups[2].Value, out badCats);
            }

            if (sigRes.ExitCode != 0 || validCats < 1 || badCats > 0)
            {
                summary.Failed = 1;
                log?.Invoke(L.T(
                    $"[حماية WHQL] تم رفض الحزمة لأن التحقق من التوقيع الرقمي .cat لم ينجح ({sigOut})!",
                    $"[WHQL Guard] Package rejected — .cat Authenticode verification failed ({sigOut})!"));
                return summary;
            }

            log?.Invoke(L.T(
                $"[حماية WHQL] توقيع مايكروسوفت الرقمي سليم ({validCats} ملف .cat موثوق). جارٍ التثبيت عبر pnputil...",
                $"[WHQL Guard] Signature valid ({validCats} trusted .cat file(s)). Installing via pnputil..."));

            progress?.Invoke(85, L.T("جارٍ تثبيت التعريف بأمان عبر pnputil...", "Installing driver safely via pnputil..."));
            string infPattern = Path.Combine(SafeTrimDir(extractDir), "*.inf");
            var pnpRes = await ProcessHelper.RunAsync("pnputil.exe", $"/add-driver \"{infPattern}\" /subdirs /install", 300_000);

            if (pnpRes.ExitCode is 0 or 3010 or 259)
            {
                summary.Succeeded = 1;
                if (pnpRes.ExitCode == 3010) summary.RebootRequired = true;
                string note = pnpRes.ExitCode == 259
                    ? L.T("التعريف المثبّت حالياً أحدث أو مطابق.", "Installed driver is already up-to-date or identical.")
                    : (pnpRes.ExitCode == 3010
                        ? L.T("تم التثبيت بنجاح — يلزم إعادة التشغيل.", "Installed successfully — reboot required.")
                        : L.T("تم التثبيت بنجاح.", "Installed successfully."));
                log?.Invoke($"[pnputil] {item.Title}: {note}");
                summary.Details.Add(note);
            }
            else
            {
                summary.Failed = 1;
                log?.Invoke(L.T(
                    $"[pnputil] انتهى برمز {pnpRes.ExitCode}: {pnpRes.StdOut} {pnpRes.StdErr}",
                    $"[pnputil] Exit code {pnpRes.ExitCode}: {pnpRes.StdOut} {pnpRes.StdErr}"));
            }
            progress?.Invoke(100, L.T("اكتملت عملية حزمة Catalog.", "Catalog package processing complete."));
        }
        catch (Exception ex)
        {
            summary.Failed = 1;
            log?.Invoke(L.T($"[خطأ Catalog] {ex.Message}", $"[Catalog Error] {ex.Message}"));
        }
        finally
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
        return summary;
    }

    // ==================== 5. 1-CLICK BACKUP & OFFLINE RESTORE ====================
    public static async Task<(bool Ok, string FolderPath, string Output)> BackupAllDriversAsync(string targetDir, Action<string>? log = null)
    {
        try
        {
            Directory.CreateDirectory(targetDir);
            string cleanDir = SafeTrimDir(targetDir);
            log?.Invoke(L.T(
                $"[نسخ التعريفات] جارٍ تصدير جميع تعريفات النظام الحالية إلى: {cleanDir}",
                $"[Driver Backup] Exporting all current system drivers to: {cleanDir}"));

            var res = await ProcessHelper.RunAsync("pnputil.exe", $"/export-driver * \"{cleanDir}\"", 600_000);
            int infCount = 0;
            try { infCount = Directory.EnumerateFiles(cleanDir, "*.inf", SearchOption.AllDirectories).Count(); } catch { }

            try
            {
                var info = new
                {
                    createdAtUtc = DateTime.UtcNow.ToString("O"),
                    machineName = Environment.MachineName,
                    infPackages = infCount,
                    exitCode = res.ExitCode
                };
                await File.WriteAllTextAsync(
                    Path.Combine(cleanDir, "backup_info.json"),
                    JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
            }
            catch { }

            bool ok = res.ExitCode == 0 || infCount > 0;
            log?.Invoke(ok
                ? L.T($"[تم] تم نسخ {infCount} حزمة تعريف بنجاح إلى: {cleanDir}", $"[OK] Exported {infCount} driver package(s) to: {cleanDir}")
                : L.T($"[تنبيه] فشل تصدير التعريفات (exit {res.ExitCode}): {res.StdOut} {res.StdErr}", $"[Warning] Driver export failed (exit {res.ExitCode}): {res.StdOut} {res.StdErr}"));

            return (ok, cleanDir, res.StdOut);
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[خطأ نسخ التعريفات] {ex.Message}", $"[Driver Backup Error] {ex.Message}"));
            return (false, targetDir, ex.Message);
        }
    }

    public static async Task<(bool Ok, bool RebootRequired, string Output)> RestoreDriversFromFolderAsync(string sourceDir, Action<string>? log = null)
    {
        try
        {
            string cleanDir = SafeTrimDir(sourceDir);
            if (!Directory.Exists(cleanDir))
                return (false, false, "Folder does not exist.");

            string infPattern = Path.Combine(cleanDir, "*.inf");
            log?.Invoke(L.T(
                $"[استعادة التعريفات] جارٍ استيراد وتثبيت التعريفات من: {cleanDir}",
                $"[Driver Restore] Importing and installing drivers from: {cleanDir}"));

            var res = await ProcessHelper.RunAsync("pnputil.exe", $"/add-driver \"{infPattern}\" /subdirs /install", 600_000);
            bool ok = res.ExitCode is 0 or 3010 or 259;
            bool reboot = res.ExitCode == 3010;
            log?.Invoke(ok
                ? L.T(
                    reboot ? "[تم] اكتملت الاستعادة — يُنصح بإعادة التشغيل." : "[تم] اكتملت استعادة التعريفات بنجاح.",
                    reboot ? "[OK] Restore finished — reboot recommended." : "[OK] Driver restore completed successfully.")
                : L.T($"[تنبيه] انتهت الاستعادة برمز {res.ExitCode}: {res.StdOut} {res.StdErr}", $"[Warning] Restore exited with code {res.ExitCode}: {res.StdOut} {res.StdErr}"));
            return (ok, reboot, res.StdOut);
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[خطأ استعادة التعريفات] {ex.Message}", $"[Driver Restore Error] {ex.Message}"));
            return (false, false, ex.Message);
        }
    }

    // ==================== 6. SAFE DRIVERSTORE CLEANUP (PROTECT IN-USE + TOP 2) ====================
    public static async Task<List<DriverStorePackageItem>> ScanDriverStoreAsync(Action<string>? log = null)
    {
        var activeInfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await Task.Run(() =>
        {
            try
            {
                using var s = new ManagementObjectSearcher("SELECT InfName FROM Win32_PnPSignedDriver");
                foreach (ManagementObject o in s.Get())
                {
                    using (o)
                    {
                        string inf = o["InfName"]?.ToString()?.Trim() ?? "";
                        if (!string.IsNullOrEmpty(inf)) activeInfs.Add(inf);
                    }
                }
            }
            catch { }
        });

        // Pre-index FileRepository folder sizes safely
        var repoSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        await Task.Run(() =>
        {
            try
            {
                string repoDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "DriverStore", "FileRepository");
                if (Directory.Exists(repoDir))
                {
                    foreach (string sub in Directory.EnumerateDirectories(repoDir))
                    {
                        string dirName = Path.GetFileName(sub);
                        int dotIdx = dirName.IndexOf(".inf_", StringComparison.OrdinalIgnoreCase);
                        if (dotIdx <= 0) continue;
                        long bytes = 0;
                        try
                        {
                            foreach (string f in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories))
                            {
                                try { bytes += new FileInfo(f).Length; } catch { }
                            }
                        }
                        catch { }
                        repoSizes[dirName] = bytes;
                    }
                }
            }
            catch { }
        });

        log?.Invoke(L.T(
            "[DriverStore] جارٍ فحص حزم التعريفات القديمة والمكررة (بلغة مستقلة وآمنة)...",
            "[DriverStore] Scanning DriverStore for old duplicate packages..."));

        var rawList = new List<(string Published, string Orig, string Provider, string Cls, string Ver, string Date, bool BootCrit, long Size)>();
        var ps = await ProcessHelper.RunPowerShellAsync(
            "Get-WindowsDriver -Online | Select-Object Driver,OriginalFileName,ProviderName,ClassName,Version,Date,BootCritical | ConvertTo-Json -Compress -Depth 2",
            120_000);

        if (!string.IsNullOrWhiteSpace(ps.StdOut))
        {
            try
            {
                string json = ps.StdOut.Trim();
                using var doc = JsonDocument.Parse(json);
                IEnumerable<JsonElement> elems = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.EnumerateArray().ToList()
                    : new List<JsonElement> { doc.RootElement };

                foreach (var el in elems)
                {
                    string pub = el.TryGetProperty("Driver", out var pEl) ? (pEl.GetString() ?? "") : "";
                    string origFull = el.TryGetProperty("OriginalFileName", out var oEl) ? (oEl.GetString() ?? "") : "";
                    string origName = string.IsNullOrWhiteSpace(origFull) ? "" : Path.GetFileName(origFull);
                    string prov = el.TryGetProperty("ProviderName", out var prEl) ? (prEl.GetString() ?? "") : "";
                    string cls = el.TryGetProperty("ClassName", out var cEl) ? (cEl.GetString() ?? "") : "";
                    string ver = el.TryGetProperty("Version", out var vEl) ? (vEl.GetString() ?? "") : "";
                    string date = "";
                    if (el.TryGetProperty("Date", out var dEl) && dEl.ValueKind != JsonValueKind.Null)
                    {
                        string ds = dEl.ToString();
                        var msMatch = Regex.Match(ds, @"/Date\((-?\d+)\)/");
                        if (msMatch.Success && long.TryParse(msMatch.Groups[1].Value, out long ms))
                            date = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd");
                        else if (DateTime.TryParse(ds, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                            date = dt.ToString("yyyy-MM-dd");
                        else
                            date = ds;
                    }
                    bool bootCrit = el.TryGetProperty("BootCritical", out var bEl) && bEl.ValueKind == JsonValueKind.True;

                    long sizeBytes = 0;
                    if (!string.IsNullOrWhiteSpace(origFull))
                    {
                        string? parentName = Path.GetFileName(Path.GetDirectoryName(origFull));
                        if (!string.IsNullOrEmpty(parentName) && repoSizes.TryGetValue(parentName, out long sz))
                            sizeBytes = sz;
                    }

                    if (!string.IsNullOrWhiteSpace(pub))
                        rawList.Add((pub, origName, prov, cls, ver, date, bootCrit, sizeBytes));
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T($"[DriverStore] تعذّر تحليل النتائج ({ex.Message}).", $"[DriverStore] Failed to parse output ({ex.Message})."));
            }
        }

        // Group by (ProviderName, ClassName, OriginalFileName) and protect In-Use + Top 2 newest versions
        var output = new List<DriverStorePackageItem>();
        var grouped = rawList.GroupBy(r => $"{r.Provider.Trim()}|{r.Cls.Trim()}|{r.Orig.Trim()}".ToLowerInvariant());

        foreach (var grp in grouped)
        {
            var sorted = grp
                .OrderByDescending(x => Version.TryParse(x.Ver, out var v) ? v : new Version(0, 0))
                .ThenByDescending(x => DateTime.TryParse(x.Date, out var dt) ? dt : DateTime.MinValue)
                .ToList();

            for (int i = 0; i < sorted.Count; i++)
            {
                var x = sorted[i];
                bool inUse = x.BootCrit || activeInfs.Contains(x.Published);
                bool top2 = i < 2; // Always keep latest + 2nd newest for rollback safety
                bool safeToDelete = !inUse && !top2;

                output.Add(new DriverStorePackageItem
                {
                    PublishedName = x.Published,
                    OriginalFileName = x.Orig,
                    ProviderName = x.Provider,
                    ClassName = x.Cls,
                    Version = x.Ver,
                    Date = x.Date,
                    SizeBytes = x.Size,
                    IsInUse = inUse,
                    IsProtectedRollback = !inUse && top2,
                    IsSafeToDelete = safeToDelete,
                    GroupKey = grp.Key,
                    Selected = false
                });
            }
        }

        output = output
            .OrderBy(p => p.IsSafeToDelete ? 0 : (p.IsProtectedRollback ? 1 : 2))
            .ThenByDescending(p => p.SizeBytes)
            .ThenBy(p => p.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int safeCount = output.Count(p => p.IsSafeToDelete);
        double safeMb = output.Where(p => p.IsSafeToDelete).Sum(p => p.SizeBytes) / 1048576.0;
        log?.Invoke(L.T(
            $"[DriverStore] الإجمالي: {output.Count} حزمة | آمن للحذف (أقدم من آخر نسختين وغير مستخدم): {safeCount} حزمة (~{safeMb:F1} MB).",
            $"[DriverStore] Total: {output.Count} package(s) | Safe to remove (3rd+ unused older): {safeCount} (~{safeMb:F1} MB)."));
        return output;
    }

    public static async Task<(int Removed, int Failed, long FreedBytes)> CleanOldDriverStorePackagesAsync(
        IReadOnlyList<DriverStorePackageItem> items,
        Action<string>? log = null,
        Action<int, string>? progress = null)
    {
        int removed = 0, failed = 0;
        long freedBytes = 0;

        var targets = items
            .Where(p => p.IsSafeToDelete && !p.IsInUse && OemInfRegex.IsMatch(p.PublishedName))
            .ToList();

        for (int i = 0; i < targets.Count; i++)
        {
            var pkg = targets[i];
            int pct = (int)(((i + 1) * 100.0) / Math.Max(1, targets.Count));
            progress?.Invoke(pct, L.T($"حذف الحزمة القديمة ({i + 1}/{targets.Count}): {pkg.PublishedName}", $"Deleting old package ({i + 1}/{targets.Count}): {pkg.PublishedName}"));

            // NEVER pass /force — refuse to remove any package Windows still considers active
            var res = await ProcessHelper.RunAsync("pnputil.exe", $"/delete-driver {pkg.PublishedName}", 60_000);
            if (res.ExitCode == 0)
            {
                removed++;
                freedBytes += pkg.SizeBytes;
                log?.Invoke(L.T(
                    $"[تم الحذف] {pkg.PublishedName} ({pkg.OriginalFileName} v{pkg.Version})",
                    $"[Removed] {pkg.PublishedName} ({pkg.OriginalFileName} v{pkg.Version})"));
            }
            else
            {
                failed++;
                log?.Invoke(L.T(
                    $"[تم التخطي] {pkg.PublishedName} (محمي أو قيد الاستخدام، exit {res.ExitCode}).",
                    $"[Skipped] {pkg.PublishedName} (protected or in use, exit {res.ExitCode})."));
            }
        }
        return (removed, failed, freedBytes);
    }

    // ==================== 7. OPTIONAL BRIDGES: NVCleanstall & CLEAN SDIO ====================
    public static async Task<bool> LaunchOrInstallNVCleanstallAsync(Action<string>? log = null)
    {
        try
        {
            string? existing = FindLocalExecutable("NVCleanstall.exe");
            if (!string.IsNullOrEmpty(existing))
            {
                ProcessHelper.LaunchDetached(existing);
                log?.Invoke(L.T($"[NVCleanstall] تم تشغيل الأداة: {existing}", $"[NVCleanstall] Launched: {existing}"));
                return true;
            }

            log?.Invoke(L.T(
                "[NVCleanstall] جارٍ تثبيت TechPowerUp.NVCleanstall عبر WinGet...",
                "[NVCleanstall] Installing TechPowerUp.NVCleanstall via WinGet..."));
            var res = await ProcessHelper.RunAsync(
                "winget.exe",
                "install --id TechPowerUp.NVCleanstall -e --accept-package-agreements --accept-source-agreements",
                300_000);
            if (res.ExitCode == 0)
            {
                string? installed = FindLocalExecutable("NVCleanstall.exe");
                if (!string.IsNullOrEmpty(installed))
                    ProcessHelper.LaunchDetached(installed);
                log?.Invoke(L.T("[تم] تم تثبيت NVCleanstall بنجاح!", "[OK] NVCleanstall installed successfully!"));
                return true;
            }

            ProcessHelper.LaunchDetached("https://www.techpowerup.com/nvcleanstall/");
            log?.Invoke(L.T(
                "[NVCleanstall] تعذّر التثبيت التلقائي عبر WinGet — تم فتح الصفحة الرسمية في المتصفح.",
                "[NVCleanstall] WinGet install failed — opened official page in browser."));
            return false;
        }
        catch (Exception ex)
        {
            ProcessHelper.LaunchDetached("https://www.techpowerup.com/nvcleanstall/");
            log?.Invoke(L.T($"[NVCleanstall] {ex.Message}", $"[NVCleanstall] {ex.Message}"));
            return false;
        }
    }

    public static async Task<bool> LaunchOrInstallSdioAsync(Action<string>? log = null)
    {
        try
        {
            string? existing = FindSdioExecutable();
            if (!string.IsNullOrEmpty(existing))
            {
                ProcessHelper.LaunchDetached(existing);
                log?.Invoke(L.T($"[SDIO] تم تشغيل Snappy Driver Installer Origin: {existing}", $"[SDIO] Launched Snappy Driver Installer Origin: {existing}"));
                return true;
            }

            log?.Invoke(L.T(
                "[SDIO] جارٍ تثبيت GlennDelahoy.SnappyDriverInstallerOrigin عبر WinGet...",
                "[SDIO] Installing GlennDelahoy.SnappyDriverInstallerOrigin via WinGet..."));
            var res = await ProcessHelper.RunAsync(
                "winget.exe",
                "install --id GlennDelahoy.SnappyDriverInstallerOrigin -e --accept-package-agreements --accept-source-agreements",
                300_000);
            if (res.ExitCode == 0)
            {
                string? installed = FindSdioExecutable();
                if (!string.IsNullOrEmpty(installed))
                    ProcessHelper.LaunchDetached(installed);
                log?.Invoke(L.T("[تم] تم تثبيت Snappy Driver Installer Origin بنجاح!", "[OK] Snappy Driver Installer Origin installed successfully!"));
                return true;
            }

            ProcessHelper.LaunchDetached("https://www.glenn.delahoy.com/snappy-driver-installer-origin/");
            log?.Invoke(L.T(
                "[SDIO] تعذّر التثبيت عبر WinGet — تم فتح الموقع الرسمي النظيف لـ SDIO في المتصفح.",
                "[SDIO] WinGet install failed — opened official SDIO site in browser."));
            return false;
        }
        catch (Exception ex)
        {
            ProcessHelper.LaunchDetached("https://www.glenn.delahoy.com/snappy-driver-installer-origin/");
            log?.Invoke(L.T($"[SDIO] {ex.Message}", $"[SDIO] {ex.Message}"));
            return false;
        }
    }

    private static string? FindSdioExecutable()
    {
        string[] roots =
        {
            Path.Combine(RuntimePaths.ToolsDir, "SDIO"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Snappy Driver Installer Origin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages")
        };
        string[] names = { "SDIO_x64_R*.exe", "SDIO_x64*.exe", "SDIO*.exe" };
        foreach (string r in roots)
        {
            if (!Directory.Exists(r)) continue;
            foreach (string pat in names)
            {
                try
                {
                    var match = Directory.EnumerateFiles(r, pat, SearchOption.AllDirectories)
                        .FirstOrDefault(f => !f.Contains("auto", StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(match)) return match;
                }
                catch { }
            }
        }
        return null;
    }

    private static string? FindLocalExecutable(string exeName)
    {
        string[] roots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Path.GetFileNameWithoutExtension(exeName)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"),
            RuntimePaths.ToolsDir
        };
        foreach (string r in roots)
        {
            if (!Directory.Exists(r)) continue;
            try
            {
                var found = Directory.EnumerateFiles(r, exeName, SearchOption.AllDirectories).FirstOrDefault();
                if (!string.IsNullOrEmpty(found)) return found;
            }
            catch { }
        }
        return null;
    }

    // ==================== 8. MULTI-SOURCE PARALLEL DRIVER & BIOS ENGINE (WUA + LENOVO VANTAGE + PC SUPPORT + NVIDIA + CATALOG) ====================

    public static string NormalizeDriverCategory(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return L.T("تعريف", "Driver");
        string low = s.ToLowerInvariant();
        if (low.Contains("bios") || low.Contains("uefi")) return "BIOS / UEFI";
        if (low.Contains("advanced firmware") || low.Contains("vbios") || low.Contains("firmware")) return "Firmware / VBIOS";
        if (low.Contains("display") || low.Contains("video") || low.Contains("graphics")) return L.T("كرت الشاشة", "Graphics");
        if (low.Contains("motherboard") || low.Contains("chipset") || low.Contains("backplanes")) return L.T("الشيبست واللوحة", "Chipset & Board");
        if (low.Contains("wireless lan") || low.Contains("wlan") || low.Contains("wi-fi") || low.Contains("wifi")) return L.T("واي فاي (WLAN)", "Wi-Fi (WLAN)");
        if (low.Contains("ethernet") || (low.Contains("lan") && !low.Contains("wlan"))) return L.T("الشبكة (LAN)", "Ethernet (LAN)");
        if (low.Contains("bluetooth")) return L.T("البلوتوث", "Bluetooth");
        if (low.Contains("audio") || low.Contains("sound")) return L.T("الصوت", "Audio");
        if (low.Contains("camera") || low.Contains("card reader")) return L.T("الكاميرا والقارئ", "Camera & Reader");
        if (low.Contains("power management") || low.Contains("energy")) return L.T("إدارة الطاقة", "Power Mgmt");
        if (low.Contains("software") || low.Contains("utilities")) return L.T("أدوات المصنّع", "OEM Utilities");
        if (low.Contains("diagnostic")) return L.T("تشخيص", "Diagnostics");
        if (low.Contains("tool")) return L.T("أداة", "Tool");
        if (low.Contains("storage") || low.Contains("nvme") || low.Contains("sata") || low.Contains("raid")) return L.T("التخزين", "Storage");
        if (low.Contains("input") || low.Contains("touchpad") || low.Contains("keyboard") || low.Contains("mouse")) return L.T("الإدخال", "Input");
        return s.Length > 26 ? s[..26].Trim() + "…" : s;
    }

    public static (string Prefix, int Build)? ParseLenovoBiosVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = Regex.Match(raw.ToUpperInvariant(), @"\b([A-Z][A-Z0-9]{3})(\d{2,3})(?:WW|W\*|\*|$)");
        if (!m.Success)
            m = Regex.Match(raw.ToUpperInvariant(), @"([A-Z][A-Z0-9]{3})(\d{2})");
        if (m.Success && int.TryParse(m.Groups[2].Value, out int num))
            return (m.Groups[1].Value, num);
        return null;
    }

    public static int CompareVersionStrings(string? a, string? b)
    {
        var biosA = ParseLenovoBiosVersion(a);
        var biosB = ParseLenovoBiosVersion(b);
        if (biosA.HasValue && biosB.HasValue && biosA.Value.Prefix == biosB.Value.Prefix)
            return biosA.Value.Build.CompareTo(biosB.Value.Build);

        string CleanVer(string? s)
        {
            var m = Regex.Match(s ?? "", @"\d+(?:\.\d+){1,3}");
            return m.Success ? m.Value : "";
        }

        string ca = CleanVer(a);
        string cb = CleanVer(b);
        if (!string.IsNullOrEmpty(ca) && !string.IsNullOrEmpty(cb))
        {
            var pa = ca.Split('.').Select(x => int.TryParse(x, out int n) ? n : 0).ToArray();
            var pb = cb.Split('.').Select(x => int.TryParse(x, out int n) ? n : 0).ToArray();
            int len = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }
        return string.Compare(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractPackageDedupKey(DriverUpdateItem item)
    {
        if (item.IsBiosOrFirmware && ParseLenovoBiosVersion(item.Version) is { } b)
            return $"BIOS:{b.Prefix}";
        if (item.Title.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
            (item.DeviceClass.Contains("Graphics", StringComparison.OrdinalIgnoreCase) || item.DeviceClass.Contains("الشاشة", StringComparison.OrdinalIgnoreCase) || item.DeviceClass.Contains("Video", StringComparison.OrdinalIgnoreCase)))
            return "GPU:NVIDIA";
        if (item.Title.Contains("Intel", StringComparison.OrdinalIgnoreCase) && item.Title.Contains("Graphics", StringComparison.OrdinalIgnoreCase))
            return "GPU:INTEL";
        string norm = Regex.Replace(item.Title.ToLowerInvariant(), @"for windows 11.*$|- 11.*$|\(64-bit\)|\(20h2.*?\)|utility|driver|update|legion 5 \w+|[^a-z0-9]", "");
        if (norm.Length > 28) norm = norm[..28];
        return $"{item.Source}:{norm}:{item.DeviceClass}";
    }

    private static string ExtractCrossSourceTitleKey(DriverUpdateItem item)
    {
        if (item.IsBiosOrFirmware && ParseLenovoBiosVersion(item.Version) is { } b)
            return $"BIOS:{b.Prefix}";
        if (item.IsBiosOrFirmware && item.Title.Contains("Management Engine", StringComparison.OrdinalIgnoreCase) && item.Title.Contains("Firmware", StringComparison.OrdinalIgnoreCase))
            return "FW:INTEL_ME";
        if (item.Title.Contains("VBIOS", StringComparison.OrdinalIgnoreCase))
            return "FW:VBIOS";
        string norm = item.Title.ToLowerInvariant();
        norm = Regex.Replace(norm, @"for windows 11.*$|for windows 10.*$|-\s*11.*$|-\s*10.*$|\(64-bit\)|\(20h2[^)]*\)|\(version[^)]*\)|legion\s+\d+\s*\w*|utility|driver|vga|graphics|[^a-z0-9]", "");
        if (norm.Length > 24) norm = norm[..24];
        return norm;
    }

    public static async Task<FullDriverScanResult> ScanAllDriverSourcesAsync(
        Action<string>? log = null,
        Action<int, string>? progress = null)
    {
        progress?.Invoke(12, L.T("فحص الأجهزة المحلية والـ BIOS وكروت الشاشة...", "Scanning local devices, BIOS & GPUs..."));
        var localTask = ScanLocalHardwareAsync(log);
        var oemTask = DetectGpuAndOemProfileAsync(log);
        await Task.WhenAll(localTask, oemTask);
        var localDevices = localTask.Result;
        var oemProfile = oemTask.Result;

        progress?.Invoke(35, L.T("فحص كل المصادر الرسمية بالتوازي (WUA + Lenovo + NVIDIA + Catalog)...", "Scanning ALL official sources in parallel (WUA + Lenovo + NVIDIA + Catalog)..."));

        // Run EVERY possible official source in parallel — NEVER stop at the first source!
        var wuaTask = ScanWuaDriverUpdatesAsync(log);

        Task<List<DriverUpdateItem>> vantageTask = !string.IsNullOrWhiteSpace(oemProfile.LenovoMachineType)
            ? TryFetchLenovoVantageXmlCatalogAsync(oemProfile.LenovoMachineType, localDevices, oemProfile, log)
            : Task.FromResult(new List<DriverUpdateItem>());

        Task<List<DriverUpdateItem>> pcSupportTask = !string.IsNullOrWhiteSpace(oemProfile.LenovoMachineType)
            ? TryFetchLenovoPcSupportApiAsync(oemProfile.LenovoMachineType, localDevices, oemProfile, log)
            : Task.FromResult(new List<DriverUpdateItem>());

        // Auto-query Microsoft Update Catalog for up to 12 devices with missing/error drivers
        var brokenHwids = localDevices
            .Where(d => d.StatusCode is "MISSING" or "ERROR" && !string.IsNullOrWhiteSpace(d.HardwareId))
            .Select(d => d.HardwareId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        Task<List<DriverUpdateItem>> missingCatTask = brokenHwids.Count > 0
            ? Task.Run(async () =>
            {
                var found = new List<DriverUpdateItem>();
                foreach (var hw in brokenHwids)
                {
                    try { found.AddRange(await SearchMicrosoftCatalogAsync(hw, log)); } catch { }
                }
                return found;
            })
            : Task.FromResult(new List<DriverUpdateItem>());

        await Task.WhenAll(wuaTask, vantageTask, pcSupportTask, missingCatTask);

        var wuaItems = wuaTask.Result;
        var vantageItems = vantageTask.Result;
        var pcSupportItems = pcSupportTask.Result;
        var missingCatItems = missingCatTask.Result;

        // 1. Merge ALL Lenovo OEM sources (Vantage XML + PC Support API) into full catalog, keeping newest version per package/BIOS!
        var oemMergedByKey = new Dictionary<string, DriverUpdateItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in vantageItems.Concat(pcSupportItems))
        {
            string key = ExtractCrossSourceTitleKey(item);
            if (string.IsNullOrWhiteSpace(key)) key = ExtractPackageDedupKey(item);

            if (!oemMergedByKey.TryGetValue(key, out var existing))
            {
                oemMergedByKey[key] = item;
            }
            else
            {
                int cmp = CompareVersionStrings(item.Version, existing.Version);
                bool preferNew = cmp > 0 || (cmp == 0 && item.ReleaseDateSortKey > existing.ReleaseDateSortKey) ||
                                 (cmp == 0 && existing.InstallStateCode == "CATALOG" && item.InstallStateCode != "CATALOG");
                if (preferNew)
                {
                    // Carry over any known installed version if the newer source didn't have one
                    if (string.IsNullOrWhiteSpace(item.InstalledVersion) && !string.IsNullOrWhiteSpace(existing.InstalledVersion))
                        item.InstalledVersion = existing.InstalledVersion;
                    oemMergedByKey[key] = item;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(existing.InstalledVersion) && !string.IsNullOrWhiteSpace(item.InstalledVersion))
                        existing.InstalledVersion = item.InstalledVersion;
                }
            }
        }

        // Cross-check GPU OEM items strictly against live Win32_VideoController versions (e.g. RTX 5050 591.47 > Lenovo 582.05)
        foreach (var item in oemMergedByKey.Values)
            ReconcileOemItemAgainstLocal(item, localDevices, oemProfile);

        var oemFullCatalog = oemMergedByKey.Values
            .OrderBy(x => x.InstallStateSortRank)
            .ThenBy(x => x.IsBiosOrFirmware ? 0 : 1)
            .ThenByDescending(x => x.ReleaseDateSortKey)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 2. Build strict NEW UPDATES ONLY list (no already-installed drivers!)
        var newUpdates = new List<DriverUpdateItem>();
        newUpdates.AddRange(wuaItems);

        // Include live NVIDIA WHQL driver update if newer than installed GPU driver
        foreach (var gpu in oemProfile.Gpus.Where(g => g.Vendor == "NVIDIA" && g.HasUpdate && !string.IsNullOrWhiteSpace(g.LatestOfficialVersion)))
        {
            newUpdates.Add(new DriverUpdateItem
            {
                Id = $"nv_whql_{gpu.LatestOfficialVersion}",
                Title = $"NVIDIA GeForce Game Ready / WHQL ({gpu.Name})",
                DeviceClass = L.T("كرت الشاشة", "Graphics"),
                InstalledVersion = gpu.FormattedVersion,
                Version = gpu.LatestOfficialVersion,
                ReleaseDate = DateTime.Now.ToString("yyyy-MM-dd"),
                HardwareId = "NVIDIA:WHQL",
                DownloadUrl = string.IsNullOrWhiteSpace(gpu.LatestOfficialUrl) ? gpu.OfficialPageUrl : gpu.LatestOfficialUrl,
                ProductPageUrl = gpu.OfficialPageUrl,
                Source = DriverSourceType.NvidiaOfficial,
                IsWhql = true,
                IsBiosOrFirmware = false,
                IsVerifiedNewUpdate = true,
                InstallStateCode = "UPDATE",
                Selected = false
            });
        }

        // Include ONLY genuinely NEW OEM updates (including newer BIOS like QNCN41WW vs QNCN38WW!)
        newUpdates.AddRange(oemFullCatalog.Where(x => x.IsVerifiedNewUpdate && x.InstallStateCode == "UPDATE"));

        // Include auto-found Catalog hits for broken/missing hardware
        var seenCat = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coveredHwids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in missingCatItems)
        {
            if (seenCat.Add(c.CatalogUpdateId + c.Title))
            {
                c.InstallStateCode = "UPDATE";
                c.IsVerifiedNewUpdate = true;
                newUpdates.Add(c);
                if (!string.IsNullOrWhiteSpace(c.HardwareId))
                    coveredHwids.Add(c.HardwareId);
            }
        }

        // Surface any still-unresolved missing devices (Err 28/1/18) directly in NewUpdates
        foreach (var dev in localDevices.Where(d => d.StatusCode is "MISSING" or "ERROR"))
        {
            if (!string.IsNullOrWhiteSpace(dev.HardwareId) && coveredHwids.Contains(dev.HardwareId))
                continue;
            newUpdates.Add(new DriverUpdateItem
            {
                Id = $"missing_{dev.HardwareId}_{dev.Name}",
                Title = dev.Name,
                DeviceClass = dev.DeviceClass,
                Version = L.T($"بحاجة لتعريف (Err {dev.ConfigManagerErrorCode})", $"Driver Needed (Err {dev.ConfigManagerErrorCode})"),
                HardwareId = dev.HardwareId,
                Source = DriverSourceType.WuaOfficial,
                IsWhql = false,
                IsMissingDevicePlaceholder = true,
                IsVerifiedNewUpdate = false,
                InstallStateCode = "MISSING",
                Selected = false
            });
        }

        newUpdates = newUpdates
            .OrderBy(x => x.IsBiosOrFirmware ? 0 : (x.IsMissingDevicePlaceholder ? 1 : 2))
            .ThenByDescending(x => x.ReleaseDateSortKey)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        progress?.Invoke(100, L.T("اكتمل الفحص الشامل لكل المصادر!", "All-source driver scan complete!"));
        log?.Invoke(L.T(
            $"[ملخص التعريفات] تحديثات جديدة فعلياً: {newUpdates.Count(u => !u.IsMissingDevicePlaceholder)} | أجهزة ناقصة: {newUpdates.Count(u => u.IsMissingDevicePlaceholder)}.",
            $"[Drivers Summary] Genuine new updates: {newUpdates.Count(u => !u.IsMissingDevicePlaceholder)} | Missing devices: {newUpdates.Count(u => u.IsMissingDevicePlaceholder)}."));

        return new FullDriverScanResult(localDevices, oemProfile, newUpdates, oemFullCatalog);
    }

    private static void ReconcileOemItemAgainstLocal(
        DriverUpdateItem item,
        IReadOnlyList<LocalHardwareDeviceItem> localDevices,
        GpuOemProfile oem)
    {
        // 1. BIOS exact prefix + build comparison
        if (item.IsBiosOrFirmware && ParseLenovoBiosVersion(item.Version) is { } candBios &&
            ParseLenovoBiosVersion(oem.CurrentBiosVersion) is { } curBios &&
            candBios.Prefix == curBios.Prefix)
        {
            item.InstalledVersion = oem.CurrentBiosVersion;
            if (candBios.Build > curBios.Build)
            {
                item.InstallStateCode = "UPDATE";
                item.IsVerifiedNewUpdate = true;
            }
            else if (candBios.Build == curBios.Build)
            {
                item.InstallStateCode = "INSTALLED";
                item.IsVerifiedNewUpdate = false;
            }
            else
            {
                item.InstallStateCode = "OLDER";
                item.IsVerifiedNewUpdate = false;
            }
            return;
        }

        // 2. Discrete NVIDIA GPU version comparison (582.05 vs 591.47!)
        if (item.Title.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
            (item.DeviceClass.Contains("Graphics", StringComparison.OrdinalIgnoreCase) || item.DeviceClass.Contains("الشاشة", StringComparison.OrdinalIgnoreCase)))
        {
            var nv = oem.Gpus.FirstOrDefault(g => g.Vendor == "NVIDIA");
            if (nv != null && !string.IsNullOrWhiteSpace(nv.InstalledVersion))
            {
                string candFmt = FormatNvidiaVersion(item.Version);
                item.InstalledVersion = nv.FormattedVersion;
                int cmp = CompareVersionStrings(candFmt, nv.FormattedVersion);
                if (cmp > 0)
                {
                    item.InstallStateCode = "UPDATE";
                    item.IsVerifiedNewUpdate = true;
                }
                else if (cmp == 0)
                {
                    item.InstallStateCode = "INSTALLED";
                    item.IsVerifiedNewUpdate = false;
                }
                else
                {
                    item.InstallStateCode = "OLDER";
                    item.IsVerifiedNewUpdate = false;
                }
                return;
            }
        }

        // 3. Intel Graphics GPU comparison
        if (item.Title.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            item.Title.Contains("Graphics", StringComparison.OrdinalIgnoreCase))
        {
            var igpu = oem.Gpus.FirstOrDefault(g => g.Vendor == "Intel");
            if (igpu != null && !string.IsNullOrWhiteSpace(igpu.InstalledVersion))
            {
                item.InstalledVersion = igpu.InstalledVersion;
                int cmp = CompareVersionStrings(item.Version, igpu.InstalledVersion);
                item.InstallStateCode = cmp > 0 ? "UPDATE" : (cmp == 0 ? "INSTALLED" : "OLDER");
                item.IsVerifiedNewUpdate = cmp > 0;
                return;
            }
        }

        // 4. If already strictly classified by Vantage XML rules, keep it
        if (item.InstallStateCode is "UPDATE" or "INSTALLED" or "OLDER" && !string.IsNullOrWhiteSpace(item.InstalledVersion))
            return;

        // 5. Fallback keyword match against local signed drivers for PC Support items without XML rules
        string[] keywords = Regex.Split(item.Title.ToLowerInvariant(), @"[^a-z0-9]+")
            .Where(w => w.Length >= 4 && w is not ("driver" or "windows" or "lenovo" or "legion" or "update" or "utility" or "series" or "version" or "64bit" or "spb" or "for" or "with"))
            .Distinct()
            .ToArray();
        if (keywords.Length >= 2)
        {
            var match = localDevices.FirstOrDefault(d =>
            {
                if (string.IsNullOrWhiteSpace(d.DriverVersion)) return false;
                string hay = $"{d.Name} {d.Provider} {d.Manufacturer}".ToLowerInvariant();
                int hits = keywords.Count(k => hay.Contains(k));
                return hits >= Math.Min(2, keywords.Length);
            });
            if (match != null)
            {
                item.InstalledVersion = match.DriverVersion;
                int cmp = CompareVersionStrings(item.Version, match.DriverVersion);
                if (cmp > 0)
                {
                    item.InstallStateCode = "UPDATE";
                    item.IsVerifiedNewUpdate = true;
                }
                else if (cmp == 0)
                {
                    item.InstallStateCode = "INSTALLED";
                    item.IsVerifiedNewUpdate = false;
                }
                else
                {
                    item.InstallStateCode = "OLDER";
                    item.IsVerifiedNewUpdate = false;
                }
            }
        }
    }

    public static async Task<List<DriverUpdateItem>> ScanLenovoVantageUpdatesAsync(string machineType, Action<string>? log = null)
    {
        var oem = await DetectGpuAndOemProfileAsync();
        var local = await ScanLocalHardwareAsync();
        var t1 = TryFetchLenovoVantageXmlCatalogAsync(machineType, local, oem, log);
        var t2 = TryFetchLenovoPcSupportApiAsync(machineType, local, oem, log);
        await Task.WhenAll(t1, t2);
        var merged = new Dictionary<string, DriverUpdateItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in t1.Result.Concat(t2.Result))
        {
            string k = ExtractCrossSourceTitleKey(it);
            if (!merged.TryGetValue(k, out var ex) || CompareVersionStrings(it.Version, ex.Version) > 0)
                merged[k] = it;
        }
        return merged.Values.ToList();
    }

    // ==================== VANTAGE XML RULE EVALUATOR (PORTED FROM LENOVO LEGION TOOLKIT) ====================
    private static (bool IsApplicable, bool NeedsUpdate, string InstalledVersion, string MatchedHwid) EvaluateVantageXmlRules(
        System.Xml.XmlDocument pDoc,
        IReadOnlyList<LocalHardwareDeviceItem> localDevices,
        string currentBiosVersion)
    {
        string matchedVer = "";
        string matchedHwid = "";

        bool EvalNode(System.Xml.XmlNode node, bool isDependencyMode)
        {
            switch (node.Name)
            {
                case "And":
                {
                    bool any = false;
                    foreach (System.Xml.XmlNode ch in node.ChildNodes)
                    {
                        if (ch.NodeType != System.Xml.XmlNodeType.Element) continue;
                        any = true;
                        if (!EvalNode(ch, isDependencyMode)) return false;
                    }
                    return any;
                }
                case "Or":
                {
                    bool any = false;
                    foreach (System.Xml.XmlNode ch in node.ChildNodes)
                    {
                        if (ch.NodeType != System.Xml.XmlNodeType.Element) continue;
                        any = true;
                        if (EvalNode(ch, isDependencyMode)) return true;
                    }
                    return !any;
                }
                case "Not":
                {
                    foreach (System.Xml.XmlNode ch in node.ChildNodes)
                    {
                        if (ch.NodeType == System.Xml.XmlNodeType.Element)
                            return !EvalNode(ch, isDependencyMode);
                    }
                    return true;
                }
                case "_OS":
                    return node.SelectNodes("OS")?.Cast<System.Xml.XmlNode>()
                        .Any(n => (n.InnerText ?? "").Contains("WIN11", StringComparison.OrdinalIgnoreCase)) ?? true;
                case "_WindowsBuildVersion":
                case "_CPUAddressWidth":
                    return true;
                case "_PnPID":
                {
                    string hwid = (node.InnerText ?? "").Trim();
                    if (string.IsNullOrEmpty(hwid)) return true;
                    return localDevices.Any(d => d.HardwareId.StartsWith(hwid, StringComparison.OrdinalIgnoreCase));
                }
                case "_Bios":
                {
                    var cur = ParseLenovoBiosVersion(currentBiosVersion);
                    if (!cur.HasValue) return true;
                    matchedVer = currentBiosVersion;
                    var levels = node.SelectNodes("Level")?.Cast<System.Xml.XmlNode>()
                        .Select(n => (n.InnerText ?? "").Trim())
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToList() ?? new List<string>();
                    if (levels.Count == 0) return true;
                    if (isDependencyMode)
                    {
                        return levels.Any(lv =>
                        {
                            var parsed = ParseLenovoBiosVersion(lv);
                            return parsed.HasValue && parsed.Value.Prefix == cur.Value.Prefix;
                        });
                    }
                    // DetectInstall: package is installed if current BIOS >= target level
                    return levels.All(lv =>
                    {
                        var parsed = ParseLenovoBiosVersion(lv);
                        return parsed.HasValue && parsed.Value.Prefix == cur.Value.Prefix && cur.Value.Build >= parsed.Value.Build;
                    });
                }
                case "_Driver":
                {
                    var hwids = node.SelectNodes("HardwareID")?.Cast<System.Xml.XmlNode>()
                        .Select(n => (n.InnerText ?? "").Trim())
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToList() ?? new List<string>();
                    string reqVer = node.SelectSingleNode("Version")?.InnerText?.Trim() ?? "";
                    string reqDateStr = node.SelectSingleNode("Date")?.InnerText?.Trim() ?? "";
                    if (hwids.Count == 0) return isDependencyMode;

                    var dev = localDevices.FirstOrDefault(d =>
                        hwids.Any(h => d.HardwareId.StartsWith(h, StringComparison.OrdinalIgnoreCase)));
                    if (dev == null) return false;

                    matchedVer = dev.DriverVersion;
                    matchedHwid = dev.HardwareId;

                    bool installedMatchesOrNewer = true;
                    if (!string.IsNullOrEmpty(reqVer) && !string.IsNullOrEmpty(dev.DriverVersion))
                        installedMatchesOrNewer = CompareVersionStrings(dev.DriverVersion, reqVer) >= 0;
                    if (installedMatchesOrNewer &&
                        DateTime.TryParse(reqDateStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var reqDt) &&
                        DateTime.TryParse(dev.DriverDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var devDt) &&
                        CompareVersionStrings(dev.DriverVersion, reqVer) == 0)
                    {
                        installedMatchesOrNewer = devDt >= reqDt;
                    }

                    return isDependencyMode ? !installedMatchesOrNewer : installedMatchesOrNewer;
                }
                default:
                    return true;
            }
        }

        bool isApplicable = true;
        var deps = pDoc.SelectSingleNode("/Package/Dependencies");
        if (deps != null && deps.HasChildNodes)
        {
            isApplicable = true;
            foreach (System.Xml.XmlNode ch in deps.ChildNodes)
            {
                if (ch.NodeType == System.Xml.XmlNodeType.Element && !EvalNode(ch, isDependencyMode: true))
                {
                    isApplicable = false;
                    break;
                }
            }
        }

        bool alreadyInstalled = false;
        var det = pDoc.SelectSingleNode("/Package/DetectInstall");
        if (det != null && det.HasChildNodes)
        {
            alreadyInstalled = true;
            foreach (System.Xml.XmlNode ch in det.ChildNodes)
            {
                if (ch.NodeType == System.Xml.XmlNodeType.Element && !EvalNode(ch, isDependencyMode: false))
                {
                    alreadyInstalled = false;
                    break;
                }
            }
        }

        return (isApplicable, isApplicable && !alreadyInstalled, matchedVer, matchedHwid);
    }

    private static async Task<List<DriverUpdateItem>> TryFetchLenovoVantageXmlCatalogAsync(
        string mtm,
        IReadOnlyList<LocalHardwareDeviceItem> localDevices,
        GpuOemProfile oem,
        Action<string>? log)
    {
        var items = new List<DriverUpdateItem>();
        string cleanMtm = (mtm ?? "").Trim().ToUpperInvariant();
        if (cleanMtm.Length != 4) return items;

        try
        {
            var defs = new List<(string Location, string Category)>();
            async Task LoadCatalogXmlAsync(string suffix, bool biosOnly)
            {
                string catalogUrl = $"https://download.lenovo.com/catalog/{cleanMtm}_{suffix}.xml";
                using var req = new HttpRequestMessage(HttpMethod.Get, catalogUrl)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                using var resp = await CatalogHttp.SendAsync(req);
                if (!resp.IsSuccessStatusCode) return;
                string catalogXml = await resp.Content.ReadAsStringAsync();
                var doc = new System.Xml.XmlDocument();
                doc.LoadXml(catalogXml);
                var nodes = doc.SelectNodes("/packages/package");
                if (nodes == null) return;
                foreach (System.Xml.XmlNode n in nodes)
                {
                    string loc = n.SelectSingleNode("location")?.InnerText?.Trim() ?? "";
                    string cat = n.SelectSingleNode("category")?.InnerText?.Trim() ?? "Driver";
                    if (biosOnly && !cat.Contains("BIOS", StringComparison.OrdinalIgnoreCase) && !cat.Contains("UEFI", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(loc) && loc.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        defs.Add((loc, cat));
                }
            }

            log?.Invoke(L.T(
                $"[Lenovo Vantage] جارٍ فحص الكتالوج الرسمي: {cleanMtm}_win11.xml...",
                $"[Lenovo Vantage] Fetching official catalog: {cleanMtm}_win11.xml..."));
            await LoadCatalogXmlAsync("win11", biosOnly: false);

            // Fallback: check win10 catalog strictly for BIOS if win11 XML had no BIOS package
            if (!defs.Any(d => d.Category.Contains("BIOS", StringComparison.OrdinalIgnoreCase) || d.Category.Contains("UEFI", StringComparison.OrdinalIgnoreCase)))
                await LoadCatalogXmlAsync("win10", biosOnly: true);

            if (defs.Count == 0) return items;

            using var sem = new SemaphoreSlim(6);
            var bag = new System.Collections.Concurrent.ConcurrentBag<DriverUpdateItem>();
            string productPage = $"https://pcsupport.lenovo.com/us/en/products/{cleanMtm.ToLowerInvariant()}/downloads/driver-list";

            // NO .Take(45) cap — fetch EVERY package in the official catalog!
            var tasks = defs.DistinctBy(d => d.Location, StringComparer.OrdinalIgnoreCase).Select(async def =>
            {
                await sem.WaitAsync();
                try
                {
                    using var pReq = new HttpRequestMessage(HttpMethod.Get, def.Location)
                    {
                        Version = HttpVersion.Version11,
                        VersionPolicy = HttpVersionPolicy.RequestVersionExact
                    };
                    using var pResp = await CatalogHttp.SendAsync(pReq);
                    if (!pResp.IsSuccessStatusCode) return;

                    string pkgXml = await pResp.Content.ReadAsStringAsync();
                    var pDoc = new System.Xml.XmlDocument();
                    pDoc.LoadXml(pkgXml);

                    string id = pDoc.SelectSingleNode("/Package/@id")?.InnerText?.Trim() ?? Guid.NewGuid().ToString("N");
                    string version = pDoc.SelectSingleNode("/Package/@version")?.InnerText?.Trim() ?? "";
                    string title = pDoc.SelectSingleNode("/Package/Title/Desc")?.InnerText?.Trim() ?? id;
                    string releaseDate = pDoc.SelectSingleNode("/Package/ReleaseDate")?.InnerText?.Trim() ?? "";
                    string fileName = pDoc.SelectSingleNode("/Package/Files/Installer/File/Name")?.InnerText?.Trim() ?? "";
                    string crcOrSha = pDoc.SelectSingleNode("/Package/Files/Installer/File/CRC")?.InnerText?.Trim() ?? "";
                    string sizeRaw = pDoc.SelectSingleNode("/Package/Files/Installer/File/Size")?.InnerText?.Trim() ?? "";
                    string readmeName = pDoc.SelectSingleNode("/Package/Files/Readme/File/Name")?.InnerText?.Trim() ?? "";

                    if (string.IsNullOrWhiteSpace(fileName)) return;
                    int slashIdx = def.Location.LastIndexOf('/');
                    if (slashIdx <= 0) return;
                    string baseLoc = def.Location[..slashIdx];
                    string dlUrl = $"{baseLoc}/{fileName}";
                    string readmeUrl = string.IsNullOrWhiteSpace(readmeName) ? "" : $"{baseLoc}/{readmeName}";

                    long szBytes = 0;
                    string sizeText = "";
                    if (long.TryParse(sizeRaw, out szBytes) && szBytes > 0)
                        sizeText = szBytes >= 1048576 ? $"{szBytes / 1048576.0:F1} MB" : $"{szBytes / 1024.0:F0} KB";

                    bool isBios = def.Category.Contains("BIOS", StringComparison.OrdinalIgnoreCase) ||
                                  def.Category.Contains("UEFI", StringComparison.OrdinalIgnoreCase) ||
                                  def.Category.Contains("Firmware", StringComparison.OrdinalIgnoreCase) ||
                                  title.Contains("BIOS", StringComparison.OrdinalIgnoreCase) ||
                                  title.Contains("UEFI", StringComparison.OrdinalIgnoreCase) ||
                                  title.Contains("Firmware", StringComparison.OrdinalIgnoreCase);

                    var (applicable, needsUpdate, instVer, matchedHwid) = EvaluateVantageXmlRules(pDoc, localDevices, oem.CurrentBiosVersion);

                    string stateCode;
                    bool isNew;
                    if (isBios && ParseLenovoBiosVersion(version) is { } cb && ParseLenovoBiosVersion(oem.CurrentBiosVersion) is { } ob && cb.Prefix == ob.Prefix)
                    {
                        instVer = oem.CurrentBiosVersion;
                        stateCode = cb.Build > ob.Build ? "UPDATE" : (cb.Build == ob.Build ? "INSTALLED" : "OLDER");
                        isNew = cb.Build > ob.Build;
                    }
                    else if (!string.IsNullOrWhiteSpace(instVer))
                    {
                        int cmp = CompareVersionStrings(version, instVer);
                        stateCode = cmp > 0 ? "UPDATE" : (cmp == 0 ? "INSTALLED" : "OLDER");
                        isNew = cmp > 0 || (needsUpdate && cmp >= 0);
                    }
                    else
                    {
                        stateCode = needsUpdate ? "UPDATE" : "CATALOG";
                        isNew = needsUpdate;
                    }

                    bag.Add(new DriverUpdateItem
                    {
                        Id = $"lnv_{id}",
                        Title = title,
                        DeviceClass = NormalizeDriverCategory(def.Category),
                        Version = version,
                        InstalledVersion = instVer,
                        ReleaseDate = DateTime.TryParse(releaseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.ToString("yyyy-MM-dd") : releaseDate,
                        SizeText = sizeText,
                        SizeBytes = szBytes,
                        HardwareId = string.IsNullOrWhiteSpace(matchedHwid) ? $"LENOVO:{cleanMtm}" : matchedHwid,
                        DownloadUrl = dlUrl,
                        ProductPageUrl = productPage,
                        ExpectedSha256 = Regex.IsMatch(crcOrSha, @"^[0-9a-fA-F]{64}$") ? crcOrSha.ToLowerInvariant() : "",
                        ReadmeUrl = readmeUrl,
                        Source = DriverSourceType.LenovoVantage,
                        IsWhql = !isBios,
                        IsBiosOrFirmware = isBios,
                        IsVerifiedNewUpdate = isNew,
                        InstallStateCode = stateCode,
                        Selected = false
                    });
                }
                catch { }
                finally { sem.Release(); }
            });

            await Task.WhenAll(tasks);
            items = bag.ToList();
            log?.Invoke(L.T(
                $"[Lenovo Vantage] تم تحليل {items.Count} حزمة رسمية للموديل {cleanMtm} (الجديدة فعلياً: {items.Count(x => x.InstallStateCode == "UPDATE")}).",
                $"[Lenovo Vantage] Analyzed {items.Count} official package(s) for {cleanMtm} (new updates: {items.Count(x => x.InstallStateCode == "UPDATE")})."));
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[Lenovo Vantage] تعذّر الوصول للكتالوج ({ex.Message}).", $"[Lenovo Vantage] Catalog fetch failed ({ex.Message})."));
        }
        return items;
    }

    private static long ParseSizeTextToBytes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        var m = Regex.Match(raw, @"(\d+(?:\.\d+)?)\s*(GB|MB|KB|B)", RegexOptions.IgnoreCase);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return 0;
        return m.Groups[2].Value.ToUpperInvariant() switch
        {
            "GB" => (long)(v * 1073741824.0),
            "MB" => (long)(v * 1048576.0),
            "KB" => (long)(v * 1024.0),
            _ => (long)v
        };
    }

    private static async Task<List<DriverUpdateItem>> TryFetchLenovoPcSupportApiAsync(
        string mtm,
        IReadOnlyList<LocalHardwareDeviceItem> localDevices,
        GpuOemProfile oem,
        Action<string>? log)
    {
        var items = new List<DriverUpdateItem>();
        string cleanMtm = (mtm ?? "").Trim().ToUpperInvariant();
        if (cleanMtm.Length != 4) return items;

        string url = $"https://pcsupport.lenovo.com/us/en/api/v4/downloads/drivers?productId={Uri.EscapeDataString(cleanMtm)}";
        string productPage = $"https://pcsupport.lenovo.com/us/en/products/{cleanMtm.ToLowerInvariant()}/downloads/driver-list";
        string json = "";

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                req.Headers.Referrer = new Uri("https://pcsupport.lenovo.com/");
                using var resp = await CatalogHttp.SendAsync(req);
                if (!resp.IsSuccessStatusCode) continue;
                json = await resp.Content.ReadAsStringAsync();
                if (!string.IsNullOrWhiteSpace(json)) break;
            }
            catch (Exception ex)
            {
                if (attempt == 2)
                    log?.Invoke(L.T($"[Lenovo PC Support] تعذّر جلب القائمة ({ex.Message}).", $"[Lenovo PC Support] API fetch failed ({ex.Message})."));
                await Task.Delay(500);
            }
        }
        if (string.IsNullOrWhiteSpace(json)) return items;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("body", out var body) ||
                !body.TryGetProperty("DownloadItems", out var dlItems) ||
                dlItems.ValueKind != JsonValueKind.Array)
                return items;

            foreach (var d in dlItems.EnumerateArray())
            {
                string id = d.TryGetProperty("ID", out var idEl) ? idEl.ToString() : Guid.NewGuid().ToString("N");
                string title = d.TryGetProperty("Title", out var tEl) ? (tEl.GetString() ?? "") : "";
                string catRaw = d.TryGetProperty("Category", out var cEl) && cEl.TryGetProperty("Name", out var cnEl)
                    ? (cnEl.GetString() ?? "Driver") : "Driver";
                string ver = d.TryGetProperty("SummaryInfo", out var sEl) && sEl.TryGetProperty("Version", out var vEl)
                    ? (vEl.GetString() ?? "") : "";

                bool isBios = catRaw.Contains("BIOS", StringComparison.OrdinalIgnoreCase) ||
                              catRaw.Contains("UEFI", StringComparison.OrdinalIgnoreCase) ||
                              catRaw.Contains("Firmware", StringComparison.OrdinalIgnoreCase) ||
                              title.Contains("BIOS", StringComparison.OrdinalIgnoreCase) ||
                              title.Contains("UEFI", StringComparison.OrdinalIgnoreCase) ||
                              title.Contains("Firmware", StringComparison.OrdinalIgnoreCase);

                // NEVER drop BIOS/UEFI/Firmware by OS filter — user wants full visibility of BIOS updates!
                if (!isBios &&
                    d.TryGetProperty("OperatingSystemKeys", out var osArr) &&
                    osArr.ValueKind == JsonValueKind.Array && osArr.GetArrayLength() > 0)
                {
                    bool win11Ok = osArr.EnumerateArray().Any(o =>
                    {
                        string osStr = o.GetString() ?? "";
                        return osStr.Contains("Windows 11", StringComparison.OrdinalIgnoreCase) ||
                               osStr.Contains("OS Independent", StringComparison.OrdinalIgnoreCase) ||
                               osStr.Contains("All", StringComparison.OrdinalIgnoreCase);
                    });
                    if (!win11Ok) continue;
                }

                if (!d.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Array) continue;
                JsonElement? mainExe = null;
                JsonElement? armExe = null;
                JsonElement? mainZip = null;
                string readmeUrl = "";

                foreach (var f in files.EnumerateArray())
                {
                    string fType = f.TryGetProperty("TypeString", out var ftEl) ? (ftEl.GetString() ?? "") : "";
                    string fUrl = f.TryGetProperty("URL", out var fuEl) ? (fuEl.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(fUrl) || fUrl.Contains("~hmac=", StringComparison.OrdinalIgnoreCase))
                    {
                        if ((fType.Equals("txt readme", StringComparison.OrdinalIgnoreCase) || fType.Equals("html", StringComparison.OrdinalIgnoreCase)) && string.IsNullOrEmpty(readmeUrl) && !string.IsNullOrWhiteSpace(fUrl))
                            readmeUrl = fUrl;
                        continue;
                    }
                    bool isArm = fUrl.Contains("arm64", StringComparison.OrdinalIgnoreCase);
                    if (fType.Equals("exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!isArm && mainExe == null) mainExe = f;
                        else if (armExe == null) armExe = f;
                    }
                    else if (fType.Equals("zip", StringComparison.OrdinalIgnoreCase) && mainZip == null)
                    {
                        mainZip = f;
                    }
                    else if ((fType.Equals("txt readme", StringComparison.OrdinalIgnoreCase) || fType.Equals("html", StringComparison.OrdinalIgnoreCase)) && string.IsNullOrEmpty(readmeUrl))
                    {
                        readmeUrl = fUrl;
                    }
                }

                var chosen = mainExe ?? mainZip ?? armExe;
                if (chosen == null) continue;

                var mf = chosen.Value;
                string dlUrl = mf.TryGetProperty("URL", out var uEl) ? (uEl.GetString() ?? "") : "";
                string szText = mf.TryGetProperty("Size", out var szEl) ? (szEl.GetString() ?? "") : "";
                string sha = mf.TryGetProperty("SHA256", out var shEl) ? (shEl.GetString() ?? "").Trim() : "";
                string relDate = "";
                if (mf.TryGetProperty("Date", out var dEl) && dEl.TryGetProperty("Unix", out var uxEl) && uxEl.TryGetInt64(out long unixMs))
                    relDate = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToString("yyyy-MM-dd");

                var item = new DriverUpdateItem
                {
                    Id = $"lnvsup_{id}",
                    Title = title,
                    DeviceClass = NormalizeDriverCategory(catRaw),
                    Version = ver,
                    ReleaseDate = relDate,
                    SizeText = szText,
                    SizeBytes = ParseSizeTextToBytes(szText),
                    HardwareId = $"LENOVO:{cleanMtm}",
                    DownloadUrl = dlUrl,
                    ProductPageUrl = productPage,
                    ExpectedSha256 = Regex.IsMatch(sha, @"^[0-9a-fA-F]{64}$") ? sha.ToLowerInvariant() : "",
                    ReadmeUrl = readmeUrl,
                    Source = DriverSourceType.LenovoSupport,
                    IsWhql = !isBios,
                    IsBiosOrFirmware = isBios,
                    IsVerifiedNewUpdate = false,
                    InstallStateCode = "CATALOG",
                    Selected = false
                };

                // Immediately classify BIOS & GPU & matching local drivers
                ReconcileOemItemAgainstLocal(item, localDevices, oem);
                items.Add(item);
            }

            log?.Invoke(L.T(
                $"[Lenovo PC Support] تم جلب {items.Count} حزمة رسمية للموديل {cleanMtm} (منها {items.Count(x => x.IsBiosOrFirmware)} BIOS/Firmware).",
                $"[Lenovo PC Support] Loaded {items.Count} official package(s) for {cleanMtm} ({items.Count(x => x.IsBiosOrFirmware)} BIOS/Firmware)."));
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[Lenovo PC Support] تعذّر قراءة البيانات ({ex.Message}).", $"[Lenovo PC Support] Parse error ({ex.Message})."));
        }
        return items;
    }

    public static async Task<DriverInstallSummary> DownloadAndLaunchLenovoOemPackageAsync(
        DriverUpdateItem item,
        Action<string>? log = null,
        Action<int, string>? progress = null)
    {
        var summary = new DriverInstallSummary();
        if (string.IsNullOrWhiteSpace(item.DownloadUrl) || !Uri.TryCreate(item.DownloadUrl, UriKind.Absolute, out var uri))
        {
            summary.Failed = 1;
            return summary;
        }

        // Strict host allowlist: only official lenovo.com HTTPS downloads
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
            !(uri.Host.Equals("download.lenovo.com", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".lenovo.com", StringComparison.OrdinalIgnoreCase)))
        {
            summary.Failed = 1;
            log?.Invoke(L.T(
                $"[حماية Lenovo] تم رفض رابط خارج نطاق lenovo.com الرسمي: {uri.Host}",
                $"[Lenovo Guard] Rejected non-Lenovo host: {uri.Host}"));
            return summary;
        }

        string safeName = Regex.Replace(Path.GetFileName(uri.LocalPath), @"[^A-Za-z0-9._\-]", "_");
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "lenovo_package.exe";
        string workDir = Path.Combine(Path.GetTempPath(), "Win11Cleaner_Lenovo");
        Directory.CreateDirectory(workDir);
        string destPath = Path.Combine(workDir, safeName);

        try
        {
            progress?.Invoke(15, L.T($"جارٍ تنزيل الحزمة الرسمية من Lenovo: {safeName}...", $"Downloading official Lenovo package: {safeName}..."));
            log?.Invoke(L.T($"[Lenovo OEM] تنزيل {item.Title} ({uri.Host})...", $"[Lenovo OEM] Downloading {item.Title} ({uri.Host})..."));

            using (var dlReq = new HttpRequestMessage(HttpMethod.Get, uri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            })
            using (var dlResp = await CatalogHttp.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead))
            {
                dlResp.EnsureSuccessStatusCode();
                await using var netStream = await dlResp.Content.ReadAsStreamAsync();
                await using var fs = File.Create(destPath);
                await netStream.CopyToAsync(fs);
            }

            if (Regex.IsMatch(item.ExpectedSha256 ?? "", @"^[0-9a-fA-F]{64}$"))
            {
                progress?.Invoke(65, L.T("التحقق من البصمة الأمنية SHA-256...", "Verifying SHA-256 checksum..."));
                string actual = UpdaterService.ComputeSha256Lower(destPath);
                if (!actual.Equals(item.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(destPath); } catch { }
                    summary.Failed = 1;
                    log?.Invoke(L.T(
                        $"[حماية Lenovo] عدم تطابق بصمة SHA-256 للحزمة {safeName}! تم حذفها فوراً.",
                        $"[Lenovo Guard] SHA-256 mismatch for {safeName}! File deleted."));
                    return summary;
                }
                log?.Invoke(L.T($"[حماية Lenovo] تطابقت بصمة SHA-256 ({actual[..12]}...).", $"[Lenovo Guard] SHA-256 verified ({actual[..12]}...)."));
            }

            if (destPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Invoke(82, L.T("التحقق من التوقيع الرقمي للمثبّت الرسمي...", "Checking official Authenticode signature..."));
                string escPath = destPath.Replace("'", "''");
                var sigRes = await ProcessHelper.RunPowerShellAsync(
                    $"(Get-AuthenticodeSignature -LiteralPath '{escPath}').Status", 45_000);
                string status = (sigRes.StdOut ?? "").Trim();
                if (!status.Equals("Valid", StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(destPath); } catch { }
                    summary.Failed = 1;
                    log?.Invoke(L.T(
                        $"[حماية Lenovo] تم رفض المثبّت لأن التوقيع الرقمي غير صالح ({status})!",
                        $"[Lenovo Guard] Installer rejected — Authenticode status: {status}!"));
                    return summary;
                }

                progress?.Invoke(100, L.T("تم التحقق — جارٍ تشغيل المثبّت الرسمي لـ Lenovo...", "Verified — launching official Lenovo installer..."));
                ProcessHelper.LaunchDetached(destPath);
                log?.Invoke(L.T(
                    $"[Lenovo OEM] تم فتح المثبّت الرسمي الموثّق: {safeName}",
                    $"[Lenovo OEM] Launched verified official installer: {safeName}"));
            }
            else
            {
                progress?.Invoke(100, L.T("اكتمل التنزيل — جارٍ فتح مجلد الحزمة...", "Downloaded — opening package folder..."));
                ProcessHelper.LaunchDetached("explorer.exe", $"/select,\"{destPath}\"");
            }

            summary.Succeeded = 1;
            summary.Details.Add(safeName);
        }
        catch (Exception ex)
        {
            summary.Failed = 1;
            log?.Invoke(L.T($"[خطأ Lenovo OEM] {ex.Message}", $"[Lenovo OEM Error] {ex.Message}"));
        }
        return summary;
    }
}
